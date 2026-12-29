using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;

namespace SharpMUSH.Messaging.NATS;

/// <summary>
/// Reads the bus streams, this process's consumers and the account's JetStream storage on an interval
/// and hands the figures to <see cref="NatsMessagingMetrics"/>. Warns when a stream or the storage
/// budget is four-fifths full, which is when a discard-new stream is about to start refusing work.
/// Repairs a consumed stream that lost its numbering, see <see cref="RepairRewindAsync"/>.
/// </summary>
public sealed class NatsBrokerMonitor(
	NatsOptions options,
	NatsMessagingMetrics metrics,
	ILogger<NatsBrokerMonitor> logger,
	NatsConsumerRegistry? registry = null) : BackgroundService
{
	private const double WarnFraction = 0.8;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await using var nats = new NatsConnection(new NatsOpts { Url = options.Url });
				await nats.ConnectAsync();
				var js = new NatsJSContext(nats);
				using var timer = new PeriodicTimer(options.MonitorInterval);
				do
				{
					await CheckAsync(js, stoppingToken);
				} while (await timer.WaitForNextTickAsync(stoppingToken));
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				return;
			}
			catch (Exception ex)
			{
				// Monitoring must never take the host down: a broker outage is reported by readiness, and
				// the next reading resumes once it is back.
				logger.LogWarning(ex, "[NATS-MONITOR] Could not read broker figures; retrying after {Interval}", options.MonitorInterval);
				try { await Task.Delay(options.MonitorInterval, stoppingToken); }
				catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
			}
		}
	}

	/// <summary>One reading: records it, and repairs or warns about what it shows.</summary>
	internal async Task CheckAsync(INatsJSContext js, CancellationToken ct)
	{
		var snapshot = await ReadAsync(js, ct);
		metrics.Record(snapshot);
		WarnWhenNearlyFull(snapshot);
		await RepairRewindAsync(js, snapshot, ct);
	}

	/// <summary>
	/// Moves a stream's numbering past the furthest of this process's consumers when it is behind it. A
	/// broker that lost power can restore a stream numbered from an earlier point while its durable
	/// consumers keep the sequence they had reached; they then wait for messages the stream will not number
	/// for a long time, and everything published until then goes unread. Purging up to a sequence above the
	/// last one sets the next message's number without touching the consumers, so readers already waiting
	/// carry on. What was published since the loss is discarded: input from minutes ago must not run late.
	/// </summary>
	private async Task RepairRewindAsync(INatsJSContext js, NatsBrokerSnapshot snapshot, CancellationToken ct)
	{
		foreach (var consumers in snapshot.Consumers.GroupBy(consumer => consumer.Stream))
		{
			if (snapshot.Streams.FirstOrDefault(stream => stream.Name == consumers.Key) is not { } reading) continue;
			var furthest = consumers.Max(consumer => consumer.Delivered);
			if (furthest <= reading.LastSequence) continue;

			var stream = await js.GetStreamAsync(reading.Name, cancellationToken: ct);
			var purged = await stream.PurgeAsync(new StreamPurgeRequest { Seq = furthest + 1 }, ct);
			metrics.RecordRewind(reading.Name);
			logger.LogError("[NATS-MONITOR] Stream {Stream} was at sequence {LastSequence} while its consumers had reached {Delivered}: "
				+ "the broker lost data, probably in a power loss. Moved the stream past them so messages are delivered again; {Purged} unread message(s) discarded",
				reading.Name, reading.LastSequence, furthest, purged.Purged);
		}
	}

	/// <summary>Streams this process watches: the one it publishes to, the one it consumes, and any extras.</summary>
	internal IEnumerable<string> StreamNames() =>
		new[] { options.StreamName, options.GetConsumeStreamName() }.Concat(options.MonitoredStreams).Distinct();

	internal async Task<NatsBrokerSnapshot> ReadAsync(INatsJSContext js, CancellationToken ct)
	{
		// Consumers before streams: a stream only counts up, so a consumer past the last sequence read after
		// it is really ahead, and not one that received a message between the two reads.
		var consumers = new List<NatsConsumerReading>();
		foreach (var registration in registry?.Registrations ?? [])
		{
			var stream = options.GetConsumeStreamName();
			try
			{
				var consumer = await js.GetConsumerAsync(stream, registration.DurableName, ct);
				consumers.Add(new NatsConsumerReading(stream, registration.DurableName, (long)consumer.Info.NumPending,
					consumer.Info.NumAckPending, consumer.Info.NumRedelivered)
				{
					Delivered = consumer.Info.Delivered.StreamSeq,
				});
			}
			catch (NatsJSApiException ex) when (ex.Error.Code == 404)
			{
				logger.LogDebug("[NATS-MONITOR] Consumer {Durable} does not exist yet", registration.DurableName);
			}
		}

		var streams = new List<NatsStreamReading>();
		foreach (var name in StreamNames())
		{
			try
			{
				var stream = await js.GetStreamAsync(name, cancellationToken: ct);
				streams.Add(new NatsStreamReading(name, stream.Info.State.Bytes, stream.Info.State.Messages,
					stream.Info.Config.MaxBytes)
				{
					LastSequence = stream.Info.State.LastSeq,
				});
			}
			catch (NatsJSApiException ex) when (ex.Error.ErrCode == NatsStreamPolicy.StreamNotFound)
			{
				logger.LogDebug("[NATS-MONITOR] Stream {Stream} does not exist yet", name);
			}
		}

		var account = await js.GetAccountInfoAsync(ct);
		return new NatsBrokerSnapshot(streams, consumers, new NatsStorageReading((long)account.Storage, account.Limits.MaxStorage));
	}

	private void WarnWhenNearlyFull(NatsBrokerSnapshot snapshot)
	{
		foreach (var stream in snapshot.Streams.Where(stream => stream.MaxBytes > 0 && stream.Bytes >= stream.MaxBytes * WarnFraction))
			logger.LogWarning("[NATS-MONITOR] Stream {Stream} holds {Bytes} of its {MaxBytes}-byte budget",
				stream.Name, stream.Bytes, stream.MaxBytes);
		if (snapshot.Storage is { Limit: > 0 } storage && storage.Used >= storage.Limit * WarnFraction)
			logger.LogWarning("[NATS-MONITOR] JetStream uses {Used} of its {Limit}-byte storage budget", storage.Used, storage.Limit);
	}
}
