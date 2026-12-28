using SharpMUSH.Library.Markup;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>A line of the tabletop's in a player's window.</summary>
public static class TabletopNotice
{
	private const string Badge = "TABLETOP";

	public static MString Of(string text, NoticeKind kind = NoticeKind.Info) => NoticeMarkup.Message(Badge, text, kind);
}
