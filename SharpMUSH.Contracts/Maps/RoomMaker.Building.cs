using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

[Experimental(PluginContractDiagnostics.Maps)]
public sealed partial class RoomMaker
{
	/// <summary>What the rooms of a kind of building are for.</summary>
	/// <param name="Main">The main room, which is larger when there is space.</param>
	/// <param name="Ground">The other rooms of the ground floor, one of each, the most important first.</param>
	/// <param name="More">What all further rooms of the ground floor are.</param>
	/// <param name="Upper">The rooms each upper floor has one of.</param>
	/// <param name="Above">What all further rooms of the upper floors are.</param>
	/// <param name="Below">What the rooms of the cellar are.</param>
	private sealed record Purpose(string Main, string[] Ground, string[] More, string[] Upper, string[] Above, string[] Below);

	private static readonly Dictionary<string, Purpose> Purposes = new()
	{
		["home"] = new("inside", ["kitchen", "bedroom", "bath"], ["bedroom", "inside"], ["bath"], ["bedroom"], ["cellar"]),
		["shop"] = new("shop", ["inside", "kitchen", "bedroom"], ["inside"], ["bath"], ["bedroom"], ["cellar"]),
		["inn"] = new("hall", ["kitchen", "bedroom", "bath"], ["bedroom"], ["bath"], ["bedroom"], ["cellar"]),
		["temple"] = new("temple", ["library", "inside", "kitchen"], ["inside", "bedroom"], ["library"], ["bedroom"], ["cellar"]),
		["library"] = new("library", ["inside"], ["library", "library", "inside"], ["inside"], ["library"], ["cellar", "library"]),
		["hall"] = new("hall", ["kitchen", "library", "bath", "inside"], ["inside", "bedroom"], ["bath", "library"], ["bedroom"], ["cellar"]),
		["barracks"] = new("barracks", ["kitchen", "bath", "hall", "prison"], ["barracks", "inside"], ["bath"], ["bedroom", "barracks"], ["prison", "cellar"]),
		["prison"] = new("barracks", ["kitchen", "bath"], ["prison"], ["barracks"], ["prison"], ["prison"]),
		["castle"] = new("hall", ["kitchen", "barracks", "temple", "smithy", "stable", "library"], ["barracks", "inside"], ["library", "bath"], ["bedroom"], ["prison", "cellar"]),
		["school"] = new("hall", ["office", "library", "laboratory", "bath", "dining"], ["classroom"], ["bath", "office"], ["classroom"], ["storage"]),
		["theatre"] = new("stage", ["lounge", "bath", "office", "storage"], ["lounge", "storage"], ["bath"], ["lounge", "office"], ["storage"]),
		["office"] = new("lounge", ["bath", "kitchen", "storage"], ["office"], ["bath", "kitchen"], ["office"], ["storage"]),
		["hospital"] = new("lounge", ["office", "bath", "laboratory", "kitchen", "storage"], ["ward"], ["bath", "office"], ["ward"], ["storage", "laboratory"]),
		["police"] = new("hall", ["office", "armoury", "bath", "prison", "kitchen"], ["office", "prison"], ["bath"], ["office"], ["prison", "storage"]),
		["restaurant"] = new("dining", ["kitchen", "bath", "storage", "office"], ["dining"], ["bath"], ["dining", "office"], ["storage"]),
		["nightclub"] = new("nightclub", ["lounge", "bath", "stage", "storage", "office"], ["lounge", "dining", "storage"], ["bath"], ["lounge", "office"], ["storage"]),
		["factory"] = new("factory", ["office", "bath", "storage", "reactor"], ["factory", "storage", "office"], ["bath"], ["office", "storage"], ["storage", "reactor"]),
		["laboratory"] = new("laboratory", ["office", "bath", "storage", "ward"], ["laboratory", "office"], ["bath"], ["laboratory", "office"], ["storage", "reactor"]),
		["apartments"] = new("lounge", ["storage", "office"], ["home"], ["bath"], ["home"], ["storage"]),
		["bunker"] = new("barracks", ["control", "kitchen", "bath", "ward", "armoury", "reactor"], ["storage", "barracks"], ["bath"], ["barracks"], ["storage", "reactor"]),
		["starship"] = new("control", ["airlock", "dining", "ward", "reactor", "armoury", "bath"], ["bedroom", "storage"], ["lounge", "bath"], ["bedroom"], ["storage", "reactor"]),
		["building"] = new("inside", ["kitchen", "bath"], ["inside"], ["bath"], ["inside"], ["cellar"]),
	};

