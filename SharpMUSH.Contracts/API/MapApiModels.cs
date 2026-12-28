using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.API;

/// <summary>How a map is drawn: the values of a map object's <c>MAP`KIND</c>.</summary>
public static class MapKinds
{
	/// <summary>A grid: each room at its x, y and z, one level at a time, north up.</summary>
	public const string Coordinates = "coordinates";

	/// <summary>Placed by its exits: north is up, east is right, up and down change the level.</summary>
	public const string Compass = "compass";

	/// <summary>Rooms at their x and y anywhere, with no grid.</summary>
	public const string Graph = "graph";

	public static IReadOnlyList<string> All { get; } = [Coordinates, Compass, Graph];

	/// <summary>The kind <paramref name="value"/> names, ignoring case and spaces; null when it names none.</summary>
	public static string? Parse(string? value) =>
		All.FirstOrDefault(kind => string.Equals(kind, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>A map as the map list shows it.</summary>
/// <param name="Id">The map object's dbref, <c>#12</c>.</param>
/// <param name="Kind">One of <see cref="MapKinds"/>.</param>
/// <param name="Parent">The dbref of the map it is zoned to, when that is a map the viewer may see: the region it is inside.</param>
public sealed record MapSummaryDto(string Id, string Name, string Kind, string? Parent);

/// <summary>One map: the rooms zoned to it that the viewer may see, and their exits.</summary>
/// <param name="Size">The map's <c>MAP`SIZE`W</c> and <c>MAP`SIZE`H</c>: cells on a coordinate map, the backdrop's pixels on a graph map; null when unset.</param>
/// <param name="Here">The viewer's room, when it is on this map.</param>
/// <param name="Truncated">The map has more rooms or exits than one read returns; some are left out.</param>
public sealed record MapDto(MapSummaryDto Map, double[]? Size, IReadOnlyList<MapRoomDto> Rooms, IReadOnlyList<MapExitDto> Exits,
	string? Here, bool Truncated)
{
	/// <summary>
	/// The maps zoned to this one that the viewer may see: the regions inside it, each placed as a room is, from the
	/// region's own <c>MAP`COORDS</c> or <c>MAP`POS</c> and <c>MAP`SIZE</c>. Its <c>MAP`TILE</c> and <c>MAP`LANDMARK</c> say
	/// what a tile set draws it as (<c>TilePictureName</c>, <see cref="MapRegionTiles.None"/>).
	/// </summary>
	public IReadOnlyList<MapRoomDto> Regions { get; init; } = [];

	/// <summary>The region the viewer's room is inside, however deep, when it is inside one of <see cref="Regions"/>.</summary>
	public string? HereRegion { get; init; }

	/// <summary>The level the map opens on for a viewer who is not on it: its <c>MAP`LEVEL</c>; null when unset.</summary>
	public int? Level { get; init; }

	/// <summary>Level names by level: <c>MAP`LEVEL`-1</c> set to <c>Sewers</c> names level -1.</summary>
	public IReadOnlyDictionary<int, string> LevelNames { get; init; } = new Dictionary<int, string>();

	/// <summary>
	/// The picture a graph map is drawn on: its <c>MAP`BACKDROP</c>, an image URL, as stored. The portal shows only a site
	/// path or an https URL; null when unset.
	/// </summary>
	public string? Backdrop { get; init; }

	/// <summary>
	/// The kinds of place this map's rooms may be, from <c>MAP`LEGEND`&lt;type&gt;`TONE</c>, <c>`ICON</c> and <c>`LABEL</c> on
	/// the map and on the maps it is inside; the nearest map that names a type decides it.
	/// </summary>
	public IReadOnlyList<MapLegendDto> Legend { get; init; } = [];

	/// <summary>
	/// The realities the viewer perceives the map in, when there is more than one to choose from, in the order
	/// <c>@reality/list</c> gives; empty otherwise.
	/// </summary>
	public IReadOnlyList<MapRealityDto> Realities { get; init; } = [];

	/// <summary>The layer of <see cref="Realities"/> the map is drawn in; null when there is none to choose.</summary>
	public string? Reality { get; init; }

	/// <summary>
	/// For a viewer who <see cref="CanEdit"/>, the settings the map has for <see cref="Reality"/> alone, each named as the ordinary
	/// attribute it takes the place of (<c>MAP`TILES</c>). Empty for anyone else, and on the ordinary land.
	/// </summary>
	public IReadOnlyList<string> OwnSettings { get; init; } = [];

	/// <summary>The viewer controls the map, so may plan changes to it: its builder mode.</summary>
	public bool CanEdit { get; init; }

	/// <summary>
	/// When a map source (a plugin) stores this map's places: the space they are in and how far they reach. The places
	/// are read a window at a time (<c>GET api/maps/{dbref}/cells</c>); <see cref="Rooms"/> still lists the rooms
	/// standing on the map. Null for a map of rooms alone.
	/// </summary>
	public MapSpaceDto? Space { get; init; }

	/// <summary>How a tile set draws the places of <see cref="Space"/>; null for a map of rooms alone.</summary>
	public MapTilesDto? Tiles { get; init; }

	/// <summary>How many tiles a tile set draws from the middle of one room to the middle of the next on a map of rooms: its <c>MAP`SPACING</c>, one of <see cref="TileRoomsSpec.Spacings"/>.</summary>
	public int Spacing { get; init; } = TileRoomsSpec.Spacing;

	/// <summary>The shape of the streets of rooms with none of their own (<see cref="MapRoomDto.Streets"/>): the map's <c>MAP`STREETS</c>, one of <see cref="StreetShapes"/>. Straight when null.</summary>
	public string? Streets { get; init; }

	/// <summary>
	/// For a viewer who <see cref="CanEdit"/>: the rooms this map's exits lead to that are on no map and that they
	/// control, which they may add to it. Empty for anyone else.
	/// </summary>
	public IReadOnlyList<MapRoomDto> Nearby { get; init; } = [];

	/// <summary>For a viewer who <see cref="CanEdit"/>: the map's settings for what characters see.</summary>
	public MapSightRulesDto? Sight { get; init; }

	/// <summary>The picture the viewer has chosen to mark their own room; null for the turning crystal at its ordinary size.</summary>
	public MapMarkerDto? Marker { get; init; }

	/// <summary>
	/// For a viewer who <see cref="CanEdit"/>: how many more objects their quota lets them build, each room and each exit
	/// one; null when no quota limits them.
	/// </summary>
	public int? BuildsLeft { get; init; }
}

/// <summary>The picture that marks a character's own room on a map, for that character alone.</summary>
/// <param name="Picture">What the character chose: a tile set's picture, as <c>package/set/picture</c>, or an image's address. Empty for the turning crystal.</param>
/// <param name="Size">How large it is drawn: 1 for its ordinary size.</param>
public sealed record MapMarkerDto(string Picture, double Size)
{
	/// <summary>Where the browser gets it, moving when it has more than one frame; null for the crystal, and when no installed tile set has the picture, which also shows the crystal.</summary>
	public string? Address { get; init; }

	/// <summary>The first frame alone, for a reader who has motion reduced; null when the game does not have one, as for an image's address.</summary>
	public string? Still { get; init; }

	/// <summary>How many places wide and high a tile set's picture is; null for an image, whose size the browser finds.</summary>
	public double? Width { get; init; }

	/// <inheritdoc cref="Width"/>
	public double? Height { get; init; }

	/// <summary>Whether it is drawn smoothly when enlarged, rather than as hard pixels.</summary>
	public bool Smooth { get; init; }
}

/// <param name="Id">The room's dbref.</param>
/// <param name="Position">
/// Where the room is, as its map's kind reads it: x, y and z from <c>MAP`COORDS</c> on a coordinate or compass map, x and
/// y from <c>MAP`POS</c> on a graph map. A missing axis is 0; null when the room has none, or one is not a number.
/// </param>
/// <param name="Size">The room's <c>MAP`SIZE`W</c> and <c>MAP`SIZE`H</c>, each at least 1 when set; null when unset (1 by 1).</param>
public sealed record MapRoomDto(string Id, string Name, double[]? Position, double[]? Size)
{
	/// <summary>The viewer controls both the map and this room, so may move it, size it or take it off the map.</summary>
	public bool Editable { get; init; }

	/// <summary>
	/// The room's terrain: its <c>ENVIRONMENT</c>, the attribute the gmcp package sends a MUD client's
	/// mapper, in lower case; null when unset. The map's <see cref="MapDto.Legend"/> says how a terrain or landmark is drawn.
	/// </summary>
	public string? Environment { get; init; }

	/// <summary>What stands on that terrain, such as an inn: the room's <c>MAP`LANDMARK</c>, in lower case; null when unset.</summary>
	public string? Landmark { get; init; }

	/// <summary>
	/// What a tile set draws the room as, whatever its kind: its <c>MAP`TILE</c>, the id of one of the set's grounds or a picture
	/// as <c>TilePictureName</c> writes it; null when unset, or when the map has no tile set.
	/// </summary>
	public string? Tile { get; init; }

	/// <summary>
	/// The shape a tile set gives the streets and paths between this room and others of the same shape: its <c>MAP`STREETS</c>, one of
	/// <see cref="StreetShapes"/>; null for the map's.
	/// </summary>
	public string? Streets { get; init; }

	/// <summary>
	/// The room's picture as the viewer may read it: its <c>IMAGE`BANNER</c>, else its <c>IMAGE</c>, as stored; null when
	/// it has neither. The portal shows only a site path or an https URL.
	/// </summary>
	public string? Picture { get; init; }

	/// <summary>The room stands on a place of the map's <see cref="MapDto.Space"/>: the map's own ways lead to it.</summary>
	public bool OnPlace { get; init; }

	/// <summary>
	/// An exit the viewer can see leads here from a room that is not on this map. Read only for a room the viewer may edit that no
	/// exit on the map leads to; false otherwise.
	/// </summary>
	public bool EnteredFromOutside { get; init; }

	/// <summary>
	/// That place, as x, y and z, when it is not hidden from the viewer; the room's <see cref="Position"/> may be elsewhere,
	/// at coordinates of its own. For the server's own drawings, not sent.
	/// </summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public double[]? Place { get; init; }

	/// <summary>The connected players the viewer may know are in the room, by name: as <c>loc()</c> would find them, and not DARK or hidden.</summary>
	public IReadOnlyList<string> People { get; init; } = [];

	/// <summary>Those of <see cref="People"/> who are not in the reality on show, whom the viewer perceives only through another.</summary>
	public IReadOnlyList<string> Faded { get; init; } = [];

	/// <summary>The same players as <see cref="People"/>, each with who they are, by name.</summary>
	public IReadOnlyList<MapPersonDto> Figures { get; init; } = [];

	/// <summary>What the room offers: its own <c>MAP`MARK</c>, then what packages mark it with.</summary>
	public IReadOnlyList<MapMarkDto> Marks { get; init; } = [];

	/// <summary>The room's own mark, from its <c>MAP`MARK</c>; null when it has none.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public MapMarkDto? Sign => Marks.FirstOrDefault(mark => mark.Package is null);
}

/// <summary>A connected player on a map.</summary>
/// <param name="Id">Their objid.</param>
public sealed record MapPersonDto(string Id, string Name)
{
	/// <summary>They are not in the reality on show: the viewer perceives them only through another.</summary>
	public bool Faded { get; init; }

	/// <summary>They are the viewer.</summary>
	public bool You { get; init; }
}

/// <summary>Something a room offers, such as a shop or a running scene, shown as a sign on it.</summary>
/// <param name="Label">What it is, in a few words.</param>
public sealed record MapMarkDto(string Label)
{
	public const int MaxLabel = 80;

	/// <summary>An icon's name, or a character or two; null for a plain sign.</summary>
	public string? Icon { get; init; }

	/// <summary>A <c>tone()</c> colour's name; null when unset.</summary>
	public string? Tone { get; init; }

	/// <summary>The portal page it opens, as a path; null for none.</summary>
	public string? Link { get; init; }

	/// <summary>The package that marks the room with it; null for the room's own.</summary>
	public string? Package { get; init; }
}

/// <summary>What changes on a map while its rooms stay as they are: who is where, and what packages mark rooms with (<c>GET api/maps/{dbref}/now</c>).</summary>
/// <param name="Here">The viewer's room, when it is on this map.</param>
/// <param name="Rooms">The rooms with anyone in them or a package's mark on them. Every other room has neither.</param>
public sealed record MapNowDto(string? Here, IReadOnlyList<MapRoomNowDto> Rooms);

/// <param name="Id">The room's dbref.</param>
/// <param name="People">As <see cref="MapRoomDto.Figures"/>.</param>
/// <param name="Marks">What packages mark the room with. Its own mark is only in <see cref="MapRoomDto.Marks"/>.</param>
public sealed record MapRoomNowDto(string Id, IReadOnlyList<MapPersonDto> People, IReadOnlyList<MapMarkDto> Marks);

/// <summary>How a map draws the rooms of one kind.</summary>
/// <param name="Type">The kind, as a room's <c>ENVIRONMENT</c> names it, in lower case.</param>
/// <param name="Label">What the legend calls it: its <c>LABEL</c>, or the kind itself when unset.</param>
/// <param name="Tone">A <c>tone()</c> colour's name (<c>info</c>, <c>green</c>); null when unset.</param>
/// <param name="Icon">An icon's name, or a character or two drawn as text; null when unset.</param>
public sealed record MapLegendDto(string Type, string Label, string? Tone, string? Icon)
{
	/// <summary>The character a drawing in text shows the kind as: its <c>CHAR</c>; null when unset.</summary>
	public string? Char { get; init; }

	/// <summary>The ground or way of the map's tile set the kind is drawn as: its <c>TILE</c>; null when the set decides by the kind's name.</summary>
	public string? Tile { get; init; }

	/// <summary>How the kind affects the view on this map, as its <c>SIGHT</c> has it: <c>clear</c>, <c>near</c> or <c>blocked</c>; null when unset, or on a map around this one.</summary>
	public string? Sight { get; init; }

	/// <summary>How high the kind's ground is on this map: its <c>HEIGHT</c>; null when unset, or on a map around this one.</summary>
	public int? Height { get; init; }

	/// <summary>Whether the entry comes from a map this one is zoned to, rather than the map itself.</summary>
	public bool Inherited { get; init; }

	/// <summary>
	/// For an entry the map holds itself, the entry a map it is zoned to gives the type, which shows again once the map's
	/// own is cleared; null when no such map names the type.
	/// </summary>
	public MapLegendDto? Parent { get; init; }
}

/// <param name="Id">The exit's dbref.</param>
/// <param name="Aliases">The exit's other names, as <c>@name</c> takes them after <c>;</c>.</param>
/// <param name="Source">The room it leaves from.</param>
/// <param name="Destination">The room it leads to, when that is a room the viewer may see; null otherwise.</param>
/// <param name="DestinationMap">The map that room is on, when that is not this one and the viewer may see it.</param>
public sealed record MapExitDto(string Id, string Name, IReadOnlyList<string> Aliases, string Source, string? Destination,
	MapSummaryDto? DestinationMap)
{
	/// <summary>The name of the room it leads to, whenever <see cref="Destination"/> is set, whether or not that room is on a map.</summary>
	public string? DestinationName { get; init; }

	/// <summary>The viewer controls both the map and this exit, so may rename it or destroy it.</summary>
	public bool Editable { get; init; }

	/// <summary>The kind of way it is, from its own <c>ENVIRONMENT</c>, such as <c>alley</c>; null for the ordinary street of the tile set.</summary>
	public string? Environment { get; init; }
}

/// <summary>Where the viewer stands, for a map list that opens on the map they are on.</summary>
/// <param name="Room">The viewer's room.</param>
/// <param name="Name">That room's name.</param>
/// <param name="Map">The map the room is on, when it is on one the viewer may see.</param>
public sealed record MapHereDto(string Room, string Name, MapSummaryDto? Map)
{
	/// <summary>The viewer may run <c>@create</c>, which is how a new map is made.</summary>
	public bool CanBuild { get; init; }
}

/// <summary>The way from where the viewer stands to a room, over exits they may see, crossing maps where it must.</summary>
/// <param name="Steps">Each exit in turn; empty when the viewer is already there.</param>
/// <param name="Command">
/// <c>walk north up</c>: one line that takes the route, each exit by its name or, when that has a space, by an alias
/// without one, or else by its name in double quotes. Null when an exit has no such name, or there are no steps.
/// </param>
public sealed record MapRouteDto(IReadOnlyList<MapStepDto> Steps, string? Command);

/// <summary>Which attribute a look shows as a room's description to the viewer: a reality layer's own, or <c>DESCRIBE</c>.</summary>
/// <param name="Attribute">The attribute's name.</param>
public sealed record MapDescriptionDto(string Attribute);

/// <param name="Exit">The exit's dbref.</param>
/// <param name="Name">The exit's name.</param>
/// <param name="Source">The room it leaves from.</param>
/// <param name="Destination">The room it leads to.</param>
/// <param name="DestinationName">That room's name.</param>
/// <param name="Map">The map that room is on, when that is a map the viewer may see; null otherwise.</param>
public sealed record MapStepDto(string Exit, string Name, string Source, string Destination, string DestinationName,
	MapSummaryDto? Map);

/// <summary>The spaces a map source may store a map's places in.</summary>
public static class MapSpaces
{
	/// <summary>Square cells at x and y, a level at a time; north is y + 1.</summary>
	public const string Square = "square";

	/// <summary>Flat-topped hexagons at axial q and r, a level at a time; their sides face n, ne, se, s, sw and nw.</summary>
	public const string Hex = "hex";

	/// <summary>Pointy-topped hexagons at axial q and r, a level at a time; their sides face ne, e, se, sw, w and nw.</summary>
	public const string PointyHex = "pointy-hex";

	/// <summary>Places at x and y, a level at a time, joined only by the named ways made between them.</summary>
	public const string Graph = "graph";

	public static IReadOnlyList<string> All { get; } = [Square, Hex, PointyHex, Graph];

	/// <summary>Whether <paramref name="kind"/> is either hex space.</summary>
	public static bool IsHex(string? kind) => kind is Hex or PointyHex;
}

/// <summary>
/// The space a map source stores a map's places in, and the box from <see cref="Left"/>, <see cref="Bottom"/> to
/// <see cref="Right"/>, <see cref="Top"/> (inclusive) that holds every place on every level.
/// </summary>
/// <param name="Kind">One of <see cref="MapSpaces"/>.</param>
/// <param name="Levels">The levels that hold a place, lowest first.</param>
public sealed record MapSpaceDto(string Kind, int Left, int Bottom, int Right, int Top, IReadOnlyList<int> Levels)
{
	/// <summary>
	/// On a hex space, the least value of any place's <see cref="Lean"/>. A hex map's x and y lean, so the box of them
	/// reaches far past the places at two of its corners; this and <see cref="LeanMost"/> say where the places end. Null
	/// for the other spaces, and from a source that does not say.
	/// </summary>
	public int? LeanLeast { get; init; }

	/// <summary>On a hex space, the greatest value of any place's <see cref="Lean"/>.</summary>
	public int? LeanMost { get; init; }

	/// <summary>This space reaching over <paramref name="other"/> too; one that holds no place adds nothing.</summary>
	public MapSpaceDto With(MapSpaceDto other) =>
		other.Levels.Count == 0 ? this
		: Levels.Count == 0 ? other
		: this with
		{
			Left = Math.Min(Left, other.Left),
			Bottom = Math.Min(Bottom, other.Bottom),
			Right = Math.Max(Right, other.Right),
			Top = Math.Max(Top, other.Top),
			Levels = [.. Levels.Union(other.Levels).Order()],
			LeanLeast = LeanLeast is { } least && other.LeanLeast is { } otherLeast ? Math.Min(least, otherLeast) : null,
			LeanMost = LeanMost is { } most && other.LeanMost is { } otherMost ? Math.Max(most, otherMost) : null,
		};

	/// <summary>
	/// How far along the direction a hex map leans in the place at (x, y) is, in halves of a hexagon: north on a
	/// flat-topped one, east on a pointy one.
	/// </summary>
	public static int Lean(string kind, int x, int y) => kind == MapSpaces.PointyHex ? 2 * x + y : 2 * y + x;
}

/// <summary>
/// The places of one level of a stored map inside a window, from <see cref="Left"/>, <see cref="Bottom"/> to
/// <see cref="Right"/>, <see cref="Top"/> inclusive, as the viewer may see them. A cell that holds nothing is left out.
/// </summary>
/// <param name="Walls">The walls, one-way edges and locked ways on the edges of these cells, each once.</param>
/// <param name="Truncated">The window holds more places than one read returns; some are left out.</param>
public sealed record MapCellsDto(int Level, int Left, int Bottom, int Right, int Top, IReadOnlyList<MapCellDto> Cells,
	IReadOnlyList<MapWallDto> Walls, bool Truncated)
{
	/// <summary>The most cells one window may cover: 128 by 128.</summary>
	public const int MaxCells = MaxSide * MaxSide;

	/// <summary>The widest and tallest a square window may be, in cells.</summary>
	public const int MaxSide = 128;

	/// <summary>On a graph map, the ways out of these cells.</summary>
	public IReadOnlyList<MapLinkDto> Links { get; init; } = [];

	/// <summary>For a viewer who may examine the map: the sides with a view setting of their own.</summary>
	public IReadOnlyList<MapPaneDto> Panes { get; init; } = [];

	/// <summary>The places that are painted, walled, named or joined otherwise in another reality the viewer perceives the map in, by row from the north.</summary>
	public IReadOnlyList<MapElsewhereDto> Elsewhere { get; init; } = [];

	/// <summary>On a map that shows a character only what they have seen: which places of the window that leaves out. Null when nothing is.</summary>
	public MapExploredDto? Explored { get; init; }
}

/// <summary>Which places of a window a character has not seen, and which they have seen but do not see now, as runs along its rows. A place in neither list is in view.</summary>
/// <param name="Unexplored">The places they have never seen, whether anything is there or not: nothing of these is among the cells.</param>
/// <param name="Remembered">The places they have seen and do not see now.</param>
public sealed record MapExploredDto(IReadOnlyList<MapRunDto> Unexplored, IReadOnlyList<MapRunDto> Remembered);

/// <summary>The places of a window that are marked as seen, by one character or for everyone, as runs along its rows.</summary>
public sealed record MapMarksDto(IReadOnlyList<MapRunDto> Seen);

/// <summary>The places of row <see cref="Y"/> from column <see cref="From"/> to <see cref="To"/>, both included.</summary>
public sealed record MapRunDto(int Y, int From, int To);

/// <summary>A side of the place at <see cref="X"/>, <see cref="Y"/> that has a view setting of its own.</summary>
/// <param name="Side">The side, by the letters of <see cref="MapWallDto.Side"/>, on the place that owns it.</param>
/// <param name="Sight"><c>clear</c> or <c>blocked</c>.</param>
public sealed record MapPaneDto(int X, int Y, string Side, string Sight);

/// <summary>A map's settings for what characters see, as written.</summary>
/// <param name="Wall">Its <c>MAP`SIGHT`WALL</c>; null when unset.</param>
/// <param name="Lock">Its <c>MAP`SIGHT`LOCK</c>; null when unset.</param>
public sealed record MapSightRulesDto(string? Wall, string? Lock)
{
	/// <summary>How many places far a character sees, on a map that shows them only the places they have seen: its <c>MAP`EXPLORE</c>; null when it shows everyone every place.</summary>
	public int? Explore { get; init; }
}

/// <summary>A place that is otherwise in other realities than the one on show; nothing may be there in this one.</summary>
/// <param name="Realities">Their layers, of <see cref="MapDto.Realities"/>.</param>
public sealed record MapElsewhereDto(int X, int Y, IReadOnlyList<string> Realities);

/// <summary>A reality a map may be drawn in.</summary>
/// <param name="Layer">Its <c>@reality</c> layer.</param>
/// <param name="Name">What the map calls it: its <c>MAP`REALITY`&lt;layer&gt;</c>, or the layer itself when unset.</param>
public sealed record MapRealityDto(string Layer, string Name);

/// <summary>One place of a stored map, drawn from its terrain type, its own data and the map's render format.</summary>
/// <param name="Type">Its terrain type, a legend type of the map (<see cref="MapDto.Legend"/>).</param>
public sealed record MapCellDto(int X, int Y, string Type)
{
	/// <summary>The place's id: the map's objid and its position, <c>#120:1761800000000/3,1,0</c>.</summary>
	public string? Id { get; init; }

	/// <summary>The place's own name; null when it is named only by its terrain.</summary>
	public string? Name { get; init; }

	/// <summary>The room standing on the place, when one does and the viewer may see it.</summary>
	public string? Room { get; init; }

	/// <summary>The room standing on it is a permanent room rather than one lent while someone is there.</summary>
	public bool Permanent { get; init; }

	/// <summary>The place cannot be entered: its terrain is closed.</summary>
	public bool Closed { get; init; }

	/// <summary>Why it cannot be entered, as a player who tries is told; null when it can.</summary>
	public string? Reason { get; init; }

	/// <summary>An icon name, or a character or two, overriding the legend's; null to use the legend's.</summary>
	public string? Icon { get; init; }

	/// <summary>A <c>tone()</c> colour's name overriding the legend's; null to use the legend's.</summary>
	public string? Tone { get; init; }

	/// <summary>
	/// The picture that stands on the place on a map drawn with a tile set, from any set, as <c>TilePictureName</c> writes it;
	/// null for what its terrain has.
	/// </summary>
	public string? Tile { get; init; }

	/// <summary>How large that picture is, 1 for as large as on maps of its own set; null for 1.</summary>
	public double? TileSize { get; init; }

	/// <summary>
	/// The terrain type or ground that lies under a road, a bridge or a picture on the place, on a map drawn with a tile set;
	/// null for what is around it.
	/// </summary>
	public string? Ground { get; init; }

	/// <summary>How high the place's ground is, where it is not as high as its terrain type's; null for as high as that.</summary>
	public int? Height { get; init; }

	/// <summary>Only the ground of the place is drawn, without the trees, stones and other things the tile set puts there.</summary>
	public bool Bare { get; init; }

	/// <summary>What the place is called on the map overriding the legend's label; null to use the legend's.</summary>
	public string? Label { get; init; }

	/// <summary>A short marker drawn on the cell; null for none.</summary>
	public string? Badge { get; init; }

	/// <summary>A picture for the place's panel: a site path or an https URL; null for none.</summary>
	public string? Image { get; init; }

	/// <summary>Labelled values the place's panel shows, in order.</summary>
	public IReadOnlyList<MapInfoDto> Info { get; init; } = [];

	/// <summary>How many connected players the viewer may know are on the place.</summary>
	public int People { get; init; }

	/// <summary>The place with <paramref name="value"/> for a kind of <see cref="MapDetail"/>; null takes away what it has of that kind.</summary>
	public MapCellDto With(string kind, string? value)
	{
		var given = value is null or MapDetail.None ? null : value;
		return kind switch
		{
			MapDetail.Height => this with { Height = given is null ? null : MapSight.Height(given) },
			MapDetail.Tile => MapDetail.TilePicture(given) is var (tile, size) ? this with { Tile = tile, TileSize = size == 1 ? null : size } : this with { Tile = null, TileSize = null },
			MapDetail.Ground => this with { Ground = given },
			MapDetail.Decor => this with { Bare = value == MapDetail.None },
			_ => this,
		};
	}

	/// <summary>What the place has of a kind of <see cref="MapDetail"/>, as it is painted; null for nothing.</summary>
	public string? Detail(string kind) => kind switch
	{
		MapDetail.Height => Height?.ToString(CultureInfo.InvariantCulture),
		MapDetail.Tile => Tile is null ? null : MapDetail.TileText(Tile, TileSize ?? 1),
		MapDetail.Ground => Ground,
		MapDetail.Decor => Bare ? MapDetail.None : null,
		_ => null,
	};
}

/// <summary>One labelled value in a place's panel.</summary>
public sealed record MapInfoDto(string Label, string Value);

/// <summary>Kinds of <see cref="MapWallDto"/>.</summary>
public static class MapWallKinds
{
	/// <summary>Nothing passes either way.</summary>
	public const string Wall = "wall";

	/// <summary>A wall that is a secret door. Only those who may read the map are told; for everyone else it is a <see cref="Wall"/>.</summary>
	public const string Secret = "secret";

	/// <summary>Passable only out of the cell it is on, through <see cref="MapWallDto.Side"/>.</summary>
	public const string OneWay = "oneway";

	/// <summary>Passable for whoever passes its lock; the map does not try it.</summary>
	public const string Lock = "lock";

	/// <summary>A door that everyone can go through: a lock whose key lets everyone through.</summary>
	public const string Door = "door";
}

/// <summary>A way out of the cell at <see cref="X"/>, <see cref="Y"/> of a graph map, to the place at <see cref="ToX"/>, <see cref="ToY"/>, <see cref="ToZ"/>.</summary>
/// <param name="Way">The name the cell knows it by: its first, in lower case.</param>
/// <param name="Names">Its names, <c>;</c> between them; the first is shown.</param>
/// <param name="Kind">Null for an open way, else <see cref="MapWallKinds.Wall"/> or <see cref="MapWallKinds.Lock"/>.</param>
/// <param name="Reason">What a player who is refused is told; null when the map does not say.</param>
public sealed record MapLinkDto(int X, int Y, string Way, string Names, int ToX, int ToY, int ToZ, string? Kind, string? Reason);

/// <summary>An edge of the cell at <see cref="X"/>, <see cref="Y"/> that is not simply open.</summary>
/// <param name="Side">The side: <c>n</c>, <c>e</c>, <c>s</c>, <c>w</c>, <c>u</c> or <c>d</c>.</param>
/// <param name="Kind">One of <see cref="MapWallKinds"/>.</param>
/// <param name="Reason">What a player who is refused is told; null when the map does not say.</param>
public sealed record MapWallDto(int X, int Y, string Side, string Kind, string? Reason);

/// <summary>A view a plugin adds to the World map page (<c>GET api/maps/views</c>).</summary>
/// <param name="Key">The plugin's id and the view's key, <c>map-3d/layers</c>.</param>
/// <param name="Label">What its button says.</param>
/// <param name="AssemblyUrl">Where the browser reads the assembly holding the component.</param>
/// <param name="ComponentType">The full name of the component that draws it.</param>
public sealed record MapViewDto(string Key, string Label, string AssemblyUrl, string ComponentType)
{
	/// <summary>Whether it shows what other plugins draw over the map.</summary>
	public bool Overlays { get; init; }
}

/// <summary>Something a plugin draws over the World map (<c>GET api/maps/overlays</c>).</summary>
/// <param name="Key">The plugin's id and the overlay's key, <c>tabletop/tokens</c>.</param>
/// <param name="Label">What the button that shows and hides it says.</param>
/// <param name="AssemblyUrl">Where the browser reads the assembly holding the component.</param>
/// <param name="ComponentType">The full name of the component that draws it.</param>
/// <param name="Packages">The packages of the play connection it hears.</param>
public sealed record MapOverlayDto(string Key, string Label, string AssemblyUrl, string ComponentType, IReadOnlyList<string> Packages);

/// <summary>A map's tile set settings.</summary>
/// <param name="Set">The set its places are drawn with, <c>package/set</c>, from the map or the nearest one around it; null when they are drawn plain. A level may have another: <see cref="At"/>.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapTilesDto(string? Set)
{
	/// <summary>The sets of the levels that have one of their own, <c>MAP`LEVEL`&lt;level&gt;`TILES</c>, or <see cref="Plain"/> for a level drawn plain. <see cref="Set"/> draws every other level.</summary>
	public IReadOnlyList<MapLevelSetDto> LevelSets { get; init; } = [];

	/// <summary>What a tile set setting holds for a map or level that is drawn plain.</summary>
	public const string Plain = "none";

	/// <summary>Whether a tile set draws any level.</summary>
	public bool Draws => Set is not null || LevelSets.Any(level => !IsPlain(level.Set));

	/// <summary>These settings with <see cref="Set"/> as the set that draws <paramref name="level"/>.</summary>
	public MapTilesDto At(int level) => LevelSets.FirstOrDefault(own => own.Level == level) is { Set: var set } ? this with { Set = IsPlain(set) ? null : set } : this;

	public static bool IsPlain(string set) => string.Equals(set, Plain, StringComparison.OrdinalIgnoreCase);

	/// <summary>For a viewer who may edit the map: the level sets as written, for the reality on show alone when there is a choice of them.</summary>
	public IReadOnlyList<MapLevelSetDto> OwnLevelSets { get; init; } = [];

	/// <summary>For a viewer who may edit the map in one of its realities: the level sets of the map in every reality, which count where that reality has no set of its own.</summary>
	public IReadOnlyList<MapLevelSetDto> InheritedLevelSets { get; init; } = [];

	/// <summary>
	/// <see cref="LevelSets"/> from what is written: a reality's own come first. A set the reality has for the whole map also comes before
	/// what a level has in every reality.
	/// </summary>
	public static IReadOnlyList<MapLevelSetDto> Levels(IReadOnlyList<MapLevelSetDto> own, string? ownSet, IReadOnlyList<MapLevelSetDto> inherited) =>
		ownSet is not null || inherited.Count == 0 ? own : [.. own.Concat(inherited).DistinctBy(level => level.Level).OrderBy(level => level.Level)];

	/// <summary>For a viewer who may edit the map: its own <c>MAP`TILES</c>; null when unset.</summary>
	public string? OwnSet { get; init; }

	/// <summary>For a viewer who may edit the map: what it uses with no <c>MAP`TILES</c> of its own.</summary>
	public string? InheritedSet { get; init; }

	/// <summary>For a viewer who may edit the map: its own <c>MAP`PALETTE</c>, as written; null when unset.</summary>
	public string? OwnPalette { get; init; }

	/// <summary>For a viewer who may edit the map: the palettes it defines, <c>MAP`PALETTE`&lt;NAME&gt;</c>, as written, by name in lower case.</summary>
	public IReadOnlyList<MapOwnPaletteDto> OwnPalettes { get; init; } = [];

	/// <summary>For a viewer who may edit the map: the effects over its pictures, <c>MAP`EFFECT`&lt;NAME&gt;</c>, as written, by name in lower case.</summary>
	public IReadOnlyList<MapOwnEffectDto> OwnEffects { get; init; } = [];

	/// <summary>For a viewer who may edit the map: the effects of the maps around it that it has under no name of its own. One that is softcode comes without its text, which is not theirs to read.</summary>
	public IReadOnlyList<MapOwnEffectDto> InheritedEffects { get; init; } = [];

	/// <summary>For a viewer who may edit the map: the pictures it brings for its places, <c>MAP`PICTURES`&lt;NAME&gt;</c>, as written, by name in lower case.</summary>
	public IReadOnlyList<MapOwnPictureDto> OwnPictures { get; init; } = [];

	/// <summary>For a viewer who may edit the map: those of the maps around it that it has under no name of its own.</summary>
	public IReadOnlyList<MapOwnPictureDto> InheritedPictures { get; init; } = [];

	/// <summary>For a viewer who may edit the map: the packages whose softcode puts effects on maps (<c>engine/map-effect</c>). An effect of the map's own with a package's name takes the place of that package's.</summary>
	public IReadOnlyList<string> PackageEffects { get; init; } = [];

	/// <summary>For a viewer who may edit the map: its <c>MAP`SEED</c>, 0 when unset.</summary>
	public int Seed { get; init; }

	/// <summary>For a viewer who may edit the map: the settings its land was last made with, as stored in <c>MAP`SEED`LAND</c>; null when unset.</summary>
	public string? Land { get; init; }
}

/// <summary>The tile set of one level of a map, <c>package/set</c>, or <see cref="MapTilesDto.Plain"/>.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapLevelSetDto(int Level, string Set);

/// <summary>A palette a map defines, as written on it: the JSON <c>MapPaletteSpec</c> reads, or something it cannot.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapOwnPaletteDto(string Id, string Text);

/// <summary>A picture a map brings, as written on it: the JSON <c>MapPictureSpec</c> reads, or something it cannot.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapOwnPictureDto(string Id, string Text);

/// <summary>An effect on a map, as written on it: the JSON <c>MapEffectSpec</c> reads, or softcode that gives it.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapOwnEffectDto(string Id, string Text);
