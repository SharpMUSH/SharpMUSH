using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// One portal layout style a <see cref="PackageKind.LayoutStyle"/> package ships (<c>layout_styles:</c>, format 1.29). It installs
/// as a layout style of the game's, which staff can make the default and offer to players, and which only the package
/// changes. It names one of the server's shells (<see cref="LayoutShells"/>) and its settings; it carries no code.
/// </summary>
/// <param name="Id">The layout style's id, a lower-case slug: what an account's choice and the game's default point at.</param>
/// <param name="Name">The name the layout chooser shows.</param>
/// <param name="Shell">The shell it places the portal with.</param>
/// <param name="Settings">Its settings, each one of a fixed list.</param>
/// <param name="StylesheetFile">The package's file holding the layout style's stylesheet, or null for none.</param>
public sealed record PackageLayoutSpec(
	string Id,
	string Name,
	string Shell,
	PortalLayoutSettings Settings,
	string? StylesheetFile)
{
	/// <summary>The stylesheet's text, read from <see cref="StylesheetFile"/> before the package is planned; null until then.</summary>
	public string? Stylesheet { get; init; }

	/// <summary>Whether the stylesheet has been read from the package.</summary>
	public bool Loaded => StylesheetFile is null || Stylesheet is not null;
}

/// <summary>One packaged layout style's line in a plan.</summary>
/// <param name="Id">The layout style's id.</param>
/// <param name="Name">Its name: the new version's, or the installed one's for a removal.</param>
/// <param name="Action">What the apply does with it.</param>
/// <param name="Detail">Why it is blocked, or what a removal means for the game.</param>
public sealed record PackageLayoutChange(string Id, string Name, PackageThemeAction Action, string? Detail = null)
{
	/// <summary>The shell the new version places the portal with; null for a removal.</summary>
	public string? Shell { get; init; }
}
