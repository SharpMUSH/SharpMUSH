using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace SharpMUSH.Plugins.Discord.Outbox;

/// <summary>Posts to one Discord channel, through its webhook.</summary>
public interface IDiscordPoster
{
	/// <returns>The id of the message Discord created.</returns>
	Task<ulong> PostAsync(DiscordPost post, CancellationToken cancellationToken);
}

/// <summary>
/// Drains one link's <see cref="DiscordOutbox"/> into its <see cref="IDiscordPoster"/>, one post at a time. Links
/// run side by side; within a link, lines leave in the order they were said.
/// </summary>
/// <param name="faulted">
/// Told when the link stops on a failure only an admin can fix. It may <see cref="Resume"/> the link at once, after
/// fixing what it can (making a new webhook for one that was deleted).
/// </param>
/// <param name="posted">
/// Told of each post Discord took, with the id of the message it made: to pair the message with its lines, and delete
/// the members' messages it stands in for. What it throws is logged; the link goes on.
/// </param>
/// <param name="mayPost">
/// Asked before every post and every retry. On false the waiting lines are dropped: people the lines are not for might
/// see the channel.
/// </param>
public sealed class DiscordLinkSender(
	IDiscordPoster poster,
	DiscordOutbox outbox,
	DiscordOutboxOptions options,
	TimeProvider time,
	ILogger logger,
	Func<LinkBroken, CancellationToken, Task>? faulted = null,
	Func<DiscordPost, ulong, CancellationToken, Task>? posted = null,
	Func<bool>? mayPost = null)
{
	private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
		new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

	public DiscordLinkState State
	{
		get
		{
			lock (outbox)
			{
				return outbox.State;
			}
		}
	}

	/// <summary>How many lines wait.</summary>
	public int Depth
	{
		get
		{
			lock (outbox)
			{
				return outbox.Depth;
			}
		}
	}

	public LinkBroken? Fault
	{
		get
		{
			lock (outbox)
			{
				return outbox.Fault;
			}
		}
	}

	public void Send(OutboundLine line)
	{
		lock (outbox)
		{
			outbox.Enqueue(line);
		}

		_wake.Writer.TryWrite(true);
	}

	/// <summary>Stops the link until <see cref="Resume"/>.</summary>
	public void Halt(LinkBroken broken)
	{
		lock (outbox)
		{
			outbox.Halt(broken);
		}
	}

	/// <summary>An admin fixed the link; what is still young enough goes out.</summary>
	public void Resume()
	{
		lock (outbox)
		{
			outbox.Resume();
		}

		_wake.Writer.TryWrite(true);
	}

	public async Task RunAsync(CancellationToken cancellationToken)
	{
		while (true)
		{
			await _wake.Reader.ReadAsync(cancellationToken);
			// The first line of a burst waits a moment, so the lines after it can join its post.
			if (options.GatherWindow > TimeSpan.Zero)
			{
				await Task.Delay(options.GatherWindow, time, cancellationToken);
			}

			await DrainAsync(cancellationToken);
		}
	}

	private async Task DrainAsync(CancellationToken cancellationToken)
	{
		while (Next() is { } post)
		{
			var outcome = await PostAsync(post, cancellationToken);
			TimeSpan wait;
			LinkBroken? stopped;
			lock (outbox)
			{
				var before = outbox.Fault;
				wait = outbox.Report(outcome, time.GetUtcNow());
				// A broken link, or one rejection too many: either way the link has just stopped.
				stopped = before is null ? outbox.Fault : null;
			}

			Log(outcome);
			if (outcome is Posted { MessageId: var messageId } && posted is { } done)
			{
				await PostedAsync(done, post, messageId, cancellationToken);
			}

			if (stopped is { } broken && faulted is not null)
			{
				await faulted(broken, cancellationToken);
			}

			if (wait > TimeSpan.Zero)
			{
				await Task.Delay(wait, time, cancellationToken);
			}
		}
	}

	private async Task PostedAsync(Func<DiscordPost, ulong, CancellationToken, Task> done, DiscordPost post, ulong messageId,
		CancellationToken cancellationToken)
	{
		try
		{
			await done(post, messageId, cancellationToken);
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			logger.LogWarning(exception, "[Discord] Could not finish after a post.");
		}
	}

	private DiscordPost? Next()
	{
		lock (outbox)
		{
			if (mayPost is not null && !mayPost())
			{
				outbox.Clear();
				return null;
			}

			return outbox.Next(time.GetUtcNow());
		}
	}

	private async Task<PostOutcome> PostAsync(DiscordPost post, CancellationToken cancellationToken)
	{
		try
		{
			return new Posted(await poster.PostAsync(post, cancellationToken));
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			return DiscordFailures.Classify(exception);
		}
	}

	private void Log(PostOutcome outcome)
	{
		switch (outcome)
		{
			case LinkBroken broken:
				logger.LogWarning("[Discord] A link stopped ({Code}): {Reason}", broken.Code, broken.Reason);
				break;
			case Rejected rejected:
				logger.LogWarning("[Discord] Discord refused a message: {Reason}", rejected.Reason);
				break;
			case Transient transient:
				logger.LogInformation("[Discord] A post will be tried again: {Reason}", transient.Reason);
				break;
		}
	}
}
