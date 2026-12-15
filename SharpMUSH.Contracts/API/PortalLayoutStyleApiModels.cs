using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Library.API;

/// <summary>
/// A portal layout style: where the portal's parts go (<see cref="Shell"/>, one of <see cref="LayoutShells"/>) and how
/// (<see cref="Settings"/>). It paints nothing; the theme does that, under every layout style.
/// </summary>
/// <param name="Id">Stable key, chosen from the name at creation and never changed after.</param>
/// <param name="BuiltIn">One that SharpMUSH ships. It cannot be edited or deleted; duplicate it instead.</param>
/// <param name="Stylesheet">
/// CSS that applies only while this layout style is on, under <c>[data-layout="id"]</c>; checked as a theme's is
/// (<see cref="ThemeStylesheet"/>).
/// </param>
public sealed record PortalLayoutStyle(
	string Id,
	string Name,
	string Shell,
	PortalLayoutSettings Settings,
	bool BuiltIn = false,
	string? Stylesheet = null)
{
	/// <summary>The layout style package that installed this layout style, or null for a built-in or staff-made one.</summary>
	public string? Package { get; init; }

	/// <summary>The version of <see cref="Package"/> that installed it, or null.</summary>
	public string? PackageVersion { get; init; }

	/// <summary>Who made <see cref="Package"/> and on what terms; null when it names none, or no package installed it.</summary>
	public Models.Packages.PackageCredits? PackageCredits { get; init; }
}

/// <summary>
/// The game's layout styles, the one everybody sees until they choose (<paramref name="DefaultLayoutId"/>), and the
/// ones players may choose from (<paramref name="Choosable"/>; empty means everyone sees the default).
/// </summary>
public sealed record PortalLayoutStylesResponse(
	IReadOnlyList<PortalLayoutStyle> Layouts,
	string DefaultLayoutId,
	IReadOnlyList<string> Choosable);

/// <summary>Creates or replaces a layout style. The id comes from the route on a replace and from the name on a create.</summary>
public sealed record PortalLayoutStyleRequest(string Name, string Shell, PortalLayoutSettings Settings, string? Stylesheet = null);

/// <summary>Makes <paramref name="LayoutId"/> the layout style everybody sees until they choose one.</summary>
public sealed record DefaultLayoutStyleRequest(string LayoutId);

/// <summary>The layout styles players may choose from; empty for none, so everyone sees the default.</summary>
public sealed record ChoosableLayoutStylesRequest(IReadOnlyList<string> LayoutIds);

/// <summary>
/// The signed-in account's own layout style: <paramref name="LayoutId"/> is one players may choose, or null for the
/// game's default.
/// </summary>
public sealed record AccountLayoutStyle(string? LayoutId);
