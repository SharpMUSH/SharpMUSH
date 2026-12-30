using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// The rules of feeds (<c>help @feed</c>) that <c>@feed</c> and the feed functions share: who may run a kind,
/// its locks, and sending a line through its tie-in attributes and taps.
/// </summary>
public interface IFeedService
{
	/// <summary>The name of a kind's tie-in attribute on its owner: <c>FEED`RADIO`ROUTE</c>.</summary>
	static string TieIn(string kind, string part) => $"FEED`{kind.ToUpperInvariant()}`{part}";

	/// <summary>The kind, or an error naming it for the person who asked.</summary>
	ValueTask<Result<SharpFeedKind>> GetKindAsync(string kind);

	/// <summary>
	/// Whether <paramref name="executor"/> may run <paramref name="kind"/>'s feeds: it controls the kind's owner,
	/// or holds <c>feed.admin</c>.
	/// </summary>
	ValueTask<bool> CanRunAsync(AnySharpObject executor, SharpFeedKind kind);

	/// <summary>
	/// Whether <paramref name="unlocker"/> passes both the kind's and the feed's lock named
	/// <paramref name="lockName"/>, each evaluated as if it were on the kind's owner, with <c>%0</c> the feed key
	/// and <c>%1</c> the kind for an evaluation lock. A lock that is not set passes.
	/// </summary>
	ValueTask<bool> PassesAsync(SharpFeedKind kind, SharpFeed feed, string lockName, AnySharpObject unlocker);

	/// <summary>
	/// Sends a line: stores it within the feed's limits (when it is logged), routes it, delivers it through the
	/// kind's <c>DELIVER</c> or <c>FORMAT</c> attribute (or the default line), then queues every tap. Refused
	/// when it is longer than the feed's <c>max_length</c>.
	/// </summary>
	ValueTask<Result<FeedDelivery>> SendAsync(IMUSHCodeParser parser, FeedSend send);

	/// <summary>Trusted transport input with no game-object authority. Configured send locks refuse external speakers.</summary>
	ValueTask<Result<FeedDelivery>> SendExternalAsync(IMUSHCodeParser parser, ExternalFeedSend send)
		=> ValueTask.FromResult<Result<FeedDelivery>>(new Error<string>("External feed input is unavailable."));

	/// <summary>
	/// Drops every line older than its feed's <c>max_age</c> as of <paramref name="now"/>, in every feed that has
	/// one, so a feed nobody writes to ages too. Returns how many lines went.
	/// </summary>
	ValueTask<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
}

/// <summary>A line to send.</summary>
/// <param name="Kind">The feed's kind.</param>
/// <param name="Feed">The feed, or <see cref="SharpFeed.New"/> for one with no members or lines yet.</param>
/// <param name="Speaker">Who the line is attributed to: the enactor of <c>@feed/send</c>.</param>
/// <param name="Executor">The object whose code sent it.</param>
/// <param name="Style">One of <see cref="FeedStyles.All"/>.</param>
/// <param name="Text">The message as written.</param>
/// <param name="To">The <c>/to</c> list, which <c>ROUTE</c> gets as <c>%6</c>; empty when none was given.</param>
/// <param name="DisplayName">The <c>/as</c> name, or empty.</param>
/// <param name="Origin">
/// Where the line came from when that was outside the game, such as <c>discord/&lt;message id&gt;</c>, so the
/// <see cref="Plugins.IFeedLineListener"/> that brought it in does not send it back out; empty for a line sent
/// in the game.
/// </param>
public sealed record FeedSend(
	SharpFeedKind Kind,
	SharpFeed Feed,
	AnySharpObject Speaker,
	AnySharpObject Executor,
	string Style,
	MString Text,
	IReadOnlyList<DBRef> To,
	string DisplayName = "",
	string Origin = "")
{
	/// <summary>
	/// A picture for the line from where it came from, as an image URL (a Discord member's avatar), for whatever shows
	/// the line to use when the speaker has no picture of its own; empty for none. Kept as the line's
	/// <see cref="SharpFeedMessage.Picture"/>, and taps get it as <c>%&lt;picture&gt;</c>.
	/// </summary>
	public string Picture { get; init; } = "";
}

/// <summary>What became of a line.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Recipients">Who it was delivered to (for <c>DELIVER</c>, who it was handed to deliver to).</param>
/// <param name="Stored">Whether it was stored.</param>
public sealed record FeedDelivery(long Id, IReadOnlyList<DBRef> Recipients, bool Stored);

/// <summary>A trusted transport's external speech; the executor does not lend its privileges to the speaker.</summary>
public sealed record ExternalFeedSend(SharpFeedKind Kind, SharpFeed Feed, AnySharpObject Executor,
	ExternalFeedIdentity Identity, string Style, MString Text, string Origin);

/// <summary>The tie-ins that show a kind's feeds in the web portal, as <see cref="IFeedService.TieIn"/> names them.</summary>
public static class FeedPortalTieIns
{
	/// <summary>
	/// <c>FEED`&lt;KIND&gt;`MESSAGE</c>: for one line and one reader, the <c>comm.message</c> JSON object. A kind
	/// without it is not served to the portal.
	/// </summary>
	public const string Message = "MESSAGE";

	/// <summary><c>FEED`&lt;KIND&gt;`WHO</c>: for one feed and one reader, the objids of who is listening.</summary>
	public const string Who = "WHO";
}
