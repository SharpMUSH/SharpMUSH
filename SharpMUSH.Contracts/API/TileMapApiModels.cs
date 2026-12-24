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
	IReadOnlyList<TilePaletteNameDto> Palettes, PackageCredits? Credits = null)
{
	/// <summary>What may fly or fall over the land, for a sky layer's <c>sprite</c>.</summary>
	public IReadOnlyList<TilePaletteNameDto> Sky { get; init; } = [];
}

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

	/// <summary>The light, fog, darkness and creatures on this level; null when it has none.</summary>
	public MapLayersDto? Layers { get; init; }

	/// <summary>Names what the level's layers say: another when one of them changed, for a page left open to read the pictures again.</summary>
	public string Stamp { get; init; } = "";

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

/// <summary>
/// The layers over one level's pictures, for this viewer: what each lies on, worked out from the places they may see.
/// </summary>
/// <param name="Step">Where places fall in the pictures: a place's middle is x times the first two numbers plus y times the last two, in pixels east and south.</param>
public sealed record MapLayersDto(IReadOnlyList<int> Step)
{
	/// <summary>The darkness over it; null for none.</summary>
	public MapDarkDto? Dark { get; init; }

	public IReadOnlyList<MapGlowDto> Lights { get; init; } = [];

	/// <summary>At most <see cref="Maps.MapLayerSpec.MostFogs"/>.</summary>
	public IReadOnlyList<MapFogDto> Fogs { get; init; } = [];

	public IReadOnlyList<MapFlightDto> Sky { get; init; } = [];

	/// <summary>At most <see cref="Maps.MapLayerSpec.MostWeathers"/>.</summary>
	public IReadOnlyList<MapWeatherDto> Weathers { get; init; } = [];

	/// <summary>Where the game serves the sheet the pictures of <see cref="Sky"/> are cut from; null when there are none.</summary>
	public string? Sheet { get; init; }
}

/// <param name="Colour">What the ground is tinted, as <c>rrggbb</c>.</param>
/// <param name="Strength">How far, 0 to 100, where no light falls.</param>
public sealed record MapDarkDto(string Colour, int Strength);

/// <summary>Lights that are alike.</summary>
/// <param name="Reach">How far each reaches, in tiles.</param>
/// <param name="Flicker">How much each wavers, 0 to 100.</param>
/// <param name="Points">Where they are, two numbers for each: pixels east and south of the corner of picture 0, 0.</param>
public sealed record MapGlowDto(string Colour, double Reach, int Strength, int Flicker, IReadOnlyList<int> Points);

/// <param name="Places">The places it lies on, three numbers for each run of them: x and y of the first, and how many eastward. Null for everywhere.</param>
public sealed record MapFogDto(string Colour, int Strength, int Drift, IReadOnlyList<int>? Places);

/// <summary>Rain, snow or another effect made of many small things in the air: see <see cref="Maps.MapEffect"/> for what each number is.</summary>
/// <param name="Shape"><c>streak</c>, <c>grain</c>, <c>flake</c> or <c>spark</c>.</param>
/// <param name="Strength">How much of it there is, 0 to 100.</param>
/// <param name="Places">The places it is over, as a fog's; null for everywhere.</param>
public sealed record MapWeatherDto(string Shape, string Colour, int Strength, IReadOnlyList<int>? Places)
{
	public double Size { get; init; }
	public double Length { get; init; }
	public double Fall { get; init; }
	public double Height { get; init; }
	public double Sway { get; init; }

	/// <summary>How fast the wind carries it east, in tiles a second.</summary>
	public double Wind { get; init; }

	public int Count { get; init; }
	public bool Splash { get; init; }
	public int Lightning { get; init; }

	/// <summary>What the land is tinted at full strength; null for nothing.</summary>
	public MapDarkDto? Veil { get; init; }
}

/// <summary>Something in the air.</summary>
/// <param name="Cut">Its picture on the layers' sheet, drawn as it looks heading east.</param>
/// <param name="Variants">How many pictures of it are side by side.</param>
/// <param name="Motion">How it moves: <c>fly</c>, <c>flutter</c> or <c>fall</c>.</param>
/// <param name="Speed">Tiles a second.</param>
/// <param name="Height">Tiles above the ground.</param>
/// <param name="Count">How many are in view at the most.</param>
public sealed record MapFlightDto(MapCutDto Cut, int Variants, string Motion, double Speed, double Height, int Count);

/// <summary>The layers a builder is trying on one level of a map (<c>POST api/maps/{dbref}/layers</c>).</summary>
/// <param name="Detail">The size of a tile in the pictures they go over.</param>
/// <param name="Tiles">The tile set the pictures are of; null for the map's own.</param>
/// <param name="Layers">Every layer the plan leaves on the map, by name, as written.</param>
/// <param name="Seed">The seed the pictures are drawn with; null for the map's own.</param>
public sealed record MapLayersRequest(int Level, int Left, int Bottom, int Right, int Top, int Detail, string? Tiles, IReadOnlyDictionary<string, string> Layers, int? Seed = null);
