using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// One tile set a <see cref="PackageKind.TileMap"/> package ships (<c>tile_maps:</c>, format 1.33): the pictures and rules
/// the World map draws a painted map's places with. A map takes one by naming it (<c>MAP`TILES</c>, <c>package/set</c>),
/// and only the package changes it.
/// </summary>
/// <param name="Id">The set's id, a lower-case slug: the second half of what <c>MAP`TILES</c> names.</param>
/// <param name="Name">The name the map settings list it by.</param>
/// <param name="Grounds">What places are drawn as, lowest first: where two meet, the later one stands over the earlier.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record PackageTileMapSpec(string Id, string Name, IReadOnlyList<TileGroundSpec> Grounds)
{
	/// <summary>The side of a tile, in pixels (<c>size:</c>): 16 to 128, a multiple of 8. Every other size in the set is in the same pixels.</summary>
	public int Size { get; init; } = 16;

	/// <summary>How its pictures are drawn (<c>style:</c>), one of <see cref="TileStyles.All"/>.</summary>
	public string Style { get; init; } = TileStyles.Pixel;

	/// <summary>Whether its style is <see cref="TileStyles.Smooth"/>.</summary>
	[JsonIgnore]
	public bool Smooth => Style == TileStyles.Smooth;

	/// <summary>
	/// Its entry in the manifest, as JSON, with the settings this server does not know; empty for a set that did not come from a
	/// manifest.
	/// </summary>
	public string Source { get; init; } = "";

	/// <summary>How much ground one of its tiles covers (<c>scale:</c>, format 1.34), one of <see cref="TileScales.All"/>. Every set says it.</summary>
	public string Scale { get; init; } = "";

	/// <summary>
	/// The kinds of game it suits, as MSSP names genres and subgenres (<c>genres:</c>, format 1.34): the map settings list it
	/// first in a game of one of them.
	/// </summary>
	public IReadOnlyList<string> Genres { get; init; } = [];

	/// <summary>
	/// The land on the set's small picture where one is chosen (<c>sample:</c>, format 1.34): rows from north to south, each
	/// of the terrain types on it from west to east. Empty for land made up from every ground.
	/// </summary>
	public IReadOnlyList<IReadOnlyList<string>> Sample { get; init; } = [];

	/// <summary>Roads and paths (<c>ways:</c>): places drawn as a line to each neighbour they join.</summary>
	public IReadOnlyList<TileWaySpec> Ways { get; init; } = [];

	/// <summary>Other colours the same pictures may be shown in (<c>palettes:</c>), after the pictures' own.</summary>
	public IReadOnlyList<TilePaletteSpec> Palettes { get; init; } = [];

	/// <summary>The light over the pictures in their own colours (<c>light:</c>); null for none.</summary>
	public MapLightDto? Light { get; init; }

	/// <summary>The colour behind a slanted map, past the edge of the land (<c>beyond:</c>, format 1.34), for a set with no sky, such as a cave; null for a sky.</summary>
	public int? Beyond { get; init; }

	/// <summary>What may fly or fall over the land (<c>sky:</c>): a map's sky effect names one.</summary>
	public IReadOnlyList<TileSkySpec> Sky { get; init; } = [];

	/// <summary>How a map of rooms joined by exits is drawn (<c>rooms:</c>, format 1.34); null when the set draws only painted maps.</summary>
	public TileRoomsSpec? Rooms { get; init; }

	/// <summary>Every picture the set names, each once, with its bytes once they have been read.</summary>
	public IReadOnlyList<PackageTileFile> Files { get; init; } = [];

	/// <summary>Whether every picture has been read from the package.</summary>
	public bool Loaded => Files.All(file => file.Content is not null || file.Unknown);
}

/// <summary>How a tile set's pictures are drawn.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TileStyles
{
	/// <summary>Each pixel keeps a sharp edge, and the set has at most 127 colours.</summary>
	public const string Pixel = "pixel";

	/// <summary>The pictures keep every colour and any see-through edge, and grounds blend into each other.</summary>
	public const string Smooth = "smooth";

	public static IReadOnlyList<string> All { get; } = [Pixel, Smooth];
}

/// <summary>How a tile set draws maps of rooms.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TileLayouts
{
	/// <summary>A room is a point where streets meet, and buildings stand beside the streets.</summary>
	public const string Streets = "streets";

	/// <summary>Each room is a floor with a wall around it.</summary>
	public const string Indoors = "indoors";

	public static IReadOnlyList<string> All { get; } = [Streets, Indoors];
}

