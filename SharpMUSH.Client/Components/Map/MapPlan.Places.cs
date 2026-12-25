using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A way out of place (<paramref name="X"/>, <paramref name="Y"/>, <paramref name="Z"/>) of a graph map that a change makes or removes.</summary>
/// <param name="Way">The name the place knows it by.</param>
/// <param name="Names">Its names, <c>;</c> between them; null when it is removed.</param>
public sealed record MapWayChange(int X, int Y, int Z, string Way, string? Names, int ToX, int ToY, int ToZ);

/// <summary>Places of a graph map that move together.</summary>
/// <param name="Places">Where they are before.</param>
/// <param name="By">How far each goes.</param>
/// <param name="Reality">The reality <paramref name="Cells"/> and <paramref name="Links"/> were read in.</param>
/// <param name="Cells">What was on show of them, for a view that no longer holds where they were.</param>
/// <param name="Links">The ways out of them, by the level they start on.</param>
public sealed record MapPlacesMoved(IReadOnlyList<(int X, int Y, int Z)> Places, (int X, int Y, int Z) By, string? Reality,
	IReadOnlyDictionary<(int X, int Y, int Z), MapCellDto> Cells, ILookup<(int X, int Y, int Z), MapLinkDto> Links)
{
	/// <summary>Where they are afterwards.</summary>
	public IEnumerable<(int X, int Y, int Z)> Targets => Places.Select(To);

	public (int X, int Y, int Z) To((int X, int Y, int Z) place) => (place.X + By.X, place.Y + By.Y, place.Z + By.Z);
}

/// <summary>What adding places did: the new ones in the order they are numbered, and how many pairs of places were joined.</summary>
public sealed record MapPlacesAdded(IReadOnlyList<(int X, int Y)> Places, int Joined);

/// <summary>The places of a graph map and the ways between them: adding, moving, joining and erasing many at once, and the map as that leaves it.</summary>
public sealed partial class MapPlan
{
	/// <summary>The most places one move takes, as <c>@world/move</c> allows.</summary>
	public const int MostMoved = 4096;

	/// <summary>
	/// The key of a change to one spot of the map. After a move another place may stand there, so what was planned for the spot before the
	/// last move stays as it is, and a change after it has a key of its own.
	/// </summary>
	private string Spot(string key)
	{
		var moved = _changes.FindLastIndex(change => change.Moved is not null);
		if (moved < 0) return key;
		if (_changes.Skip(moved + 1).FirstOrDefault(change => Of(change.Key)) is { } later) return later.Key;
		return _changes.Take(moved).Any(change => Of(change.Key)) ? $"{key} {++_next}" : key;

		bool Of(string planned) => planned == key || planned.StartsWith($"{key} ", StringComparison.Ordinal);
	}

	/// <summary>Whether what the map holds at a spot still tells what is there: no place has moved.</summary>
	private bool Settled => !_changes.Any(change => change.Moved is not null);

	/// <summary>The names of the ways of the places on show, and which places they join, kept up while many are added.</summary>
	private sealed class PlaceWays
	{
		private readonly Dictionary<(int X, int Y), HashSet<string>> _names = new();
		private readonly HashSet<((int X, int Y) From, (int X, int Y) To)> _joined = [];
		private readonly Dictionary<(int X, int Y), string?> _labels;

		public PlaceWays(MapCellsDto shown)
		{
			_labels = shown.Cells.DistinctBy(cell => (cell.X, cell.Y)).ToDictionary(cell => (cell.X, cell.Y), cell => cell.Name);
			foreach (var link in shown.Links)
			{
				Used((link.X, link.Y)).UnionWith([link.Way, .. link.Names.Split(';')]);
				if (link.ToZ == shown.Level) _joined.Add(((link.X, link.Y), (link.ToX, link.ToY)));
			}
		}

		public bool Has((int X, int Y) place) => _labels.ContainsKey(place);

		public void Label((int X, int Y) place, string? name) => _labels[place] = name;

		public bool Joined((int X, int Y) from, (int X, int Y) to) => _joined.Contains((from, to));

