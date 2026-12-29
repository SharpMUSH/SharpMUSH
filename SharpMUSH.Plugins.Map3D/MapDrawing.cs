using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Plugins.Map3D;

/// <summary>What <c>map3d.js</c> draws of a map before its places are read: its levels, its rooms and the ways between them.</summary>
/// <param name="Kind">The shape of its places: one of <see cref="MapSpaces"/>, square for a map of rooms alone.</param>
/// <param name="Clipped">Only a window of its places is read, so the drawing says when its middle moves.</param>
public sealed record Drawing(string Id, string Kind, IReadOnlyList<MapViewLevel> Levels, IReadOnlyList<DrawnRoom> Rooms,
	IReadOnlyList<DrawnExit> Exits, string? Here, string? HereRegion, DrawnPicture? Picture, bool Clipped)
{
	/// <summary>The picture that marks the reader's own room; null for the turning crystal.</summary>
	public MapMarkerDto? Marker { get; init; }
}

/// <param name="Token">The custom property of the tone the map's legend gives its kind, or null.</param>
/// <param name="Picture">The picture it takes its colour from where the map gives it none; null for a room with a tone.</param>
public sealed record DrawnRoom(string Id, string Name, double X, double Y, double W, double H, int Level, bool Placed, int People,
	string? Token, string? Svg, string? Glyph, string? Picture = null)
{
	/// <summary>Whether it is a map inside this one.</summary>
	public bool Region { get; init; }
}

/// <param name="Both">An exit leads back the other way too; otherwise the line carries an arrow.</param>
public sealed record DrawnExit(string A, string B, bool Both, bool Over = false);

public sealed record DrawnPicture(string? Url, double W, double H);

/// <summary>How the places of one look are drawn: their tone's custom property, their icon, and what they are called.</summary>
/// <param name="Type">The terrain type, by which a tile set says which places it draws.</param>
public sealed record DrawnKind(string Type, string Label, string? Token, string? Svg, string? Glyph)
{
	/// <summary>How high their ground is.</summary>
	public int Height { get; init; }
}

/// <summary>
/// One level's tile pictures in the palette its map asks for. Their corner 0, 0 is at <paramref name="X"/>, <paramref name="Y"/>
/// in drawing units, and one of their pixels is <paramref name="Across"/> by <paramref name="Down"/> of them.
/// </summary>
/// <param name="Types">The terrain types they draw.</param>
/// <param name="Effects">The level's own light, fog, darkness and creatures; null for none.</param>
public sealed record DrawnPictures(double X, double Y, double Across, double Down, int Side, bool Smooth, MapPaletteDto Palette,
	IReadOnlyList<string> Types, IReadOnlyList<MapPictureDto> Pictures, MapStandingDto? Standing, MapEffectsDto? Effects, IReadOnlyList<int>? Edge)
{
	/// <summary>Whether they draw a map of rooms, with a street for each exit.</summary>
	public bool Rooms => CellTiles > 1;

	/// <summary>How many of their tiles there are from one place to the next.</summary>
	public int CellTiles { get; init; } = 1;

	/// <summary>The cliffs under high ground; null when the ground is level.</summary>
	public MapCliffsDto? Cliffs { get; init; }

	/// <summary>How high the ground past the map's edge is.</summary>
	public int EdgeHeight { get; init; }

	/// <summary>The colour past the edge of a slanted map, for a set with no sky; null for a sky.</summary>
	public int? Beyond { get; init; }

	/// <summary>The rooms that roofs hide, each with the room its building's door leads to, which stands for the others and is not among them.</summary>
	public IReadOnlyDictionary<string, string> Roofed { get; init; } = new Dictionary<string, string>();

	/// <summary>The roofs of the buildings, as <see cref="MapBuildingDto.Roofs"/> has them, one after another.</summary>
	public IReadOnlyList<int> Roofs { get; init; } = [];

	/// <summary>The maps inside this one that have a picture there, by dbref.</summary>
	public IReadOnlyList<string> Regions { get; init; } = [];
}

