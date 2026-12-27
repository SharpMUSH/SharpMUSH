namespace SharpMUSH.Library.Maps;

public sealed partial class RoomMaker
{
	/// <summary>The most cells in one lane.</summary>
	private const int LongestLane = 4;

	private readonly HashSet<(int X, int Y)> _streets = [];

	/// <summary>The cells of the main streets that have bends.</summary>
	private readonly HashSet<(int X, int Y)> _bent = [];

	/// <summary>The cells of the streets that were added to reach a room outside.</summary>
	private readonly HashSet<(int X, int Y)> _led = [];

	/// <summary>The cells at the ends of streets where a town with walls can have a gate. No building opens on one.</summary>
	private readonly HashSet<(int X, int Y)> _ends = [];

	private MadeRooms Town()
	{
		var middle = (X: MainStreet(true), Y: MainStreet(false));
		Streets(middle);
		// A street that leads to water ends before the wall, where a harbour can stand.
		_streets.RemoveWhere(at => !Free(at, _level) || !Within(at) && ByWater(at));
		if (_streets.Count == 0) return MadeRooms.None;
		Thin();
		// Rooms that are there already may cut the streets apart. The largest part is kept.
		var parts = Parts(_streets);
		_streets.IntersectWith(parts.MaxBy(part => part.Count)!);
		LeadOut();
		var square = _streets.MinBy(at => (Math.Abs(at.X - middle.X) + Math.Abs(at.Y - middle.Y), at.Y, at.X));

		var main = _streets.Where(at => _bent.Count > 0 ? _bent.Contains(at) : at.X == middle.X || at.Y == middle.Y).ToHashSet();
		if (_recipe.Walls) _ends.UnionWith(_streets.Where(at => at != square && IsEnd(at) && (Joinable(at) || main.Contains(at) && !ByWater(at) && Beside(at).Any(to => !Free(to, _level)))));
		var buildings = Buildings(square, main, MostRooms - _streets.Count);
		var laid = _streets.ToHashSet();
		Prune(square, main, buildings.Select(building => building.At));
		var gates = _recipe.Walls ? Gates(square, laid, buildings.Select(building => Front(building.At)).ToHashSet()) : [];
		var alleys = _recipe.Alleys ? Alleys(square, main, gates) : [];

		var names = StreetNames(square);
		var rooms = new List<MadeRoom>();
		var index = new Dictionary<(int X, int Y), int>();
		foreach (var at in _streets.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			index[at] = rooms.Count;
			if (gates.Contains(at))
			{
				var before = Beside(at).First(_streets.Contains);
				rooms.Add(new(at.X, at.Y, _level, MadeRoomPart.Gate, GateType) { Street = names[at], Side = (at.X - before.X, at.Y - before.Y) });
				continue;
			}

			rooms.Add(new(at.X, at.Y, _level, at == square && _streets.Count >= 9 ? MadeRoomPart.Square : MadeRoomPart.Street, "city")
			{
				Street = names[at],
				Landmark = at == square && _recipe.Centre.Length > 0 ? _recipe.Centre : null,
			});
		}

		var ways = new List<MadeWay>();
		foreach (var (at, room) in index)
			foreach (var (east, north) in new[] { (1, 0), (0, 1) })
				if (index.TryGetValue((at.X + east, at.Y + north), out var other)) ways.Add(new(room, other, east, north, 0) { Street = Kind(at, (at.X + east, at.Y + north)) });

		foreach (var (at, building) in buildings)
		{
			var street = Front(at);
			ways.Add(new(index[street], rooms.Count, at.X - street.X, at.Y - street.Y, 0) { Street = alleys.Contains(street) ? "alley" : null });
			rooms.Add(new(at.X, at.Y, _level, MadeRoomPart.Room, building));
		}

		return Order(rooms, ways, TownJoins(index, square, gates), index[square]);

		// The kind of street between two cells beside each other.
		string? Kind((int X, int Y) one, (int X, int Y) other) =>
			alleys.Contains(one) || alleys.Contains(other) ? "alley" : _recipe.Avenues && main.Contains(one) && main.Contains(other) ? "avenue" : null;
	}

