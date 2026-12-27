using System.Globalization;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Changes to many rooms at once: digging and joining rooms along what a builder drew, and moving several together.</summary>
public sealed partial class MapPlan
{
	/// <summary>The most rooms one drag digs.</summary>
	public const int MostDug = 200;

	/// <summary>The names of the exits of the map as planned, and which rooms they join, kept up while many are added.</summary>
	private sealed class Ways
	{
		private readonly Dictionary<string, HashSet<string>> _names = new();
		private readonly HashSet<(string From, string To)> _joined = [];

		public Ways(MapDto map)
		{
			foreach (var exit in map.Exits) Add(exit.Source, exit.Destination, [exit.Name, .. exit.Aliases]);
		}

		public bool Joined(string from, string to) => _joined.Contains((from, to));

		public void Add(string from, string? to, IEnumerable<string> names)
		{
			if (!_names.TryGetValue(from, out var used)) _names[from] = used = new(StringComparer.OrdinalIgnoreCase);
			used.UnionWith(names);
			if (to is not null) _joined.Add((from, to));
		}

		/// <summary><paramref name="direction"/> when no exit of <paramref name="from"/> has any of its names, else a name after the room it leads to.</summary>
		public string Name(string from, string? direction, string toName)
		{
			var used = _names.GetValueOrDefault(from);
			if (direction is not null && (used is null || !direction.Split(';').Any(used.Contains))) return direction;
			var name = string.Concat(toName.Where(letter => !";,=[]%\\".Contains(letter))).Trim();
			if (ExitNameProblem(name) is not null) name = "Door";
			var numbered = name;
			for (var number = 2; used?.Contains(numbered) == true; number++) numbered = $"{name} {number}";
			return numbered;
		}
	}

	/// <summary>
	/// Digs a room on each free cell a builder drew over on level <paramref name="z"/> and joins them; rooms already there stay. Along a
	/// path each room is joined to the one before it. In a block each new room is joined to the rooms north, south, east and west of it in
	/// the block. When the cells hold no room that can be joined, the first room dug is joined to the nearest room beside it, if there is one.
	/// </summary>
	/// <param name="drawn">The map as planned.</param>
	/// <param name="cells">The cells in the order drawn; in a block, every cell of it.</param>
	/// <param name="pattern">What the rooms are called; see <see cref="NewNames"/>.</param>
	/// <param name="nearer">The room to join the first to when more than one is equally near.</param>
	/// <param name="oneWay">No exits lead back.</param>
	/// <returns>The keys of the new rooms, in the order they are numbered.</returns>
	public IReadOnlyList<string> DigCells(MapLayout drawn, int z, IReadOnlyList<(int X, int Y)> cells, bool block, string pattern, string? nearer = null, bool oneWay = false)
	{
		var rooms = RoomCells(drawn, z);
		var free = cells.Distinct().Where(cell => !rooms.ContainsKey(cell)).Take(MostDug).ToList();
		var ways = new Ways(drawn.Map);
		if (free.Count == 0)
		{
			if (!block) JoinAlong(cells);
			return [];
		}
		// Rows from the top, as the rooms of a block are read.
		if (block) free = [.. free.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X)];
		var names = free.Zip(NewNames(pattern, free.Count, drawn.Map.Rooms.Select(room => room.Name))).ToDictionary(named => named.First, named => named.Second);
		var dug = new Dictionary<(int X, int Y), string>();
		if (block) DigBlock();
		else DigPath();
		return [.. free.Where(dug.ContainsKey).Select(cell => dug[cell])];

		void DigPath()
		{
			(string Id, (int X, int Y) At)? last = null;
			foreach (var cell in cells)
			{
				if (rooms.TryGetValue(cell, out var room))
				{
					if (!room.Room.Editable) last = null;
					else
					{
						if (last is { } before && before.Id != room.Room.Id) Link(before.Id, room.Room.Id, Direction(before.At, cell));
						last = (room.Room.Id, cell);
					}
				}
				else if (dug.TryGetValue(cell, out var again))
				{
					if (last is { } before && before.Id != again) Link(before.Id, again, Direction(before.At, cell));
					last = (again, cell);
				}
				else if (names.ContainsKey(cell))
				{
					last = (DigFrom(cell, last ?? (dug.Count == 0 ? Beside(cell) : null)), cell);
				}
			}
		}