/// <summary>One level's places. A place is four numbers in <paramref name="Cells"/>: x, y, its look in <paramref name="Palette"/>, and <see cref="PlaceFlags"/>.</summary>
public sealed record DrawnPlaces(int Level, IReadOnlyList<DrawnKind> Palette, IReadOnlyList<int> Cells, IReadOnlyList<DrawnName> Names,
	IReadOnlyList<DrawnWall> Walls, IReadOnlyList<DrawnLink> Links)
{
	/// <summary>The places the character has not seen, two numbers each: x and y. Tile pictures reach a few places into them, and the cover hides that part.</summary>
	public IReadOnlyList<int> Unexplored { get; init; } = [];
}

public sealed record DrawnName(int X, int Y, string Text);
public sealed record DrawnWall(int X, int Y, string Side, string Kind);

/// <summary>A wall or a door that another plugin puts up between two places.</summary>
/// <param name="Is"><c>wall</c>, <c>door</c> or <c>open</c>.</param>
public sealed record DrawnSolid(int X, int Y, int Dx, int Dy, int Level, string Is);
public sealed record DrawnLink(int X, int Y, int Tx, int Ty, int Tz, string? Kind);

[Flags]
public enum PlaceFlags
{
	None = 0,

	/// <summary>It cannot be entered, so it is hatched.</summary>
	Closed = 1,

	/// <summary>A room is drawn standing on it.</summary>
	Room = 2,
}

/// <summary>Turns the page's map into what the drawing needs, and decides how much of a stored map is read. No UI state.</summary>
public static class MapDrawing
{
	public static DrawnSolid Solid(MapSolid solid) => new(solid.X, solid.Y, solid.Dx, solid.Dy, solid.Level, solid.Kind switch
	{
		MapSolidKind.Wall => "wall",
		MapSolidKind.OpenDoor => "open",
		_ => "door",
	});

	/// <summary>The most places drawn at once, over every level.</summary>
	public const int MostPlaces = 60_000;

	/// <summary>The most levels drawn at once: those nearest the level on show.</summary>
	public const int MostLevels = 64;

	/// <summary>The least side of a level's window, however many levels there are.</summary>
	private const int LeastSide = 16;

	/// <summary>The levels drawn: all of them, or the <see cref="MostLevels"/> nearest the one on show.</summary>
	public static IReadOnlyList<MapViewLevel> Levels(MapViewState state)
	{
		if (state.Levels.Count <= MostLevels) return state.Levels;
		var at = 0;
		while (at < state.Levels.Count - 1 && state.Levels[at].Level < state.Level) at++;
		var first = Math.Clamp(at - MostLevels / 2, 0, state.Levels.Count - MostLevels);
		return [.. state.Levels.Skip(first).Take(MostLevels)];
	}

	/// <summary>
	/// The window of places read on every level, around <paramref name="x"/>, <paramref name="y"/>: the whole space when it
	/// is small enough for <see cref="MostPlaces"/>, else a square that is, moved to stay on the stored places.
	/// </summary>
	public static (int Left, int Bottom, int Right, int Top, bool Clipped) Window(MapSpaceDto space, int levels, int x, int y)
	{
		var side = Math.Clamp((int)Math.Sqrt((double)MostPlaces / Math.Max(1, levels)), LeastSide, MapCellsDto.MaxSide);
		var (left, right) = Span(space.Left, space.Right, x);
		var (bottom, top) = Span(space.Bottom, space.Top, y);
		return (left, bottom, right, top, (left, bottom, right, top) != (space.Left, space.Bottom, space.Right, space.Top));

		(int, int) Span(int low, int high, int middle)
		{
			if ((long)high - low < side) return (low, high);
			var start = (int)Math.Clamp((long)middle - side / 2, low, (long)high - side + 1);
			return (start, start + side - 1);
		}
	}

	/// <summary>Where the drawing opens on a stored map: the chosen place, the reader's room, or the middle.</summary>
	public static (int X, int Y) Middle(MapViewState state, MapSpaceDto space)
	{
		if (state.Place is { } place) return (place.X, place.Y);
		var standing = state.Map.Rooms.FirstOrDefault(room => room.Id == (state.Room ?? state.Map.Here));
		return standing?.Position is [var x, var y, ..]
			? ((int)Math.Round(x), (int)Math.Round(y))
			: ((int)(((long)space.Left + space.Right) / 2), (int)(((long)space.Bottom + space.Top) / 2));
	}

