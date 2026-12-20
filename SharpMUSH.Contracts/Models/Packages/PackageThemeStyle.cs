namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// One choice a <see cref="PackageKind.ThemeStyle"/> package adds to a theme style setting (<c>theme_styles:</c>, format
/// 1.32). It joins the setting's menu in the theme editor beside the built-in choices, and only the package changes it.
/// </summary>
/// <param name="Setting">The setting it is a choice of, such as <c>motion</c> (<c>ThemeStyles.Extensible</c>).</param>
/// <param name="Name">The value a theme stores for it, a lower-case slug unique within the setting.</param>
/// <param name="Label">What the theme editor's menu calls it.</param>
/// <param name="StylesheetFile">Its stylesheet's path in the package.</param>
/// <param name="Images">The pictures the stylesheet shows, by path in the package.</param>
public sealed record PackageThemeStyleSpec(
	string Setting,
	string Name,
	string Label,
	string StylesheetFile,
	IReadOnlyList<PackageThemeImage> Images)
{
	/// <summary>One sentence on what it does, for the theme editor (<c>description:</c>); null for none.</summary>
	public string? Description { get; init; }

	/// <summary>The stylesheet's text, read from <see cref="StylesheetFile"/> before the package is planned; null until then.</summary>
	public string? Stylesheet { get; init; }

	/// <summary>Whether the stylesheet and every picture have been read from the package.</summary>
	public bool Loaded => Stylesheet is not null && Images.All(image => image.Content is not null);

	/// <summary>How a message names it: <c>setting/name</c>.</summary>
	public string Key => $"{Setting}/{Name}";
}

/// <summary>One packaged theme style choice's line in a plan.</summary>
/// <param name="Setting">The setting it is a choice of.</param>
/// <param name="Name">Its name.</param>
/// <param name="Label">Its label: the new version's, or the installed one's for a removal.</param>
/// <param name="Action">What the apply does with it.</param>
/// <param name="Detail">Why it is blocked, or which themes a removal changes.</param>
public sealed record PackageThemeStyleChange(string Setting, string Name, string Label, PackageThemeAction Action, string? Detail = null)
{
	/// <summary>The package's sentence on what the choice does, for a choice it adds or updates.</summary>
	public string? Description { get; init; }
}
