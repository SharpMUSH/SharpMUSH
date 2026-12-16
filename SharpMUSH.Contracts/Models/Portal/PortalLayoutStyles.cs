using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Models.Portal;

/// <summary>
/// The shells a portal layout style can place the portal with. A theme paints the portal; a layout style places its
/// parts (the site menu, a section's menu, the widget zones, the page) and a shell is the arrangement it uses.
/// </summary>
public static class LayoutShells
{
	/// <summary>An icon rail down the left, the section menu beside it: the portal's own arrangement.</summary>
	public const string Rail = "rail";

	/// <summary>A bar across the top with the game's name and its menu groups as drop-downs.</summary>
	public const string Masthead = "masthead";

	/// <summary>A contents tree down the left, with the section's own menu under it, like a manual.</summary>
	public const string Codex = "codex";

	/// <summary>A thin strip across the top and the game's connection docked under every page.</summary>
	public const string Console = "console";

	/// <summary>
	/// An editor's workspace: an activity bar down the left, a side panel with the open pages and a menu group, the
	/// open pages as tabs over the page, the game in a group beside it and a status bar along the bottom.
	/// </summary>
	public const string Workbench = "workbench";

	/// <summary>A browser's tab strip across the top, a launcher on its plus button; the page takes the rest.</summary>
	public const string Tabs = "tabs";

	/// <summary>A toolbar across the top and a board of tiles under it: the page, the game and the widgets.</summary>
	public const string Tiles = "tiles";

	/// <summary>A desktop: the theme's art as wallpaper, the page and the game in windows, and a taskbar.</summary>
	public const string Windows = "windows";

	/// <summary>Every shell, in the order the admin page lists them.</summary>
	public static readonly IReadOnlyList<string> All = [Rail, Masthead, Codex, Console, Workbench, Tabs, Tiles, Windows];

	/// <summary>The shells that keep the pages a player opened (as tabs, or in the side panel).</summary>
	public static bool KeepsOpenPages(string shell) => shell is Workbench or Tabs;

	/// <summary>The shells that put the game beside the page, in a pane or a window of its own.</summary>
	public static bool PanesTheGame(string shell) => shell is Workbench or Tiles or Windows;
}

/// <summary>A layout style's settings, each one of a fixed list (<see cref="LayoutStyleChoices"/>).</summary>
/// <param name="Width">How wide pages run: <c>reading</c>, <c>wide</c> or <c>full</c>.</param>
/// <param name="FrontPage">Home's head: <c>plain</c>, or <c>picture</c> for the game's banner across the page.</param>
/// <param name="SectionMenu">A section's own menu before the player folds or opens it: <c>open</c> or <c>folded</c>.</param>
/// <param name="Footer">Whether a site footer with the menu's groups runs under every page.</param>
public sealed record PortalLayoutSettings(
	string Width = LayoutStyleChoices.Full,
	string FrontPage = LayoutStyleChoices.Plain,
	string SectionMenu = LayoutStyleChoices.Open,
	bool Footer = false)
{
	/// <summary>What is wrong with the settings, one line each; empty when every one is a choice the list has.</summary>
	public IReadOnlyList<string> Problems()
	{
		var problems = new List<string>();
		if (!LayoutStyleChoices.Widths.Contains(Width))
			problems.Add($"Width is one of {string.Join(", ", LayoutStyleChoices.Widths)}, not '{Width}'.");
		if (!LayoutStyleChoices.FrontPages.Contains(FrontPage))
			problems.Add($"Front page is one of {string.Join(", ", LayoutStyleChoices.FrontPages)}, not '{FrontPage}'.");
		if (!LayoutStyleChoices.SectionMenus.Contains(SectionMenu))
			problems.Add($"Section menu is one of {string.Join(", ", LayoutStyleChoices.SectionMenus)}, not '{SectionMenu}'.");
		return problems;
	}
}

/// <summary>The fixed lists a layout style's settings choose from.</summary>
public static class LayoutStyleChoices
{
	public const string Reading = "reading";
	public const string Wide = "wide";
	public const string Full = "full";
	public const string Plain = "plain";
	public const string Picture = "picture";
	public const string Open = "open";
	public const string Folded = "folded";

	public static readonly IReadOnlyList<string> Widths = [Reading, Wide, Full];
	public static readonly IReadOnlyList<string> FrontPages = [Plain, Picture];
	public static readonly IReadOnlyList<string> SectionMenus = [Open, Folded];
}

/// <summary>The layout styles SharpMUSH ships. They cannot be edited or deleted; duplicate one to change it.</summary>
public static class BuiltInLayoutStyles
{
	public const string RailId = "rail";
	public const string MastheadId = "masthead";
	public const string CodexId = "codex";
	public const string ConsoleId = "console";
	public const string WorkbenchId = "workbench";
	public const string TabsId = "tabs";
	public const string TilesId = "tiles";
	public const string WindowsId = "windows";

	public static readonly PortalLayoutStyle Rail = new(RailId, "Rail", LayoutShells.Rail, new PortalLayoutSettings(), BuiltIn: true);

	public static readonly PortalLayoutStyle Masthead = new(MastheadId, "Masthead", LayoutShells.Masthead,
		new PortalLayoutSettings(Width: LayoutStyleChoices.Wide, Footer: true), BuiltIn: true);

	public static readonly PortalLayoutStyle Codex = new(CodexId, "Codex", LayoutShells.Codex,
		new PortalLayoutSettings(Width: LayoutStyleChoices.Reading), BuiltIn: true);

	public static readonly PortalLayoutStyle Console = new(ConsoleId, "Console", LayoutShells.Console,
		new PortalLayoutSettings(SectionMenu: LayoutStyleChoices.Folded), BuiltIn: true);

	public static readonly PortalLayoutStyle Workbench = new(WorkbenchId, "Workbench", LayoutShells.Workbench,
		new PortalLayoutSettings(), BuiltIn: true);

	public static readonly PortalLayoutStyle Tabs = new(TabsId, "Tabs", LayoutShells.Tabs,
		new PortalLayoutSettings(Width: LayoutStyleChoices.Wide, SectionMenu: LayoutStyleChoices.Folded), BuiltIn: true);

	public static readonly PortalLayoutStyle Tiles = new(TilesId, "Tiles", LayoutShells.Tiles,
		new PortalLayoutSettings(SectionMenu: LayoutStyleChoices.Folded), BuiltIn: true);

	public static readonly PortalLayoutStyle Windows = new(WindowsId, "Windows", LayoutShells.Windows,
		new PortalLayoutSettings(SectionMenu: LayoutStyleChoices.Folded), BuiltIn: true);

	/// <summary>Every built-in layout style, the game's first default first.</summary>
	public static readonly IReadOnlyList<PortalLayoutStyle> All = [Rail, Masthead, Codex, Console, Workbench, Tabs, Tiles, Windows];

	public static bool IsBuiltIn(string id) => All.Any(layout => layout.Id == id);
}