	/// <summary>The kinds of building that can be made.</summary>
	public static IReadOnlyList<string> BuildingTypes { get; } = [.. Purposes.Keys];

	/// <summary>How far from the front door each kind of room prefers to be: 0 beside it, 1 the furthest.</summary>
	private static double Depth(string type) => type switch
	{
		"shop" or "hall" or "temple" or "stable" or "airlock" or "lounge" => 0,
		"barracks" or "smithy" or "dining" => 0.2,
		"inside" or "library" or "office" => 0.4,
		"kitchen" or "ward" => 0.5,
		"bath" => 0.7,
		_ => 1,
	};

	/// <summary>One floor while it is made. Cells are counted from the front of the building.</summary>
	/// <param name="Halls">The cells of its corridors.</param>
	/// <param name="Rooms">The cells of each room.</param>
	/// <param name="Start">The cell of the front door, or of the stairs on other floors.</param>
	private sealed record Floor(int Level, HashSet<(int X, int Y)> Halls, List<List<(int X, int Y)>> Rooms, (int X, int Y) Start);

	/// <summary>Which side of the area the front of the building is on, as a step out of the front door.</summary>
	private (int X, int Y) _front;

	/// <summary>How many cells wide the front of the building is, and how many cells deep it is behind that.</summary>
	private (int Wide, int Deep) _size;

	private MadeRooms Building()
	{
		var purpose = Purposes.GetValueOrDefault(_recipe.Building, Purposes["building"]);
		var (door, outside) = FrontDoor();
		var plan = Footprint(door);
		if (!plan.Contains((door, 0)) || !Free(Cell((door, 0)), _level)) return MadeRooms.None;
		var halls = Corridors(plan, door);
		// Every floor has its stairs in the same cell.
		(int X, int Y) stairs = halls.Where(at => at.X == door).OrderBy(at => at.Y).Skip(1).FirstOrDefault((door, 0));

		var ground = Lay(plan, halls, (door, 0), _level, purpose, true);
		if (!ground.Halls.Contains(stairs)) stairs = (door, 0);
		var floors = new List<Floor> { ground };
		// The upper floors and the cellar have a room over or under the front door.
		HashSet<(int X, int Y)> inner = [.. halls.Where(at => at.Y >= stairs.Y)];
		for (var up = 1; up < _recipe.Storeys && Free(Cell(stairs), _level + up); up++)
			floors.Add(Lay(plan, inner, stairs, _level + up, purpose, false));
		if (_recipe.Cellar && Free(Cell(stairs), _level - 1)) floors.Add(Cellar(Lay(plan, inner, stairs, _level - 1, purpose, false)));

		var (rooms, ways) = (new List<MadeRoom>(), new List<MadeWay>());
		var at = new Dictionary<(int X, int Y, int Level), int>();
		foreach (var floor in floors)
		{
			foreach (var hall in floor.Halls.OrderBy(hall => hall.Y).ThenBy(hall => hall.X))
			{
				var part = hall == stairs && floors.Count > 1 ? MadeRoomPart.Stairs : floor.Level == _level && hall == (door, 0) ? MadeRoomPart.Entrance : MadeRoomPart.Corridor;
				Put([hall], part, "corridor", floor.Level);
			}

			var types = Types(floor, purpose);
			for (var i = 0; i < floor.Rooms.Count; i++) Put(floor.Rooms[i], MadeRoomPart.Room, types[i], floor.Level);
			Join(floor);
		}

		foreach (var floor in floors.Where(floor => floor.Level != _level))
			ways.Add(new(Room(stairs, floor.Level - Math.Sign(floor.Level - _level)), Room(stairs, floor.Level), 0, 0, Math.Sign(floor.Level - _level)));
		var joins = outside is var (x, y) ? [new(Room((door, 0), _level), x, y)] : SideDoor(rooms);
		return Order(rooms, ways, joins, Room((door, 0), _level));

		int Room((int X, int Y) cell, int level) => at[(cell.X, cell.Y, level)];

		void Put(List<(int X, int Y)> cells, MadeRoomPart part, string type, int level)
		{
			foreach (var cell in cells) at[(cell.X, cell.Y, level)] = rooms.Count;
			var real = cells.Select(Cell).ToList();
			var (left, bottom) = (real.Min(cell => cell.X), real.Min(cell => cell.Y));
			rooms.Add(new(left, bottom, level, part, type) { Width = real.Max(cell => cell.X) - left + 1, Height = real.Max(cell => cell.Y) - bottom + 1 });
		}

		void Join(Floor floor)
		{
			foreach (var (from, to) in Doors(floor))
			{
				var ((x, y), (toX, toY)) = (Cell(from), Cell(to));
				ways.Add(new(Room(from, floor.Level), Room(to, floor.Level), toX - x, toY - y, 0));
			}
		}
	}