/// <summary>How much ground one tile covers, from the most to the least. A town, a forest or a harbour can be drawn at several of them.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TileScales
{
	/// <summary>A tile is a star system.</summary>
	public const string Galactic = "galactic";

	/// <summary>A tile is a country.</summary>
	public const string Planetary = "planetary";

	/// <summary>A tile is a day's walk or less: a town or a forest is one picture.</summary>
	public const string Overworld = "overworld";

	/// <summary>A tile is a building lot: a town is blocks and main roads.</summary>
	public const string District = "district";

	/// <summary>A tile is a few steps, outdoors or indoors, on any floor.</summary>
	public const string Room = "room";

	public static IReadOnlyList<string> All { get; } = [Galactic, Planetary, Overworld, District, Room];
}

/// <summary>
/// How a set draws a map of rooms joined by exits, a compass or coordinate map. Rooms are <see cref="Spacing"/> tiles apart.
/// </summary>
/// <param name="Room">The terrain type of a room that has no type, or one the set does not draw (<c>room:</c>).</param>
/// <param name="Exit">The terrain type drawn between two rooms that an exit joins (<c>exit:</c>).</param>
/// <param name="Around">The terrain types where there is no room (<c>around:</c>): the first, with patches of the second.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileRoomsSpec(string Room, string Exit, IReadOnlyList<string> Around)
{
	/// <summary>How many tiles there are from the middle of one room to the middle of the next, on a map that sets no <c>MAP`SPACING</c>.</summary>
	public const int Spacing = 4;

	/// <summary>The distances <c>MAP`SPACING</c> may set, in tiles.</summary>
	public static IReadOnlyList<int> Spacings { get; } = [Spacing, 6, 8];

	/// <summary>How many tiles past the outermost rooms are drawn, at least.</summary>
	public const int Beyond = 5;

	/// <summary>How many tiles past the outermost rooms are drawn when rooms are <paramref name="spacing"/> tiles apart: enough for a town's wall, which is as far away as the next room is.</summary>
	public static int Past(int spacing) => Math.Max(Beyond, spacing + 1);

	/// <summary>What a room is drawn as (<c>layout:</c>), one of <see cref="TileLayouts.All"/>.</summary>
	public string Layout { get; init; } = TileLayouts.Streets;

	/// <summary>Whether its layout is <see cref="TileLayouts.Indoors"/>.</summary>
	[JsonIgnore]
	public bool Indoors => Layout == TileLayouts.Indoors;

	/// <summary>
	/// The ids of the grounds whose picture stands beside the room, off the street (<c>buildings:</c>). The picture of any
	/// other ground stands on the room itself.
	/// </summary>
	public IReadOnlyList<string> Buildings { get; init; } = [];

	/// <summary>The ids of the grounds that fill all the land near the room, besides those with tiles of their own (<c>land:</c>).</summary>
	public IReadOnlyList<string> Land { get; init; } = [];

	/// <summary>The pictures of plain houses that fill the space left along the streets (<c>houses:</c>).</summary>
	public IReadOnlyList<string> Houses { get; init; } = [];

	/// <summary>
	/// The id of the ground whose wall is a row of joined houses (<c>rows:</c>). The rows stand along the streets of a town in place of
	/// <see cref="Houses"/>, which stay around a home on open land. Only for a set that draws streets; null for none.
	/// </summary>
	public string? Rows { get; init; }

	/// <summary>The pictures that stand behind houses at the edge of a town (<c>gardens:</c>).</summary>
	public IReadOnlyList<string> Gardens { get; init; } = [];

	/// <summary>The small pictures at some street corners, such as lamps (<c>corners:</c>).</summary>
	public IReadOnlyList<string> Corners { get; init; } = [];

	/// <summary>The pictures that float beside a room of water, such as boats (<c>afloat:</c>).</summary>
	public IReadOnlyList<string> Afloat { get; init; } = [];

	/// <summary>
	/// The picture of a door in the wall between a room and what is north or south of it, seen from the front (<c>door:</c>).
	/// Only for a set drawn indoors, as are the three below; null for an opening without a door.
	/// </summary>
	public string? Door { get; init; }

	/// <summary>
	/// How wide the walls look from above, in pixels (<c>wall_width:</c>); 0 for as wide as a place. The floor runs up to a thin wall. A thin
	/// wall goes on over a <see cref="Door"/>, which hangs on its face, and has an opening where a way through it goes east or west.
	/// </summary>
	public int WallWidth { get; init; }

	/// <summary>The picture of a door in the wall between a room and what is east or west of it, seen from its side (<c>side_door:</c>).</summary>
	public string? SideDoor { get; init; }

	/// <summary>The picture of a door on the south side of the house, seen from outside (<c>front_door:</c>); null for <see cref="Door"/>.</summary>
	public string? FrontDoor { get; init; }

	/// <summary>The pictures of windows in the walls between a room and the open land around the house (<c>windows:</c>).</summary>
	public IReadOnlyList<string> Windows { get; init; } = [];

	/// <summary>
	/// The picture of the stairs in a room with an exit to a room on a higher level (<c>stairs_up:</c>); null for a set without one. As a
	/// map names pictures, <c>steps:2</c> is the second variant of the picture <c>steps</c>.
	/// </summary>
	public string? StairsUp { get; init; }

	/// <summary>The picture of the stairs, or the opening in the floor, in a room with an exit to a room on a lower level (<c>stairs_down:</c>).</summary>
	public string? StairsDown { get; init; }

	/// <summary>
	/// The types of room that several rooms side by side share (<c>merge:</c>): joined by exits, they are drawn as one large room,
	/// or have one building between them. Rooms of any other type each have their own. A standard type stands for the other words for it too.
	/// </summary>
	public IReadOnlyList<string> Merge { get; init; } = [];

	/// <summary>
	/// The roofs and front walls of buildings whose rooms are on the map too (<c>building:</c>), for a set drawn as streets: the first for
	/// any building, and the others for buildings with a room of their <see cref="TileBuildingSpec.Types"/>. Empty for a set that draws such rooms as part of the street.
	/// </summary>
	public IReadOnlyList<TileBuildingSpec> Building { get; init; } = [];

	/// <summary>
	/// The set that draws the rooms of a <see cref="Building"/> when its roof is off (<c>inside:</c>): the id of an indoor set of the same package, or
	/// <c>package/set</c>. Null when the roofs stay on.
	/// </summary>
	public string? Inside { get; init; }

	/// <summary>
	/// The id of the ground whose wall goes around a town that has a gate (<c>wall:</c>): the wall runs through every room that is drawn as a gate of
	/// it. Only for a set that draws streets; null for none.
	/// </summary>
	public string? Wall { get; init; }

	/// <summary>
	/// The pictures that take the place of a building whose street is not on its south side, by the building's own picture
	/// (<c>facing:</c>). A building without one is always drawn from the front.
	/// </summary>
	public IReadOnlyDictionary<string, TileFacingSpec> Facing { get; init; } = new Dictionary<string, TileFacingSpec>();
}

