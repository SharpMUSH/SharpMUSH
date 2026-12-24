using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.API;

/// <summary>A tile set the game has installed from a package (<c>kind: tile_map</c>), for the map settings to offer.</summary>
/// <param name="Key">What a map's <c>MAP`TILES</c> names: <c>package/set</c>.</param>
/// <param name="Name">The name it is listed by.</param>
/// <param name="Package">The package that installed it.</param>
/// <param name="Preview">Where the game serves a small picture of made-up land drawn with it.</param>
/// <param name="Grounds">What a place may be drawn as, for a legend entry's <c>TILE</c>.</param>
/// <param name="Palettes">The colours it may be shown in, its own first.</param>
/// <param name="Credits">Who made it and under what licence, as the package says; null when it says nothing.</param>
public sealed record TileMapSummaryDto(string Key, string Name, string Package, string Preview, IReadOnlyList<TileGroundDto> Grounds,
	IReadOnlyList<TilePaletteNameDto> Palettes, PackageCredits? Credits = null);

/// <param name="Id">The ground's id in its set.</param>
/// <param name="Types">The terrain types drawn as it when a map's legend does not say otherwise.</param>
public sealed record TileGroundDto(string Id, IReadOnlyList<string> Types);

public sealed record TilePaletteNameDto(string Id, string Name);

/// <summary>Every tile set the game has installed, in the order they were installed.</summary>
public sealed record TileMapsResponse(IReadOnlyList<TileMapSummaryDto> Sets);

/// <summary>
/// The pictures that cover a window of a painted map, as the viewer may see it (<c>GET api/maps/{dbref}/pictures</c>).
/// Each picture holds palette numbers rather than colours: a pixel's red is its number in <see cref="MapPaletteDto.Colours"/>
/// and its green how much lamp light reaches it, 0 to 4. The frames of a moving picture are side by side, two to a row.
/// </summary>
/// <param name="Set">The tile set they are drawn with, <c>package/set</c>.</param>
/// <param name="Side">How many pixels wide and high one frame of a picture is.</param>
/// <param name="Frames">How many frames each picture holds: 1, 2 or 4.</param>
/// <param name="Palettes">The colours the set may be shown in, its own first.</param>
/// <param name="Palette">The one the map asks for, for this viewer.</param>
/// <param name="Types">The terrain types the set draws on this map: a place of any other type keeps the map's plain drawing.</param>
public sealed record MapPicturesDto(string Set, int Level, int Side, int Frames, IReadOnlyList<MapPaletteDto> Palettes, string Palette,
	IReadOnlyList<string> Types, IReadOnlyList<MapPictureDto> Pictures)
{
	/// <summary><see cref="Side"/> of every picture: 32 square places.</summary>
	public const int PictureSide = 512;

	/// <summary>The most pictures one read lists: those over the widest window of cells, on a square or a hex map.</summary>
	public const int MaxPictures = 48;
}

/// <summary>One picture and where it goes.</summary>
/// <param name="X">Pictures east of the one whose left edge is the middle of place 0, 0's column.</param>
/// <param name="Y">Pictures south of the one whose top edge is the middle of place 0, 0's row.</param>
/// <param name="Address">Where the game serves it. The address changes whenever the picture does.</param>
public sealed record MapPictureDto(int X, int Y, string Address);

/// <summary>The colours of a tile set.</summary>
/// <param name="Colours">A colour for each number, as <c>rrggbb</c>, one after another; number 0 is see-through.</param>
/// <param name="Lit">The colours where a lamp shines, laid out the same way; null when it lights none.</param>
public sealed record MapPaletteDto(string Id, string Name, string Colours, string? Lit);
