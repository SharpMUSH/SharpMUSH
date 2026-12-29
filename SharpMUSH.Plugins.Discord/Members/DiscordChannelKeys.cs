using System.Threading.Channels;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Roles;

namespace SharpMUSH.Plugins.Discord.Members;

/// <summary>
/// Keeps each linked channel that has a lock (<see cref="DiscordChannelKey"/>) visible on Discord to the members who
/// pass it, and to nobody else. The channel is hidden from <c>@everyone</c>, and each member who passes is let in by
/// name. A Discord role is not used: the whole server can see who holds a role, and so could tell who is in a group.
/// </summary>
/// <remarks>
/// A member is looked at again when anything changes for their account in the game, when they link or unlink, and when
/// they join the server. Every channel is gone over each <see cref="PassEvery"/>, since a lock can change what it
/// answers without any of those. The work runs one item at a time, off the game's queue and the gateway's thread.
/// </remarks>
public sealed class DiscordChannelKeys(
	IDiscordLinkStore links,
	IDiscordAccountStore accounts,
	IDiscordChannels channels,
	IDiscordKeyCheck check,
	DiscordLinkMutationGate mutations,
	TimeProvider time,
	ILogger<DiscordChannelKeys> logger)
	: BackgroundService, IDiscordClientHandler, IAccountChangeListener, IDiscordMemberSync
{
	/// <summary>How often every channel with a lock is gone over.</summary>
	public static readonly TimeSpan PassEvery = TimeSpan.FromMinutes(5);

	/// <summary>How often a channel that is not hidden yet is tried again; nothing is posted there meanwhile.</summary>
	public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(1);

	/// <summary>Past this many waiting items new ones are dropped; the next pass covers what they were for.</summary>
	public const int MaxWaiting = 1000;

	private readonly Channel<Func<CancellationToken, Task>> _work = Channel.CreateBounded<Func<CancellationToken, Task>>(
		new BoundedChannelOptions(MaxWaiting) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

	/// <summary>One member's permission at a time, so none is given while the lock is being dropped.</summary>
	private readonly SemaphoreSlim _members = new(1, 1);

	public void Attach(DiscordSocketClient client)
	{
		client.GuildAvailable += guild => GuildSoon(guild.Id);
		client.UserJoined += member =>
		{
			UserChanged(member.Id);
			return Task.CompletedTask;
		};
		client.ChannelUpdated += (_, changed) =>
		{
			// Somebody opened the channel by hand on Discord. Staff open it in the game, so it is hidden again.
			if (changed is SocketTextChannel text && links.Get(text.Id) is { Key.Applied: true }
				&& text.GetPermissionOverwrite(text.Guild.EveryoneRole)?.ViewChannel != PermValue.Deny)
			{
				Queue(async cancellationToken =>
				{
					await MarkAsync(text.Id, key => key with { Applied = false });
					await PassAsync(text.Id, cancellationToken);
				});
			}

			return Task.CompletedTask;
		};
	}

	private Task GuildSoon(ulong guildId)
	{
		foreach (var link in links.List().Where(link => link.GuildId == guildId && link.Key is not null))
		{
			PassSoon(link.ChannelId);
		}

		return Task.CompletedTask;
	}

	public ValueTask AccountChangedAsync(string accountId, CancellationToken cancellationToken)
	{
		if (accounts.ForAccount(accountId) is { } link)
		{
			UserChanged(link.UserId);
		}

		return ValueTask.CompletedTask;
	}

	public void UserChanged(ulong userId)
	{
		foreach (var link in links.List().Where(link => link.Key is not null))
		{
			Queue(cancellationToken => SettleAsync(link.ChannelId, [userId], cancellationToken));
		}
	}

	/// <summary>Goes over everyone in the channel soon.</summary>
	public void PassSoon(ulong channelId) => Queue(cancellationToken => PassAsync(channelId, cancellationToken));

	private void Queue(Func<CancellationToken, Task> work)
	{
		if (!_work.Writer.TryWrite(work))
		{
			logger.LogWarning("[Discord] Too many channel access changes are waiting; the next pass covers this one.");
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		var untilPass = PassEvery;
		await using var timer = time.CreateTimer(_ =>
		{
			untilPass -= RetryEvery;
			var all = untilPass <= TimeSpan.Zero;
			if (all)
			{
				untilPass = PassEvery;
			}

			foreach (var link in links.List().Where(link => link.Key is { } key && (all || !key.Applied)))
			{
				PassSoon(link.ChannelId);
			}
		}, null, RetryEvery, RetryEvery);

		await foreach (var work in _work.Reader.ReadAllAsync(stoppingToken))
		{
			try
			{
				await work(stoppingToken);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				logger.LogError(exception, "[Discord] Changing who may see a channel failed.");
			}
		}
	}

	/// <summary>
	/// Hides the channel from <c>@everyone</c>, keeping the bot in it, and notes what was there before. Run while no
	/// other change to the channel is under way (<see cref="DiscordLinkMutationGate"/>).
	/// </summary>
	/// <returns>Null once it is hidden, else why it is not.</returns>
	public async Task<string?> HideAsync(ulong channelId, CancellationToken cancellationToken)
	{
		if (links.Get(channelId)?.Key is not { } key)
		{
			return null;
		}

		// A channel already hidden stays so while Discord does not answer; one seen open does not.
		var open = false;
		try
		{
			var view = await channels.ViewAsync(channelId, cancellationToken);
			var state = await view.ReadAsync(cancellationToken);
			open = state.Everyone != PermValue.Deny;
			// The bot first: hidden from everyone, it would lose the channel itself.
			if (state.Member(view.BotId) != PermValue.Allow)
			{
				await MarkAsync(channelId, current => current with { BotAdded = true });
				await view.SetMemberAsync(view.BotId, PermValue.Allow, cancellationToken);
			}

			await MarkAsync(channelId, current => current with { Everyone = current.Everyone ?? state.Everyone });
			if (open)
			{
				await view.SetEveryoneAsync(PermValue.Deny, cancellationToken);
			}

			// With nobody let in yet there is nobody to take out, so lines may be posted already.
			await MarkAsync(channelId, current => current.SameLock(key) && current.Granted.Count == 0
				? current with { Applied = true, Problem = null }
				: current);
			return null;
		}
		catch (Exception exception) when (Discords(exception))
		{
			return await FailedAsync(channelId, applied: !open, $"Discord refused: {exception.Message}");
		}
	}

	/// <summary>Drops the channel's lock and puts back who saw the channel before it.</summary>
	/// <returns>Null once that is done, else why it is not; asking again goes on from there.</returns>
	public async Task<string?> ReleaseAsync(ulong channelId, CancellationToken cancellationToken)
	{
		if (links.Get(channelId)?.Key is null)
		{
			return null;
		}

		await _members.WaitAsync(cancellationToken);
		try
		{
			if (links.Get(channelId)?.Key is not { } key)
			{
				return null;
			}

			var view = await channels.ViewAsync(channelId, cancellationToken);
			var state = await view.ReadAsync(cancellationToken);
			foreach (var userId in key.Granted)
			{
				await RevokeAsync(view, state, channelId, userId, cancellationToken);
			}

			if (state.Everyone == PermValue.Deny && key.Everyone is { } before and not PermValue.Deny)
			{
				await view.SetEveryoneAsync(before, cancellationToken);
			}

			if (key.BotAdded && state.Member(view.BotId) == PermValue.Allow)
			{
				await view.SetMemberAsync(view.BotId, PermValue.Inherit, cancellationToken);
			}

			await links.UpdateAsync(channelId, current => current with { Key = null }, CancellationToken.None);
			return null;
		}
		catch (Exception exception) when (Discords(exception))
		{
			return $"Discord permission update failed: {exception.Message} Retry the operation after fixing the bot's permissions.";
		}
		finally
		{
			_members.Release();
		}
	}

	/// <summary>Hides the channel if it is not, then settles every linked member and everyone the bot let in.</summary>
	public async Task PassAsync(ulong channelId, CancellationToken cancellationToken)
	{
		if (links.Get(channelId)?.Key is not { } key || !channels.IsConnected)
		{
			return;
		}

		if (await mutations.RunAsync(() => HideAsync(channelId, cancellationToken), cancellationToken) is not null)
		{
			return;
		}

		var everyone = accounts.List().Where(link => link.Linked).Select(link => link.UserId).Union(key.Granted).ToList();
		if (await SettleAsync(channelId, everyone, cancellationToken))
		{
			await MarkAsync(channelId, current => current.SameLock(key) ? current with { Applied = true } : current);
		}
	}

	/// <summary>Lets in those of <paramref name="users"/> who pass the channel's lock now, and takes out those who do not.</summary>
	/// <returns>Whether everyone who had to be taken out was.</returns>
	private async Task<bool> SettleAsync(ulong channelId, IReadOnlyList<ulong> users, CancellationToken cancellationToken)
	{
		if (links.Get(channelId) is not { Key: { } key } link)
		{
			return true;
		}

		var granted = key.Granted.ToHashSet();
		var losing = new List<ulong>();
		var asked = false;
		try
		{
			var passing = new List<ulong>();
			foreach (var userId in users)
			{
				var passes = accounts.Get(userId) is { Linked: true } account
					&& await check.AccountPassesAsync(link, account.AccountId, cancellationToken);
				if (passes)
				{
					passing.Add(userId);
				}
				else if (granted.Contains(userId))
				{
					losing.Add(userId);
				}
			}

			asked = true;
			if (losing.Count == 0 && passing.Count == 0)
			{
				return true;
			}

			var view = await channels.ViewAsync(channelId, cancellationToken);
			var state = await view.ReadAsync(cancellationToken);
			foreach (var userId in losing)
			{
				await MemberAsync(channelId, key, () => RevokeAsync(view, state, channelId, userId, cancellationToken), cancellationToken);
			}

			losing.Clear();
			foreach (var userId in passing)
			{
				await MemberAsync(channelId, key, () => AdmitAsync(view, state, channelId, userId, granted.Contains(userId), cancellationToken), cancellationToken);
			}

			await MarkAsync(channelId, current => current.SameLock(key) ? current with { Problem = null } : current);
			return true;
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			if (!asked)
			{
				logger.LogError(exception, "[Discord] Asking who may see channel {ChannelId} failed.", channelId);
			}

			// Someone who no longer passes may still be reading, so nothing more is posted until they are out. A lock that
			// could not be asked counts as that too.
			var safe = asked && losing.Count == 0;
			if (!safe || channels.IsConnected)
			{
				await FailedAsync(channelId, applied: safe, asked
					? $"Discord refused: {exception.Message}"
					: "The lock could not be checked; the server log says why.");
			}

			return safe;
		}
	}

	private async Task MemberAsync(ulong channelId, DiscordChannelKey key, Func<Task> change, CancellationToken cancellationToken)
	{
		await _members.WaitAsync(cancellationToken);
		try
		{
			// The lock may have been dropped or replaced since the members were asked; a pass over the new one follows.
			if (links.Get(channelId)?.Key is { } current && current.SameLock(key))
			{
				await change();
			}
		}
		finally
		{
			_members.Release();
		}
	}

	private async Task AdmitAsync(IDiscordChannelView view, DiscordViewState state, ulong channelId, ulong userId, bool granted,
		CancellationToken cancellationToken)
	{
		switch (state.Member(userId))
		{
			case PermValue.Inherit when view.HasMember(userId):
				// Noted first, so a permission given just before a crash is still known to be the bot's to take away.
				await MarkAsync(channelId, key => key with { Members = [.. key.Granted.Where(id => id != userId), userId] });
				await view.SetMemberAsync(userId, PermValue.Allow, cancellationToken);
				break;
			case PermValue.Deny when granted:
				// Staff shut this member out by hand on Discord, and that stands.
				await ForgetAsync(channelId, userId);
				break;
		}
	}

	private async Task RevokeAsync(IDiscordChannelView view, DiscordViewState state, ulong channelId, ulong userId, CancellationToken cancellationToken)
	{
		if (state.Member(userId) == PermValue.Allow)
		{
			await view.SetMemberAsync(userId, PermValue.Inherit, cancellationToken);
		}

		await ForgetAsync(channelId, userId);
	}

	private Task ForgetAsync(ulong channelId, ulong userId)
		=> MarkAsync(channelId, key => key with { Members = [.. key.Granted.Where(id => id != userId)] });

	private async Task MarkAsync(ulong channelId, Func<DiscordChannelKey, DiscordChannelKey> change)
		=> await links.UpdateAsync(channelId, current => current.Key is { } key ? current with { Key = change(key) } : current, CancellationToken.None);

	private async Task<string> FailedAsync(ulong channelId, bool applied, string problem)
	{
		await MarkAsync(channelId, key => key with { Applied = applied && key.Applied, Problem = problem });
		logger.LogWarning("[Discord] Channel {ChannelId} does not follow its lock: {Problem}", channelId, problem);
		return problem;
	}

	/// <summary>Whether it is Discord, or the bot's place there, that stopped the change.</summary>
	private static bool Discords(Exception exception)
		=> exception is HttpException or HttpRequestException or TimeoutException or InvalidOperationException;
}