	public static Drawing Of(MapViewState state, IMapViewHost host, IReadOnlyList<MapViewLevel> levels, bool clipped)
	{
		var map = state.Map;
		var legend = map.Legend.ToDictionary(entry => entry.Type, StringComparer.OrdinalIgnoreCase);
		var rooms = state.Rooms.Select(room =>
		{
			var kind = new[] { room.Room.Landmark, room.Room.Environment }.OfType<string>().Select(type => legend.GetValueOrDefault(type)).FirstOrDefault(entry => entry is not null);
			var (svg, glyph) = Icon(host, kind?.Icon);
			var token = host.ToneToken(kind?.Tone);
			return new DrawnRoom(room.Room.Id, room.Room.Name, room.X, room.Y, room.Width, room.Height, room.Level, room.Placed,
				room.Room.People.Count, token, svg, glyph, token is null ? PictureUrl(room.Room.Picture) : null)
			{
				Region = room.Region,
			};
		}).ToList();
		var picture = map.Map.Kind == MapKinds.Graph && map.Size is [> 0 and var width, > 0 and var height, ..]
			? new DrawnPicture(PictureUrl(map.Backdrop), width, height)
			: null;
		return new Drawing(map.Map.Id, map.Space?.Kind ?? MapSpaces.Square, levels, rooms, Exits(state), map.Here, map.HereRegion, picture, clipped)
		{
			Marker = map.Marker is { } marker ? marker with { Address = PictureUrl(marker.Address) } : null,
		};
	}

	/// <summary>
	/// One line for each pair of rooms an exit joins, whichever way it leads. It goes over the rooms between when every exit
	/// that joins the two strays from its direction.
	/// </summary>
	private static List<DrawnExit> Exits(MapViewState state)
	{
		var exits = state.Map.Exits.Where(exit => exit.Destination is not null && exit.Destination != exit.Source)
			.ToLookup(exit => (A: exit.Source, B: exit.Destination!), exit => !state.Strays.Contains(exit.Id));
		var ways = exits.Select(way => way.Key).ToHashSet();
		return [.. ways.Where(way => !ways.Contains((way.B, way.A)) || string.CompareOrdinal(way.A, way.B) < 0)
			.Select(way => new DrawnExit(way.A, way.B, ways.Contains((way.B, way.A)),
				Over: !exits[way].Concat(exits[(way.B, way.A)]).Any(straight => straight)))];
	}

