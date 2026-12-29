using System.Net;
using Discord;
using Discord.Net;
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

/// <summary>A category on a Discord server, which the bot makes channels in.</summary>
/// <param name="Problem">Why the bot cannot make a channel there, or null when it can.</param>
public sealed record DiscordCategory(ulong CategoryId, string Name, ulong GuildId, string GuildName, string? Problem);

/// <summary>A channel the bot made.</summary>
public sealed record DiscordMadeChannel(ulong ChannelId, string Name);

/// <summary>Finds, makes and deletes Discord channels.</summary>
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

	/// <summary>The categories in every server the bot is in; empty while it is away.</summary>
	IReadOnlyList<DiscordCategory> Categories();

	Result<DiscordCategory> Category(ulong categoryId);

	/// <summary>Makes a text channel in the category.</summary>
	/// <param name="hidden">Whether only the bot sees it to begin with.</param>
	Task<Result<DiscordMadeChannel>> CreateAsync(ulong categoryId, string name, bool hidden, CancellationToken cancellationToken);

	/// <summary>Deletes a channel, with every message in it. Discord cannot undo this.</summary>
	/// <returns>Null once it is gone, else why it is not.</returns>
	Task<string?> DeleteAsync(ulong channelId, CancellationToken cancellationToken);
}

/// <summary>The Discord side of <see cref="IDiscordChannels"/>, over the bot's connection.</summary>
public sealed class DiscordChannels : IDiscordClientHandler, IDiscordChannels
{
	/// <summary>How many channels Discord allows in a category.</summary>
	public const int CategoryLimit = 50;

	private const string NotConnected = "The bot is not connected to Discord. @discord shows why.";

	/// <summary>How long a new channel may take to reach the bot's connection, after Discord has made it.</summary>
	private static readonly TimeSpan SeenWithin = TimeSpan.FromSeconds(10);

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

	public IReadOnlyList<DiscordCategory> Categories()
		=> Connected is { } client
			? client.Guilds
				.OrderBy(guild => guild.Name, StringComparer.OrdinalIgnoreCase)
				.SelectMany(guild => guild.CategoryChannels.OrderBy(category => category.Position).Select(Described))
				.ToList()
			: [];

	public Result<DiscordCategory> Category(ulong categoryId)
		=> Connected is not { } client
			? new Error<string>(NotConnected)
			: client.GetChannel(categoryId) is SocketCategoryChannel category
				? Described(category)
				: new Error<string>("The bot cannot see a category with that id.");

	private static DiscordCategory Described(SocketCategoryChannel category)
	{
		var guild = category.Guild;
		var problem = guild.CurrentUser.GuildPermissions switch
		{
			{ ManageChannels: false } => $"The bot lacks Manage Channels in {guild.Name}. Give its role that permission in Server Settings, Roles.",
			{ ManageRoles: false } => $"The bot lacks Manage Roles in {guild.Name}. Give its role that permission in Server Settings, Roles.",
			_ when category.Channels.Count >= CategoryLimit => $"{category.Name} is full: Discord allows {CategoryLimit} channels in a category. Delete some, or choose another category.",
			_ => null,
		};
		return new DiscordCategory(category.Id, category.Name, guild.Id, guild.Name, problem);
	}

	public async Task<Result<DiscordMadeChannel>> CreateAsync(ulong categoryId, string name, bool hidden, CancellationToken cancellationToken)
	{
		if (Connected is not { } client)
		{
			return new Error<string>(NotConnected);
		}

		if (client.GetChannel(categoryId) is not SocketCategoryChannel category)
		{
			return new Error<string>("The category new channels go in is gone. Choose another with @discord/category.");
		}

		if (Described(category).Problem is { } problem)
		{
			return new Error<string>(problem);
		}

		// Past this point the request is not cancelled: a caller who left would not learn of a channel Discord had created.
		cancellationToken.ThrowIfCancellationRequested();
		var guild = category.Guild;
		ulong made;
		try
		{
			var channel = await guild.CreateTextChannelAsync(name, properties =>
			{
				properties.CategoryId = categoryId;
				if (hidden)
				{
					// Hidden from the moment it exists. The category's own permissions are not copied: a role allowed to see
					// the category would see the channel too.
					properties.PermissionOverwrites = new List<Overwrite>
					{
						new(guild.EveryoneRole.Id, PermissionTarget.Role, OverwritePermissions.InheritAll.Modify(viewChannel: PermValue.Deny)),
						new(client.CurrentUser.Id, PermissionTarget.User, OverwritePermissions.InheritAll.Modify(viewChannel: PermValue.Allow)),
					};
				}
			}, new RequestOptions { AuditLogReason = "Created from the game" });
			made = channel.Id;
			name = channel.Name;
		}
		catch (HttpException exception)
		{
			return new Error<string>($"Discord refused to create #{name}: {exception.Reason ?? exception.Message}");
		}
		catch (RateLimitedException)
		{
			return new Error<string>($"Discord limits how fast the bot may create channels, so #{name} was not created. Try again in a few minutes.");
		}
		catch (Exception exception) when (Unanswered(exception))
		{
			return new Error<string>($"Discord did not answer, so #{name} may exist without being linked. Look in {category.Name} on Discord before creating it again.");
		}

		// The channel is made. The bot's connection hears of it a moment later, and linking it needs that.
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (client.GetChannel(made) is null && waited.Elapsed < SeenWithin)
		{
			await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken.None);
		}

		return new DiscordMadeChannel(made, name);
	}

	public async Task<string?> DeleteAsync(ulong channelId, CancellationToken cancellationToken)
	{
		if (Connected is not { } client)
		{
			return NotConnected;
		}

		try
		{
			var options = new RequestOptions { CancelToken = cancellationToken, AuditLogReason = "Deleted from the game" };
			if (await client.Rest.GetChannelAsync(channelId, options) is IGuildChannel channel)
			{
				await channel.DeleteAsync(options);
			}

			return null;
		}
		catch (HttpException exception) when (exception.HttpCode == HttpStatusCode.NotFound)
		{
			// Somebody deleted it on Discord first.
			return null;
		}
		catch (HttpException exception)
		{
			return $"Discord refused to delete the channel: {exception.Reason ?? exception.Message}";
		}
		catch (Exception exception) when (Unanswered(exception))
		{
			return "Discord did not answer, so the channel may still be there. Try again.";
		}
	}

	private static bool Unanswered(Exception exception)
		=> exception is HttpRequestException or TimeoutException or OperationCanceledException;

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
