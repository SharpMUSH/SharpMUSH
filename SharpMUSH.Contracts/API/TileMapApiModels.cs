using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using SharpMUSH.Library.Maps;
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
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileMapSummaryDto(string Key, string Name, string Package, string Preview, IReadOnlyList<TileGroundDto> Grounds,
	IReadOnlyList<TilePaletteNameDto> Palettes, PackageCredits? Credits = null)
{
	/// <summary>What may fly or fall over the land, for a sky effect's <c>sprite</c>.</summary>
	public IReadOnlyList<TilePaletteNameDto> Sky { get; init; } = [];

	/// <summary>Whether it can draw a map of rooms.</summary>
	public bool Rooms { get; init; }

	/// <summary>What it draws those rooms as, one of <see cref="TileLayouts.All"/>; null when it draws none.</summary>
	public string? Layout { get; init; }

	/// <summary>Whether it draws those rooms as the inside of a building or a cave.</summary>
	[JsonIgnore]
	public bool Indoors => Layout == TileLayouts.Indoors;

	/// <summary>The installed set that draws the rooms inside this set's buildings; null when it puts no roofs over rooms, or that set is not there.</summary>
	public string? Inside { get; init; }

	/// <summary>How much ground one tile covers, one of <see cref="TileScales.All"/>.</summary>
	public string Scale { get; init; } = "";

	/// <summary>Whether it is made for a genre or subgenre the game says it is, in its MSSP report.</summary>
	public bool SuitsGame { get; init; }

	/// <summary>The genres it is made for, the ones that fit best first.</summary>
	public IReadOnlyList<string> Genres { get; init; } = [];

	/// <summary>
	/// Where the game serves the pictures of <see cref="Grounds"/>: squares of <see cref="TileGroundDto.PictureSide"/> pixels side
	/// by side, one for each ground in the same order.
	/// </summary>
	public string GroundPictures { get; init; } = "";

	/// <summary>How its pictures are drawn, one of <see cref="TileStyles.All"/>.</summary>
	public string Style { get; init; } = TileStyles.Pixel;

	/// <summary>Whether the set is painted: its pictures blur when enlarged instead of keeping hard pixels.</summary>
	[JsonIgnore]
	public bool Smooth => Style == TileStyles.Smooth;
}

/// <param name="Id">The ground's id in its set.</param>
/// <param name="Types">The terrain types drawn as it when a map's legend does not say otherwise.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileGroundDto(string Id, IReadOnlyList<string> Types)
{
	/// <summary>The numbers of the colours it and what stands on it are drawn with, most used first, leaving out those an earlier one has.</summary>
	public IReadOnlyList<int> Colours { get; init; } = [];

	/// <summary>What kind of thing it is: one of <see cref="TileCategories.All"/>.</summary>
	public string Category { get; init; } = TileCategories.Other;

	public IReadOnlyList<string> Tags { get; init; } = [];

	/// <summary>Whether it is a road, river or wall that joins the places beside it, and not a ground.</summary>
	public bool Way { get; init; }

	/// <summary>
	/// Whether it is the rock, wall or open space around the rooms of an indoor map. Such a map draws a room as a plain one when
	/// this ground is only the nearest the set has to the room's type.
	/// </summary>
	public bool AroundRooms { get; init; }

	/// <summary>The ground, by id, that it has under what stands on it, as a forest has grass; null for ground of its own and for a way.</summary>
	public string? On { get; init; }

	/// <summary>The side of its picture in <see cref="TileMapSummaryDto.GroundPictures"/>, in pixels.</summary>
	public const int PictureSide = 48;
}

