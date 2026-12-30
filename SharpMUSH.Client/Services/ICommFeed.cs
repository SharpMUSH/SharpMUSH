namespace SharpMUSH.Client.Services;

/// <summary>
/// A channel the viewer may see, with how many lines arrived since they last looked. One they are not on
/// (<paramref name="Joined"/> false) is there for the channel browser alone.
/// </summary>
/// <param name="Gagged">They are on it with it gagged: still on, hearing nothing.</param>
/// <param name="Members">Everyone on it, connected or not, when the game said.</param>
/// <param name="Description">Its <c>@channel/describe</c> text, empty when it has none or the game did not say.</param>
public sealed record CommChannel(string Name, int Unread, bool Joined = true, bool Gagged = false, int? Members = null,
	string Description = "")
{
	/// <summary>The package that lists it, or null for a channel of the game's own.</summary>
	public CommSource? Source { get; init; }

	/// <summary>What a package calls it. Its <see cref="Name"/> is then a <see cref="SharpMUSH.Library.API.CommFeedKey"/>.</summary>
	public string? Label { get; init; }

	/// <summary>How the game's commands name it.</summary>
	public string Argument
	{
		get => field ?? Label ?? Name;
		init;
	}

	/// <summary>
	/// The name the viewer's own lines go out under there, when the package says it is not simply theirs: a title or an
	/// alterego (<c>Sgt Nightowl</c>).
	/// </summary>
	public string? SpeakAs { get; init; }

	/// <summary>Its name on screen: <c>#Public</c>, or a package's own name for it as it stands.</summary>
	public string DisplayName => Source is null ? $"#{Name}" : Label ?? Name;

	/// <summary>Whether the portal can send a line to it.</summary>
	public bool TakesLines => Source is null or { Commands.Send: not null };
}

/// <summary>One channel line or page, as the viewer received it.</summary>
/// <param name="Id">The line's id where it has one: a channel line or a page, pulled from the server or
/// pushed. Two copies of a line with the same id are one line. A game whose comm-feed package predates ids
/// sends none.</param>
/// <param name="Markup"><paramref name="Text"/> with its colour and markup, as a serialized MString, when the game
/// sent it.</param>
/// <param name="Picture">The picture the line was sent with, shown beside it: a character's objid or an image URL; null
/// for none.</param>
/// <param name="Style">How it was said: <c>say</c>, <c>pose</c>, <c>semipose</c> or <c>emit</c> (<see cref="CommStyles"/>);
/// null when the game did not say. A pose's and a semipose's text already carries the name.</param>
public sealed record CommMessage(string Kind, string? Channel, IReadOnlyList<string> To, string From, string? FromObjId, string Text, DateTimeOffset Timestamp, long? Id = null,
	string? Markup = null, string? Picture = null, string? Style = null);

/// <summary>The styles of a <see cref="CommMessage"/> the portal tells apart.</summary>
public static class CommStyles
{
	public const string Say = "say";
	public const string Pose = "pose";
	public const string Semipose = "semipose";
	public const string Emit = "emit";
}

/// <summary>The comm feed has not heard from the game whose feed it is: there is nowhere yet to file a page.</summary>
public readonly record struct FeedNotReady;

/// <summary>A conversation's key, to open it, or <see cref="FeedNotReady"/>.</summary>
public union ConversationOpening(string, FeedNotReady);

/// <summary>A page conversation: the other people in it (one, or several for a group page).</summary>
public sealed record CommConversation(string Key, IReadOnlyList<string> With, IReadOnlyList<string?> WithObjIds, int Unread, DateTimeOffset LastAt);

/// <summary>
/// Channels and pages for the Play sidebar and the channel view (README §5.1, §7.3). Keys are a
/// channel's name, a listed feed's <c>feed kind/key</c>, or a conversation's <see cref="CommConversation.Key"/>.
/// </summary>
public interface ICommFeed
{
	IReadOnlyList<CommChannel> Channels { get; }
	IReadOnlyList<CommConversation> Conversations { get; }
	IReadOnlyList<CommMessage> Messages(string key);
	void MarkRead(string key);

	/// <summary>
	/// Pulls a channel's recent lines, or a conversation's logged pages, from the server and files them with
	/// what has been pushed, keeping one copy of a line known by its id. False when the feed cannot pull yet
	/// (it has not caught up with the server since it connected); it pulls the key's lines itself once it has.
	/// </summary>
	Task<bool> LoadHistoryAsync(string key);

	/// <summary>
	/// Whether the game keeps a page log (<c>page_log</c>), as the server last said; null until it has. With
	/// it off a conversation holds only the pages that arrived since the portal loaded.
	/// </summary>
	bool? PageLogging { get; }

	/// <summary>
	/// The key the viewer is looking at, or null. Its lines don't count as unread; setting it marks the
	/// key read.
	/// </summary>
	string? Viewing { get; set; }

	/// <summary>
	/// Every key the viewer is looking at: one channel or conversation, or each channel of a channel group shown
	/// as one view. None of them counts lines as unread; setting it marks each read. <see cref="Viewing"/> is the
	/// one key when there is exactly one, else null; setting it sets this to that key alone.
	/// </summary>
	IReadOnlyList<string> Viewed { get; set; }

	/// <summary>
	/// The key of the viewer's conversation with the one character <paramref name="objId"/>, filed empty when there
	/// is none yet, so it can be opened before the first page; <see cref="FeedNotReady"/> until the game's
	/// <c>comm.channels</c> has said whose feed this is. One filed empty is dropped again when the viewer stops
	/// viewing it with nothing in it.
	/// </summary>
	ConversationOpening Converse(string name, string objId);

	event Action? Changed;
}