		void DigBlock()
		{
			var inside = free.ToHashSet();
			var held = cells.Where(cell => rooms.TryGetValue(cell, out var room) && room.Room.Editable).ToHashSet();
			var next = new Queue<((int X, int Y) At, (string Id, (int X, int Y) At)? From)>();
			foreach (var cell in held) Reach(cell, rooms[cell].Room.Id);
			if (next.Count == 0)
			{
				var way = free.Select(cell => (Cell: cell, Room: Beside(cell))).Where(way => way.Room is not null).OrderBy(way => Steps(way.Cell, way.Room!.Value.At)).FirstOrDefault();
				next.Enqueue((way.Room is null ? free[0] : way.Cell, way.Room));
			}
			while (true)
			{
				while (next.TryDequeue(out var step))
				{
					if (dug.ContainsKey(step.At)) continue;
					var key = DigFrom(step.At, step.From);
					Reach(step.At, key);
				}
				// Rooms of someone else may part the block in two.
				if (free.Where(cell => !dug.ContainsKey(cell)).Take(1).ToList() is not [var apart]) break;
				next.Enqueue((apart, null));
			}
			foreach (var (cell, key) in dug.ToList())
			{
				foreach (var beside in Around(cell))
				{
					var other = dug.GetValueOrDefault(beside) ?? (held.Contains(beside) ? rooms[beside].Room.Id : null);
					if (other is not null) Link(key, other, Direction(cell, beside));
				}
			}

			void Reach((int X, int Y) from, string id)
			{
				foreach (var beside in Around(from).Where(inside.Contains)) next.Enqueue((beside, (id, from)));
			}
		}

		string DigFrom((int X, int Y) cell, (string Id, (int X, int Y) At)? from)
		{
			var name = names[cell];
			if (from is not var (source, at))
				return dug[cell] = Dig(name, cell.X, cell.Y, z, null, "", null, Map.Map.Kind == MapKinds.Compass && drawn.Rooms.Count == 0 && dug.Count == 0 && (cell.X, cell.Y, z) == (0, 0, 0));
			var settled = dug.ContainsValue(source) || drawn.Rooms.TryGetValue(source, out var placed) && drawn.Spot(placed) == (at.X, at.Y, z);
			return dug[cell] = DigBeside(ways, name, (cell.X, cell.Y, z), source, Direction(at, cell), settled, oneWay);
		}

		void Link(string from, string to, (string To, string Back)? direction)
		{
			// A pair comes by from both of its rooms: one way stays one way.
			if (!oneWay || !ways.Joined(to, from)) LinkRooms(ways, from, to, direction, oneWay);
		}

		void JoinAlong(IReadOnlyList<(int X, int Y)> along)
		{
			var passed = along.Select(cell => rooms[cell].Room).Where(room => room.Editable).Select(room => room.Id).ToList();
			Connect(drawn, passed, oneWay);
		}