[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePaletteNameDto(string Id, string Name);

/// <summary>Every tile set the game has installed: those that suit its genre first, then in the order they were installed.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileMapsResponse(IReadOnlyList<TileMapSummaryDto> Sets)
{
	/// <summary>The kinds of effect that packages and plugins bring, besides <see cref="MapEffectKinds.BuiltIn"/>.</summary>
	public IReadOnlyList<MapEffectKind> EffectKinds { get; init; } = [];
}

/// <summary>
/// The pictures of a tile set that may stand on a place of any map (<c>GET api/tile-maps/{package}/{set}/pictures</c>), all on
/// one sheet in the set's own colours.
/// </summary>
/// <param name="Address">Where the game serves the sheet.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePicturesDto(string Address, int Width, int Height, IReadOnlyList<TilePictureDto> Pictures)
{
	/// <summary>Whether the set is painted: its pictures blur when enlarged instead of keeping hard pixels.</summary>
	public bool Smooth { get; init; }
}

/// <summary>One of them, in pixels of the sheet: its variants are side by side from its corner.</summary>
/// <param name="Id">Its name in the set, as a <c>TilePictureName</c> ends.</param>
/// <param name="Across">How many places wide it is on a map.</param>
/// <param name="Types">The terrain types its own set draws with it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePictureDto(string Id, int Left, int Top, int Width, int Height, int Variants, double Across, IReadOnlyList<string> Types)
{
	/// <summary>What kind of thing it is: one of <see cref="TileCategories.All"/>.</summary>
	public string Category { get; init; } = TileCategories.Other;

	public IReadOnlyList<string> Tags { get; init; } = [];

	/// <summary>Whether it is the picture of a <see cref="TileGroundDto.Way"/>.</summary>
	public bool Way { get; init; }
}

/// <summary>
/// The pictures that cover a window of a painted map, as the viewer may see it (<c>GET api/maps/{dbref}/pictures</c>).
/// Each picture holds palette numbers rather than colours: a pixel's red is its number in <see cref="MapPaletteDto.Colours"/>
/// and its green how much lamp light reaches it, 0 to 4; its blue is 0, or which of <see cref="MapPaletteDto.Pages"/> the
/// number is on. The pictures of a <see cref="Smooth"/> set hold colours: a pixel's
/// alpha is 0 where nothing is drawn, else 255 less the lamp light that reaches it, 0 to 100. The frames of a moving picture
/// are side by side, two to a row; a smooth one in which nothing moves has one.
/// </summary>
/// <param name="Set">The tile set they are drawn with, <c>package/set</c>.</param>
/// <param name="Side">How many pixels wide and high one frame of a picture is.</param>
/// <param name="Frames">How many frames each picture holds: 1, 2 or 4.</param>
/// <param name="Palettes">The colours the set may be shown in: its own first, then its others and those the map defines.</param>
/// <param name="Palette">The one the map asks for, for this viewer.</param>
/// <param name="Types">The terrain types the set draws on this map: a place of any other type keeps the map's plain drawing.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPicturesDto(string Set, int Level, int Side, int Frames, IReadOnlyList<MapPaletteDto> Palettes, string Palette,
	IReadOnlyList<string> Types, IReadOnlyList<MapPictureDto> Pictures)
{
	/// <summary>The side of a tile in these pictures, in pixels: the set's own, or a half or a quarter of it for a map seen from far off.</summary>
	public int Size { get; init; } = 16;

	/// <summary>How many tiles there are to a cell of the map each way: 1 on a painted map, <see cref="MapDto.Spacing"/> on a map of rooms.</summary>
	public int CellTiles { get; init; } = 1;

	/// <summary>On a map of rooms, the exits from this level to others, one up and one down for each room at most.</summary>
	public IReadOnlyList<MapStairDto> Stairs { get; init; } = [];

	/// <summary>
	/// The pictures of the floor under this one over the same places, for a flat view to draw beneath: a floor above the ground shows it wherever
	/// it has nothing of its own. Null when nothing shows, and for a view that draws every level.
	/// </summary>
	public MapPicturesDto? Under { get; init; }

	/// <summary>How many floors show under one at most.</summary>
	public const int MaxUnder = 3;

	/// <summary>Whether the pictures hold colours, for the browser to grade by the palette, instead of palette numbers.</summary>
	public bool Smooth { get; init; }

	/// <summary>The colour behind the map where it is seen at a slant, for a set with no sky; null for a sky.</summary>
	public int? Beyond { get; init; }

	/// <summary>
	/// <see cref="Side"/> of every picture. Larger ones load more land that is out of view. With smaller ones there are many more
	/// to load, and the game draws more land twice, as each needs what reaches into it from outside.
	/// </summary>
	public const int PictureSide = 256;

	/// <summary>What stands on the ground, when it was asked for apart from it; null when it is in the pictures.</summary>
	public MapStandingDto? Standing { get; init; }

	/// <summary>The buildings of a map of rooms whose set puts roofs over them.</summary>
	public IReadOnlyList<MapBuildingDto> Buildings { get; init; } = [];

	/// <summary>The cliffs between places of different heights, for a view that raises the ground; null when it is level or the cliffs are in the pictures.</summary>
	public MapCliffsDto? Cliffs { get; init; }

	/// <summary>The light, fog, darkness and creatures on this level; null when it has none.</summary>
	public MapEffectsDto? Effects { get; init; }

	/// <summary>
	/// The box the ground past the map's edge goes to, when an effect puts any there: left, top, right and bottom, in pixels east
	/// and south of the corner of picture 0, 0. The pictures are empty outside it.
	/// </summary>
	public IReadOnlyList<int>? Edge { get; init; }

	/// <summary>How high the ground past the map's edge is.</summary>
	public int EdgeHeight { get; init; }

	/// <summary>
	/// The box the level's pictures take, in the same pixels as <see cref="Edge"/>: its places, and the treetops, towers and
	/// mountains that stand out past the outermost of them. Null when <see cref="Edge"/> or a view of its own bounds the map.
	/// </summary>
	public IReadOnlyList<int>? Reach { get; init; }

	/// <summary>The maps inside this one that have a picture on it, such as a city. The others are outlines the portal draws.</summary>
	public IReadOnlyList<MapRegionPictureDto> Regions { get; init; } = [];

	/// <summary>Names what the level's effects say: another when one of them changed, for a page left open to read the pictures again.</summary>
	public string Stamp { get; init; } = "";

	/// <summary>The most pictures one read lists.</summary>
	public const int MaxPictures = 640;
}