	/// <summary>The gates of a town with walls: the ends of the streets that lead out of it, and of each main street, with no building at them.</summary>
	/// <param name="laid">The streets as they were before those that lead to no building were taken away.</param>
	/// <param name="fronts">The street cells that buildings open on.</param>
	private HashSet<(int X, int Y)> Gates((int X, int Y) square, IReadOnlySet<(int X, int Y)> laid, IReadOnlySet<(int X, int Y)> fronts)
	{
		var gates = new HashSet<(int X, int Y)>();
		foreach (var end in _ends.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			// The cell nearest to the end that is still a street. When it is a corner or a building opens on it, the gate is one cell further out.
			var steps = Reach(end, laid);
			var near = steps.Keys.First(_streets.Contains);
			if (near != end && (!IsEnd(near) || near == square || fronts.Contains(near))) near = Beside(near).Where(steps.ContainsKey).MinBy(at => steps[at]);
			if (!IsEnd(near)) continue;
			_streets.Add(near);
			gates.Add(near);
		}

		return gates;
	}

	/// <summary>Whether a street ends at a cell of it, or a cell beside the streets touches only one of theirs.</summary>
	private bool IsEnd((int X, int Y) at) => Beside(at).Count(_streets.Contains) == 1;

	/// <summary>Whether a room that is there already, and can be joined, is beside a cell.</summary>
	private bool Joinable((int X, int Y) at) => Beside(at).Any(to => Joins(_there.GetValueOrDefault((to.X, to.Y, _level))));

	/// <summary>Whether the town can be joined to a room that is there already. A town with walls has no gate to the water.</summary>
	private bool Joins(RoomThere room) => room.Joinable && !(_recipe.Walls && room.Water);

	/// <summary>Whether a room of water is beside a cell.</summary>
	private bool ByWater((int X, int Y) at) => Beside(at).Any(to => _there.GetValueOrDefault((to.X, to.Y, _level)).Water);

	/// <summary>The cells of the side streets that end between the buildings. A main street is none, nor is a street that leads out of the town.</summary>
	private HashSet<(int X, int Y)> Alleys((int X, int Y) square, IReadOnlySet<(int X, int Y)> main, IReadOnlySet<(int X, int Y)> gates)
	{
		var (rest, alleys) = (_streets.ToHashSet(), new HashSet<(int X, int Y)>());
		while (rest.Where(at => at != square && !main.Contains(at) && !gates.Contains(at) && !_led.Contains(at) && !Joinable(at) && Beside(at).Count(rest.Contains) < 2).ToList() is { Count: > 0 } ends)
		{
			rest.ExceptWith(ends);
			alleys.UnionWith(ends);
		}

		return alleys;
	}

	/// <summary>
	/// The column of the main street that runs north, or the row of the one that runs east: in line with a street just outside the area when there
	/// is one, else near the middle.
	/// </summary>
	private int MainStreet(bool column)
	{
		var (from, size) = column ? (_x, _width) : (_y, _height);
		var middle = from + size / 2;
		var outside = Enumerable.Range(from + Edge, size - 2 * Edge)
			.Where(at => column ? Leads((at, _y - 1), (at, _y)) || Leads((at, _y + _height), (at, _y + _height - 1)) : Leads((_x - 1, at), (_x, at)) || Leads((_x + _width, at), (_x + _width - 1, at)))
			.OrderBy(at => Math.Abs(at - middle)).Cast<int?>().FirstOrDefault();
		return outside ?? Math.Clamp(size < 7 ? middle : middle + (int)(Chance(column ? 0 : 1, 0, Middle) * 3) - 1, from + 1, from + size - 2);

		bool Leads((int X, int Y) from, (int X, int Y) into) => Free(into, _level) && _there.TryGetValue((from.X, from.Y, _level), out var room) && room is { Street: true, Joinable: true };
	}

	private void Streets((int X, int Y) middle)
	{
		switch (_recipe.Shape)
		{
			case TownShapes.Grid:
				// Streets three rows apart leave two rows of buildings between them, each beside a street.
				for (var y = middle.Y - (middle.Y - _y) / 3 * 3; y < _y + _height; y += 3) Straight(false, y, y != middle.Y);
				var block = 4 + (int)(Chance(2, 0, Middle) * 2);
				for (var x = middle.X - (middle.X - _x) / block * block; x < _x + _width; x += block) Straight(true, x, x != middle.X);
				return;
			case TownShapes.Winding:
				Bent(true, middle.X);
				Bent(false, middle.Y);
				break;
			default:
				Straight(true, middle.X);
				Straight(false, middle.Y);
				if (_recipe.Shape == TownShapes.Ring && Math.Min(_width, _height) - 2 * Edge >= 7) Ring(middle);
				break;
		}

		_streets.RemoveWhere(at => !Free(at, _level));
		Lanes();
	}

