using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>theme_styles:</c> block of a <c>kind: theme_style</c> package (format 1.32).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>kind: theme_style</c> and <c>theme_styles:</c>.</summary>
	public static PackageFormatVersion ThemeStyleFormat { get; } = new(1, 32);

	/// <summary>The most choices one package may add.</summary>
	public const int MaxPackageStyleChoices = 20;

	private static readonly IReadOnlySet<string> KnownStyleChoiceKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"setting", "name", "label", "description", "stylesheet", "images"
	};

	/// <summary>
	/// Reads <c>theme_styles:</c>: required for a theme style package, forbidden otherwise. Each entry names the setting it
	/// adds a choice to (one of <see cref="ThemeStyles.Extensible"/>), the choice's name and label, optionally a sentence on
	/// what it does, its stylesheet and the pictures that stylesheet shows. The files are read later
	/// (<see cref="PackageThemeFiles"/>).
	/// </summary>
	private static IReadOnlyList<PackageThemeStyleSpec> ReadStyleChoices(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("theme_styles", out var node) && node is not null;
		if (kind != PackageKind.ThemeStyle)
		{
			if (present)
			{
				issues.Add(PackageManifestIssue.Error("theme_styles", "'theme_styles' is only valid when 'kind: theme_style'."));
			}

			return [];
		}

		if (format.Major == ThemeStyleFormat.Major && format.Minor < ThemeStyleFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error("kind",
				$"'kind: theme_style' needs format {ThemeStyleFormat} or later; set format: \"{ThemeStyleFormat}\"."));
		}

		foreach (var key in ThemeForbiddenKeys.Concat(["themes", "layout_styles", "sound_packs", "preferences", "commands", "slots", "contributes"])
			.Where(doc.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error(key, $"A theme style package ships theme style choices only. Remove '{key}'."));
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("theme_styles", "A theme style package requires a 'theme_styles' list."));
			return [];
		}

		if (node is not List<object> { Count: > 0 } list)
		{
			issues.Add(PackageManifestIssue.Error("theme_styles", "'theme_styles' must be a list of at least one choice."));
			return [];
		}

		if (list.Count > MaxPackageStyleChoices)
		{
			issues.Add(PackageManifestIssue.Error("theme_styles",
				$"A package adds at most {MaxPackageStyleChoices} choices; this one lists {list.Count}."));
			return [];
		}

		var choices = new List<PackageThemeStyleSpec>();
		foreach (var (entry, path) in Entries(doc, "theme_styles", "theme_styles", KnownStyleChoiceKeys, issues))
		{
			if (ReadStyleChoice(entry, path, issues) is not { } choice)
			{
				continue;
			}

			if (choices.Any(c => c.Setting == choice.Setting && c.Name == choice.Name))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.name", $"The {choice.Setting} choice '{choice.Name}' is listed twice."));
				continue;
			}

			if (choices.Any(c => c.Setting == choice.Setting && string.Equals(c.Label, choice.Label, StringComparison.OrdinalIgnoreCase)))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.label", $"Two {choice.Setting} choices are labelled '{choice.Label}'."));
				continue;
			}

			choices.Add(choice);
		}

		return choices;
	}

	private static PackageThemeStyleSpec? ReadStyleChoice(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var ok = true;
		var setting = (entry.GetValueOrDefault("setting") as string)?.Trim();
		if (setting is null || !ThemeStyles.Extensible.Contains(setting))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.setting",
				$"'{setting}' is not a setting a package can add to: one of {string.Join(", ", ThemeStyles.Extensible)}."));
			ok = false;
		}

		var name = (entry.GetValueOrDefault("name") as string)?.Trim();
		if (!ThemeStyleChoice.IsName(name))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name",
				$"'{name}' is not a choice name: lower-case letters, digits and hyphens, starting with a letter, at most {ThemeStyleChoice.MaxNameLength} long."));
			ok = false;
		}
		else if (setting is not null && ThemeStyles.Choices.TryGetValue(setting, out var builtIn) && builtIn.Contains(name!))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name", $"'{name}' is already a built-in {setting} choice."));
			ok = false;
		}

		var label = string.Join(' ', ((entry.GetValueOrDefault("label") as string) ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (label.Length is 0 or > ThemeStyleChoice.MaxLabelLength)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.label", $"A choice's label is 1 to {ThemeStyleChoice.MaxLabelLength} characters."));
			ok = false;
		}

		string? description = null;
		if (entry.GetValueOrDefault("description") is { } descriptionNode)
		{
			description = string.Join(' ', (descriptionNode as string ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
			if (description.Length is 0 or > ThemeStyleChoice.MaxDescriptionLength)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.description",
					$"A choice's description is 1 to {ThemeStyleChoice.MaxDescriptionLength} characters."));
				ok = false;
			}
		}

		var stylesheet = PackageFilePath.Normalize(entry.GetValueOrDefault("stylesheet") as string);
		if (stylesheet is null || !stylesheet.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || !PackageThemeFiles.SafePath().IsMatch(stylesheet))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.stylesheet",
				$"'stylesheet' is required: a .css file in the package, a relative path of {SafePathCharacters} with / between folders and no '..'."));
			ok = false;
		}

		var images = new List<PackageThemeImage>();
		switch (entry.GetValueOrDefault("images"))
		{
			case null:
				break;
			case List<object> list when list.Count > MaxThemeImages:
				issues.Add(PackageManifestIssue.Error($"{path}.images", $"A choice carries at most {MaxThemeImages} pictures; this one lists {list.Count}."));
				ok = false;
				break;
			case List<object> list:
				for (var i = 0; i < list.Count; i++)
				{
					var file = PackageFilePath.Normalize(list[i] as string);
					if (file is null || PackageThemeImageTypes.For(file) is null || !PackageThemeFiles.SafePath().IsMatch(file))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.images[{i}]",
							$"'{list[i]}' is not a picture in the package: a relative path of {SafePathCharacters} ending in "
							+ $"{string.Join(", ", PackageThemeImageTypes.ByExtension.Keys.Select(e => "." + e))}."));
						ok = false;
						continue;
					}

					if (images.Any(image => image.File == file))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.images[{i}]", $"'{file}' is listed twice."));
						ok = false;
						continue;
					}

					images.Add(new PackageThemeImage(file));
				}

				break;
			default:
				issues.Add(PackageManifestIssue.Error($"{path}.images", "'images' must be a list of file paths."));
				ok = false;
				break;
		}

		return ok ? new PackageThemeStyleSpec(setting!, name!, label, stylesheet!, images) { Description = description } : null;
	}
}