/// <summary>An exit from a room to one on another level.</summary>
/// <param name="Room">The room it leads from, by dbref.</param>
/// <param name="To">The room it leads to.</param>
/// <param name="Up">Whether that room is higher.</param>
/// <param name="X">The tile its stairs stand on, counted east from the middle of cell 0, 0; null when the tile set has no picture of stairs, or the room has no space for one.</param>
/// <param name="Y">The same tile, counted north.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapStairDto(string Room, string To, bool Up, int? X = null, int? Y = null);

/// <summary>
/// The trees, houses and mountains that stand on a map's ground, for a view that draws them upright. They are cut from one
/// sheet, which holds palette numbers and lamp light as the ground's pictures do.
/// </summary>
/// <param name="Address">Where the game serves the sheet.</param>
/// <param name="Cuts">Every picture on the sheet that something here has.</param>
/// <param name="Things">
/// What stands where, furthest north first, five numbers for each: its picture in <paramref name="Cuts"/>, which variant of it,
/// the point its bottom middle stands on, in pixels east and south of the corner of picture 0, 0, and four times the lamp
/// light there, 0 to 4, plus the frame it starts on, plus 32 for each pixel of its height that is its length along the floor of a room.
/// That length is -1 for a door or a window, which is on the face of a wall.
/// </param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapStandingDto(string Address, IReadOnlyList<MapCutDto> Cuts, IReadOnlyList<int> Things)
{
	/// <summary>How high the ground under each of <see cref="Things"/> is; null when all of it is level.</summary>
	public IReadOnlyList<int>? Heights { get; init; }

	/// <summary>
	/// The walls between the rooms of an indoor map, for a view that stands them up: five numbers for each part, in the same pixels as
	/// <paramref name="Things"/>. They are its left, top, width and depth on the floor, and what it is: 0 for the top of a wall, whose picture is on that
	/// part of the ground, and 1 to 4 for the side that faces north, east, south or west, which has no depth or no width. Null for none.
	/// </summary>
	public IReadOnlyList<int>? Walls { get; init; }

	/// <summary>The picture that repeats along the sides of the walls, as high as they are; null when there are no walls.</summary>
	public MapCutDto? Wall { get; init; }
}

