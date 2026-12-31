using SharpMUSH.Library.Models.Portal.Widgets;

namespace SharpMUSH.Client.Services;

/// <summary>
/// A customizable page layout: its scope key, a human label, and the zones an admin may edit for it.
/// </summary>
/// <param name="Scope">Machine key passed to <see cref="ILayoutService"/> and the layout REST API.</param>
/// <param name="DisplayNameKey"><c>SharedResource</c> key for the label shown in the admin layout index.</param>
/// <param name="DescriptionKey"><c>SharedResource</c> key for a short explanation of what the scope drives.</param>
/// <param name="Zones">Zones this scope renders, and therefore the zones the editor exposes.</param>
public record LayoutScope(string Scope, string DisplayNameKey, string DescriptionKey, WidgetZone[] Zones);

/// <summary>
/// The known, editable layout scopes. <c>"global"</c> drives the shell chrome (top bar, sidebars,
/// footer) rendered by <c>MainLayout</c>; the page scopes drive an individual page's own zones.
/// </summary>
public static class LayoutScopes
{
	public const string Global = "global";
	public const string Home = "home";
	public const string WikiIndex = "wiki-index";
	public const string Profile = "profile";
	public const string Play = "play";

	/// <summary>
	/// The name card (a character's sheet in Play, a name's hover card elsewhere). It has no layout of its own:
	/// every widget application registered for it is drawn there, by order.
	/// </summary>
	public const string Card = "card";

	/// <summary>
	/// The scene schedule. It has no layout of its own: every widget application registered for it is drawn under
	/// the list or the calendar, by order.
	/// </summary>
	public const string Schedule = "schedule";

	public static readonly IReadOnlyList<LayoutScope> All =
	[
		new(Global, "LayScopeGlobal", "LayScopeGlobalDesc",
			[WidgetZone.TopBar, WidgetZone.LeftSidebar, WidgetZone.RightSidebar, WidgetZone.Footer]),
		new(Home, "LayScopeHome", "LayScopeHomeDesc",
			[WidgetZone.MainContent, WidgetZone.RightSidebar]),
		new(WikiIndex, "LayScopeWikiIndex", "LayScopeWikiIndexDesc",
			[WidgetZone.MainContent, WidgetZone.RightSidebar]),
		new(Profile, "LayScopeProfile", "LayScopeProfileDesc",
			[WidgetZone.MainContent, WidgetZone.RightSidebar]),
		// README §7.4: the play page's aside; its main column is the scene card, not a zone.
		new(Play, "LayScopePlay", "LayScopePlayDesc",
			[WidgetZone.RightSidebar]),
	];

	public static LayoutScope? Find(string scope)
		=> All.FirstOrDefault(s => string.Equals(s.Scope, scope, StringComparison.OrdinalIgnoreCase));
}
