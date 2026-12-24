using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads <c>styles:</c> and <c>global_styles:</c> (format 1.28): the stylesheets a package ships for the portal.</summary>
public partial class PackageManifestService
{
	/// <summary>
	/// Reads <c>styles:</c> and <c>global_styles:</c>, each a list of <c>.css</c> files in the package. The portal applies
	/// <c>styles:</c> only inside the package's own content and <c>global_styles:</c> to the whole portal
	/// (<see cref="PackageStyles"/>); they are read and checked later, with the package's other files
	/// (<see cref="PackageStyleFiles"/>). A theme package styles the whole portal through its themes instead.
	/// </summary>
	private static IReadOnlyList<PackageStyleFile> ReadStyles(Dictionary<string, object?> doc, PackageKind kind,
		PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var styles = new List<PackageStyleFile>();
		foreach (var (key, global) in new[] { ("styles", false), ("global_styles", true) })
		{
			if (!doc.TryGetValue(key, out var node) || node is null)
			{
				continue;
			}

			if (IsBefore(format, SlotsFormat))
			{
				issues.Add(PackageManifestIssue.Warning(key,
					$"'{key}' needs format {SlotsFormat} or later and is ignored; set format: \"{SlotsFormat}\"."));
				continue;
			}

			if (PackageKindNames.ShipsOneBlock(kind))
			{
				issues.Add(PackageManifestIssue.Error(key, kind switch
				{
					PackageKind.Theme => $"A theme package styles the portal through each theme's 'stylesheet'. Remove '{key}'.",
					PackageKind.LayoutStyle => $"A layout style package styles the portal through each layout style's 'stylesheet'. Remove '{key}'.",
					PackageKind.ThemeStyle => $"A style pack styles the portal through each choice's 'stylesheet'. Remove '{key}'.",
					PackageKind.TileMap => $"A tile map package ships tile sets only. Remove '{key}'.",
					_ => $"A sound pack package ships sounds only. Remove '{key}'."
				}));
				continue;
			}

			if (node is not List<object> list)
			{
				issues.Add(PackageManifestIssue.Error(key, $"'{key}' must be a list of .css file paths."));
				continue;
			}

			for (var i = 0; i < list.Count; i++)
			{
				var file = PackageFilePath.Normalize(list[i] as string);
				if (file is null || !file.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || !PackageThemeFiles.SafePath().IsMatch(file))
				{
					issues.Add(PackageManifestIssue.Error($"{key}[{i}]",
						$"'{list[i]}' is not a .css file in the package: a relative path of {SafePathCharacters} with / between folders and no '..'."));
					continue;
				}

				if (styles.Any(style => style.File == file))
				{
					issues.Add(PackageManifestIssue.Error($"{key}[{i}]", $"'{file}' is listed twice."));
					continue;
				}

				styles.Add(new PackageStyleFile(file) { Global = global });
			}
		}

		if (styles.Count > PackageStyles.MaxFiles)
		{
			issues.Add(PackageManifestIssue.Error("styles",
				$"A package lists at most {PackageStyles.MaxFiles} stylesheets, under styles: and global_styles: together; this one lists {styles.Count}."));
			return [];
		}

		return styles;
	}
}
