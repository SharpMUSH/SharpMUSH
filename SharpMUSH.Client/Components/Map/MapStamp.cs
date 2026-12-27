using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A copied place, with its distance from the middle of what was copied.</summary>
public sealed record MapStampPlace(int X, int Y, string Type)
{
	public string? Name { get; init; }

	/// <summary>The item on it, and its size.</summary>
	public string? Tile { get; init; }
	public double Size { get; init; } = 1;

	/// <summary>The ground under its road, bridge or item.</summary>
	public string? Ground { get; init; }

	/// <summary>The height given to the place itself; null for that of its terrain type.</summary>
	public int? Height { get; init; }
}

/// <summary>A side of a copied place, on the place a one-way door there leads out of.</summary>
/// <param name="State">One of <see cref="MapWallKinds"/>, or <c>open</c>.</param>
/// <param name="Sight">Whether it can be seen through, as <see cref="MapPlan.SideSight"/> takes it.</param>
public sealed record MapStampSide(MapSide At, string State, string? Reason, string Sight);

/// <summary>A copied room. On a grid, X and Y are its south-west cell; on a picture, its centre in pixels.</summary>
public sealed record MapStampRoom(double X, double Y, int Width, int Height, MapRoomDto Room);

/// <summary>An exit between two copied rooms, or a way between two copied places, by their positions in the list.</summary>
/// <param name="Names">Its names, <c>;</c> between them.</param>
/// <param name="State">For a way between places: null when it is open, else one of <see cref="MapWallKinds"/>.</param>
public sealed record MapStampWay(int From, int To, string Names, string? State = null, string? Reason = null)
{
	/// <summary>The kind of street a tile set draws the exit as, such as an alley; null for the ordinary one.</summary>
	public string? Street { get; init; }
}

/// <summary>What the builder copied on a map: places of a world map, or rooms. It never changes: a turn makes another.</summary>
/// <param name="Kind">The kind of map it can be pasted on: one of <see cref="MapSpaces"/>, <see cref="RoomGrid"/> or <see cref="Picture"/>.</param>
/// <param name="Map">The map it was copied from.</param>
public sealed record MapStamp(string Kind, string Map)
{
	/// <summary>Rooms on a grid.</summary>
	public const string RoomGrid = "rooms";

	/// <summary>Rooms on a picture.</summary>
	public const string Picture = "picture";

	/// <summary>The most places copied at once, as many as one drag chooses.</summary>
	public const int MostPlaces = MapDrawStroke.MostPlaces;

	public IReadOnlyList<MapStampPlace> Places { get; init; } = [];
	public IReadOnlyList<MapStampSide> Sides { get; init; } = [];
	public IReadOnlyList<MapStampRoom> Rooms { get; init; } = [];
	public IReadOnlyList<MapStampWay> Ways { get; init; } = [];

	/// <summary>Something on the copied places is not in the copy: a room, the key of a locked side, or data that only softcode sets.</summary>
	public bool Partial { get; init; }

	/// <summary>How many rooms or places it holds.</summary>
	public int Count => Places.Count + Rooms.Count;

	/// <summary>Whether it can be turned and flipped: a picture's rooms belong where the picture shows them.</summary>
	public bool Turns => Kind != Picture;

	/// <summary>The space its places or cells are laid out in.</summary>
	private string Space => Kind is RoomGrid or MapSpaces.Graph ? MapSpaces.Square : Kind;

	/// <summary>What can be pasted on the map <paramref name="layout"/> draws, as <see cref="Kind"/> has it.</summary>
	public static string KindOf(MapLayout layout) => layout.Space is { } space ? space.Kind : layout.IsGraph ? Picture : RoomGrid;