		/// <summary>
		/// Names a new way: for the direction it goes in, when the place has none of that name, else after the place it leads to, else for the
		/// direction with a number.
		/// </summary>
		public string Name((int X, int Y) from, (int X, int Y) to)
		{
			var used = Used(from);
			var direction = Toward(from, to);
			var names = direction.Split(';').Any(used.Contains) ? Label(used, _labels.GetValueOrDefault(to)) ?? Numbered(used, First(direction)) : direction;
			used.UnionWith([Way(names), .. names.Split(';')]);
			_joined.Add((from, to));
			return names;
		}

		private HashSet<string> Used((int X, int Y) place)
		{
			if (!_names.TryGetValue(place, out var used)) _names[place] = used = new(StringComparer.OrdinalIgnoreCase);
			return used;
		}

		private static string? Label(HashSet<string> used, string? name)
		{
			var label = string.Concat((name ?? "").Where(letter => !";,=/|[]%\\".Contains(letter))).Trim();
			return label.Length is > 0 and <= 64 && ExitNameProblem(label) is null && !used.Contains(label) && !used.Contains(Way(label)) ? label : null;
		}

		private static string Numbered(HashSet<string> used, string name) =>
			Enumerable.Range(2, used.Count + 1).Select(number => $"{name} {number}").First(numbered => !used.Contains(numbered) && !used.Contains(Way(numbered)));

		/// <summary>The nearest of the eight directions.</summary>
		private static string Toward((int X, int Y) from, (int X, int Y) to)
		{
			var eighth = (int)Math.Round(Math.Atan2(to.Y - from.Y, to.X - from.X) / (Math.PI / 4));
			var (dx, dy) = ((eighth + 8) % 8) switch
			{
				0 => (1, 0),
				1 => (1, 1),
				2 => (0, 1),
				3 => (-1, 1),
				4 => (-1, 0),
				5 => (-1, -1),
				6 => (0, -1),
				_ => (1, -1),
			};
			return DirectionNames(dx, dy, 0)!.Value.To;
		}
	}

	/// <summary>
	/// Adds a place of terrain <paramref name="type"/> on each free spot of <paramref name="spots"/> and joins them; places already there stay.
	/// Along a path each is joined to the one before it, and the first to <paramref name="from"/>. In a block each is joined to those beside it
	/// in its row and column, and <paramref name="from"/> to the nearest of them.
	/// </summary>
	/// <param name="shown">The places on show, as planned.</param>
	/// <param name="apart">How many cells apart the spots of a block are.</param>
	/// <param name="pattern">What the places are called; see <see cref="NewNames"/>. Empty names none.</param>
	public MapPlacesAdded AddPlaces(MapCellsDto shown, IReadOnlyList<(int X, int Y)> spots, bool block, int apart, string type, string pattern, (int X, int Y)? from, bool oneWay)
	{
		var ways = new PlaceWays(shown);
		var z = shown.Level;
		var free = spots.Distinct().Where(spot => !ways.Has(spot)).ToList();
		if (block) free = [.. free.OrderByDescending(spot => spot.Y).ThenBy(spot => spot.X)];
		if (free.Count > 0)
		{
			PaintPlaces(free, z, type);
			_changes[^1] = _changes[^1] with { Adds = [.. free.Select(spot => (spot.X, spot.Y, z))] };
			var names = pattern.Trim().Length == 0 ? [] : NewNames(pattern, free.Count, shown.Cells.Select(cell => cell.Name).OfType<string>());
			foreach (var (spot, name) in free.Zip(names)) NamePlace(spot.X, spot.Y, z, name);
			foreach (var (index, spot) in free.Index()) ways.Label(spot, names.Count > index ? names[index] : null);
		}

		var joined = 0;
		var start = from is { } chosen && ways.Has(chosen) && !spots.Contains(chosen) ? from : null;
		if (!block)
		{
			var last = start;
			foreach (var spot in spots)
			{
				if (last is { } before && before != spot) Join(before, spot);
				last = spot;
			}
			return new(free, joined);
		}
		var inside = spots.ToHashSet();
		foreach (var spot in inside.OrderByDescending(spot => spot.Y).ThenBy(spot => spot.X))
			foreach (var beside in new[] { (spot.X + apart, spot.Y), (spot.X, spot.Y - apart) })
				if (inside.Contains(beside)) Join(spot, beside);
		if (start is { } outside && inside.Count > 0) Join(outside, inside.MinBy(spot => Math.Pow(spot.X - outside.X, 2) + Math.Pow(spot.Y - outside.Y, 2)));
		return new(free, joined);

		void Join((int X, int Y) a, (int X, int Y) b)
		{
			if (JoinPlaces(ways, z, a, b, oneWay)) joined++;
		}
	}

