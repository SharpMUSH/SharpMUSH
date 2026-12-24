using System.Text.Json.Serialization;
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
public sealed record TileGroundDto(string Id, IReadOnlyList<string> Types)
{
	/// <summary>The numbers of the colours it and what stands on it are drawn with, most used first, leaving out those an earlier one has.</summary>
	public IReadOnlyList<int> Colours { get; init; } = [];
}

public sealed record TilePaletteNameDto(string Id, string Name);

/// <summary>Every tile set the game has installed, in the order they were installed.</summary>
public sealed record TileMapsResponse(IReadOnlyList<TileMapSummaryDto> Sets);

/// <summary>
/// The pictures that cover a window of a painted map, as the viewer may see it (<c>GET api/maps/{dbref}/pictures</c>).
/// Each picture holds palette numbers rather than colours: a pixel's red is its number in <see cref="MapPaletteDto.Colours"/>
/// and its green how much lamp light reaches it, 0 to 4. The pictures of a <see cref="Smooth"/> set hold colours: a pixel's
/// alpha is 0 where nothing is drawn, else 255 less the lamp light that reaches it, 0 to 100. The frames of a moving picture
/// are side by side, two to a row; a smooth one in which nothing moves has one.
/// </summary>
/// <param name="Set">The tile set they are drawn with, <c>package/set</c>.</param>
/// <param name="Side">How many pixels wide and high one frame of a picture is.</param>
/// <param name="Frames">How many frames each picture holds: 1, 2 or 4.</param>
/// <param name="Palettes">The colours the set may be shown in: its own first, then its others and those the map defines.</param>
/// <param name="Palette">The one the map asks for, for this viewer.</param>
/// <param name="Types">The terrain types the set draws on this map: a place of any other type keeps the map's plain drawing.</param>
public sealed record MapPicturesDto(string Set, int Level, int Side, int Frames, IReadOnlyList<MapPaletteDto> Palettes, string Palette,
	IReadOnlyList<string> Types, IReadOnlyList<MapPictureDto> Pictures)
{
	/// <summary>The side of a tile in these pictures, in pixels: the set's own, or a half or a quarter of it for a map seen from far off.</summary>
	public int Size { get; init; } = 16;

	/// <summary>Whether the pictures hold colours, for the browser to grade by the palette, instead of palette numbers.</summary>
	public bool Smooth { get; init; }

	/// <summary><see cref="Side"/> of every picture.</summary>
	public const int PictureSide = 512;

	/// <summary>What stands on the ground, when it was asked for apart from it; null when it is in the pictures.</summary>
	public MapStandingDto? Standing { get; init; }

	/// <summary>The most pictures one read lists.</summary>
	public const int MaxPictures = 160;
}

/// <summary>
/// The trees, houses and mountains that stand on a map's ground, for a view that draws them upright. They are cut from one
/// sheet, which holds palette numbers and lamp light as the ground's pictures do.
/// </summary>
/// <param name="Address">Where the game serves the sheet.</param>
/// <param name="Cuts">Every picture on the sheet that something here has.</param>
/// <param name="Things">
/// What stands where, furthest north first, five numbers for each: its picture in <paramref name="Cuts"/>, which variant of it,
/// the point its bottom middle stands on, in pixels east and south of the corner of picture 0, 0, and four times the lamp
/// light there, 0 to 4, plus the frame it starts on.
/// </param>
public sealed record MapStandingDto(string Address, IReadOnlyList<MapCutDto> Cuts, IReadOnlyList<int> Things);

/// <summary>A picture on a sheet, in pixels: its variants are side by side from its corner, each with its frames below it.</summary>
public sealed record MapCutDto(int Left, int Top, int Width, int Height, int Frames);

/// <summary>One picture and where it goes.</summary>
/// <param name="X">Pictures east of the one whose left edge is the middle of place 0, 0's column.</param>
/// <param name="Y">Pictures south of the one whose top edge is the middle of place 0, 0's row.</param>
/// <param name="Address">Where the game serves it. The address changes whenever the picture does.</param>
public sealed record MapPictureDto(int X, int Y, string Address);

/// <summary>The colours of a tile set.</summary>
/// <param name="Colours">A colour for each number, as <c>rrggbb</c>, one after another; number 0 is see-through. A smooth
/// set's are what each of 9 steps of blue, for each of 9 of green, for each of 9 of red becomes, from number 1.</param>
/// <param name="Lit">The colours where a lamp shines, laid out the same way; null when it lights none.</param>
public sealed record MapPaletteDto(string Id, string Name, string Colours, string? Lit)
{
	/// <summary>The light over the pictures; null for none.</summary>
	public MapLightDto? Light { get; init; }

	/// <summary>Whether these are a smooth set's colours: evenly spread ones, more than a pixel's number can say.</summary>
	[JsonIgnore]
	public bool Smooth => Colours.Length / 6 > 256;

	/// <summary>Whether the map, or one around it, defines it rather than the tile set.</summary>
	public bool Defined { get; init; }
}

/// <summary>Light the browser adds over a map's pictures, each part from 0, for none, to 100.</summary>
/// <param name="Glow">How far lamps, lit windows and other bright spots shine past their edges.</param>
/// <param name="Clouds">How dark the shadows of clouds are that drift over the land.</param>
/// <param name="Mist">How thick the mist is that drifts over the land.</param>
/// <param name="Blur">How much of what is nearest and furthest is out of focus, where the map is seen at a slant.</param>
public sealed record MapLightDto(int Glow = 0, int Clouds = 0, int Mist = 0, int Blur = 0);
