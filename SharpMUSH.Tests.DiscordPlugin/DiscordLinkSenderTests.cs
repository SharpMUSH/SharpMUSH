using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Plugins.Discord.Outbox;

namespace SharpMUSH.Tests.DiscordPlugin;

public class DiscordLinkSenderTests
{
	private static readonly DateTimeOffset Now = new(2026, 10, 15, 3, 0, 0, TimeSpan.Zero);

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private sealed class RecordingPoster(int expected) : IDiscordPoster
	{
		private readonly List<DiscordPost> _posts = [];

		public TaskCompletionSource<IReadOnlyList<DiscordPost>> All { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task<ulong> PostAsync(DiscordPost post, CancellationToken cancellationToken)
		{
			lock (_posts)
			{
				_posts.Add(post);
				if (_posts.Count == expected)
				{
					All.TrySetResult([.. _posts]);
				}

				return Task.FromResult((ulong)_posts.Count);
			}
		}
	}

	[Test, Timeout(30_000)]
	public async Task LinesGoOut_InOrder_OnePostPerSpeakerRun(CancellationToken cancellationToken)
	{
		var options = new DiscordOutboxOptions(Gather: TimeSpan.Zero);
		var poster = new RecordingPoster(2);
		var sender = new DiscordLinkSender(poster, new DiscordOutbox(options, new Random(1)), options, new FixedClock(),
			NullLogger.Instance);
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		var now = Now;

		sender.Send(new OutboundLine("Ann", null, "one", now));
		sender.Send(new OutboundLine("Ann", null, "two", now));
		sender.Send(new OutboundLine("Bo", null, "three", now));
		var running = sender.RunAsync(stop.Token);
		var posts = await poster.All.Task.WaitAsync(cancellationToken);
		await stop.CancelAsync();
		await Assert.That(async () => await running).Throws<OperationCanceledException>();

		await Assert.That(posts.Select(post => $"{post.Speaker}: {post.Content}"))
			.IsEquivalentTo(new[] { "Ann: one\ntwo", "Bo: three" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	private sealed class FailsFirst(Action failed) : IDiscordPoster
	{
		public List<string> Tried { get; } = [];

		public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task<ulong> PostAsync(DiscordPost post, CancellationToken cancellationToken)
		{
			Tried.Add(post.Content);
			if (Tried.Count == 1)
			{
				failed();
				throw new HttpRequestException("Discord did not answer.");
			}

			Posted.TrySetResult();
			return Task.FromResult(1UL);
		}
	}

	[Test, Timeout(30_000)]
	public async Task WhenPostingIsNoLongerAllowed_TheRetryAndTheWaitingLinesAreDropped(CancellationToken cancellationToken)
	{
		var options = new DiscordOutboxOptions(Gather: TimeSpan.Zero, BackoffBase: TimeSpan.Zero);
		var allowed = true;
		var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var poster = new FailsFirst(() => Volatile.Write(ref allowed, false));
		var sender = new DiscordLinkSender(poster, new DiscordOutbox(options, new Random(1)), options, new FixedClock(),
			NullLogger.Instance, mayPost: () =>
			{
				if (Volatile.Read(ref allowed))
				{
					return true;
				}

				asked.TrySetResult();
				return false;
			});
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

		sender.Send(new OutboundLine("Ann", null, "retried", Now));
		sender.Send(new OutboundLine("Bo", null, "waiting", Now));
		var running = sender.RunAsync(stop.Token);
		await asked.Task.WaitAsync(cancellationToken);
		Volatile.Write(ref allowed, true);
		sender.Send(new OutboundLine("Ann", null, "after", Now));
		await poster.Posted.Task.WaitAsync(cancellationToken);
		await stop.CancelAsync();
		await Assert.That(async () => await running).Throws<OperationCanceledException>();

		await Assert.That(poster.Tried).IsEquivalentTo(new[] { "retried", "after" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}
}
