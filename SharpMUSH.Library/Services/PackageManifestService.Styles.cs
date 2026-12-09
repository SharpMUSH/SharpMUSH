using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads <c>styles:</c> (format 1.28): the stylesheets a package ships for its own portal content.</summary>
public partial class PackageManifestService
{
	/// <summary>
	/// Reads <c>styles:</c>, a list of <c>.css</c> files in the package. The portal applies them only inside the
	/// package's own content (<see cref="PackageStyles"/>); they are read and checked later, with the package's other
	/// files (<see cref="PackageStyleFiles"/>). A theme package styles the whole portal through its themes instead.
	/// </summary>
	private static IReadOnlyList<PackageStyleFile> ReadStyles(Dictionary<string, object?> doc, PackageKind kind,
		PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue("styles", out var node) || node is null)
		{
			return [];
		}

		if (IsBefore(format, SlotsFormat))
		{
			issues.Add(PackageManifestIssue.Warning("styles",
				$"'styles' needs format {SlotsFormat} or later and is ignored; set format: \"{SlotsFormat}\"."));
			return [];
		}

		if (kind == PackageKind.Theme)
		{
			issues.Add(PackageManifestIssue.Error("styles",
				"A theme package styles the portal through each theme's 'stylesheet'. Remove 'styles'."));
			return [];
		}

		if (node is not List<object> list)
		{
			issues.Add(PackageManifestIssue.Error("styles", "'styles' must be a list of .css file paths."));
			return [];
		}

		if (list.Count > PackageStyles.MaxFiles)
		{
			issues.Add(PackageManifestIssue.Error("styles",
				$"A package lists at most {PackageStyles.MaxFiles} stylesheets; this one lists {list.Count}."));
			return [];
		}

		var styles = new List<PackageStyleFile>();
		for (var i = 0; i < list.Count; i++)
		{
			var file = PackageFilePath.Normalize(list[i] as string);
			if (file is null || !file.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || !PackageThemeFiles.SafePath().IsMatch(file))
			{
				issues.Add(PackageManifestIssue.Error($"styles[{i}]",
					$"'{list[i]}' is not a .css file in the package: a relative path of {SafePathCharacters} with / between folders and no '..'."));
				continue;
			}

			if (styles.Any(style => style.File == file))
			{
				issues.Add(PackageManifestIssue.Error($"styles[{i}]", $"'{file}' is listed twice."));
				continue;
			}

			styles.Add(new PackageStyleFile(file));
		}

		return styles;
	}
}