/// <summary>The sides of high ground, as strips that repeat from left to right.</summary>
/// <param name="Address">Where the sheet with the strips is served; its pixels are as those of the pictures.</param>
/// <param name="Types">The number in <paramref name="Cuts"/> of the strip under each terrain type.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapCliffsDto(string Address, IReadOnlyList<MapCutDto> Cuts, IReadOnlyDictionary<string, int> Types)
{
	/// <summary>
	/// The roads that slope between two places of different heights, eight numbers for each: the x and y of both places; where it starts to climb or
	/// go down and for how long, in halves of the way from the middle of the first place to that of the second, less than 0 for before the first; half
	/// its width in thousandths of a tile; and where the same slope goes on beside it, 1 for the left, 2 for the right and 3 for both. Null when there are none.
	/// </summary>
	public IReadOnlyList<int>? Slopes { get; init; }

	/// <summary>
	/// The sides where a liquid falls to one beside it that is lower, five numbers for each: the x and y of both places, and the number of its strip. That
	/// picture is a tile wide and a tile and a quarter high: streaks to repeat all the way down, then the spray at the foot, the lowest row of which is the
	/// bright line at the top. Null when there are none.
	/// </summary>
	public IReadOnlyList<int>? Falls { get; init; }

	/// <summary>
	/// The places where a road is on a high bridge, nine numbers for each: its x and y; how high the ground under it is; where the road goes and where other lanes of it are
	/// beside it, a bit for each side from the east on against the clock; half the width of the road in thousandths of a tile; and the numbers of three pictures: the road from
	/// above, the edge below it, and the side of a pier, which is -1 for none. The height of the place's terrain is that of the road. Null when there are none.
	/// </summary>
	public IReadOnlyList<int>? Bridges { get; init; }
}

/// <summary>A picture on a sheet, in pixels: its variants are side by side from its corner, each with its frames below it.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapCutDto(int Left, int Top, int Width, int Height, int Frames)
{
	/// <summary>
	/// The slices of a picture that has a depth: one list for each variant, with the slice nearest the front first. The 3D view draws the
	/// slices instead of the whole picture. Each slice is seven numbers, in pixels: its left and top on the sheet, its width and height, its
	/// distance from the picture's left side, the height of its lowest row above the ground, and its distance behind the front of the
	/// picture. Null for a flat picture.
	/// </summary>
	public IReadOnlyList<IReadOnlyList<int>>? Slices { get; init; }

	/// <summary>
	/// How the 3D view makes a solid building of the picture, which then has no slices; null for one that is not a building with a roof.
	/// </summary>
	public MapRoofCutDto? Roof { get; init; }

	/// <summary>How the 3D view makes a solid thing of each variant of a picture that has a depth; null for a variant that has slices instead, and for a picture without any.</summary>
	public IReadOnlyList<MapSolidCutDto?>? Solid { get; init; }

	/// <summary>
	/// What the solid thing of each variant of a tower in a wall is put together from: two numbers for each part, a picture's place in the list of pictures and one of
	/// its variants. They are the tower that stands alone and the wall that runs through it. Null for any other picture, whose variants are each one solid thing.
	/// </summary>
	public IReadOnlyList<IReadOnlyList<int>>? Parts { get; init; }

	/// <summary>Whether it joins the pictures on the places beside it, as a town's wall does. It then does not turn to face the reader.</summary>
	public bool Joins { get; init; }
}

/// <summary>How the 3D view makes a solid thing of a picture that has a depth. The numbers are pixels.</summary>
/// <param name="Surfaces">
/// The flat surfaces that the picture shows: six numbers for each. They are its first column and how many columns it has, its lowest row, counted from the bottom of
/// the picture, and the row after its last, and its distance behind the front at those two rows. How high a row is above the ground is its number less that distance.
/// </param>
/// <param name="Ends">
/// The back of each group of columns that touch: four numbers for each. They are its first column and how many it has, how far behind the front it ends, and 1 when that is
/// the ridge of a roof, behind which it is as it is in front, or 0 for a straight wall.
/// </param>
/// <param name="Side">Where the picture of its two ends is on the sheet, with its front on the left: left, top and width.</param>
/// <param name="Rear">Where the picture of its back is on the sheet, in the columns of the front: left, top and width.</param>
/// <param name="Tall">How high those two are.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapSolidCutDto(IReadOnlyList<int> Surfaces, IReadOnlyList<int> Ends, IReadOnlyList<int> Side, IReadOnlyList<int> Rear, int Tall);