/// <summary>
/// The pictures that a building of any size is put together from, each one tile wide and standing on one place. In every one of
/// them the first variant is the left end, the second is the right end, and the others go between.
/// </summary>
/// <param name="Front">The front wall, with the lowest row of the roof above it (<c>front:</c>).</param>
/// <param name="Roof">A row of the roof between the front and the ridge (<c>roof:</c>).</param>
/// <param name="Ridge">The top of the roof, along its middle (<c>ridge:</c>).</param>
/// <param name="Behind">A row of the roof behind the ridge (<c>behind:</c>).</param>
/// <param name="Back">The last row of the roof (<c>back:</c>).</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileBuildingSpec(string Front, string Roof, string Ridge, string Behind, string Back)
{
	/// <summary>The types of room that a building has this for, whichever other rooms it has (<c>types:</c>).</summary>
	public IReadOnlyList<string> Types { get; init; } = [];

	/// <summary>The front wall where an exit goes out through it (<c>door:</c>). All its variants go between the ends. Null for a plain wall.</summary>
	public string? Door { get; init; }

	/// <summary>The front wall with a window (<c>window:</c>), at every other place. All its variants go between the ends. Null for none.</summary>
	public string? Window { get; init; }

	/// <summary>The ridge with a chimney (<c>chimney:</c>), at one place of each roof. All its variants go between the ends. Null for none.</summary>
	public string? Chimney { get; init; }

	/// <summary>
	/// Whether the roof is level (<c>flat:</c>). It then has no ridge: <see cref="Ridge"/> and <see cref="Behind"/> are the <see cref="Roof"/> unless the set
	/// names others, and the <see cref="Chimney"/> is whatever stands in the middle of the roof, such as a water tank.
	/// </summary>
	public bool Flat { get; init; }

	/// <summary>Every picture it names.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public IEnumerable<string> Pictures => new[] { Front, Roof, Ridge, Behind, Back, Door, Window, Chimney }.OfType<string>();
}

/// <summary>A building seen from its other sides; null for a side it has no picture of.</summary>
/// <param name="North">The picture of the building with its front to the north, so that its back shows (<c>north:</c>).</param>
/// <param name="East">With its front to the east (<c>east:</c>).</param>
/// <param name="West">With its front to the west (<c>west:</c>).</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileFacingSpec(string? North, string? East, string? West);

/// <summary>A picture in a tile map package, PNG or WebP.</summary>
/// <param name="File">Its path in the package.</param>
/// <param name="Content">Its bytes, read before the package is planned; null until then.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record PackageTileFile(string File, byte[]? Content = null)
{
	/// <summary>
	/// Whether only a setting this server does not know names it. It is kept, so that a newer server has it, and may be missing from
	/// the package.
	/// </summary>
	public bool Unknown { get; init; }
}

