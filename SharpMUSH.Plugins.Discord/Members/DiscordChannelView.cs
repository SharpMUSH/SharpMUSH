using Discord;
using Discord.WebSocket;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Discord.Members;

/// <summary>
/// Who may see one Discord channel: the View Channel part of its permission overwrites. A write leaves every other
/// permission as it is, and removes an overwrite that says nothing more.
/// </summary>
public interface IDiscordChannelView
{
	ulong BotId { get; }

	/// <summary>Reads the channel afresh from Discord.</summary>
	Task<DiscordViewState> ReadAsync(CancellationToken cancellationToken);

	Task SetEveryoneAsync(PermValue view, CancellationToken cancellationToken);

	Task SetMemberAsync(ulong userId, PermValue view, CancellationToken cancellationToken);

	/// <summary>Whether the user is in the channel's server.</summary>
	bool HasMember(ulong userId);
}

/// <param name="Members">Each user with an overwrite of their own, and what it says about View Channel.</param>
public sealed record DiscordViewState(PermValue Everyone, IReadOnlyDictionary<ulong, PermValue> Members)
{
	public PermValue Member(ulong userId) => Members.GetValueOrDefault(userId, PermValue.Inherit);
}

/// <summary>Finds Discord channels.</summary>
public interface IDiscordChannels
{
	bool IsConnected { get; }

	/// <summary>The channel's viewing permissions.</summary>
	/// <exception cref="InvalidOperationException">The bot is away, cannot see the channel, or may not change its permissions.</exception>
	Task<IDiscordChannelView> ViewAsync(ulong channelId, CancellationToken cancellationToken);

	/// <summary>Whether the channel was deleted on Discord. False while the bot cannot tell.</summary>
	Task<bool> GoneAsync(ulong channelId, CancellationToken cancellationToken);

	/// <summary>
	/// The roles the channel, or the whole server, lets see it whatever the lock says: a role the channel allows, and one
	/// with Administrator. Null when the bot cannot tell.
	/// </summary>
	IReadOnlyList<string>? AlsoSeenBy(ulong channelId);
}

/// <summary>The Discord side of <see cref="IDiscordChannels"/>, over the bot's connection.</summary>
public sealed class DiscordChannels : IDiscordClientHandler, IDiscordChannels
{
	private DiscordSocketClient? _client;

	public void Attach(DiscordSocketClient client) => _client = client;

	public bool IsConnected => Connected is not null;

	private DiscordSocketClient? Connected => _client is { ConnectionState: ConnectionState.Connected } client ? client : null;

	public Task<IDiscordChannelView> ViewAsync(ulong channelId, CancellationToken cancellationToken)
	{
		if (Connected is not { } client)
		{
			throw new InvalidOperationException("The bot is not connected to Discord.");
		}

		if (client.GetChannel(channelId) is not SocketTextChannel channel)
		{
			throw new InvalidOperationException("The bot cannot see that channel.");
		}

		return channel.Guild.CurrentUser.GetPermissions(channel).ManageRoles
			? Task.FromResult<IDiscordChannelView>(new View(client, channel))
			: throw new InvalidOperationException($"The bot lacks Manage Permissions in #{channel.Name}.");
	}

	public async Task<bool> GoneAsync(ulong channelId, CancellationToken cancellationToken)
		=> Connected is { } client
			&& client.GetChannel(channelId) is null
			// Null only when Discord answers that there is no such channel; one the bot may not see is refused instead.
			&& await client.Rest.GetChannelAsync(channelId, new RequestOptions { CancelToken = cancellationToken }) is null;

	public IReadOnlyList<string>? AlsoSeenBy(ulong channelId)
		=> Connected?.GetChannel(channelId) is SocketTextChannel channel
			? channel.Guild.Roles
				// A bot's own role is left out: a bot is not a person reading the channel.
				.Where(role => !role.IsManaged && (role.Permissions.Administrator
					|| (role.Id != channel.Guild.EveryoneRole.Id && channel.GetPermissionOverwrite(role)?.ViewChannel == PermValue.Allow)))
				.OrderByDescending(role => role.Position)
				.Select(role => "@" + role.Name.TrimStart('@'))
				.ToList()
			: null;

	private sealed class View(DiscordSocketClient client, SocketTextChannel channel) : IDiscordChannelView
	{
		public ulong BotId => client.CurrentUser.Id;

		public bool HasMember(ulong userId) => channel.Guild.GetUser(userId) is not null;

		// From Discord itself: the connection's copy lags behind the bot's own changes.
		private async Task<IGuildChannel> FreshAsync(CancellationToken cancellationToken)
			=> await client.Rest.GetChannelAsync(channel.Id, new RequestOptions { CancelToken = cancellationToken }) as IGuildChannel
				?? throw new InvalidOperationException("The channel is gone.");

		public async Task<DiscordViewState> ReadAsync(CancellationToken cancellationToken)
		{
			var overwrites = (await FreshAsync(cancellationToken)).PermissionOverwrites;
			return new DiscordViewState(
				overwrites.FirstOrDefault(overwrite => overwrite.TargetType == PermissionTarget.Role && overwrite.TargetId == channel.Guild.EveryoneRole.Id)
					.Permissions.ViewChannel,
				overwrites.Where(overwrite => overwrite.TargetType == PermissionTarget.User)
					.ToDictionary(overwrite => overwrite.TargetId, overwrite => overwrite.Permissions.ViewChannel));
		}

		public async Task SetEveryoneAsync(PermValue view, CancellationToken cancellationToken)
		{
			var fresh = await FreshAsync(cancellationToken);
			var role = channel.Guild.EveryoneRole;
			var current = fresh.GetPermissionOverwrite(role) ?? OverwritePermissions.InheritAll;
			await fresh.AddPermissionOverwriteAsync(role, current.Modify(viewChannel: view), Options(cancellationToken));
		}

		public async Task SetMemberAsync(ulong userId, PermValue view, CancellationToken cancellationToken)
		{
			// Someone who left the server can still have an overwrite, so the user need not be a member.
			if ((channel.Guild.GetUser(userId) as IUser
				?? await client.Rest.GetUserAsync(userId, new RequestOptions { CancelToken = cancellationToken })) is not { } user)
			{
				return;
			}

			var fresh = await FreshAsync(cancellationToken);
			var changed = (fresh.GetPermissionOverwrite(user) ?? OverwritePermissions.InheritAll).Modify(viewChannel: view);
			await (changed is { AllowValue: 0, DenyValue: 0 }
				? fresh.RemovePermissionOverwriteAsync(user, Options(cancellationToken))
				: fresh.AddPermissionOverwriteAsync(user, changed, Options(cancellationToken)));
		}

		private static RequestOptions Options(CancellationToken cancellationToken)
			=> new() { CancelToken = cancellationToken, AuditLogReason = "SharpMUSH channel access" };
	}
}
