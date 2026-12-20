using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Library.API;

/// <summary>
/// A portal theme: a named set of the editable design tokens (<see cref="Models.Portal.ThemeTokens.Editable"/>),
/// each a <c>#rrggbb</c> colour, and its style (<see cref="Models.Portal.ThemeStyles"/>: typefaces, corners,
/// texture, ornament, card frame, title lettering), each one of a fixed set of choices. Everything else the portal
/// paints with is derived from these by <see cref="Models.Portal.ThemeResolver"/>.
/// </summary>
/// <param name="Id">Stable key, chosen from the name at creation and never changed after.</param>
/// <param name="Dark">Whether the theme is dark: picks MudBlazor's dark or light palette and the derived shades.</param>
/// <param name="Published">Whether players may choose it. An unpublished theme is visible to theme editors only.</param>
/// <param name="BuiltIn">One that SharpMUSH ships. It cannot be edited or deleted; duplicate it instead.</param>
/// <param name="Stylesheet">
/// Staff-written CSS laid over the tokens (<see cref="Models.Portal.ThemeStylesheet"/>): checked on save, so it loads
/// nothing from another site and cannot leave its <c>&lt;style&gt;</c>. Colour tokens it sets in <c>:root</c> count as
/// the theme's own, so contrast is checked against them.
/// </param>
public sealed record PortalTheme(
	string Id,
	string Name,
	bool Dark,
	bool Published,
	IReadOnlyDictionary<string, string> Tokens,
	bool BuiltIn = false,
	string? Stylesheet = null)
{
	/// <summary>
	/// The theme package that installed this theme, or null for a built-in or staff-made one. A packaged theme changes
	/// only with its package: duplicate it to make a version of the game's own.
	/// </summary>
	public string? Package { get; init; }

	/// <summary>The version of <see cref="Package"/> that installed it, or null.</summary>
	public string? PackageVersion { get; init; }

	/// <summary>Who made <see cref="Package"/> and on what terms, as its manifest says; null when it names none, or for a theme no package installed.</summary>
	public Models.Packages.PackageCredits? PackageCredits { get; init; }
}

/// <summary>
/// The themes a viewer may use, and the game's defaults: what a visitor, or a character that chose none, sees when
/// the browser prefers dark (<paramref name="DefaultThemeId"/>) or light (<paramref name="DefaultLightThemeId"/>).
/// </summary>
public sealed record PortalThemesResponse(IReadOnlyList<PortalTheme> Themes, string DefaultThemeId, string DefaultLightThemeId)
{
	public PortalThemeDefaults Defaults => new(DefaultThemeId, DefaultLightThemeId);

	/// <summary>The choices the game's theme style packages add to the theme editor's style settings, in install order.</summary>
	public IReadOnlyList<ThemeStyleChoice> StyleChoices { get; init; } = [];

	/// <summary>The style choices every theme on this game may use: the built-in ones and <see cref="StyleChoices"/>.</summary>
	public ThemeStyleCatalog StyleCatalog() => StyleChoices.Count == 0 ? ThemeStyleCatalog.BuiltIn : new ThemeStyleCatalog(StyleChoices);
}

/// <summary>The game's default theme for a browser that prefers dark, and for one that prefers light.</summary>
public sealed record PortalThemeDefaults(string DarkThemeId, string LightThemeId)
{
	public string For(bool prefersLight) => prefersLight ? LightThemeId : DarkThemeId;
}

/// <summary>Creates or replaces a theme. The id comes from the route on a replace and from the name on a create.</summary>
public sealed record PortalThemeRequest(string Name, bool Dark, bool Published, Dictionary<string, string> Tokens, string? Stylesheet = null);

/// <summary>
/// Makes <paramref name="ThemeId"/> the default for its own mode: a dark theme for browsers that prefer dark, a light
/// one for browsers that prefer light.
/// </summary>
public sealed record DefaultThemeRequest(string ThemeId);

/// <summary>
/// A character's own look in the portal, stored with the character so it follows the player to every device.
/// </summary>
/// <param name="ThemeId">A published theme, or null for the game's default, which follows the browser's light or dark preference.</param>
/// <param name="Accent">A <c>#rrggbb</c> accent laid over the theme's, or null for the theme's own.</param>
/// <param name="Vision">
/// The player's colour vision (<see cref="SharpMUSH.Library.Models.Portal.ThemeVision"/>), or null for typical. With no
/// <paramref name="ThemeId"/> it picks that vision's theme for the browser's light or dark preference; with any theme
/// it swaps the status and code colours for ones that stay apart for that vision.
/// </param>
public sealed record CharacterAppearance(string? ThemeId, string? Accent, string? Vision = null)
{
	/// <summary>
	/// Whether pictures take the theme's picture tone (its <c>imagery</c>, such as Directive's monochrome); false shows
	/// every picture as it was made, under any theme.
	/// </summary>
	public bool ImageFilters { get; init; } = true;

	/// <summary>
	/// Whether the portal holds still: a theme's background stops moving and nothing slides, as under the browser's
	/// reduced-motion preference, which turns it on whatever this says.
	/// </summary>
	public bool ReduceMotion { get; init; }
}