/// <summary>How the 3D view makes a solid building of a picture: one with a roof, or one of the pieces that the buildings of rooms are put together from. The numbers are pixels of the picture.</summary>
/// <param name="Eaves">How high above the ground the roof begins. What is lower is the front wall.</param>
/// <param name="Deep">How many rows of roof are above the eaves, which is how much ground it is over from south to north.</param>
/// <param name="Side">
/// The part of a front wall that the walls no picture shows are drawn like: three numbers, its left and top on the sheet and its width, for each variant, or
/// for all alike. It is as high as the eaves.
/// </param>
/// <param name="Inset">How far the walls at the two ends are from the edges of the roof.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapRoofCutDto(int Eaves, int Deep, IReadOnlyList<int> Side, int Inset)
{
	/// <summary>Whether the picture is a building of its own, with a ridge along the middle of its roof. Otherwise the <see cref="MapBuildingDto.Roofs"/> say where the ridge is.</summary>
	public bool Whole { get; init; }

	/// <summary>Whether the roof is level at the height of the eaves, and not two slopes up to a ridge.</summary>
	public bool Flat { get; init; }

	/// <summary>
	/// The chimney that stands on the ridge, for each variant: four numbers for each part of it that is equally wide all the way down, from the top. They
	/// are its left, top, width and height in the picture. Null for a picture without one.
	/// </summary>
	public IReadOnlyList<IReadOnlyList<int>>? Chimney { get; init; }
}

/// <summary>A building on a map of rooms: rooms indoors that exits join.</summary>
/// <param name="Entrance">The room its door leads to.</param>
/// <param name="Rooms">Every room in it that the viewer may see.</param>
/// <param name="Open">Whether the pictures show its rooms, and not its roof.</param>
/// <param name="Box">Where it is: left, top, right and bottom, in pixels east and south of the corner of picture 0, 0.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapBuildingDto(string Entrance, IReadOnlyList<string> Rooms, bool Open, IReadOnlyList<int> Box)
{
	/// <summary>
	/// The roofs over it, one for each rectangle it is made up of: five numbers for each, its left, top, right and bottom, and how far south its ridge is.
	/// They are in the same pixels as <see cref="Box"/>. Empty while it is open.
	/// </summary>
	public IReadOnlyList<int> Roofs { get; init; } = [];

	/// <summary>What stands for every building where a request names rooms to open.</summary>
	public const string All = "all";
}

/// <summary>The picture of a map that is inside the one drawn, for a link over it.</summary>
/// <param name="Id">The map's dbref.</param>
/// <param name="Left">The left side of the picture's box, in pixels east of the corner of picture 0, 0.</param>
/// <param name="Top">The top of the box, in pixels south of that corner.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapRegionPictureDto(string Id, int Left, int Top, int Width, int Height);

/// <summary>One picture and where it goes.</summary>
/// <param name="X">Pictures east of the one whose left edge is the middle of place 0, 0's column.</param>
/// <param name="Y">Pictures south of the one whose top edge is the middle of place 0, 0's row.</param>
/// <param name="Address">Where the game serves it. The address changes whenever the picture does.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPictureDto(int X, int Y, string Address);

