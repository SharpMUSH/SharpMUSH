using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// A broker that loses power can come back with a stream numbered from 1 again while its durable
/// consumers still wait for the sequence they had reached. Nothing is delivered until that is repaired.
/// </summary>
public class NatsStreamRewindTests
{
	private const ulong LostPosition = 500_746;

	[ClassDataSource<NatsTestServer>(Shared = SharedType.PerTestSession)]
	public required NatsTestServer NatsTestServer { get; init; }

	private NatsOptions Options(string id) => new()
	{
		Url = $"nats://localhost:{NatsTestServer.Instance.GetMappedPublicPort(4222)}",
		StreamName = "REWIND-" + id,
		SubjectPrefix = "rewind." + id,
		MonitorInterval = TimeSpan.FromMilliseconds(200),
	};

	private static string NewId() => Guid.NewGuid().ToString("N")[..12];

	private static NatsConsumerRegistry Registry(NatsOptions options, string durable)
	{
		var registry = new NatsConsumerRegistry();
		registry.Registrations.Add(new(typeof(RewindMessage), $"{options.SubjectPrefix}.rewind", durable,
			(_, _, _) => Task.CompletedTask));
		return registry;
	}

	[Test]
	public async Task A_consumer_ahead_of_its_stream_receives_new_messages_again()
	{
		var id = NewId();
		var options = Options(id);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		await using var connection = new NatsConnection(new NatsOpts { Url = options.Url });
		var js = new NatsJSContext(connection);
		await js.CreateStreamAsync(NatsStreamPolicy.BusStream(options.StreamName, options.SubjectPrefix, options), timeout.Token);
		var consumer = await js.CreateOrUpdateConsumerAsync(options.StreamName, new ConsumerConfig("ahead" + id)
		{
			FilterSubject = $"{options.SubjectPrefix}.rewind",
			DeliverPolicy = ConsumerConfigDeliverPolicy.ByStartSequence,
			OptStartSeq = LostPosition + 1,
			AckPolicy = ConsumerConfigAckPolicy.Explicit,
		}, timeout.Token);
		await js.PublishAsync($"{options.SubjectPrefix}.rewind", "stuck", cancellationToken: timeout.Token);

		// A reader that is already waiting, as the running game's is.
		var received = Task.Run(async () =>
		{
			await foreach (var message in consumer.ConsumeAsync<string>(cancellationToken: timeout.Token))
			{
				await message.AckAsync(cancellationToken: timeout.Token);
				return message.Metadata!.Value.Sequence.Stream;
			}
			return 0UL;
		}, timeout.Token);

		using var metrics = new NatsMessagingMetrics();
		using var recorder = new MessagingMeterRecorder(metrics);
		using var monitor = new NatsBrokerMonitor(options, metrics, NullLogger<NatsBrokerMonitor>.Instance, Registry(options, "ahead" + id));
		await monitor.StartAsync(timeout.Token);
		try
		{
			while (!received.IsCompleted)
			{
				await js.PublishAsync($"{options.SubjectPrefix}.rewind", "after", cancellationToken: timeout.Token);
				await Task.WhenAny(received, Task.Delay(100, timeout.Token));
			}
			await Assert.That(await received).IsGreaterThan(LostPosition);
			await Assert.That(recorder.Sum("sharpmush.messaging.stream.rewinds", "stream", options.StreamName)).IsEqualTo(1L);
		}
		finally
		{
			await monitor.StopAsync(CancellationToken.None);
		}
	}

	[Test]
	public async Task A_backlog_its_consumer_has_not_read_is_left_alone()
	{
		var id = NewId();
		var options = Options(id);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		await using var connection = new NatsConnection(new NatsOpts { Url = options.Url });
		var js = new NatsJSContext(connection);
		await js.CreateStreamAsync(NatsStreamPolicy.BusStream(options.StreamName, options.SubjectPrefix, options), timeout.Token);
		var consumer = await js.CreateOrUpdateConsumerAsync(options.StreamName, new ConsumerConfig("behind" + id)
		{
			FilterSubject = $"{options.SubjectPrefix}.rewind",
			AckPolicy = ConsumerConfigAckPolicy.Explicit,
		}, timeout.Token);
		for (var i = 0; i < 5; i++)
			await js.PublishAsync($"{options.SubjectPrefix}.rewind", i.ToString(), cancellationToken: timeout.Token);
		var first = await consumer.NextAsync<string>(cancellationToken: timeout.Token);
		await first!.AckAsync(new AckOpts { DoubleAck = true }, timeout.Token);

		using var metrics = new NatsMessagingMetrics();
		using var recorder = new MessagingMeterRecorder(metrics);
		var monitor = new NatsBrokerMonitor(options, metrics, NullLogger<NatsBrokerMonitor>.Instance, Registry(options, "behind" + id));
		await monitor.CheckAsync(js, timeout.Token);

		await Assert.That(metrics.Snapshot.Streams.Single(stream => stream.Name == options.StreamName).Messages).IsEqualTo(4L);
		await Assert.That((await js.GetStreamAsync(options.StreamName, cancellationToken: timeout.Token)).Info.State.Messages).IsEqualTo(4L);
		await Assert.That(recorder.Sum("sharpmush.messaging.stream.rewinds", "stream", options.StreamName)).IsEqualTo(0L);
	}

	public record RewindMessage(string Value);
}
