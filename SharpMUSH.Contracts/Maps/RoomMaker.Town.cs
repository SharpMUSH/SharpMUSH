namespace SharpMUSH.Library.Maps;

public sealed partial class RoomMaker
{
	/// <summary>The most cells in one lane.</summary>
	private const int LongestLane = 4;

	private readonly HashSet<(int X, int Y)> _streets = [];

	/// <summary>How far from the square each special building prefers to be: 0 beside it, 1 at the edge of the town.</summary>
	private static double Ideal(string building) => building switch
	{
		"hall" => 0,
		"temple" => 0.15,
		"inn" or "shop" => 0.2,
		"library" => 0.35,
		"smithy" => 0.6,
		"stable" => 0.7,
		"tower" => 0.8,
		"barracks" => 0.85,
		_ => 1,
	};

	private MadeRooms Town()
	{
		var middle = (X: MainStreet(true), Y: MainStreet(false));
		Streets(middle);
		_streets.RemoveWhere(at => !Free(at, _level));
		if (_streets.Count == 0) return MadeRooms.None;
		Thin();
		// Rooms that are there already may cut the streets apart. The largest part is kept.
		var parts = Parts(_streets);
		_streets.IntersectWith(parts.MaxBy(part => part.Count)!);
		LeadOut();
		var square = _streets.MinBy(at => (Math.Abs(at.X - middle.X) + Math.Abs(at.Y - middle.Y), at.Y, at.X));

		var names = StreetNames(square);
		var rooms = new List<MadeRoom>();
		var index = new Dictionary<(int X, int Y), int>();
		foreach (var at in _streets.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			index[at] = rooms.Count;
			rooms.Add(new(at.X, at.Y, _level, at == square && _streets.Count >= 9 ? MadeRoomPart.Square : MadeRoomPart.Street, "city") { Street = names[at] });
		}

		var ways = new List<MadeWay>();
		foreach (var (at, room) in index)
			foreach (var (east, north) in new[] { (1, 0), (0, 1) })
				if (index.TryGetValue((at.X + east, at.Y + north), out var other)) ways.Add(new(room, other, east, north, 0));

		foreach (var (at, building) in Buildings(square, MostRooms - rooms.Count))
		{
			// The front of a building is on the south side of its picture, so it opens on a street south of it when there is one.
			var street = Beside(at).First(_streets.Contains);
			ways.Add(new(index[street], rooms.Count, at.X - street.X, at.Y - street.Y, 0));
			rooms.Add(new(at.X, at.Y, _level, MadeRoomPart.Room, building));
		}

		return Order(rooms, ways, TownJoins(index, square), index[square]);
	}

	/// <summary>
	/// The column of the main street that runs north, or the row of the one that runs east: in line with a street just outside the area when there
	/// is one, else near the middle.
	/// </summary>
	private int MainStreet(bool column)
	{
		var (from, size) = column ? (_x, _width) : (_y, _height);
		var middle = from + size / 2;
		var outside = Enumerable.Range(from, size)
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
				for (var y = middle.Y - (middle.Y - _y) / 3 * 3; y < _y + _height; y += 3) Straight(false, y);
				var block = 4 + (int)(Chance(2, 0, Middle) * 2);
				for (var x = middle.X - (middle.X - _x) / block * block; x < _x + _width; x += block) Straight(true, x);
				return;
			case TownShapes.Winding:
				Bent(true, middle.X);
				Bent(false, middle.Y);
				break;
			default:
				Straight(true, middle.X);
				Straight(false, middle.Y);
				if (_recipe.Shape == TownShapes.Ring && _width >= 7 && _height >= 7) Ring(middle);
				break;
		}