	/// <summary>
	/// Decides where the front is, and gives the column of the front door and the room outside it. The front faces a street beside the area when
	/// there is one, else another room, else south.
	/// </summary>
	private (int Door, (int X, int Y)? Outside) FrontDoor()
	{
		foreach (var street in new[] { true, false })
			foreach (var front in Steps)
			{
				Face(front);
				var middle = _size.Wide / 2;
				var found = Enumerable.Range(0, _size.Wide).Where(door => Free(Cell((door, 0)), _level) && Outside(door) is { Joinable: true } room && (room.Street || !street))
					.OrderBy(door => Math.Abs(door - middle)).Cast<int?>().FirstOrDefault();
				if (found is { } door && Cell((door, -1)) is var beside) return (door, beside);
			}

		Face((0, -1));
		var free = Enumerable.Range(0, _size.Wide).Where(door => Free(Cell((door, 0)), _level)).ToList();
		var wanted = _size.Wide / 2 - (_size.Wide % 2 == 0 && Chance(0, 0, Door) < 0.5 ? 1 : 0);
		return (free.Count == 0 ? wanted : free.MinBy(door => (Math.Abs(door - wanted), door)), null);

		RoomThere Outside(int door) => Cell((door, -1)) is var (x, y) ? _there.GetValueOrDefault((x, y, _level)) : default;
	}

	/// <summary>
	/// The way in when no room is outside the front but some stand within the area: from the first of them beside a corridor, else beside any
	/// other room of the ground floor. A street comes before other rooms.
	/// </summary>
	private List<MadeJoin> SideDoor(List<MadeRoom> rooms) =>
		[.. (from room in rooms.Index()
			 where room.Item.Level == _level
			 from x in Enumerable.Range(room.Item.X, room.Item.Width)
			 from y in Enumerable.Range(room.Item.Y, room.Item.Height)
			 from to in Beside((x, y))
			 let there = _there.GetValueOrDefault((to.X, to.Y, _level))
			 where there.Joinable
			 orderby there.Street descending, room.Item.Part == MadeRoomPart.Room, room.Index
			 select new MadeJoin(room.Index, to.X, to.Y)).Take(1)];

	private void Face((int X, int Y) front) => (_front, _size) = (front, front.X == 0 ? (_width, _height) : (_height, _width));

	/// <summary>The cell of the map that a cell of the building is on.</summary>
	private (int X, int Y) Cell((int X, int Y) at) => _front switch
	{
		(0, 1) => (_x + _width - 1 - at.X, _y + _height - 1 - at.Y),
		(1, 0) => (_x + _width - 1 - at.Y, _y + at.X),
		(-1, 0) => (_x + at.Y, _y + _height - 1 - at.X),
		_ => (_x + at.X, _y + at.Y),
	};