	/// <param name="side">Whether it is a side street, which does not go through the wall of a town.</param>
	private void Straight(bool column, int at, bool side = false)
	{
		var cells = column ? Enumerable.Range(_y, _height).Select(y => (X: at, Y: y)) : Enumerable.Range(_x, _width).Select(x => (X: x, Y: at));
		_streets.UnionWith(cells.Where(cell => !side || Within(cell)));
	}

	/// <summary>A street from one edge of the area to the other that moves a cell to the side now and then.</summary>
	private void Bent(bool column, int start)
	{
		var (from, length, least, most) = column ? (_y, _height, _x + 1, _x + _width - 2) : (_x, _width, _y + 1, _y + _height - 2);
		var (at, since) = (start, 0);
		for (var along = from; along < from + length; along++)
		{
			Add(along, at);
			var chance = Chance(along, column ? 0 : 1, Bend);
			if (++since < 2 || chance > 0.5 || along >= from + length - 2) continue;
			var to = Math.Clamp(at + (chance < 0.25 ? 1 : -1), least, most);
			if (to == at) continue;
			(at, since) = (to, 0);
			Add(along, at);
		}

		void Add(int along, int across)
		{
			var at = column ? (across, along) : (along, across);
			_streets.Add(at);
			_bent.Add(at);
		}
	}

	/// <summary>A street around the middle, halfway to the edges of the area.</summary>
	private void Ring((int X, int Y) middle)
	{
		var (left, right) = (Half(middle.X, _x + Edge), Half(middle.X, _x + _width - 1 - Edge));
		var (bottom, top) = (Half(middle.Y, _y + Edge), Half(middle.Y, _y + _height - 1 - Edge));
		for (var x = left; x <= right; x++) _streets.UnionWith([(x, bottom), (x, top)]);
		for (var y = bottom; y <= top; y++) _streets.UnionWith([(left, y), (right, y)]);

		// At least one cell lies between the ring and the main street.
		static int Half(int middle, int edge) => middle + Math.Sign(edge - middle) * Math.Max(2, Math.Abs(edge - middle) * 2 / 3);
	}

	/// <summary>
	/// Adds lanes until every cell is beside a street, or no lane would add at least two cells to build on. Each time the lane is added that gives
	/// the most of them for its length.
	/// </summary>
	private void Lanes()
	{
		while (true)
		{
			var beside = _streets.SelectMany(Beside).Concat(_streets).ToHashSet();
			var (best, worth) = ((List<(int X, int Y)>?)null, 0d);
			foreach (var start in _streets.OrderBy(at => at.Y).ThenBy(at => at.X))
				foreach (var step in Steps)
				{
					var lane = new List<(int X, int Y)>();
					var at = (X: start.X + step.X, Y: start.Y + step.Y);
					while (lane.Count < LongestLane && Free(at, _level) && Within(at) && !_streets.Contains(at) && Beside(at).Count(_streets.Contains) == (lane.Count == 0 ? 1 : 0))
					{
						lane.Add(at);
						var added = lane.SelectMany(Beside).Where(cell => Free(cell, _level) && Within(cell) && !beside.Contains(cell)).Distinct().Except(lane).Count();
						var value = added - lane.Count * 0.7 + Chance(at.X, at.Y, Lane) * 1.2;
						if (added >= 2 && value > worth) (best, worth) = ([.. lane], value);
						at = (at.X + step.X, at.Y + step.Y);
					}
				}

			if (best is null) return;
			_streets.UnionWith(best);
		}
	}

	/// <summary>Adds the shortest lane to a room beside the free cells that can be joined, when no street is beside one: to a street if there is any.
	/// In a town with walls the lane goes through the place of the wall only with its last cell, which can be a gate.</summary>
	private void LeadOut()
	{
		foreach (var street in new[] { true, false })
		{
			if (_streets.Any(at => Leads(at) && (!_recipe.Walls || IsEnd(at)))) return;
			var from = _streets.ToDictionary(at => at, at => at);
			var next = new Queue<(int X, int Y)>(_streets.OrderBy(at => at.Y).ThenBy(at => at.X));
			while (next.TryDequeue(out var at))
			{
				if (!_streets.Contains(at) && Leads(at) && (!_recipe.Walls || Beside(at).All(to => to == from[at] || !_streets.Contains(to))))
				{
					for (; !_streets.Contains(at); at = from[at])
					{
						_streets.Add(at);
						_led.Add(at);
					}

					return;
				}

				if (!Within(at)) continue;
				foreach (var to in Beside(at).Where(to => Free(to, _level)))
					if (from.TryAdd(to, at)) next.Enqueue(to);
			}

			bool Leads((int X, int Y) at) => Beside(at).Any(to => _there.GetValueOrDefault((to.X, to.Y, _level)) is var room && Joins(room) && (room.Street || !street));
		}
	}