		_streets.RemoveWhere(at => !Free(at, _level));
		Lanes();
	}

	private void Straight(bool column, int at)
	{
		if (column) _streets.UnionWith(Enumerable.Range(_y, _height).Select(y => (at, y)));
		else _streets.UnionWith(Enumerable.Range(_x, _width).Select(x => (x, at)));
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

		void Add(int along, int across) => _streets.Add(column ? (across, along) : (along, across));
	}

	/// <summary>A street around the middle, halfway to the edges of the area.</summary>
	private void Ring((int X, int Y) middle)
	{
		var (left, right) = (Half(middle.X, _x), Half(middle.X, _x + _width - 1));
		var (bottom, top) = (Half(middle.Y, _y), Half(middle.Y, _y + _height - 1));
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
					while (lane.Count < LongestLane && Free(at, _level) && !_streets.Contains(at) && Beside(at).Count(_streets.Contains) == (lane.Count == 0 ? 1 : 0))
					{
						lane.Add(at);
						var added = lane.SelectMany(Beside).Where(cell => Free(cell, _level) && !beside.Contains(cell)).Distinct().Except(lane).Count();
						var value = added - lane.Count * 0.7 + Chance(at.X, at.Y, Lane) * 1.2;
						if (added >= 2 && value > worth) (best, worth) = ([.. lane], value);
						at = (at.X + step.X, at.Y + step.Y);
					}
				}

			if (best is null) return;
			_streets.UnionWith(best);
		}
	}

	/// <summary>Adds the shortest lane to a room beside the free cells that can be joined, when no street is beside one: to a street if there is any.</summary>
	private void LeadOut()
	{
		foreach (var street in new[] { true, false })
		{
			if (_streets.Any(Leads)) return;
			var from = _streets.ToDictionary(at => at, at => at);
			var next = new Queue<(int X, int Y)>(_streets.OrderBy(at => at.Y).ThenBy(at => at.X));
			while (next.TryDequeue(out var at))
			{
				if (Leads(at))
				{
					for (; !_streets.Contains(at); at = from[at]) _streets.Add(at);
					return;
				}

				foreach (var to in Beside(at).Where(to => Free(to, _level)))
					if (from.TryAdd(to, at)) next.Enqueue(to);
			}

			bool Leads((int X, int Y) at) => Beside(at).Any(to => _there.GetValueOrDefault((to.X, to.Y, _level)) is { Joinable: true } room && (room.Street || !street));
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

	/// <summary>The buildings of the town and the cell of each: the special ones first, then shops, then homes.</summary>
	private IEnumerable<((int X, int Y) At, string Building)> Buildings((int X, int Y) square, int most)
	{
		var steps = Reach(square, _streets);
		var furthest = Math.Max(1, steps.Values.Max());
		var plots = _streets.SelectMany(Beside).Where(at => Free(at, _level) && !_streets.Contains(at)).Distinct()
			.ToDictionary(at => at, at => Beside(at).Where(_streets.Contains).Min(street => steps[street]) / (double)furthest);
		foreach (var building in _recipe.Buildings.Where(TownBuildings.Contains).Distinct().Concat(Enumerable.Repeat("shop", Math.Clamp(_recipe.Shops, 0, RoomRecipe.MostShops))))
		{
			if (most == 0 || plots.Count == 0) yield break;
			var at = plots.MinBy(plot => (Math.Abs(plot.Value - Ideal(building)) + Chance(plot.Key.X, plot.Key.Y, Plot) * 0.2
				- (_streets.Contains((plot.Key.X, plot.Key.Y - 1)) ? 0.1 : 0)
				- (building == "harbour" && ByWater(plot.Key) ? 10 : 0), plot.Key.Y, plot.Key.X)).Key;
			plots.Remove(at);
			most--;
			yield return (at, building);
		}

		var homes = Math.Min(most, (int)Math.Round(plots.Count * Math.Clamp(_recipe.Homes, 0, 100) / 100d));
		foreach (var at in plots.OrderBy(plot => plot.Value * 0.4 + Chance(plot.Key.X, plot.Key.Y, House)).ThenBy(plot => plot.Key.Y).ThenBy(plot => plot.Key.X).Take(homes))
			yield return (at.Key, "home");

		bool ByWater((int X, int Y) at) => Beside(at).Any(cell => _there.TryGetValue((cell.X, cell.Y, _level), out var room) && room.Water);
	}

	/// <summary>
	/// Joins each street that runs up to a street outside. When none does, one street is joined to a room of any other kind that is beside it.
	/// </summary>
	private List<MadeJoin> TownJoins(Dictionary<(int X, int Y), int> index, (int X, int Y) square)
	{
		var pairs = (from at in index.Keys
								 from to in Beside(at)
								 let room = _there.GetValueOrDefault((to.X, to.Y, _level))
								 where room.Joinable
								 let straight = _streets.Contains((2 * at.X - to.X, 2 * at.Y - to.Y))
								 orderby Math.Abs(at.X - square.X) + Math.Abs(at.Y - square.Y), at.Y, at.X
								 select (Join: new MadeJoin(index[at], to.X, to.Y), room.Street, Straight: straight)).ToList();
		var streets = pairs.Where(pair => pair is { Street: true, Straight: true }).Select(pair => pair.Join).ToList();
		return streets.Count > 0 ? streets : [.. pairs.OrderByDescending(pair => pair.Street).Take(1).Select(pair => pair.Join)];
	}
}