	/// <summary>The cells of the building: the whole area, or for some larger ones without one of the corners at the back.</summary>
	private HashSet<(int X, int Y)> Footprint(int door)
	{
		var (wide, deep) = _size;
		var cells = (from y in Enumerable.Range(0, deep) from x in Enumerable.Range(0, wide) select (X: x, Y: y)).ToHashSet();
		var chance = Chance(0, 0, Notch);
		if (wide < 5 || deep < 5 || chance > 0.6) return cells;
		var (across, back) = (wide / 3, deep / 3);
		var left = chance < 0.3;
		cells.RemoveWhere(at => at.Y >= deep - back && (left ? at.X < across && at.X < door : at.X >= wide - across && at.X > door));
		return cells;
	}

	/// <summary>
	/// The corridors: one across the building behind its front rooms, more behind that in a deep one, and one from the front door that joins them.
	/// A narrow building has only the one from the front door, and a very small one has none.
	/// </summary>
	private HashSet<(int X, int Y)> Corridors(HashSet<(int X, int Y)> plan, int door)
	{
		var (wide, deep) = _size;
		var halls = new HashSet<(int X, int Y)>();
		if (wide * deep <= 6 || wide == 1) return halls;
		if (deep <= 2) return [.. plan.Where(at => at.Y == 0)];
		if (wide <= 3) return [.. plan.Where(at => at.X == door && at.Y < deep - 1)];
		for (var y = 1; y < deep; y += 3)
		{
			var row = y == deep - 1 ? y - 1 : y;
			halls.UnionWith(plan.Where(at => at.Y == row || at.X == door && at.Y <= row));
		}

		return halls;
	}

	/// <summary>Divides the free cells of a floor into corridors and rooms, and leaves out what cannot be reached from <paramref name="start"/>.</summary>
	private Floor Lay(HashSet<(int X, int Y)> plan, HashSet<(int X, int Y)> halls, (int X, int Y) start, int level, Purpose purpose, bool ground)
	{
		var free = plan.Where(at => Free(Cell(at), level)).ToHashSet();
		free.IntersectWith(Reach(start, free).Keys);
		HashSet<(int X, int Y)> open = halls.Contains(start) ? [.. Reach(start, halls.Intersect(free).ToHashSet()).Keys] : [];
		var left = free.Except(open).ToHashSet();
		var rooms = new List<List<(int X, int Y)>>();
		if (ground && purpose.Main != "inside" && _recipe.LargeRooms && LargeRoom(left, open) is { } large)
		{
			rooms.Add(large);
			left.ExceptWith(large);
		}

		rooms.AddRange(left.OrderBy(at => at.Y).ThenBy(at => at.X).Select(at => (List<(int X, int Y)>)[at]));
		return new(level, open, rooms, start);
	}

	/// <summary>A space of two by two cells beside a corridor for the main room, or of two cells in a smaller building; null when there is none.</summary>
	private List<(int X, int Y)>? LargeRoom(HashSet<(int X, int Y)> left, HashSet<(int X, int Y)> halls)
	{
		if (halls.Count == 0 || left.Count < 6) return null;
		foreach (var (wide, deep) in left.Count >= 9 ? new[] { (2, 2), (2, 1) } : [(2, 1)])
		{
			var spaces = left.Select(at => (List<(int X, int Y)>)[.. from y in Enumerable.Range(at.Y, deep) from x in Enumerable.Range(at.X, wide) select (x, y)])
				.Where(space => space.All(left.Contains) && space.SelectMany(Beside).Any(halls.Contains)).ToList();
			if (spaces.Count > 0) return spaces.MinBy(space => (space[0].Y + Chance(space[0].X, space[0].Y, Large) * 3, space[0].Y, space[0].X));
		}

		return null;
	}