/// <summary>The colours of a tile set.</summary>
/// <param name="Colours">A colour for each number, as <c>rrggbb</c>, one after another; number 0 is see-through. A smooth
/// set's are what each of 9 steps of blue, for each of 9 of green, for each of 9 of red becomes, from number 1.</param>
/// <param name="Lit">The colours where a lamp shines, laid out the same way; null when it lights none.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPaletteDto(string Id, string Name, string Colours, string? Lit)
{
	/// <summary>The colours of what places have from other tile sets, a page for each of those; empty for a smooth set and where nothing is borrowed.</summary>
	public IReadOnlyList<MapPalettePageDto> Pages { get; init; } = [];

	/// <summary>The light over the pictures; null for none.</summary>
	public MapLightDto? Light { get; init; }

	/// <summary>Whether these are a smooth set's colours: evenly spread ones, more than a pixel's number can say.</summary>
	[JsonIgnore]
	public bool Smooth => Colours.Length / 6 > 256;

	/// <summary>The palette before a night effect of the map changed it, for a reader whose system asks for more contrast; null when no effect did.</summary>
	public MapPaletteDto? Day { get; init; }

	/// <summary>Whether the map, or one around it, defines it rather than the tile set.</summary>
	public bool Defined { get; init; }
}

/// <summary>Colours by number, as <see cref="MapPaletteDto"/>'s own, of the pixels whose blue is <paramref name="Page"/>.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPalettePageDto(int Page, string Colours, string? Lit);

/// <summary>Light the browser adds over a map's pictures, each part from 0, for none, to 100.</summary>
/// <param name="Glow">How far lamps, lit windows and other bright spots shine past their edges.</param>
/// <param name="Clouds">How dark the shadows of clouds are that drift over the land.</param>
/// <param name="Mist">How thick the mist is that drifts over the land.</param>
/// <param name="Blur">How much of what is nearest and furthest is out of focus, where the map is seen at a slant.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapLightDto(int Glow = 0, int Clouds = 0, int Mist = 0, int Blur = 0);

/// <summary>
/// The effects over one level's pictures, for this viewer: what each draws and which places it lies on, worked out from those
/// they may see.
/// </summary>
/// <param name="Step">Where places fall in the pictures: a place's middle is x times the first two numbers plus y times the last two, in pixels east and south.</param>
/// <param name="Effects">From the ground up. The light the tile set itself gives off comes last.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapEffectsDto(IReadOnlyList<int> Step, IReadOnlyList<MapLaidEffectDto> Effects);

/// <summary>One effect, or lights of the tile set that are alike. It lies everywhere when it has neither places nor points.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapLaidEffectDto(IReadOnlyList<MapPartDto> Parts)
{
	/// <summary>The places it lies on, three numbers for each run of them: x and y of the first, and how many eastward.</summary>
	public IReadOnlyList<int>? Places { get; init; }

	/// <summary>The points it lies on, two numbers for each: pixels east and south of the corner of picture 0, 0.</summary>
	public IReadOnlyList<int>? Points { get; init; }
}

/// <summary>One thing an effect draws.</summary>
/// <param name="Draw">How: the id of a <see cref="MapDrawing"/>.</param>
/// <param name="Settings">Every setting of that drawing, by id.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPartDto(string Draw, IReadOnlyDictionary<string, MapSetting> Settings)
{
	/// <summary>The picture its <c>sprite</c> names.</summary>
	public MapSpriteDto? Sprite { get; init; }

	/// <summary>The picture a package brings for each of many particles; null for the shape the settings name.</summary>
	public MapPartPictureDto? Picture { get; init; }

	/// <summary>Where the game serves the script that draws it, when that is a plugin's.</summary>
	public string? Script { get; init; }
}

/// <summary>What each of many particles looks like.</summary>
/// <param name="Address">Where the game serves it.</param>
/// <param name="Width">The width of one frame, in pixels.</param>
/// <param name="Height">The height of one frame; each is below the one before it.</param>
/// <param name="Speed">Frames a second.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPartPictureDto(string Address, int Width, int Height, int Frames, double Speed);

/// <summary>A picture of something in the air.</summary>
/// <param name="Sheet">Where the game serves the sheet it is cut from.</param>
/// <param name="Cut">Where it is on the sheet, drawn as it looks heading east.</param>
/// <param name="Variants">How many pictures of it are side by side.</param>
/// <param name="Motion">How it moves: <c>fly</c>, <c>flutter</c> or <c>fall</c>.</param>
/// <param name="Speed">Tiles a second.</param>
/// <param name="Height">Tiles above the ground.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapSpriteDto(string Sheet, MapCutDto Cut, int Variants, string Motion, double Speed, double Height);

