using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// Where the rooms of a compass map are drawn, by their exits. The portal's World map and <c>mapdraw()</c> both read it, so
/// a room is in the same place on either.
/// </summary>
/// <param name="Cells">The south-west cell of every room, by dbref.</param>
/// <param name="Strays">The exits named for a direction their rooms are not drawn in, because the exits contradict each other or the stored cells.</param>
internal sealed record CompassPlaces(IReadOnlyDictionary<string, (int X, int Y, int Z)> Cells, IReadOnlySet<string> Strays)
{
	private static readonly Dictionary<string, (int X, int Y, int Z)> Directions = new(StringComparer.OrdinalIgnoreCase)
	{
		["north"] = (0, 1, 0), ["n"] = (0, 1, 0),
		["south"] = (0, -1, 0), ["s"] = (0, -1, 0),
		["east"] = (1, 0, 0), ["e"] = (1, 0, 0),
		["west"] = (-1, 0, 0), ["w"] = (-1, 0, 0),
		["northeast"] = (1, 1, 0), ["ne"] = (1, 1, 0),
		["northwest"] = (-1, 1, 0), ["nw"] = (-1, 1, 0),
		["southeast"] = (1, -1, 0), ["se"] = (1, -1, 0),
		["southwest"] = (-1, -1, 0), ["sw"] = (-1, -1, 0),
		["up"] = (0, 0, 1), ["u"] = (0, 0, 1),
		["down"] = (0, 0, -1), ["d"] = (0, 0, -1),
	};

	/// <summary>
	/// The steps on a flat-topped hex map, in its axial coordinates; east and west go round a corner to the hex two over.
	/// </summary>
	private static readonly Dictionary<string, (int X, int Y, int Z)> HexDirections = new(StringComparer.OrdinalIgnoreCase)
	{
		["north"] = (0, 1, 0), ["n"] = (0, 1, 0),
		["south"] = (0, -1, 0), ["s"] = (0, -1, 0),
		["east"] = (2, -1, 0), ["e"] = (2, -1, 0),
		["west"] = (-2, 1, 0), ["w"] = (-2, 1, 0),
		["northeast"] = (1, 0, 0), ["ne"] = (1, 0, 0),
		["northwest"] = (-1, 1, 0), ["nw"] = (-1, 1, 0),
		["southeast"] = (1, -1, 0), ["se"] = (1, -1, 0),
		["southwest"] = (-1, 0, 0), ["sw"] = (-1, 0, 0),
		["up"] = (0, 0, 1), ["u"] = (0, 0, 1),
		["down"] = (0, 0, -1), ["d"] = (0, 0, -1),
	};

	/// <summary>
	/// The steps on a pointy-topped hex map, in its axial coordinates; north and south go round a corner to the hex two over.
	/// </summary>
	private static readonly Dictionary<string, (int X, int Y, int Z)> PointyHexDirections = new(StringComparer.OrdinalIgnoreCase)
	{
		["north"] = (-1, 2, 0), ["n"] = (-1, 2, 0),
		["south"] = (1, -2, 0), ["s"] = (1, -2, 0),
		["east"] = (1, 0, 0), ["e"] = (1, 0, 0),
		["west"] = (-1, 0, 0), ["w"] = (-1, 0, 0),
		["northeast"] = (0, 1, 0), ["ne"] = (0, 1, 0),
		["northwest"] = (-1, 1, 0), ["nw"] = (-1, 1, 0),
		["southeast"] = (1, -1, 0), ["se"] = (1, -1, 0),
		["southwest"] = (0, -1, 0), ["sw"] = (0, -1, 0),
		["up"] = (0, 0, 1), ["u"] = (0, 0, 1),
		["down"] = (0, 0, -1), ["d"] = (0, 0, -1),
	};