	/// <summary>
	/// Copies <paramref name="chosen"/> places of a world map: their terrain, names and items, and their walls and doors, or on a map of
	/// joined places the ways between them. Null when none of them is there.
	/// </summary>
	public static MapStamp? Copy(MapLayout layout, MapCellsDto shown, IReadOnlySet<(int X, int Y)> chosen)
	{
		var cells = shown.Cells.Where(cell => chosen.Contains((cell.X, cell.Y))).DistinctBy(cell => (cell.X, cell.Y))
			.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).Take(MostPlaces).ToList();
		if (cells.Count == 0) return null;
		var (x, y) = ((int)Math.Floor(cells.Average(cell => (double)cell.X) + 0.5), (int)Math.Floor(cells.Average(cell => (double)cell.Y) + 0.5));
		var index = cells.Index().ToDictionary(cell => (cell.Item.X, cell.Item.Y), cell => cell.Index);
		var ways = shown.Links.Where(link => link.ToZ == shown.Level && index.ContainsKey((link.X, link.Y)) && index.ContainsKey((link.ToX, link.ToY)))
			.Select(link => new MapStampWay(index[(link.X, link.Y)], index[(link.ToX, link.ToY)], link.Names, link.Kind, link.Reason)).ToList();
		var sides = SidesOf(layout.SpaceKind, shown, index.Keys.ToHashSet());
		return new(KindOf(layout), layout.Map.Map.Id)
		{
			Places = [.. cells.Select(cell => new MapStampPlace(cell.X - x, cell.Y - y, cell.Type) { Name = cell.Name, Tile = cell.Tile, Size = cell.TileSize ?? 1, Ground = cell.Ground, Height = cell.Height })],
			Sides = [.. sides.Select(side => side with { At = side.At with { X = side.At.X - x, Y = side.At.Y - y } })],
			Ways = ways,
			Partial = cells.Any(cell => cell.Permanent || cell.Icon is not null || cell.Tone is not null || cell.Label is not null || cell.Badge is not null || cell.Image is not null || cell.Info.Count > 0
					|| layout.HasWays && (cell.Tile is not null || cell.Ground is not null))
				|| sides.Any(side => side.State == MapWallKinds.Lock) || ways.Any(way => way.State == MapWallKinds.Lock),
		};
	}

	/// <summary>What is on the sides of <paramref name="places"/>, and the open sides between any two of them.</summary>
	private static List<MapStampSide> SidesOf(string space, MapCellsDto shown, HashSet<(int X, int Y)> places)
	{
		var walls = shown.Walls.Where(wall => wall.Side is not ("u" or "d")).DistinctBy(wall => Owner(wall.X, wall.Y, wall.Side)).ToDictionary(wall => Owner(wall.X, wall.Y, wall.Side));
		var panes = shown.Panes.DistinctBy(pane => Owner(pane.X, pane.Y, pane.Side)).ToDictionary(pane => Owner(pane.X, pane.Y, pane.Side), pane => pane.Sight);
		var sides = new List<MapStampSide>();
		foreach (var side in places.SelectMany(place => MapSides.Of(space).Select(side => Owner(place.X, place.Y, side))).Distinct())
		{
			var (beyondX, beyondY, _) = MapSides.Beyond(space, side.X, side.Y, side.Side);
			var (wall, sight) = (walls.GetValueOrDefault(side), panes.GetValueOrDefault(side));
			if (wall is not null) sides.Add(new(new(wall.X, wall.Y, wall.Side), wall.Kind, wall.Reason, sight ?? ""));
			else if (sight is not null || places.Contains((side.X, side.Y)) && places.Contains((beyondX, beyondY))) sides.Add(new(side, "open", null, sight ?? ""));
		}
		return sides;

		MapSide Owner(int x, int y, string side)
		{
			var (ownerX, ownerY, owned) = MapSides.Owner(space, x, y, side);
			return new(ownerX, ownerY, owned);
		}
	}

	/// <summary>
	/// Copies the <paramref name="chosen"/> rooms of a level, with the exits between them. Null when none of them is placed on it.
	/// </summary>
	public static MapStamp? Copy(MapLayout layout, int level, IReadOnlySet<string> chosen)
	{
		var rooms = layout.On(level).Where(room => !room.Region && chosen.Contains(room.Room.Id)).OrderBy(room => room.Y).ThenBy(room => room.X).ToList();
		if (rooms.Count == 0) return null;
		var index = rooms.Index().ToDictionary(room => room.Item.Room.Id, room => room.Index);
		var copied = rooms.Select(room =>
		{
			var (x, y, _) = layout.Spot(room);
			var (width, height) = layout.IsGraph ? (1, 1) : (Math.Max(1, (int)Math.Round(room.Width / MapLayout.Cell)), Math.Max(1, (int)Math.Round(room.Height / MapLayout.Cell)));
			return new MapStampRoom(x, y, width, height, room.Room);
		}).ToList();
		return new MapStamp(KindOf(layout), layout.Map.Map.Id)
		{
			Rooms = copied,
			Ways = [.. layout.Map.Exits.Where(exit => exit.Destination is { } to && index.ContainsKey(exit.Source) && index.ContainsKey(to))
				.Select(exit => new MapStampWay(index[exit.Source], index[exit.Destination!], string.Join(';', [exit.Name, .. exit.Aliases])) { Street = exit.Environment })],
		}.Centred();
	}

	/// <summary>The copy turned or flipped. Exits and ways named for a compass direction get the name of the direction they then lead in.</summary>
	public MapStamp Turned(Func<string, MapTurn> by)
	{
		if (!Turns) return this;
		var turn = by(Space);
		return (this with
		{
			Places = [.. Places.Select(place => turn.Of(place.X, place.Y) is var (x, y) ? place with { X = x, Y = y } : place)],
			Sides = [.. Sides.Select(side => turn.Of(side.At.X, side.At.Y) is var (x, y) ? side with { At = new(x, y, turn.Side(Space, side.At.Side)) } : side)],
			Rooms = [.. Rooms.Select(Turned)],
			Ways = [.. Ways.Select(way => way with { Names = turn.Names(way.Names) })],
		}).Centred();

		MapStampRoom Turned(MapStampRoom room)
		{
			// The south-west cell of a room of several cells is another one after a turn.
			var (x1, y1) = turn.Of((int)room.X, (int)room.Y);
			var (x2, y2) = turn.Of((int)room.X + room.Width - 1, (int)room.Y + room.Height - 1);
			var size = room.Room.Size is [var wide, var tall, ..] && turn.Of(1, 0).X == 0 ? [tall, wide] : room.Room.Size;
			return room with { Room = room.Room with { Size = size }, X = Math.Min(x1, x2), Y = Math.Min(y1, y2), Width = Math.Abs(x2 - x1) + 1, Height = Math.Abs(y2 - y1) + 1 };
		}
	}

	/// <summary>The copy with its middle at (0, 0).</summary>
	private MapStamp Centred()
	{
		if (Rooms.Count > 0)
		{
			var (left, bottom, right, top) = (Rooms.Min(room => room.X), Rooms.Min(room => room.Y), Rooms.Max(room => room.X + room.Width - 1), Rooms.Max(room => room.Y + room.Height - 1));
			var (midX, midY) = Kind == Picture ? ((left + right) / 2, (bottom + top) / 2) : (Math.Floor((left + right + 1) / 2), Math.Floor((bottom + top + 1) / 2));
			return this with { Rooms = [.. Rooms.Select(room => room with { X = room.X - midX, Y = room.Y - midY })] };
		}
		var (x, y) = ((int)Math.Floor(Places.Average(place => (double)place.X) + 0.5), (int)Math.Floor(Places.Average(place => (double)place.Y) + 0.5));
		return this with
		{
			Places = [.. Places.Select(place => place with { X = place.X - x, Y = place.Y - y })],
			Sides = [.. Sides.Select(side => side with { At = side.At with { X = side.At.X - x, Y = side.At.Y - y } })],
		};
	}

	/// <summary>The cells its places or, on a grid, its rooms cover, with its middle at (x, y).</summary>
	public IEnumerable<(int X, int Y)> Cells(int x, int y) => Kind == Picture ? []
		: Places.Select(place => (place.X + x, place.Y + y))
			.Concat(Rooms.SelectMany(room => from dx in Enumerable.Range(0, room.Width) from dy in Enumerable.Range(0, room.Height) select ((int)room.X + dx + x, (int)room.Y + dy + y)));
}