	/// <summary>The part of a floor nearest the stairs: about a third of its rooms, at least two.</summary>
	private static Floor Cellar(Floor floor)
	{
		var steps = Reach(floor.Start, floor.Halls.Concat(floor.Rooms.SelectMany(room => room)).ToHashSet());
		var rooms = floor.Rooms.Where(room => room[0] != floor.Start).OrderBy(room => steps[room[0]]).ThenBy(room => room[0].Y).ThenBy(room => room[0].X)
			.Take(Math.Max(2, floor.Rooms.Count / 3)).ToList();
		// A corridor is kept as far as the last of those rooms.
		var furthest = rooms.Count == 0 ? 0 : rooms.Max(room => steps[room[0]]);
		HashSet<(int X, int Y)> halls = [.. floor.Halls.Where(at => at == floor.Start || steps[at] < furthest && rooms.Any(room => steps[room[0]] > steps[at] && Beside(at).Contains(room[0])))];
		halls = [.. Reach(floor.Start, floor.Halls.Where(at => steps[at] <= halls.Max(hall => steps[hall])).ToHashSet()).Keys];
		return floor with { Halls = floor.Halls.Count == 0 ? [] : halls, Rooms = [.. floor.Rooms.Where(room => room[0] == floor.Start), .. rooms] };
	}

	/// <summary>What each room of a floor is for, in the order of its rooms.</summary>
	private string[] Types(Floor floor, Purpose purpose)
	{
		var ground = floor.Level == _level;
		var (one, more) = floor.Level < _level ? ([], purpose.Below) : ground ? (purpose.Ground, purpose.More) : (purpose.Upper, purpose.Above);
		var types = new string[floor.Rooms.Count];
		var left = Enumerable.Range(0, types.Length).ToHashSet();
		if (left.Count == 0) return types;
		// An upper floor of one or two rooms is for what most of its rooms would be.
		if (!ground && left.Count < 3) one = [];
		if (ground)
		{
			// The main room is the large one, else the one nearest the front door.
			var main = left.MinBy(room => (-floor.Rooms[room].Count, Far(room), room));
			types[main] = purpose.Main;
			left.Remove(main);
		}

		var furthest = Math.Max(1, Enumerable.Range(0, types.Length).Max(Far));
		foreach (var type in one)
		{
			if (left.Count == 0) return types;
			var room = left.MinBy(room => (Math.Abs(Far(room) / (double)furthest - Depth(type)) + Chance(floor.Rooms[room][0].X, floor.Rooms[room][0].Y, Use + floor.Level * 16) * 0.35, room));
			types[room] = type;
			left.Remove(room);
		}

		foreach (var room in left) types[room] = more[(int)(Chance(floor.Rooms[room][0].X, floor.Rooms[room][0].Y, Fill + floor.Level * 16) * more.Length)];
		return types;

		int Far(int room) => floor.Rooms[room].Min(at => Math.Abs(at.X - floor.Start.X) + Math.Abs(at.Y - floor.Start.Y));
	}

	/// <summary>
	/// The cells to join. Cells of a corridor are all joined. Each room has one door to a corridor, or to another room when no corridor is beside it.
	/// </summary>
	private List<((int X, int Y) From, (int X, int Y) To)> Doors(Floor floor)
	{
		var doors = new List<((int X, int Y) From, (int X, int Y) To)>();
		foreach (var at in floor.Halls)
			foreach (var to in new[] { (at.X + 1, at.Y), (at.X, at.Y + 1) })
				if (floor.Halls.Contains(to)) doors.Add((at, to));

		var reached = floor.Halls.ToHashSet();
		var left = floor.Rooms.ToList();
		if (floor.Halls.Count == 0 && left.Find(room => room.Contains(floor.Start)) is { } first)
		{
			reached.UnionWith(first);
			left.Remove(first);
		}

		while (left.Count > 0)
		{
			// Rooms beside what is joined already are joined in one pass, so that rooms open off each other as little as possible.
			var found = left.Select(room => (Room: room, Ways: (from to in room from at in Beside(to) where reached.Contains(at) select (At: at, To: to)).ToList()))
				.Where(room => room.Ways.Count > 0).ToList();
			if (found.Count == 0) break;
			foreach (var (room, ways) in found)
			{
				doors.Add(ways.MinBy(way => (Chance(way.At.X * 7 + way.To.X, way.At.Y * 7 + way.To.Y, Door), way.To.Y, way.To.X)));
				left.Remove(room);
			}

			foreach (var (room, _) in found) reached.UnionWith(room);
		}

		return doors;
	}
}
