using Microsoft.Extensions.Localization;
using MudBlazor;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Models;

/// <summary>How the package lists name and draw what a package ships.</summary>
public static class PackageKinds
{
	/// <summary>The order the tags are listed in.</summary>
	public static IReadOnlyList<PackageContents> Order { get; } =
		[PackageContents.Softcode, PackageContents.Wiki, PackageContents.Application, PackageContents.Plugin, PackageContents.Ui, PackageContents.Theme, PackageContents.LayoutStyle, PackageContents.SoundPack, PackageContents.ThemeStyle, PackageContents.TileMap, PackageContents.MapEffects];

	/// <summary>What an installed package ships, from its kind and what it installed: objects or attributes are softcode.</summary>
	public static PackageContents Of(PackageKind kind, int objectCount, int attributeCount, int wikiPageCount, int mapEffectCount = 0) =>
		(objectCount > 0 || attributeCount > 0 ? PackageContents.Softcode : PackageContents.None)
		| (wikiPageCount > 0 ? PackageContents.Wiki : PackageContents.None)
		| (mapEffectCount > 0 ? PackageContents.MapEffects : PackageContents.None)
		| kind switch
		{
			PackageKind.Application => PackageContents.Application,
			PackageKind.Plugin => PackageContents.Plugin,
			PackageKind.Ui => PackageContents.Ui,
			PackageKind.Theme => PackageContents.Theme,
			PackageKind.LayoutStyle => PackageContents.LayoutStyle,
			PackageKind.SoundPack => PackageContents.SoundPack,
			PackageKind.ThemeStyle => PackageContents.ThemeStyle,
			PackageKind.TileMap => PackageContents.TileMap,
			_ => PackageContents.None
		};

	/// <summary>The one kind a package's icon shows: what it mainly is.</summary>
	public static PackageContents Primary(PackageContents contents) =>
		new[] { PackageContents.Plugin, PackageContents.Application, PackageContents.Ui, PackageContents.Theme, PackageContents.LayoutStyle, PackageContents.SoundPack, PackageContents.ThemeStyle, PackageContents.TileMap, PackageContents.Softcode, PackageContents.Wiki, PackageContents.MapEffects }
			.FirstOrDefault(kind => contents.HasFlag(kind), PackageContents.Softcode);

	public static string Icon(PackageContents kind) => kind switch
	{
		PackageContents.Wiki => Icons.Material.Outlined.MenuBook,
		PackageContents.Application => Icons.Material.Outlined.Apps,
		PackageContents.Plugin => Icons.Material.Outlined.Extension,
		PackageContents.Ui => Icons.Material.Outlined.WebAsset,
		PackageContents.Theme => Icons.Material.Outlined.Palette,
		PackageContents.LayoutStyle => Icons.Material.Outlined.ViewQuilt,
		PackageContents.SoundPack => Icons.Material.Outlined.LibraryMusic,
		PackageContents.ThemeStyle => Icons.Material.Outlined.AutoAwesome,
		PackageContents.TileMap => Icons.Material.Outlined.Landscape,
		PackageContents.MapEffects => Icons.Material.Outlined.Layers,
		_ => Icons.Material.Outlined.Code
	};

	public static string Name(PackageContents kind, IStringLocalizer localizer) => kind switch
	{
		PackageContents.Wiki => localizer["PkgKindWiki"],
		PackageContents.Application => localizer["PkgKindApplication"],
		PackageContents.Plugin => localizer["PkgKindPlugin"],
		PackageContents.Ui => "UI",
		PackageContents.Theme => localizer["PkgKindTheme"],
		PackageContents.LayoutStyle => localizer["PkgKindLayoutStyle"],
		PackageContents.SoundPack => localizer["PkgKindSoundPack"],
		PackageContents.ThemeStyle => localizer["PkgKindThemeStyle"],
		PackageContents.TileMap => localizer["PkgKindTileMap"],
		PackageContents.MapEffects => localizer["PkgKindMapEffects"],
		_ => localizer["PkgKindSoftcode"]
	};
}