		(string Id, (int X, int Y) At)? Beside((int X, int Y) cell) => (
			from dx in new[] { -1, 0, 1 }
			from dy in new[] { -1, 0, 1 }
			where (dx, dy) != (0, 0)
			let at = (X: cell.X + dx, Y: cell.Y + dy)
			let room = rooms.GetValueOrDefault(at)
			where room is { Room.Editable: true }
			orderby Math.Abs(dx) + Math.Abs(dy), room.Room.Id == nearer ? 0 : 1
			select ((string, (int, int))?)(room.Room.Id, at)).FirstOrDefault();
	}

	/// <summary>
	/// Digs a room at a point of a picture, joined to <paramref name="from"/> when given, with each exit called after the room it leads to.
	/// Returns its key.
	/// </summary>
	public string DigAt(MapLayout drawn, double x, double y, string pattern, string? from, bool oneWay = false)
	{
		var name = NewNames(pattern, 1, drawn.Map.Rooms.Select(room => room.Name))[0];
		if (from is null) return Dig(name, x, y, 0, null, "", null);
		var to = new Ways(drawn.Map).Name(from, null, name);
		return Dig(name, x, y, 0, from, to, oneWay ? null : new Ways(drawn.Map with { Exits = [] }).Name("", null, Name(from)));
	}

	/// <summary>
	/// Joins each of <paramref name="rooms"/> to the next, both ways unless <paramref name="oneWay"/>. An exit is named for its direction when
	/// the rooms stand in line on the map and no other exit has that name, and otherwise after the room it leads to. Returns how many
	/// pairs got an exit: those joined already get none.
	/// </summary>
	public int Connect(MapLayout drawn, IReadOnlyList<string> rooms, bool oneWay = false)
	{
		var ways = new Ways(drawn.Map);
		return rooms.Zip(rooms.Skip(1)).Count(pair => pair.First != pair.Second && LinkRooms(ways, pair.First, pair.Second, DirectionBetween(drawn, pair.First, pair.Second), oneWay));
	}

	/// <summary>Joins each of <paramref name="rooms"/> to those of them right beside it to the north, south, east and west. Returns how many pairs got an exit.</summary>
	public int ConnectBeside(MapLayout drawn, IReadOnlySet<string> rooms, bool oneWay = false)
	{
		var ways = new Ways(drawn.Map);
		var joined = 0;
		foreach (var level in rooms.Where(drawn.Rooms.ContainsKey).Select(id => drawn.Rooms[id].Level).Distinct().ToList())
		{
			var cells = RoomCells(drawn, level).Where(cell => rooms.Contains(cell.Value.Room.Id) && cell.Value.Room.Editable).ToDictionary(cell => cell.Key, cell => cell.Value.Room.Id);
			var seen = new HashSet<(string, string)>();
			foreach (var (at, id) in cells.OrderByDescending(cell => cell.Key.Y).ThenBy(cell => cell.Key.X))
				foreach (var beside in new[] { (at.X + 1, at.Y), (at.X, at.Y - 1) })
					if (cells.GetValueOrDefault(beside) is { } other && other != id && seen.Add((id, other)) && LinkRooms(ways, id, other, Direction(at, beside), oneWay)) joined++;
		}
		return joined;
	}

	/// <summary>Digs a room joined to <paramref name="source"/>, with exits named for <paramref name="direction"/> where those names are free.</summary>
	/// <param name="street">The kind of street a tile set draws the exits as; null for the ordinary one.</param>
	/// <param name="settled">Whether <paramref name="source"/> is on the cell next to it, so that on a compass map the exit alone puts the room there.</param>
	private string DigBeside(Ways ways, string name, (int X, int Y, int Z) cell, string source, (string To, string Back)? direction, bool settled, bool oneWay, string? street = null)
	{
		var to = ways.Name(source, direction?.To, name);
		var back = oneWay ? null : direction?.Back ?? ways.Name("", null, Name(source));
		// A compass map puts a room where its exit leads: a stored place as well would hold it there when later rooms need the space.
		var key = Dig(name, cell.X, cell.Y, cell.Z, source, to, back, Map.Map.Kind == MapKinds.Compass && settled && to == direction?.To, street);
		ways.Add(source, key, to.Split(';'));
		if (back is not null) ways.Add(key, source, back.Split(';'));
		return key;
	}

	private bool LinkRooms(Ways ways, string from, string to, (string To, string Back)? direction, bool oneWay, string? street = null)
	{
		var (there, back) = (!ways.Joined(from, to), !oneWay && !ways.Joined(to, from));
		if (!there && !back) return false;
		var names = there ? ways.Name(from, direction?.To, Name(to)) : null;
		var returning = back ? ways.Name(to, direction?.Back, Name(from)) : null;
		if (names is not null) Join(from, to, names, returning, street: street);
		else Join(to, from, returning!, null, street: street);
		if (names is not null) ways.Add(from, to, names.Split(';'));
		if (returning is not null) ways.Add(to, from, returning.Split(';'));
		return true;
	}

	/// <summary>
	/// The names <paramref name="count"/> new rooms get: <paramref name="pattern"/> with a number in place of <c>#</c>, or after it when
	/// several rooms would have the same name. Numbers used by a room in <paramref name="taken"/> are passed over.
	/// </summary>
	public static IReadOnlyList<string> NewNames(string pattern, int count, IEnumerable<string> taken)
	{
		pattern = pattern.Trim();
		if (!pattern.Contains('#'))
		{
			if (count == 1) return [pattern];
			pattern += " #";
		}
		var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
		return [.. Enumerable.Range(1, count + used.Count).Select(number => pattern.Replace("#", number.ToString(CultureInfo.InvariantCulture))).Where(name => !used.Contains(name)).Take(count)];
	}

	/// <summary>
	/// Moves <paramref name="rooms"/> together, by cells and levels, or by pixels on a picture, where they stop together at its edge. False
	/// when another room is where one of them would go: then none moves. A room with no place yet is not moved.
	/// </summary>
	public bool MoveTogether(MapLayout drawn, IReadOnlySet<string> rooms, double dx, double dy, int dz = 0)
	{
		var moving = rooms.Where(drawn.Rooms.ContainsKey).Select(id => drawn.Rooms[id]).Where(room => room.Room.Editable && !room.Region && room.Placed).ToList();
		if (moving.Count == 0) return false;
		if (IsGraph)
		{
			if (drawn.Picture is var (width, height))
			{
				var spots = moving.Select(room => (Spot: drawn.Spot(room), Half: drawn.Extent(room))).ToList();
				(dx, dy) = (Within(dx, spots.Min(at => at.Spot.X - at.Half.Width / 2), spots.Max(at => at.Spot.X + at.Half.Width / 2), width),
					Within(dy, spots.Min(at => at.Spot.Y - at.Half.Height / 2), spots.Max(at => at.Spot.Y + at.Half.Height / 2), height));
			}
			(dx, dy) = (Math.Round(dx), Math.Round(dy));
		}
		else
		{
			// A chosen room that may not be moved stays, and is in the way like any other.
			var ids = moving.Select(room => room.Room.Id).ToHashSet();
			foreach (var level in moving.GroupBy(room => room.Level))
			{
				var others = RoomCells(drawn, level.Key + dz).Where(cell => !ids.Contains(cell.Value.Room.Id)).Select(cell => cell.Key).ToHashSet();
				if (level.SelectMany(Cells).Any(cell => others.Contains((cell.X + (int)dx, cell.Y + (int)dy)))) return false;
			}
		}
		if ((dx, dy, dz) == (0, 0, 0)) return false;
		if (Map.Map.Kind == MapKinds.Compass)
		{
			// The rooms left behind are placed by their exits: without a place of its own, one of them keeps the cell it is drawn on.
			var left = moving.SelectMany(room => Joined(drawn, room.Room.Id)).Where(other => !rooms.Contains(other.Room.Id)).DistinctBy(other => other.Room.Id).ToList();
			if (left.All(other => other.Room.Position is null) && left.Find(other => other.Room.Editable) is { } anchor)
			{
				var (keptX, keptY, keptZ) = drawn.Spot(anchor);
				Place(anchor.Room.Id, keptX, keptY, keptZ);
			}
		}
		foreach (var room in moving)
		{
			var (x, y, z) = drawn.Spot(room);
			Place(room.Room.Id, x + dx, y + dy, z + dz);
		}
		return true;

		static double Within(double by, double least, double most, double size) => most - least > size ? 0 : Math.Clamp(by, -least, size - most);
	}

	/// <summary>The rooms of level <paramref name="z"/> by the cells they cover.</summary>
	private static Dictionary<(int X, int Y), MapPlacement> RoomCells(MapLayout drawn, int z)
	{
		var cells = new Dictionary<(int X, int Y), MapPlacement>();
		foreach (var room in drawn.On(z).Where(room => !room.Region))
			foreach (var cell in Cells(room)) cells[cell] = room;
		return cells;
	}

	private static IEnumerable<(int X, int Y)> Cells(MapPlacement room)
	{
		var (left, bottom, right, top) = MapLayout.CellsIn(room.X + 1, room.Y + 1, room.X + room.Width - 1, room.Y + room.Height - 1);
		for (var y = bottom; y <= top; y++)
			for (var x = left; x <= right; x++) yield return (x, y);
	}

	private static (int X, int Y)[] Around((int X, int Y) cell) => [(cell.X - 1, cell.Y), (cell.X, cell.Y + 1), (cell.X + 1, cell.Y), (cell.X, cell.Y - 1)];

	private static int Steps((int X, int Y) from, (int X, int Y) to) => Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y);

	private static (string To, string Back)? Direction((int X, int Y) from, (int X, int Y) to) => DirectionNames(to.X - from.X, to.Y - from.Y, 0);

	/// <summary>The direction names between two rooms that stand in line, in a row, a column or a diagonal; null otherwise, and on a picture.</summary>
	private (string To, string Back)? DirectionBetween(MapLayout drawn, string from, string to)
	{
		if (IsGraph || !drawn.Rooms.TryGetValue(from, out var a) || !drawn.Rooms.TryGetValue(to, out var b) || !a.Placed || !b.Placed) return null;
		var (across, up) = (Gap(a.X, a.Width, b.X, b.Width), -Gap(a.Y, a.Height, b.Y, b.Height));
		return across == 0 || up == 0 || Math.Abs(across) == Math.Abs(up) ? DirectionNames(across, up, b.Level - a.Level) : null;

		static int Gap(double from, double size, double to, double toSize) => (int)Math.Round((to >= from + size - 1 ? to - from - size + MapLayout.Cell : to + toSize <= from + 1 ? to + toSize - from - MapLayout.Cell : 0) / MapLayout.Cell);
	}
}