	/// <summary>Takes a cell out of each square of four street cells, where the streets stay joined without it.</summary>
	private void Thin()
	{
		foreach (var (x, y) in _streets.OrderBy(at => at.Y).ThenBy(at => at.X).ToList())
		{
			(int X, int Y)[] four = [(x, y), (x + 1, y), (x, y + 1), (x + 1, y + 1)];
			if (!four.All(_streets.Contains)) continue;
			var parts = Parts(_streets).Count;
			foreach (var at in four)
			{
				_streets.Remove(at);
				if (Parts(_streets).Count == parts) break;
				_streets.Add(at);
			}
		}
	}

	private static List<HashSet<(int X, int Y)>> Parts(IReadOnlySet<(int X, int Y)> cells)
	{
		var (parts, seen) = (new List<HashSet<(int X, int Y)>>(), new HashSet<(int X, int Y)>());
		foreach (var at in cells.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			if (seen.Contains(at)) continue;
			var part = Reach(at, cells).Keys.ToHashSet();
			seen.UnionWith(part);
			parts.Add(part);
		}

		return parts;
	}

	/// <summary>
	/// The number of the street each street cell is part of. A street is a straight row of cells, and goes on around a corner where nothing else
	/// joins it. Those that cross at the square come first, and longer ones before shorter ones.
	/// </summary>
	private Dictionary<(int X, int Y), int> StreetNames((int X, int Y) square)
	{
		var rows = _streets.Where(at => !_streets.Contains((at.X - 1, at.Y))).Select(at => Row(at, 1, 0))
			.Concat(_streets.Where(at => !_streets.Contains((at.X, at.Y - 1))).Select(at => Row(at, 0, 1)))
			.OrderByDescending(row => row.Count).ThenBy(row => row[0].Y).ThenBy(row => row[0].X).ToList();
		var street = new Dictionary<(int X, int Y), int>();
		var number = 0;
		foreach (var row in rows)
		{
			if (row.All(street.ContainsKey)) continue;
			foreach (var at in row) street.TryAdd(at, number);
			number++;
		}

		foreach (var corner in _streets.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			if (Beside(corner).Where(_streets.Contains).ToList() is not [var one, var other] || one.X == other.X || one.Y == other.Y) continue;
			var (keep, drop) = (Math.Min(street[one], street[other]), Math.Max(street[one], street[other]));
			foreach (var at in street.Where(entry => entry.Value == drop || entry.Key == corner).Select(entry => entry.Key).ToList()) street[at] = keep;
		}

		var main = Beside(square).Append(square).Where(street.ContainsKey).Select(at => street[at]).ToHashSet();
		var order = street.Values.CountBy(value => value).OrderByDescending(entry => main.Contains(entry.Key)).ThenByDescending(entry => entry.Value).ThenBy(entry => entry.Key).Select((entry, place) => (entry.Key, place)).ToDictionary();
		return street.ToDictionary(entry => entry.Key, entry => order[entry.Value]);

		List<(int X, int Y)> Row((int X, int Y) at, int east, int north)
		{
			var row = new List<(int X, int Y)>();
			for (; _streets.Contains(at); at = (at.X + east, at.Y + north)) row.Add(at);
			return row;
		}
	}

	/// <summary>
	/// Joins each street that runs up to a street outside. When none does, one street is joined to a room of any other kind that is beside it.
	/// A town with walls is joined at its gates only: every room that is reached without a gate is inside the wall.
	/// </summary>
	private List<MadeJoin> TownJoins(Dictionary<(int X, int Y), int> index, (int X, int Y) square, IReadOnlySet<(int X, int Y)> gates)
	{
		var pairs = (from at in _recipe.Walls ? gates.AsEnumerable() : index.Keys
								 from to in Beside(at)
								 let room = _there.GetValueOrDefault((to.X, to.Y, _level))
								 where Joins(room)
								 let straight = _streets.Contains((2 * at.X - to.X, 2 * at.Y - to.Y))
								 orderby Math.Abs(at.X - square.X) + Math.Abs(at.Y - square.Y), at.Y, at.X
								 select (Join: new MadeJoin(index[at], to.X, to.Y), room.Street, Straight: straight)).ToList();
		var streets = pairs.Where(pair => pair is { Street: true, Straight: true }).Select(pair => pair.Join).ToList();
		return streets.Count > 0 ? streets : [.. pairs.OrderByDescending(pair => pair.Street).Take(1).Select(pair => pair.Join)];
	}
}