	/// <summary>
	/// The direction an exit named <paramref name="exit"/> goes, by its name or any alias, in the cells of a map whose space
	/// is <paramref name="space"/>: a square grid's unless it names a hex one; null when it names none.
	/// </summary>
	public static (int X, int Y, int Z)? Direction(MapExitDto exit, string? space = null)
	{
		var steps = space switch
		{
			MapSpaces.Hex => HexDirections,
			MapSpaces.PointyHex => PointyHexDirections,
			_ => Directions,
		};
		return new[] { exit.Name }.Concat(exit.Aliases)
			.Select(name => steps.TryGetValue(name.Trim(), out var step) ? step : ((int, int, int)?)null)
			.FirstOrDefault(step => step is not null);
	}

	/// <summary>Whether a tile set's picture of a square map of rooms shows <paramref name="exit"/> as a street: it leads the way it is named, to a room on the same level.</summary>
	/// <param name="stray">Whether it is one of <see cref="Strays"/>.</param>
	/// <param name="from">The cells its source covers, from south-west to north-east.</param>
	/// <param name="to">The cells its destination covers.</param>
	public static bool IsStreet(MapExitDto exit, bool stray, (int Left, int Bottom, int Right, int Top) from, (int Left, int Bottom, int Right, int Top) to)
	{
		return !stray && exit.Destination is { } end && end != exit.Source && Direction(exit) is { Z: 0 } step
			&& Way(from.Left, from.Right, to.Left, to.Right, step.X) && Way(from.Bottom, from.Top, to.Bottom, to.Top, step.Y);

		// Along an axis the direction does not go, the rooms are beside each other in some cell.
		static bool Way(int low, int high, int toLow, int toHigh, int step) =>
			step == 0 ? low <= toHigh && toLow <= high : (toLow + toHigh).CompareTo(low + high) == step;
	}

	/// <summary>
	/// Places the rooms of <paramref name="map"/> one cell apart where that gives every exit its direction and every room a
	/// cell of its own. Where it does not, a square map stretches its exits (<see cref="CompassLayout"/>); a hex map, whose
	/// rooms stand on its places, puts a room whose place is taken in a part of its own.
	/// </summary>
	public static CompassPlaces Of(MapDto map)
	{
		var space = map.Space?.Kind;
		var hex = MapSpaces.IsHex(space);
		var rooms = map.Rooms.DistinctBy(room => room.Id).OrderBy(room => Number(room.Id)).ToList();
		var index = rooms.Select((room, at) => (room.Id, at)).ToDictionary(room => room.Id, room => room.at);
		var exits = map.Exits.OrderBy(exit => Number(exit.Id))
			.Where(exit => exit.Destination is { } to && to != exit.Source && index.ContainsKey(exit.Source) && index.ContainsKey(to))
			.Select(exit => (exit.Id, From: index[exit.Source], To: index[exit.Destination!], Step: Direction(exit, space)))
			.Where(exit => exit.Step is not null)
			.Select(exit => (exit.Id, Way: new CompassExit(exit.From, exit.To, exit.Step.GetValueOrDefault()))).ToList();
		var ways = exits.Select(exit => exit.Way).ToList();
		var sizes = rooms.Select(room => new CompassRoom(Side(room, 0), Side(room, 1), StoredCell(room))).ToList();

		// A hex map with nothing stored starts from the viewer's room, so the part they stand in keeps its shape.
		var cells = OneCellApart(sizes, ways, hex && map.Here is { } here && index.TryGetValue(here, out var start) ? start : 0);
		if (!hex && !CompassLayout.Fits(sizes, ways, cells)) cells = CompassLayout.Place(sizes, ways);
		return new(rooms.Select((room, at) => (room.Id, Cell: cells[at])).ToDictionary(room => room.Id, room => room.Cell),
			exits.Where(exit => !Leads(exit.Way.Step, cells[exit.Way.From], cells[exit.Way.To], hex)).Select(exit => exit.Id).ToHashSet());

		int Side(MapRoomDto room, int axis) => hex ? 1 : CellsOf(room, axis);
	}

	/// <summary>The widest a room counts as when rooms are kept apart; one larger is still drawn at its size.</summary>
	private const int MostCells = 64;

