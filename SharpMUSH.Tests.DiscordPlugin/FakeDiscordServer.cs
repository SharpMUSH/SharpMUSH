using Discord;
using SharpMUSH.Library.DiscriminatedUnions;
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

	public List<ulong> Removed { get; } = [];

	/// <summary>Whether the bot could ever no longer see the channel.</summary>
	public bool BotLostIt { get; private set; }

	/// <summary>The id the next created channel gets.</summary>
	public ulong MadeId { get; set; } = 42;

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

	public IReadOnlyList<DiscordCategory> Categories() => [Roleplay];

	public Result<DiscordCategory> Category(ulong categoryId) => categoryId == Roleplay.CategoryId
		? Roleplay
		: new Error<string>("The bot sees no category with that id.");

	public DiscordCategory Roleplay { get; set; } = new(500, "Roleplay", 9, "Guild", null);

	public bool MadeHidden { get; private set; }

	/// <summary>Why the next channel is not created, or null when it is.</summary>
	public string? CreateProblem { get; set; }

	public Task<Result<DiscordMadeChannel>> CreateAsync(ulong categoryId, string name, bool hidden, CancellationToken cancellationToken)
	{
		if (CreateProblem is { } problem) return Task.FromResult<Result<DiscordMadeChannel>>(new Error<string>(problem));
		MadeHidden = hidden;
		if (hidden)
		{
			Members[BotId] = PermValue.Allow;
			Everyone = PermValue.Deny;
		}

		return Task.FromResult<Result<DiscordMadeChannel>>(new DiscordMadeChannel(MadeId, name));
	}

	public Task<string?> DeleteAsync(ulong channelId, CancellationToken cancellationToken)
	{
		Removed.Add(channelId);
		return Task.FromResult<string?>(null);
	}
}
