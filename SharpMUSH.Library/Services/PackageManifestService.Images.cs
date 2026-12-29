using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads <c>images:</c> (format 1.26): the pictures a package's wiki pages and settings show.</summary>
public partial class PackageManifestService
{
	/// <summary>The most pictures one package may list under <c>images:</c>.</summary>
	public const int MaxWikiImages = 100;

	/// <summary>
	/// Reads <c>images:</c>, a list of picture files in the package. A page names one by its path, as a Markdown image
	/// or link target (<c>![Harbour](images/harbour.webp)</c>), and a setting by a value that is only its path
	/// (<c>wiki_home_image: images/banner.webp</c>); installing stores each with the game's media and points them at
	/// it. Only a package that ships wiki pages may list them, and a theme package lists its pictures under each theme.
	/// </summary>
	private static IReadOnlyList<PackageThemeImage> ReadImages(Dictionary<string, object?> doc, PackageKind kind,
		PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue("images", out var node) || node is null)
		{
			return [];
		}

		if (IsBefore(format, WikiKindFormat))
		{
			issues.Add(PackageManifestIssue.Warning("images",
				$"'images' needs format {WikiKindFormat} or later and is ignored; set format: \"{WikiKindFormat}\"."));
			return [];
		}

		// A theme, layout style, sound pack, style pack or tile map package is told once, by ReadThemes, ReadLayouts, ReadSoundPacks, ReadStyleChoices or ReadTileMaps, what it ships.
		if (PackageKindNames.ShipsOneBlock(kind))
		{
			issues.Add(PackageManifestIssue.Error("images", kind switch
			{
				PackageKind.Theme => "A theme package lists its pictures under each theme's 'images'. Remove the top-level 'images'.",
				PackageKind.LayoutStyle => "A layout style package ships no pictures. Remove the top-level 'images'.",
				PackageKind.ThemeStyle => "A style pack lists its pictures under each choice's 'images'. Remove the top-level 'images'.",
				PackageKind.TileMap => "A tile map package names its pictures in 'tile_maps'. Remove the top-level 'images'.",
				_ => "A sound pack package ships no pictures. Remove the top-level 'images'."
			}));
			return [];
		}

		if (kind is PackageKind.Plugin or PackageKind.Ui or PackageKind.Application
			|| doc.GetValueOrDefault("wiki") is not List<object> { Count: > 0 })
		{
			issues.Add(PackageManifestIssue.Error("images",
				"'images' holds the pictures a package's wiki pages show, and this package ships no wiki pages."));
			return [];
		}

		if (node is not List<object> list)
		{
			issues.Add(PackageManifestIssue.Error("images", "'images' must be a list of file paths."));
			return [];
		}

		if (list.Count > MaxWikiImages)
		{
			issues.Add(PackageManifestIssue.Error("images", $"A package lists at most {MaxWikiImages} pictures; this one lists {list.Count}."));
			return [];
		}

		var images = new List<PackageThemeImage>();
		for (var i = 0; i < list.Count; i++)
		{
			var file = PackageFilePath.Normalize(list[i] as string);
			if (file is null || PackageThemeImageTypes.For(file) is null || !PackageThemeFiles.SafePath().IsMatch(file))
			{
				issues.Add(PackageManifestIssue.Error($"images[{i}]",
					$"'{list[i]}' is not a picture in the package: a relative path of {SafePathCharacters} ending in "
					+ $"{string.Join(", ", PackageThemeImageTypes.ByExtension.Keys.Select(e => "." + e))}."));
				continue;
			}

			if (images.Any(image => image.File == file))
			{
				issues.Add(PackageManifestIssue.Error($"images[{i}]", $"'{file}' is listed twice."));
				continue;
			}

			images.Add(new PackageThemeImage(file));
		}

		return images;
	}
}