	/// <summary>How many cells <paramref name="room"/> covers from west to east (0) or south to north (1).</summary>
	public static int CellsOf(MapRoomDto room, int axis) =>
		room.Size is { Length: > 1 } size ? (int)Math.Clamp(Math.Ceiling(size[axis]), 1, MostCells) : 1;

	/// <summary>The furthest a stored cell counts as, either way: one further out is drawn there, so that sums of cells fit an <see cref="int"/>.</summary>
	public const int Furthest = 10_000_000;

	/// <summary>The cell <paramref name="room"/>'s coordinates name; null when it has none.</summary>
	public static (int X, int Y, int Z)? StoredCell(MapRoomDto room)
	{
		return room.Position is [var x, var y, ..] at ? Cell((x, y, at.Length > 2 ? at[2] : 0)) : null;
	}

	/// <summary>The cell a position is in.</summary>
	public static (int X, int Y, int Z) Cell((double X, double Y, double Z) at)
	{
		return (Axis(at.X), Axis(at.Y), Axis(at.Z));

		static int Axis(double at) => (int)Math.Clamp(Math.Round(at), -Furthest, Furthest);
	}

	/// <summary>
	/// Whether <paramref name="to"/> is the way <paramref name="step"/> says from <paramref name="from"/>, at any distance.
	/// On a hex map a direction is one line of hexagons, a whole number of steps long.
	/// </summary>
	private static bool Leads((int X, int Y, int Z) step, (int X, int Y, int Z) from, (int X, int Y, int Z) to, bool hex)
	{
		if (!hex || step.Z != 0) return CompassLayout.Leads(step, from, to);
		var (dx, dy) = (to.X - from.X, to.Y - from.Y);
		var steps = step.X != 0 ? dx / step.X : dy / step.Y;
		return from.Z == to.Z && steps > 0 && (dx, dy) == (steps * step.X, steps * step.Y);
	}

	/// <summary>
	/// The cell of each room when every exit is one cell long: a walk from the stored rooms, then, for each room none
	/// reached, one of its own east of everything so far, <paramref name="first"/> before the others. A room whose cell is
	/// taken is not reached.
	/// </summary>
	private static (int X, int Y, int Z)[] OneCellApart(IReadOnlyList<CompassRoom> rooms, IReadOnlyList<CompassExit> exits, int first)
	{
		var at = new (int X, int Y, int Z)?[rooms.Count];
		var taken = new HashSet<(int X, int Y, int Z)>();
		var walk = new Queue<int>();
		// Each compass exit is a step both ways: north from A to B puts B north of A, and A south of B.
		var steps = exits.SelectMany(exit => new[] { exit, new CompassExit(exit.To, exit.From, (-exit.Step.X, -exit.Step.Y, -exit.Step.Z)) })
			.ToLookup(exit => exit.From);
		var east = -2;
		// Two stored rooms in one cell: the lower dbref keeps it.
		for (var room = 0; room < rooms.Count; room++) if (rooms[room].Stored is { } stored) Take(room, stored);
		Walk();
		foreach (var room in Enumerable.Range(0, rooms.Count).OrderBy(room => room == first ? 0 : 1))
		{
			if (at[room] is not null) continue;
			Take(room, (east + 2, 0, 0));
			Walk();
		}
		return [.. at.Select(cell => cell.GetValueOrDefault())];

		void Take(int room, (int X, int Y, int Z) cell)
		{
			if (!taken.Add(cell)) return;
			at[room] = cell;
			east = taken.Count == 1 ? cell.X : Math.Max(east, cell.X);
			walk.Enqueue(room);
		}

		void Walk()
		{
			while (walk.TryDequeue(out var from))
			{
				var cell = at[from].GetValueOrDefault();
				foreach (var exit in steps[from].Where(exit => at[exit.To] is null))
				{
					Take(exit.To, (cell.X + exit.Step.X, cell.Y + exit.Step.Y, cell.Z + exit.Step.Z));
				}
			}
		}
	}

	public static int Number(string dbref) => int.TryParse(dbref.AsSpan(1), out var number) ? number : int.MaxValue;
}