/// <summary>The effects a builder is trying on one level of a map (<c>POST api/maps/{dbref}/effects</c>).</summary>
/// <param name="Detail">The size of a tile in the pictures they go over.</param>
/// <param name="Tiles">The tile set the pictures are of; null for the map's own.</param>
/// <param name="Effects">Every effect the plan leaves on the map, by name, as written.</param>
/// <param name="Seed">The seed the pictures are drawn with; null for the map's own.</param>
/// <param name="Reality">The reality the map is drawn in; null for the one the viewer last chose.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapEffectsRequest(int Level, int Left, int Bottom, int Right, int Top, int Detail, string? Tiles, IReadOnlyDictionary<string, string> Effects, int? Seed = null,
	string? Reality = null)
{
	/// <summary>The heights, pictures and other details the plan paints on places, as <see cref="MapDetails.Write"/> gives them; null for no change.</summary>
	public string? Details { get; init; }

	/// <summary>The pictures the plan has the map bring, by id, as written; null for no change.</summary>
	public IReadOnlyDictionary<string, string>? Pictures { get; init; }

	/// <summary>What the plan draws terrain types as, where that changes; empty text for as the set decides, null for no change.</summary>
	public IReadOnlyDictionary<string, string>? Types { get; init; }

	/// <summary>How high the plan makes terrain types, where that changes; empty text for as high as a type with no height, null for no change.</summary>
	public IReadOnlyDictionary<string, string>? Heights { get; init; }

	/// <summary>What the plan draws rooms as, by dbref, where that changes. Empty text lets the room's type decide. Null for no change.</summary>
	public IReadOnlyDictionary<string, string>? Rooms { get; init; }

	/// <summary>The terrain the plan paints on the level, in the form of <see cref="MapGround.Write"/>; null when it paints none.</summary>
	public string? Ground { get; init; }

	/// <summary>How many tiles apart the plan sets the rooms (<see cref="MapDto.Spacing"/>); null for the map's own.</summary>
	public int? Spacing { get; init; }
}

/// <summary>
/// Asks for the pictures of a window of a map with a builder's plan applied (<c>POST api/maps/{dbref}/pictures</c>). It takes the same settings
/// as the GET address of <see cref="MapPicturesDto"/>, and what the plan paints, which can be too long for an address.
/// </summary>
/// <param name="Ground">The terrain the plan paints on the level, in the form of <see cref="MapGround.Write"/>; null when it paints none.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPicturesRequest(int Level, int Left, int Bottom, int Right, int Top, int Detail, string? Ground = null)
{
	/// <summary>The tile set in the plan; null for the map's own.</summary>
	public string? Tiles { get; init; }

	/// <summary>The seed in the plan; null for the map's own.</summary>
	public int? Seed { get; init; }

	/// <summary>The effect in the plan that draws ground outside the edge of the map, or <c>none</c>; null for the map's own.</summary>
	public string? Edge { get; init; }

	/// <summary>How many tiles apart the plan sets the rooms (<see cref="MapDto.Spacing"/>); null for the map's own.</summary>
	public int? Spacing { get; init; }

	/// <summary>The heights, pictures and other details the plan paints on places, in the form of <see cref="MapDetails.Write"/>; null when the plan changes none.</summary>
	public string? Details { get; init; }

	/// <summary>The uploaded pictures the plan changes, as a JSON object of settings by picture id; null when it changes none.</summary>
	public string? Own { get; init; }

	/// <summary>The pictures the plan chooses for terrain types, as a JSON object by type; null when it changes none.</summary>
	public string? Types { get; init; }

	/// <summary>The heights the plan gives terrain types, as a JSON object by type; null when it changes none.</summary>
	public string? Heights { get; init; }

	/// <summary>The pictures the plan chooses for rooms, as a JSON object by dbref; null when it changes none.</summary>
	public string? Rooms { get; init; }

	/// <summary>The reality to draw; null for the one the viewer chose last.</summary>
	public string? Reality { get; init; }

	/// <summary>The rooms whose buildings are drawn without a roof, by dbref with commas between them, or <c>all</c>; null for the viewer's own alone.</summary>
	public string? Open { get; init; }
}
