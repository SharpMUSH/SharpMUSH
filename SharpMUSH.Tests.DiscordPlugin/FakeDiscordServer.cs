using Discord;
using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Tests.DiscordPlugin;

/// <summary>One channel's viewing permissions, as Discord would keep them.</summary>
public sealed class FakeDiscordServer : IDiscordChannels, IDiscordChannelView
{
	public PermValue Everyone { get; set; } = PermValue.Inherit;

	public Dictionary<ulong, PermValue> Members { get; } = [];

	public HashSet<ulong> Joined { get; } = [101, 102];

	public bool Refuses { get; set; }

	public bool IsConnected { get; set; } = true;

	public bool Deleted { get; set; }

	/// <summary>Whether the bot could ever no longer see the channel.</summary>
	public bool BotLostIt { get; private set; }

	public ulong BotId => 7;

	public Task<IDiscordChannelView> ViewAsync(ulong channelId, CancellationToken cancellationToken)
		=> IsConnected ? Task.FromResult<IDiscordChannelView>(this) : throw new InvalidOperationException("The bot is not connected to Discord.");

	public Task<DiscordViewState> ReadAsync(CancellationToken cancellationToken)
		=> Task.FromResult(new DiscordViewState(Everyone, new Dictionary<ulong, PermValue>(Members)));

	public Task SetEveryoneAsync(PermValue view, CancellationToken cancellationToken)
	{
		if (Refuses) throw new HttpRequestException("Missing Permissions");
		Everyone = view;
		Look();
		return Task.CompletedTask;
	}

	public Task SetMemberAsync(ulong userId, PermValue view, CancellationToken cancellationToken)
	{
		if (Refuses) throw new HttpRequestException("Missing Permissions");
		if (view == PermValue.Inherit) Members.Remove(userId);
		else Members[userId] = view;
		Look();
		return Task.CompletedTask;
	}

	private void Look() => BotLostIt |= Everyone == PermValue.Deny && Members.GetValueOrDefault(BotId, PermValue.Inherit) != PermValue.Allow;

	public bool HasMember(ulong userId) => Joined.Contains(userId);

	public bool Sees(ulong userId) => Members.GetValueOrDefault(userId, PermValue.Inherit) == PermValue.Allow
		|| (Everyone != PermValue.Deny && Members.GetValueOrDefault(userId, PermValue.Inherit) != PermValue.Deny);

	public Task<bool> GoneAsync(ulong channelId, CancellationToken cancellationToken) => Task.FromResult(Deleted);

	public IReadOnlyList<string>? AlsoSeenBy(ulong channelId) => [];
}
