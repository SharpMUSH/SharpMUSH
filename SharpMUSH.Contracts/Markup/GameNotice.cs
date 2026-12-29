using MarkupString;

namespace SharpMUSH.Library.Markup;

/// <summary>
/// A game-wide notice: shutdown, restart, backups, connections, component updates. Each is a <c>[GAME]</c> notice
/// (<see cref="NoticeMarkup.Message(string, MarkupText, NoticeKind)"/>), its lead in the reader's theme colour, so every
/// one of them reads alike.
/// </summary>
public static class GameNotice
{
	/// <summary>What a reader is told in place of output too large to send them, in English.</summary>
	public const string OutputTooLarge = "A message to you was too large to send, so you can't see it.";

	/// <summary>The badge every game-wide notice carries.</summary>
	public const string Source = "GAME";

	/// <summary><paramref name="text"/> as a game-wide notice of <paramref name="kind"/>.</summary>
	public static MarkupText Of(MarkupText text, NoticeKind kind = NoticeKind.Info) => NoticeMarkup.Message(Source, text, kind);

	/// <inheritdoc cref="Of(MarkupText, NoticeKind)"/>
	public static MarkupText Of(string text, NoticeKind kind = NoticeKind.Info) => NoticeMarkup.Message(Source, text, kind);
}