/// <summary>What places of some terrain types are drawn as.</summary>
/// <param name="Id">Its id within the set, a lower-case slug: what a map's legend may name (<c>MAP`LEGEND`&lt;type&gt;`TILE</c>).</param>
/// <param name="Types">The terrain types drawn as it, in lower case.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileGroundSpec(string Id, IReadOnlyList<string> Types)
{
	/// <summary>What kind of thing it is, one of <see cref="TileCategories.Named"/> (<c>category:</c>, format 1.34); null when the package does not say.</summary>
	public string? Category { get; init; }

	/// <summary>Words a builder may find it by, besides its id and its types (<c>tags:</c>, format 1.34).</summary>
	public IReadOnlyList<string> Tags { get; init; } = [];

	/// <summary>Another ground's id, listed before this one, whose tiles and edges these places have (<c>on:</c>); null for tiles of its own.</summary>
	public string? On { get; init; }

	/// <summary>A row of tiles, one picked for each square of ground, with a row for each frame (<c>tiles:</c>).</summary>
	public string? Tiles { get; init; }

	/// <summary>
	/// Whether <see cref="Tiles"/>, <see cref="Deep"/> and a patch's tiles are each one picture that repeats over the land,
	/// any number of tiles wide and high, instead of a row to pick from (<c>texture:</c>).
	/// </summary>
	public bool Texture { get; init; }

	/// <summary>How many frames <see cref="Tiles"/> has: 1, 2 or 4.</summary>
	public int Frames { get; init; } = 1;

	/// <summary>How often each tile of the row is picked, against the others; empty for equally often.</summary>
	public IReadOnlyList<int> Weights { get; init; } = [];

	/// <summary>Whether it is water, lava or the like: <see cref="Bank"/> and <see cref="Foam"/> are drawn where land meets it, and a way over it is a bridge.</summary>
	public bool Liquid { get; init; }

	/// <summary>The tiles of a liquid place whose neighbours are all the same liquid (<c>deep:</c>), laid out as <see cref="Tiles"/>.</summary>
	public string? Deep { get; init; }

	/// <summary>The strip drawn down from its lower edge over liquid (<c>bank:</c>): repeated across, one row of pixels for each step down.</summary>
	public string? Bank { get; init; }

	/// <summary>The strip drawn down from its lower edge over any ground below it (<c>cliff:</c>).</summary>
	public string? Cliff { get; init; }

	/// <summary>The strip drawn inside its edge (<c>rim:</c>): one row of pixels for each step in from the edge.</summary>
	public string? Rim { get; init; }

	/// <summary>As <see cref="Rim"/>, for the edges on its right and lower sides (<c>rim_shade:</c>); null to use the same.</summary>
	public string? RimShade { get; init; }

	/// <summary>On a liquid, the strip drawn along land (<c>foam:</c>): one row of pixels for each step out, and the rows again for each frame.</summary>
	public string? Foam { get; init; }

	/// <summary>In a smooth set, how far its edge blends into lower ground, from 0, which is sharp, to 100, a whole tile (<c>soft:</c>).</summary>
	public int Soft { get; init; } = DefaultSoft;

	public const int DefaultSoft = 40;

	/// <summary>Whether its sides are straight, as paving's are, instead of ragged.</summary>
	public bool Straight { get; init; }

	/// <summary>Whether single stones are missing from its <see cref="Straight"/> sides and others stick out, as at the edge of old paving (<c>worn:</c>).</summary>
	public bool Worn { get; init; }

	/// <summary>
	/// The grounds, by id, it meets along a clean straight line with neither one's rim drawn there, as a road meets a bridge
	/// (<c>joins:</c>, format 1.34). Naming one of the two is enough.
	/// </summary>
	public IReadOnlyList<string> Joins { get; init; } = [];

	/// <summary>Rims of its own for the edges where it meets some grounds, in place of <see cref="Rim"/> (<c>edges:</c>, format 1.34).</summary>
	public IReadOnlyList<TileEdgeSpec> Edges { get; init; } = [];

	/// <summary>
	/// On a liquid of a square map, whether two of its places that touch only at a corner run together as one stream
	/// (<c>diagonal:</c>, format 1.34). Otherwise the land between them does.
	/// </summary>
	public bool Diagonal { get; init; }

	/// <summary>Patches of other tiles on it, such as flowers in grass; null for none.</summary>
	public TilePatchSpec? Patch { get; init; }

	/// <summary>
	/// The small things that lie on it, several to a place, such as flowers and mushrooms (<c>scatter:</c>, format 1.34). Null when the package
	/// does not say: a ground that is <see cref="On"/> another then has that one's.
	/// </summary>
	public IReadOnlyList<TileScatterSpec>? Scatter { get; init; }

	/// <summary>Pictures laid over its tiles in places, each on the one before it, such as moss on paving (<c>overlay:</c>).</summary>
	public IReadOnlyList<TileOverlaySpec> Overlay { get; init; } = [];

	/// <summary>The light each of its places gives off, as lava does (<c>light:</c>); null for none.</summary>
	public TileGlowSpec? Light { get; init; }

	/// <summary>What stands on it, such as trees: for each place, the first that fits and whose chance comes up.</summary>
	public IReadOnlyList<TileCoverSpec> Cover { get; init; } = [];

	/// <summary>
	/// How its places join into a wall (<c>wall:</c>, format 1.34); null for any other ground. The pictures of the wall are its <see cref="Cover"/>. A wall
	/// that is not <see cref="On"/> a ground stands on the ground around it.
	/// </summary>
	public TileWallSpec? Wall { get; init; }

	/// <summary>Whether it has tiles of its own.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public bool IsLand => On is null && Wall is null;
}