	/// <summary>Only a site path or an https address is shown, as on the flat map.</summary>
	private static string? PictureUrl(string? url) =>
		url is not null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
			|| (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal)))
			? url
			: null;

	public static DrawnPlaces Places(MapDto map, MapCellsDto cells, IMapViewHost host)
	{
		var legend = map.Legend.ToDictionary(entry => entry.Type, StringComparer.OrdinalIgnoreCase);
		var rooms = map.Rooms.Select(room => room.Id).ToHashSet();
		var looks = new Dictionary<(string, string?, string?, string?, int), int>();
		var palette = new List<DrawnKind>();
		var numbers = new List<int>(cells.Cells.Count * 4);
		var names = new List<DrawnName>();
		foreach (var cell in cells.Cells)
		{
			var kind = legend.GetValueOrDefault(cell.Type);
			var height = cell.Height ?? (kind is { Inherited: false } ? kind.Height : null) ?? 0;
			var look = (cell.Type, cell.Tone, cell.Icon, cell.Label, height);
			if (!looks.TryGetValue(look, out var index))
			{
				index = looks[look] = palette.Count;
				var (svg, glyph) = Icon(host, cell.Icon ?? kind?.Icon);
				palette.Add(new DrawnKind(cell.Type, cell.Label ?? kind?.Label ?? cell.Type, host.ToneToken(cell.Tone ?? kind?.Tone), svg, glyph) { Height = height });
			}

			var stands = cell.Room is { } room && rooms.Contains(room);
			numbers.AddRange(cell.X, cell.Y, index, (int)((cell.Closed ? PlaceFlags.Closed : PlaceFlags.None) | (stands ? PlaceFlags.Room : PlaceFlags.None)));
			// A room standing here has a name of its own over it.
			if (!stands && Name(cell) is { } name) names.Add(new DrawnName(cell.X, cell.Y, name));
		}

		return new DrawnPlaces(cells.Level, palette, numbers, names,
			[.. cells.Walls.Select(wall => new DrawnWall(wall.X, wall.Y, wall.Side, wall.Kind == MapWallKinds.Secret ? MapWallKinds.Wall : wall.Kind))],
			[.. cells.Links.Select(link => new DrawnLink(link.X, link.Y, link.ToX, link.ToY, link.ToZ, link.Kind))])
		{
			Unexplored = [.. (cells.Explored?.Unexplored ?? []).SelectMany(run => Enumerable.Range(run.From, run.To - run.From + 1).SelectMany(x => new[] { x, run.Y }))],
		};
	}

	/// <summary>The most tile pictures of the level on show, and of all the others together: what a phone's graphics memory holds.</summary>
	public const int MostPictures = 192, MostOthers = 192;

	/// <summary>
	/// The size to ask a level's tile pictures for, in pixels of a place: <paramref name="wanted"/>, halved until a window
	/// <paramref name="width"/> by <paramref name="height"/> places takes no more pictures than the level may have.
	/// </summary>
	public static int Detail(int wanted, int width, int height, bool chosen, int levels)
	{
		var most = chosen ? MostPictures : Math.Max(1, MostOthers / Math.Max(1, levels - 1));
		while (wanted > 16 && Side(width) * Side(height) > most) wanted /= 2;
		return wanted;

		double Side(int places) => Math.Ceiling((double)places * wanted / MapPicturesDto.PictureSide);
	}

	/// <summary>The tiles to read a level's pictures over on a map of rooms, around the room chosen or the reader's own; null when no room is on it.</summary>
	public static (int Left, int Bottom, int Right, int Top)? Town(MapViewState state, int level)
	{
		if (state.Map.Map.Kind == MapKinds.Graph) return null;
		var rooms = state.Rooms.Where(room => room.Level == level && room.Placed).ToList();
		var middle = rooms.FirstOrDefault(room => room.Room.Id == state.Room) ?? rooms.FirstOrDefault(room => room.Room.Id == state.Map.Here);
		return RoomTiles.Window([.. rooms.Select(Cells)], state.Map.Spacing, middle is null ? null : Cells(middle) is var (left, bottom, _, _) ? (left, bottom) : null);

		static (int, int, int, int) Cells(MapViewRoom room) => RoomTiles.Cells(room.X, room.Y, room.Width, room.Height);
	}

	public static DrawnPictures Pictures(MapViewPictures read) => new(read.X, read.Y, read.Across, read.Down, read.Pictures.Side, read.Pictures.Smooth,
		Palette(read.Pictures), read.Pictures.Types, read.Pictures.Pictures, read.Pictures.Standing, read.Pictures.Effects, read.Pictures.Edge)
	{
		CellTiles = read.Pictures.CellTiles,
		Beyond = read.Pictures.Beyond,
		Roofed = read.Pictures.Buildings.Where(building => !building.Open)
			.SelectMany(building => building.Rooms.Where(room => room != building.Entrance).Select(room => (Room: room, building.Entrance))).ToDictionary(hidden => hidden.Room, hidden => hidden.Entrance),
		Roofs = [.. read.Pictures.Buildings.SelectMany(building => building.Roofs)],
		Regions = [.. read.Pictures.Regions.Select(region => region.Id)],
		Cliffs = read.Pictures.Cliffs,
		EdgeHeight = read.Pictures.EdgeHeight,
	};

	/// <summary>The palette to show the pictures in, for this reader: the one the map asks for, as its night effects change it.</summary>
	public static MapPaletteDto Palette(MapPicturesDto pictures) => MapNight.Shown(pictures);

	/// <summary>What is written over a place: its name, with its badge and how many are there; null when it has none of them.</summary>
	private static string? Name(MapCellDto cell)
	{
		string?[] parts = [cell.Name ?? cell.Label, cell.Badge, cell.People > 0 ? cell.People.ToString() : null];
		var said = parts.Where(part => !string.IsNullOrWhiteSpace(part)).ToList();
		return said.Count == 0 ? null : string.Join(" · ", said);
	}

	/// <summary>An icon as the drawing takes it: a map icon's SVG, or the character or two it is instead.</summary>
	private static (string? Svg, string? Glyph) Icon(IMapViewHost host, string? icon) => host.IconSvg(icon) switch
	{
		{ } svg => (svg, null),
		_ when icon?.Trim() is { Length: > 0 and <= 4 } glyph => (null, glyph),
		_ => (null, null),
	};
}
