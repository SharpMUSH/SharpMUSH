using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>layout_styles:</c> block of a <c>kind: layout_style</c> package (format 1.29).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>kind: layout_style</c> and <c>layout_styles:</c>.</summary>
	public static PackageFormatVersion LayoutFormat { get; } = new(1, 29);

	/// <summary>The most layout styles one package may ship.</summary>
	public const int MaxPackageLayouts = 20;

	private static readonly IReadOnlySet<string> KnownLayoutKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"id", "name", "shell", "settings", "stylesheet"
	};

	private static readonly IReadOnlySet<string> KnownLayoutSettingKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"width", "front_page", "section_menu", "footer"
	};

	/// <summary>
	/// Reads <c>layout_styles:</c>: required for a layout style package, forbidden otherwise. Each entry names its id, name and
	/// shell, its settings (each from a fixed list) and optionally a stylesheet file, read later
	/// (<see cref="PackageThemeFiles"/>).
	/// </summary>
	private static IReadOnlyList<PackageLayoutSpec> ReadLayouts(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("layout_styles", out var node) && node is not null;
		if (kind != PackageKind.LayoutStyle)
		{
			if (present)
			{
				issues.Add(PackageManifestIssue.Error("layout_styles", "'layout_styles' is only valid when 'kind: layout_style'."));
			}

			return [];
		}

		if (format.Major == LayoutFormat.Major && format.Minor < LayoutFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error("kind", $"'kind: layout_style' needs format {LayoutFormat} or later; set format: \"{LayoutFormat}\"."));
		}

		foreach (var key in ThemeForbiddenKeys.Append("themes").Append("preferences").Where(doc.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error(key, $"A layout style package ships layout styles only. Remove '{key}'."));
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("layout_styles", "A layout style package requires a 'layout_styles' list."));
			return [];
		}

		if (node is not List<object> { Count: > 0 } list)
		{
			issues.Add(PackageManifestIssue.Error("layout_styles", "'layout_styles' must be a list of at least one layout style."));
			return [];
		}

		if (list.Count > MaxPackageLayouts)
		{
			issues.Add(PackageManifestIssue.Error("layout_styles", $"A package ships at most {MaxPackageLayouts} layout styles; this one lists {list.Count}."));
			return [];
		}

		var layouts = new List<PackageLayoutSpec>();
		foreach (var (entry, path) in Entries(doc, "layout_styles", "layout_styles", KnownLayoutKeys, issues))
		{
			if (ReadLayout(entry, path, issues) is not { } layout)
			{
				continue;
			}

			if (layouts.Any(l => l.Id == layout.Id))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.id", $"Layout style '{layout.Id}' is listed twice."));
				continue;
			}

			if (layouts.Any(l => string.Equals(l.Name, layout.Name, StringComparison.OrdinalIgnoreCase)))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.name", $"Two layout styles are named '{layout.Name}'."));
				continue;
			}

			layouts.Add(layout);
		}

		return layouts;
	}

	private static PackageLayoutSpec? ReadLayout(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var ok = true;
		var id = (entry.GetValueOrDefault("id") as string)?.Trim();
		if (string.IsNullOrEmpty(id) || !ThemeIdRegex().IsMatch(id) || id.Length > MaxThemeIdLength
			|| id is "default" or "choosable" or "mine")
		{
			issues.Add(PackageManifestIssue.Error($"{path}.id",
				$"'{id}' is not a layout style id: lower-case letters, digits and hyphens, starting with a letter, at most {MaxThemeIdLength} long, and not 'default', 'choosable' or 'mine'."));
			ok = false;
		}

		var name = string.Join(' ', ((entry.GetValueOrDefault("name") as string) ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (name.Length is 0 or > PortalThemeNameLimit)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name", $"A layout style's name is 1 to {PortalThemeNameLimit} characters."));
			ok = false;
		}

		var shell = (entry.GetValueOrDefault("shell") as string)?.Trim().ToLowerInvariant();
		if (shell is null || !LayoutShells.All.Contains(shell))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.shell",
				$"Layout style '{id}' uses shell '{shell}', which this server does not have. A shell is one of {string.Join(", ", LayoutShells.All)}."));
			ok = false;
		}

		var settings = new PortalLayoutSettings();
		switch (entry.GetValueOrDefault("settings"))
		{
			case null:
				break;
			case Dictionary<object, object> raw when raw.Keys.Any(key => key is not string):
				issues.Add(PackageManifestIssue.Error($"{path}.settings", "Each setting's name is text, such as width or footer."));
				ok = false;
				break;
			case Dictionary<object, object> raw:
				var values = raw.ToDictionary(pair => pair.Key.ToString() ?? "", pair => pair.Value?.ToString()?.Trim().ToLowerInvariant() ?? "",
					StringComparer.Ordinal);
				foreach (var unknown in values.Keys.Where(key => !KnownLayoutSettingKeys.Contains(key)))
				{
					issues.Add(PackageManifestIssue.Warning($"{path}.settings.{unknown}", $"Unknown setting '{unknown}' is ignored."));
				}

				var footer = values.GetValueOrDefault("footer");
				bool? footerOn = footer switch
				{
					null => false,
					"on" or "true" or "yes" => true,
					"off" or "false" or "no" => false,
					_ => null
				};
				if (footerOn is null)
				{
					issues.Add(PackageManifestIssue.Error($"{path}.settings.footer", $"'footer' is on or off, not '{footer}'."));
					ok = false;
				}

				settings = new PortalLayoutSettings(
					values.GetValueOrDefault("width") ?? settings.Width,
					values.GetValueOrDefault("front_page") ?? settings.FrontPage,
					values.GetValueOrDefault("section_menu") ?? settings.SectionMenu,
					footerOn ?? false);
				foreach (var problem in settings.Problems())
				{
					issues.Add(PackageManifestIssue.Error($"{path}.settings", problem));
					ok = false;
				}

				break;
			default:
				issues.Add(PackageManifestIssue.Error($"{path}.settings",
					"'settings' must be a mapping of width, front_page, section_menu and footer."));
				ok = false;
				break;
		}

		string? stylesheet = null;
		if (entry.GetValueOrDefault("stylesheet") is { } sheetNode)
		{
			stylesheet = PackageFilePath.Normalize(sheetNode as string);
			if (stylesheet is null || !stylesheet.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
				|| !PackageThemeFiles.SafePath().IsMatch(stylesheet))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.stylesheet",
					$"'{sheetNode}' is not a .css file in the package: a relative path of {SafePathCharacters} with / between folders and no '..'."));
				ok = false;
			}
		}

		return ok ? new PackageLayoutSpec(id!, name, shell!, settings, stylesheet) : null;
	}
}