/// <summary>The part of a wall that a place of a ground is.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum TileWallPart
{
	Wall,
	Gate,
	Tower,
	/// <summary>Water that runs through the wall, under an arch.</summary>
	Water,
}

/// <summary>
/// A wall whose places join. Each place has the picture for the sides on which the wall goes on, a tower where it turns, ends or branches, and a
/// gate where a road crosses it. The numbers are those of its pictures in <see cref="TileGroundSpec.Cover"/>; -1 for a picture it does not have.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileWallSpec
{
	/// <summary>
	/// How many pictures there are of a wall or a tower on a square map: one for each way to go on to the north (1), east (2), south (4) and west (8), in
	/// the order of the sum of those.
	/// </summary>
	public const int Pieces = 16;

	/// <summary>How many pictures a gate has: in a wall that runs from west to east, and in one that runs from north to south.</summary>
	public const int GatePieces = 2;

	/// <summary>
	/// How many pictures a wall has for a hex map: a tower, a gate, the wall from the middle of a place to each of its six sides, and the wall straight
	/// across it in each of three directions.
	/// </summary>
	public const int HexPieces = 11;

	/// <summary>
	/// The pictures of a water gate: in a wall that runs from west to east, from north to south, from south-west to north-east and from north-west to
	/// south-east.
	/// </summary>
	public const int WaterPieces = 4;

	/// <summary>
	/// The pictures of a wall that runs from corner to corner of its places. In order: beside a tower, the wall from the middle to the north-east,
	/// south-east, south-west and north-west corner; the wall straight across from south-west to north-east, and from north-west to south-east; the
	/// wall from the north side to the south-east and to the south-west corner, from the east side to the south-west and the north-west, from the south
	/// side to the north-west and the north-east, and from the west side to the north-east and the south-east; and the gates for a road that runs north
	/// and south, then for one that runs east and west, each in the two straight walls.
	/// </summary>
	public const int DiagonalPieces = 18;

	/// <summary>How far south of its place the lowest row of a picture of <see cref="Diagonal"/> or <see cref="Water"/> is, as a part of a tile.</summary>
	public const int BelowPlace = 8;

	/// <summary>How many looks a wall may have besides its first.</summary>
	public const int MostLooks = 3;

	/// <summary>The id of the ground whose wall this is a part of (<c>of:</c>); null for a wall of its own.</summary>
	public string? Of { get; init; }

	/// <summary>What each place of the ground is (<c>part:</c>).</summary>
	public TileWallPart Part { get; init; }

	/// <summary>How many looks the wall has, one picked for each place: its own picture and the ones in <c>looks:</c>, which are the first of its pictures.</summary>
	public int Looks { get; init; } = 1;

	/// <summary>How many places there are from one tower to the next on a straight stretch (<c>every:</c> of <c>tower:</c>); 0 for none.</summary>
	public int Every { get; init; }

	/// <summary>The ids of the grounds the wall runs up to, such as a castle (<c>joins:</c>).</summary>
	public IReadOnlyList<string> Joins { get; init; } = [];

	/// <summary>The picture of its towers (<c>tower:</c>), laid out like those of the wall.</summary>
	public int Tower { get; init; } = -1;

	/// <summary>The picture of its gates (<c>gate:</c>).</summary>
	public int Gate { get; init; } = -1;

	/// <summary>Its pictures on a hex map with flat tops (<c>hex:</c>), and on one with pointed tops (<c>pointy:</c>).</summary>
	public int Hex { get; init; } = -1;

	public int Pointy { get; init; } = -1;

	/// <summary>Its pictures where it runs from corner to corner (<c>diagonal:</c>). A wall without them joins only across the sides of its places.</summary>
	public int Diagonal { get; init; } = -1;

	/// <summary>Its pictures where water runs through it (<c>water:</c>). A wall without them ends at the water.</summary>
	public int Water { get; init; } = -1;
}

/// <summary>The rim along the edge where one ground, or one way, meets some others.</summary>
/// <param name="To">The ids of what it meets there: for a ground other grounds, for a way the grounds it lies on and the ways it runs into.</param>
/// <param name="Rim">The strip drawn inside the edge, one row of pixels for each step in, repeated along the edge.</param>
/// <param name="RimShade">The same for edges on its right and lower sides; null to use <paramref name="Rim"/>.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileEdgeSpec(IReadOnlyList<string> To, string Rim, string? RimShade = null);