	/// <summary>Joins each of <paramref name="places"/> to the next. Returns how many pairs got a way: those joined already get none.</summary>
	public int ConnectPlaces(MapCellsDto shown, IReadOnlyList<(int X, int Y)> places, bool oneWay)
	{
		var ways = new PlaceWays(shown);
		return places.Zip(places.Skip(1)).Count(pair => pair.First != pair.Second && JoinPlaces(ways, shown.Level, pair.First, pair.Second, oneWay));
	}

	/// <summary>Joins each of <paramref name="places"/> to the next of them to its east and to its south. Returns how many pairs got a way.</summary>
	public int ConnectPlacesBeside(MapCellsDto shown, IReadOnlyCollection<(int X, int Y)> places, bool oneWay)
	{
		var ways = new PlaceWays(shown);
		var rows = places.GroupBy(place => place.Y).OrderByDescending(row => row.Key).Select(row => row.OrderBy(place => place.X).ToList());
		var columns = places.GroupBy(place => place.X).OrderBy(column => column.Key).Select(column => column.OrderByDescending(place => place.Y).ToList());
		return rows.Concat(columns).Sum(line => line.Zip(line.Skip(1)).Count(pair => JoinPlaces(ways, shown.Level, pair.First, pair.Second, oneWay)));
	}

	private bool JoinPlaces(PlaceWays ways, int z, (int X, int Y) from, (int X, int Y) to, bool oneWay)
	{
		var (there, back) = (!ways.Joined(from, to), !oneWay && !ways.Joined(to, from));
		if (!there && !back) return false;
		var names = there ? ways.Name(from, to) : "";
		var returning = back ? ways.Name(to, from) : "";
		if (there) Link(from.X, from.Y, z, to.X, to.Y, z, names, returning);
		else Link(to.X, to.Y, z, from.X, from.Y, z, returning, "");
		return true;
	}

	/// <summary>Removes the ways between any two of <paramref name="places"/>. Returns how many there were.</summary>
	public int UnlinkPlaces(MapCellsDto shown, IReadOnlySet<(int X, int Y)> places)
	{
		var between = shown.Links.Where(link => link.ToZ == shown.Level && places.Contains((link.X, link.Y)) && places.Contains((link.ToX, link.ToY))).ToList();
		foreach (var link in between) Unlink(link.X, link.Y, shown.Level, link.Way);
		return between.Count;
	}

	/// <summary>
	/// Erases <paramref name="places"/>, with their names, the ways out of them and the ways on show that lead to them, and takes placed rooms off
	/// them. For one reality only their terrain goes, and they are there as they ordinarily are.
	/// </summary>
	public void ErasePlaces(MapCellsDto shown, IReadOnlySet<(int X, int Y)> places)
	{
		var z = shown.Level;
		var there = shown.Cells.Where(cell => places.Contains((cell.X, cell.Y))).ToList();
		if (Reality is null)
		{
			// A place the plan adds by itself is dropped from it.
			foreach (var cell in there.ToList())
			{
				if (!Settled || _changes.Find(change => change.Adds is [var only] && only == (cell.X, cell.Y, z)) is not { } adds || StoredAt(cell.X, cell.Y, z) is not null) continue;
				Drop(adds.Key);
				there.Remove(cell);
			}
			var gone = there.Select(cell => (cell.X, cell.Y)).ToHashSet();
			foreach (var link in shown.Links.Where(link => gone.Contains((link.X, link.Y)) || link.ToZ == z && gone.Contains((link.ToX, link.ToY))))
				Unlink(link.X, link.Y, z, link.Way);
			foreach (var cell in there)
			{
				if (cell.Room is not null && cell.Permanent) PlaceRoom(cell.X, cell.Y, z, "");
				if (cell.Name is not null) NamePlace(cell.X, cell.Y, z, "");
			}
		}
		PaintPlaces([.. there.Select(cell => (cell.X, cell.Y))], z, "");
	}

