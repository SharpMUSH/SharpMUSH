using SharpMUSH.Library.Markup;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>A line of the tabletop's in a player's window. One about a stage begins with the stage's name.</summary>
public static class TabletopNotice
{
	private const string Badge = "TABLETOP";

	public static MString Of(string text, NoticeKind kind = NoticeKind.Info, string? source = null) => NoticeMarkup.Message(source ?? Badge, text, kind);

	/// <summary>A stage's name as a line begins with it.</summary>
	public static string Source(TabletopStage stage) => char.ToUpperInvariant(stage.Name[0]) + stage.Name[1..];
}