/// <summary>Patches of other tiles on a ground.</summary>
/// <param name="Tiles">A row of tiles, one picked for each square inside a patch.</param>
/// <param name="Size">About how many tiles across a patch is.</param>
/// <param name="Chance">The share of the ground inside a patch, 0 to 1.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePatchSpec(string Tiles, int Size, double Chance);

/// <summary>Where a picture is found when it grows in clumps, with open ground between them (<c>clump:</c>, format 1.34).</summary>
/// <param name="Size">About how many tiles across a clump is.</param>
/// <param name="Chance">The share of the ground inside a clump, 0 to 1.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileClumpSpec(int Size, double Chance);

/// <summary>
/// Small pictures painted on the ground, several to a place, under everything that stands there. They have no shadow and do not stand up in the 2.5D
/// and 3D views.
/// </summary>
/// <param name="File">The picture: <see cref="Variants"/> side by side, each at most a tile wide and high.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileScatterSpec(string File)
{
	public const int DefaultCount = 4, MaxCount = 16;

	public int Variants { get; init; } = 1;

	/// <summary>As <see cref="TileCoverSpec.Kinds"/>.</summary>
	public int Kinds { get; init; } = 1;

	/// <summary>The most of them on one place. A place that has any has at least half as many.</summary>
	public int Count { get; init; } = DefaultCount;

	/// <summary>How likely a place is to have any, 0 to 1.</summary>
	public double Chance { get; init; } = 1;

	/// <summary>The clumps they are found in; null for anywhere on the ground.</summary>
	public TileClumpSpec? Clump { get; init; }

	/// <summary>How much of the place they are spread over, in percent of its width. A small number puts them close together, somewhere on the place.</summary>
	public int Spread { get; init; } = 100;

	/// <summary>Whether they stand in a circle, as mushrooms do, instead of anywhere in that part of the place.</summary>
	public bool Ring { get; init; }
}

/// <summary>A picture laid over the tiles of a ground in places.</summary>
/// <param name="Tiles">As large as one frame of the ground's own <c>tiles</c>, each of its tiles lying over the one in the same place there. Its see-through parts show the ground, and it does not change where the ground moves.</param>
/// <param name="Size">About how many tiles across one of the places it covers is.</param>
/// <param name="Chance">The share of the ground it covers, 0 to 1; with an <paramref name="Edge"/>, the share right beside the edge.</param>
/// <param name="Edge">How many tiles in from the edge beside other dry ground it reaches, thinning out on the way; 0 for all of the ground.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileOverlaySpec(string Tiles, int Size, double Chance, double Edge)
{
	/// <summary>The most a ground may have.</summary>
	public const int Most = 8;
}