	/// <summary>
	/// Moves <paramref name="places"/> of the level on show by the same step, in every reality. When they moved last, the two moves are one. Gives
	/// the first spot where another place on show is in the way, and then nothing moves; null when they moved.
	/// </summary>
	/// <param name="places">At most <see cref="MostMoved"/> of them.</param>
	public (int X, int Y)? MovePlaces(MapCellsDto shown, IReadOnlySet<(int X, int Y)> places, int dx, int dy, int dz = 0)
	{
		var z = shown.Level;
		var cells = shown.Cells.Where(cell => places.Contains((cell.X, cell.Y))).OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).ToList();
		if (cells.Count == 0 || (dx, dy, dz) == (0, 0, 0)) return null;
		var moving = cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
		if (dz == 0 && shown.Cells.FirstOrDefault(cell => !moving.Contains((cell.X, cell.Y)) && moving.Contains((cell.X - dx, cell.Y - dy))) is { } taken) return (taken.X, taken.Y);

		var last = _changes.LastOrDefault();
		if (last?.Moved is { } before && before.Targets.ToHashSet().SetEquals(cells.Select(cell => (cell.X, cell.Y, z))))
		{
			var by = (X: before.By.X + dx, Y: before.By.Y + dy, Z: before.By.Z + dz);
			_changes.RemoveAt(_changes.Count - 1);
			if (by != (0, 0, 0)) _changes.Add(MoveChange(last.Key, before with { By = by }));
			return null;
		}
		_changes.Add(MoveChange($"move:{++_next}", new([.. cells.Select(cell => (cell.X, cell.Y, z))], (dx, dy, dz), Reality,
			cells.ToDictionary(cell => (cell.X, cell.Y, z)), shown.Links.Where(link => moving.Contains((link.X, link.Y))).ToLookup(link => (link.X, link.Y, z)))));
		return null;
	}

	private MapChange MoveChange(string key, MapPlacesMoved moved)
	{
		var id = Map.Map.Id;
		var (first, places) = (moved.Places[0], moved.Places.ToHashSet());
		var target = moved.To(first);
		// They moved when a spot they left is free and one they went to is taken. Only spots that no other of them goes to, or comes from, tell.
		var targets = moved.Targets.ToHashSet();
		var (x, y, z) = moved.Targets.First(to => !places.Contains(to));
		var (oldX, oldY, oldZ) = moved.Places.First(from => !targets.Contains(from));
		return new(key, MapChangeKind.MovePlaces, id, Place(first.X, first.Y, first.Z),
			[new($"@world/move {id}/{string.Join(' ', moved.Places.Select(place => Place(place.X, place.Y, place.Z)))}={Place(target.X, target.Y, target.Z)}",
				$"and(t(worldcell({Land},{Place(x, y, z)})),not(t(worldcell({Land},{Place(oldX, oldY, oldZ)}))))", "1")])
		{ Other = Place(target.X, target.Y, target.Z), Moved = moved };
	}

	/// <summary>Takes a planned way out of the plan; a way back planned with it stays. False when the plan makes no such way after the last move.</summary>
	private bool Unplan(int x, int y, int z, string way)
	{
		var moved = _changes.FindLastIndex(change => change.Moved is not null);
		var found = false;
		while (_changes.FindLastIndex(change => change.Kind == MapChangeKind.Link && change.Reality == Reality && change.Ways.Any(Is)) is var at && at > moved)
		{
			found = true;
			var other = _changes[at].Ways.FirstOrDefault(made => !Is(made));
			var kept = other is null ? null : LinkChange(Spot(Scoped($"link:{Place(other.X, other.Y, other.Z)}/{other.Way}")), other, null);
			_changes.RemoveAt(at);
			// A later change may make that way lead elsewhere.
			if (kept is not null && !_changes.Any(change => change.Key == kept.Key)) _changes.Insert(at, kept);
			var side = $"{Place(x, y, z)}/{way}";
			foreach (var state in _changes.Skip(at).Where(change => change.Kind == MapChangeKind.Side && change.Reality == Reality && change.Name == side).ToList()) _changes.Remove(state);
		}
		return found;

		bool Is(MapWayChange made) => (made.X, made.Y, made.Z, made.Way) == (x, y, z, way);
	}

	private MapChange LinkChange(string key, MapWayChange way, string? back)
	{
		var (at, to) = (Place(way.X, way.Y, way.Z), Place(way.ToX, way.ToY, way.ToZ));
		return new(key, MapChangeKind.Link, Map.Map.Id, at,
			[new($"@world/link {Land}/{at}={to},{way.Names}{(back is null ? "" : $",{back}")}", $"worldway({Land},{at},{way.Way},to)", to)])
		{
			Other = First(way.Names!),
			Reality = Reality,
			Ways = back is null ? [way] : [way, new(way.ToX, way.ToY, way.ToZ, Way(back), back, way.X, way.Y, way.Z)],
		};
	}

	/// <summary>
	/// Drops the changes from <paramref name="from"/> on that are about places or ways which are not there, or not where they were, without
	/// <paramref name="dropped"/>.
	/// </summary>
	private void DropFollowing(MapChange dropped, int from)
	{
		var places = new HashSet<(int X, int Y, int Z)>();
		var ways = new HashSet<(int X, int Y, int Z, string Way)>();
		Lose(dropped);
		if (places.Count == 0 && ways.Count == 0) return;
		for (var at = from; at < _changes.Count;)
		{
			var change = _changes[at];
			if (!About(change))
			{
				at++;
				continue;
			}
			_changes.RemoveAt(at);
			Lose(change);
		}

		void Lose(MapChange change)
		{
			places.UnionWith(change.Adds);
			if (change.Moved is { } moved) places.UnionWith([.. moved.Places, .. moved.Targets]);
			if (change.Kind == MapChangeKind.Link) ways.UnionWith(change.Ways.Select(way => (way.X, way.Y, way.Z, way.Way)));
		}

		bool About(MapChange change) => change.Moved is { } moved ? moved.Places.Concat(moved.Targets).Any(places.Contains)
			: change.Adds.Any(places.Contains)
			|| change.Ways.Any(way => places.Contains((way.X, way.Y, way.Z)) || way.Names is not null && places.Contains((way.ToX, way.ToY, way.ToZ)) || way.Names is null && ways.Contains((way.X, way.Y, way.Z, way.Way)))
			|| change.Sides.Any(side => places.Contains((side.At.X, side.At.Y, side.Z)) || ways.Contains((side.At.X, side.At.Y, side.Z, side.At.Side)))
			|| change.Kind is MapChangeKind.NamePlace or MapChangeKind.HidePlace or MapChangeKind.PlaceRoom && places.Any(place => Place(place.X, place.Y, place.Z) == change.Name)
			|| _paints.TryGetValue(change.Key, out var paints) && places.Any(paints.Covers);
	}

	/// <summary>Where a place that is at (x, y, z) now is once the plan has run.</summary>
	private (int X, int Y, int Z) Moved((int X, int Y, int Z) place) =>
		_changes.Select(change => change.Moved).OfType<MapPlacesMoved>().Aggregate(place, (at, moved) => moved.Places.Contains(at) ? moved.To(at) : at);

	/// <summary>
	/// The places of a graph map and their ways with every change made in turn: a place that moves takes along what was changed before, and
	/// another may then be changed where it stood.
	/// </summary>
	private MapCellsDto PlannedPlaces(MapCellsDto stored)
	{
		if (_changes.Count == 0) return stored;
		var level = stored.Level;
		var cells = stored.Cells.DistinctBy(cell => (cell.X, cell.Y)).ToDictionary(cell => (cell.X, cell.Y));
		var links = stored.Links.DistinctBy(link => (link.X, link.Y, link.Way)).ToDictionary(link => (link.X, link.Y, link.Way));
		var closed = stored.Cells.Where(cell => cell.Closed).DistinctBy(cell => cell.Type).ToDictionary(cell => cell.Type, cell => cell.Reason, StringComparer.Ordinal);
		foreach (var change in _changes)
		{
			if (change.Moved is { } moved) Move(moved);
			else if (change.Reality == Reality) Make(change);
		}
		return stored with { Cells = [.. cells.Values], Links = [.. links.Values] };

		void Make(MapChange change)
		{
			if (_paints.TryGetValue(change.Key, out var paints) && paints.Level == level) Paint(paints);
			foreach (var way in change.Ways.Where(way => way.Z == level))
			{
				var key = (way.X, way.Y, way.Way);
				if (way.Names is null) links.Remove(key);
				else links[key] = new(way.X, way.Y, way.Way, way.Names, way.ToX, way.ToY, way.ToZ, null, null);
			}
			foreach (var side in change.Sides.Where(side => side.Z == level))
			{
				var key = (side.At.X, side.At.Y, side.At.Side);
				if (side.State is null or OrdinarySide || !links.TryGetValue(key, out var link)) continue;
				links[key] = side.State == "open" ? link with { Kind = null, Reason = null } : link with { Kind = side.State, Reason = side.Reason };
			}
			if (change is { Kind: MapChangeKind.NamePlace, Other: { } name } && PlaceOf(change.Name) is var (x, y, z) && z == level && cells.TryGetValue((x, y), out var named))
				cells[(x, y)] = named with { Name = NullIfEmpty(name) };
		}

		void Paint(Paints paints)
		{
			if (paints.Places is { } places)
			{
				foreach (var (place, type) in places) Put(place, type);
				return;
			}
			if (paints.Type is null)
			{
				foreach (var place in cells.Keys.Where(place => place.X >= paints.Left && place.X <= paints.Right && place.Y >= paints.Bottom && place.Y <= paints.Top).ToList()) Put(place, null);
				return;
			}
			// A box may reach far past the view.
			for (var x = Math.Max(paints.Left, stored.Left); x <= Math.Min(paints.Right, stored.Right); x++)
				for (var y = Math.Max(paints.Bottom, stored.Bottom); y <= Math.Min(paints.Top, stored.Top); y++) Put((x, y), paints.Type);
		}

		void Put((int X, int Y) place, string? type)
		{
			// What a place is ordinarily is not known here, so one that is erased for a reality alone stays as it is on show.
			if (type is null && Reality is null) cells.Remove(place);
			if (type is null) return;
			cells[place] = (cells.GetValueOrDefault(place) ?? new(place.X, place.Y, type)) with { Type = type, Closed = closed.ContainsKey(type), Reason = closed.GetValueOrDefault(type) };
		}

		void Move(MapPlacesMoved moved)
		{
			var moving = moved.Places.ToHashSet();
			var held = new List<((int X, int Y, int Z) To, MapCellDto? Cell, List<MapLinkDto> Links)>();
			var ways = links.Values.ToLookup(link => (link.X, link.Y));
			foreach (var place in moved.Places)
			{
				var here = (place.X, place.Y);
				if (place.Z == level && cells.Remove(here, out var cell))
				{
					var own = ways[here].ToList();
					foreach (var link in own) links.Remove((link.X, link.Y, link.Way));
					held.Add((moved.To(place), cell, own));
				}
				else if (moved.Reality == Reality) held.Add((moved.To(place), moved.Cells.GetValueOrDefault(place), [.. moved.Links[place]]));
			}
			foreach (var (key, link) in links.ToList()) links[key] = Led(link);
			foreach (var (to, cell, own) in held.Where(place => place.To.Z == level))
			{
				if (cell is not null) cells[(to.X, to.Y)] = cell with { X = to.X, Y = to.Y };
				foreach (var link in own) links[(to.X, to.Y, link.Way)] = Led(link) with { X = to.X, Y = to.Y };
			}

			MapLinkDto Led(MapLinkDto link)
			{
				if (!moving.Contains((link.ToX, link.ToY, link.ToZ))) return link;
				var (x, y, z) = moved.To((link.ToX, link.ToY, link.ToZ));
				return link with { ToX = x, ToY = y, ToZ = z };
			}
		}
	}

	/// <summary>The place a change names, as <see cref="Place(int, int, int)"/> writes it.</summary>
	private static (int X, int Y, int Z) PlaceOf(string at) => at.Split(',') is [var x, var y, var z] ? (int.Parse(x), int.Parse(y), int.Parse(z)) : default;
}