/// <summary>A picture that stands on places, its bottom middle on the ground.</summary>
/// <param name="File">The picture: <see cref="Variants"/> side by side, one picked for each place, with a row for each frame.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileCoverSpec(string File)
{
	/// <summary>
	/// What kind of thing it is, one of <see cref="TileCategories.Named"/> (<c>category:</c>, format 1.34); null for that of its
	/// ground. A picture that stands on several grounds needs it on one of them.
	/// </summary>
	public string? Category { get; init; }

	/// <summary>Words a builder may find it by, besides its name and its grounds' types and tags (<c>tags:</c>, format 1.34).</summary>
	public IReadOnlyList<string> Tags { get; init; } = [];

	public int Variants { get; init; } = 1;

	/// <summary>
	/// How many kinds of thing the variants show, such as oaks and birches (<c>kinds:</c>, format 1.34): the first variants are the first kind, and
	/// each kind has as many. Places near each other mostly have the same kind.
	/// </summary>
	public int Kinds { get; init; } = 1;

	/// <summary>1, 2 or 4.</summary>
	public int Frames { get; init; } = 1;

	/// <summary>How likely it is to stand on a place it fits, 0 to 1.</summary>
	public double Chance { get; init; } = 1;

	/// <summary>The clumps it is found in; null for anywhere on its ground. Outside a clump the next picture of the ground may stand.</summary>
	public TileClumpSpec? Clump { get; init; }

	/// <summary>Which places of its ground it stands on (<c>stands:</c>, format 1.34).</summary>
	public TileStanding Stands { get; init; }

	/// <summary>Whether it stands on a group of places at once: two by two on a square map, three that meet on a hex map.</summary>
	public bool Group { get; init; }

	/// <summary>
	/// Whether it stands on a group only where that group is all there is of the ground, wherever on the map it lies
	/// (<c>landmark:</c>): a castle painted on four places is one large castle. Any other number of places takes the next picture.
	/// </summary>
	public bool Landmark { get; init; }

	/// <summary>Whether it also stands in the gap between four places it stands on, or between two groups; square maps only.</summary>
	public bool Between { get; init; }

	/// <summary>How far from the middle of its places it may stand, across and down, in pixels; each place's own distance is fixed by the map's seed.</summary>
	public int Stray { get; init; }

	/// <summary>
	/// How much of its sides melts into what is behind it, 0 to 100: none at its top and the most at its foot, so hills and
	/// mountains that overlap run together. A pixel set's sides are broken up into single pixels instead.
	/// </summary>
	public int Soft { get; init; }

	/// <summary>Whether to draw a shadow in the shape of the picture, falling to the right and behind it (<c>shadow: cast</c>).</summary>
	public bool Casts { get; init; }

	/// <summary>
	/// The height of the picture's lowest pixel above the ground, in tiles (<c>float: 1.25</c>); 0 for an object that stands on the ground. A
	/// floating object always has a shadow. On the flat map it is a round shadow directly below. In the 2.5D and 3D views it has the outline of the
	/// object, and it is fainter, softer and further to the side the higher the object floats.
	/// </summary>
	public double Float { get; init; }

	/// <summary>
	/// The distance from the front to the back of the object, in tiles (<c>depth: 1.25</c>). The top of the picture, as many tiles high as
	/// this number, is drawn as a flat roof, and the rest as the front wall. 0 for a flat picture, such as a tree.
	/// </summary>
	public double Depth { get; init; }

	/// <summary>
	/// A grey picture of the same size that gives the depth of each pixel (<c>depth: castle-depth.png</c>). The grey value, 0 for black to 255 for
	/// white, is the distance behind the front of the object in pixels. Null when there is no such picture.
	/// </summary>
	public string? DepthFile { get; init; }

	/// <summary>
	/// Whether the 3D view makes a solid shape of a picture that has a depth (<c>solid: true</c>, format 1.34; the set's own <c>solid:</c> when it has none). False,
	/// the default, for a picture that always faces the player.
	/// </summary>
	public bool Solid { get; init; }

	/// <summary>
	/// For a picture of a building seen from the south, how high its front wall is, in tiles (<c>roof:</c>, format 1.34). The rest of the picture is its roof, with
	/// a ridge along the middle, and what is above the roof is a chimney. The 3D view makes a solid building of it. 0 for any other picture.
	/// </summary>
	public double Roof { get; init; }

	/// <summary>Its lamps, lit at night: each across and down from its bottom middle, and how far the light reaches, in pixels.</summary>
	public IReadOnlyList<TileLight> Light { get; init; } = [];

	/// <summary>
	/// The colour its lamps shine in and how much they waver, as flames do (<c>flame:</c>); each keeps its own
	/// reach. Null for lamps that are part of the picture and only change the colours of a night palette.
	/// </summary>
	public TileGlowSpec? Flame { get; init; }

	/// <summary>The smoke or steam that rises from it (<c>smoke:</c>); null for none.</summary>
	public TileSmokeSpec? Smoke { get; init; }

	/// <summary>The lamps that are drawn into the picture of the ground.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public IReadOnlyList<TileLight> Painted => Flame is null ? Light : [];
}

/// <summary>Which places of its ground a picture stands on, so that a furnished room keeps space for people.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum TileStanding
{
	/// <summary>Any of them.</summary>
	Anywhere,

	/// <summary>
	/// Those at the back of a room (<c>stands: wall</c>): the place north of it is another ground, and no place beside it has the tag
	/// <c>entrance</c>, as doors and stairs do. On a map of rooms, two places against the north wall.
	/// </summary>
	Wall,

	/// <summary>Places away from the walls, every other one at most (<c>stands: apart</c>). On a map of rooms, two places.</summary>
	Apart,
}

/// <summary>Light the browser adds over the pictures.</summary>
/// <param name="Reach">How far it reaches, in tiles.</param>
/// <param name="Strength">0 to 100.</param>
/// <param name="Flicker">How much it wavers, 0 to 100.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileGlowSpec(int Colour, double Reach, int Strength, int Flicker);

/// <summary>Smoke that the browser draws rising from a picture.</summary>
/// <param name="At">Where it leaves the picture, in pixels across and down from its bottom middle: one point for every variant, or one for each in order, null for a variant without.</param>
/// <param name="Strength">0 to 100.</param>
/// <param name="Size">How wide it has spread at its top, in tiles.</param>
/// <param name="Rise">How far it rises, in tiles.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileSmokeSpec(IReadOnlyList<TilePoint?> At, int Colour, int Strength, double Size, double Rise)
{
	/// <summary>Where it leaves <paramref name="variant"/>, or null.</summary>
	public TilePoint? Of(int variant) => At is [var all] ? all : At.ElementAtOrDefault(variant);
}

/// <summary>A point of a picture, in pixels from its bottom middle.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePoint(int X, int Y);

/// <summary>Something that flies or falls over the land.</summary>
/// <param name="Id">Its id within the set, a lower-case slug: what a sky effect's <c>sprite</c> names.</param>
/// <param name="Name">The name the map settings list it by.</param>
/// <param name="File">Its picture, heading right: <see cref="Variants"/> side by side, with a row for each frame.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileSkySpec(string Id, string Name, string File)
{
	public int Variants { get; init; } = 1;

	/// <summary>1, 2 or 4.</summary>
	public int Frames { get; init; } = 1;

	/// <summary>How it moves (<c>motion:</c>): one of <see cref="Motions"/>.</summary>
	public string Motion { get; init; } = "fly";

	/// <summary><c>fly</c> crosses the view, <c>flutter</c> crosses it wavering, and <c>fall</c> comes down with a drift and has no shadow.</summary>
	public static readonly IReadOnlyList<string> Motions = ["fly", "flutter", "fall"];

	/// <summary>How fast, in tiles a second (<c>speed:</c>).</summary>
	public double Speed { get; init; } = 1.5;

	/// <summary>How high over the ground, in tiles (<c>height:</c>): how far its shadow is from it.</summary>
	public double Height { get; init; } = 2;
}

/// <summary>A lamp on a picture.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileLight(int X, int Y, int Reach);

/// <summary>A road, path or bridge: places drawn as a line to each neighbour they join, over the ground around them.</summary>
/// <param name="Id">Its id within the set, a lower-case slug.</param>
/// <param name="Types">The terrain types that are ways; two neighbours of these types join.</param>
/// <param name="Tiles">A tile the line is filled with.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TileWaySpec(string Id, IReadOnlyList<string> Types, string Tiles)
{
	/// <summary>The grounds, by id, it is for (<c>over:</c>); empty for any that no other way of its type names.</summary>
	public IReadOnlyList<string> Over { get; init; } = [];

	/// <summary>
	/// The ground, by id, that is always under it, as water is under a bridge (<c>on:</c>, format 1.34); null for the ground
	/// around it, where water on both sides makes it a crossing.
	/// </summary>
	public string? On { get; init; }

	/// <summary>The grounds, by id, a way runs into, such as a village, and other ways it runs on as (<c>joins:</c>).</summary>
	public IReadOnlyList<string> Joins { get; init; } = [];

	/// <summary>How wide it is, in pixels.</summary>
	public int Width { get; init; } = 8;

	/// <summary>The strip its edge is drawn with, one row of pixels for each step in; null for none.</summary>
	public string? Rim { get; init; }

	/// <summary>Rims for the ground it lies on and the ways it runs into, in place of <see cref="Rim"/> (<c>edges:</c>, format 1.34).</summary>
	public IReadOnlyList<TileEdgeSpec> Edges { get; init; } = [];

	/// <summary>
	/// Whether places of it side by side are one broad way, with no gap where four of them meet, or three on a hex map
	/// (<c>wide:</c>, format 1.34). Otherwise each is a line of its own.
	/// </summary>
	public bool Wide { get; init; }

	/// <summary>Whether its tile turns with it, as a bridge's planks do; the tile is drawn for a way that runs left to right.</summary>
	public bool Turn { get; init; }
}

/// <summary>Other colours for a set's pictures.</summary>
/// <param name="Id">Its id, a lower-case slug: what <c>MAP`PALETTE</c> names.</param>
/// <param name="Name">The name the map settings list it by.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePaletteSpec(string Id, string Name)
{
	/// <summary>A picture two pixels high (<c>colours:</c>): each colour of the top row is shown as the one below it. Null changes none.</summary>
	public string? Colours { get; init; }

	/// <summary>Whether it is night: every colour <see cref="Colours"/> does not name is darkened, and lamps are lit.</summary>
	public bool Night { get; init; }

	/// <summary>Changes to every colour after that (<c>grade:</c>), as a map's own palette makes them; null for none.</summary>
	public MapPaletteSpec? Grade { get; init; }

	/// <summary>The light over the pictures in these colours (<c>light:</c>); null for none.</summary>
	public MapLightDto? Light { get; init; }
}

/// <summary>One packaged tile set's line in a plan.</summary>
/// <param name="Id">The set's id.</param>
/// <param name="Name">Its name: the new version's, or the installed one's for a removal.</param>
/// <param name="Action">What the apply does with it.</param>
/// <param name="Preview">A small picture of made-up land drawn with it, as a <c>data:</c> URL; null when it cannot be drawn, or is removed.</param>
/// <param name="Detail">Why it is blocked, or what a removal means for maps that use it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record PackageTileMapChange(string Id, string Name, PackageThemeAction Action, string? Preview = null, string? Detail = null)
{
	/// <summary>One of <see cref="TileScales"/>.</summary>
	public string? Scale { get; init; }
}

/// <summary>The palette ids every tile set has.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TilePaletteIds
{
	/// <summary>The colours the pictures are drawn in.</summary>
	public const string Own = "day";
}
