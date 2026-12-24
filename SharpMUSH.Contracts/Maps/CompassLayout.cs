namespace SharpMUSH.Library.Maps;

/// <summary>A room to place: the cells it covers and, when the builder stored one, its south-west cell.</summary>
internal readonly record struct CompassRoom(int Width, int Height, (int X, int Y, int Z)? Stored);

/// <summary>An exit between two of the rooms, by their index, and the way it leads: -1, 0 or 1 on each axis.</summary>
internal readonly record struct CompassExit(int From, int To, (int X, int Y, int Z) Step);

/// <summary>
/// Places the rooms of a square compass map whose exits do not fit together one cell at a time.
/// <para>
/// An exit says which way a room is, not how far. North from A to B says that B is somewhere north of A and in line
/// with it. Each exit is held as an order between its two rooms on each axis (<see cref="Arc"/>), and a room that has to
/// make way moves together with every room that order ties to it, so exits grow longer and keep their direction.
/// </para>
/// <list type="number">
/// <item>Exits that disagree with the short way round between their rooms are set aside, so the rest is drawn without them.</item>
/// <item>Rooms are placed one cell from a neighbour, and each exit that closes a loop stretches the loop to fit.</item>
/// <item>Rooms on one cell, and exits that would run through a room, are pushed apart; then the slack is taken out.</item>
/// </list>
/// A stored cell never moves, except the later of two rooms stored on one. The result depends only on the rooms and
/// exits, in the order given. All searching is counted in steps, not in time, so every browser draws the same map.
/// </summary>
internal sealed partial class CompassLayout
{
	private const int X = 0;
	private const int Y = 1;
	private const int Z = 2;

	/// <summary>The cells between two parts of a map that no exit joins.</summary>
	private const int PartGap = 1;

	/// <summary>One direction between two rooms: an exit, or an exit and the way back.</summary>
	private sealed class Link(int from, int to, (int X, int Y, int Z) step, bool bothWays, int rank)
	{
		public int From => from;
		public int To => to;
		public bool BothWays => bothWays;

		/// <summary>Its place among the exits: of two that cannot both be kept, the later gives way.</summary>
		public int Rank => rank;

		/// <summary>The other rooms leave no place where it could lead the way it says.</summary>
		public bool Broken { get; set; }

		/// <summary>It leads the way it says without its rooms being in line, as when two exits lead north to one room.</summary>
		public bool Leans { get; set; }

		public int Step(int axis) => axis switch { X => step.X, Y => step.Y, _ => step.Z };
		public int Other(int room) => room == from ? to : from;
		public bool Diagonal => step.X != 0 && step.Y != 0;
	}

	private readonly int _count;
	private readonly int[] _width;
	private readonly int[] _height;
	private readonly bool[] _fixed;
	private readonly bool[] _placed;
	private readonly int[] _part;
	private readonly List<Link> _links = [];

	/// <summary>The links at each room, by index in <see cref="_links"/>: those with a way back first, then those on one level.</summary>
	private readonly List<int>[] _at;
	private int _parts;

	/// <summary>
	/// The south-west cell of each of <paramref name="rooms"/>. Both lists are in the order that decides which of two
	/// gives way: dbref order, the earlier staying put.
	/// </summary>
	public static (int X, int Y, int Z)[] Place(IReadOnlyList<CompassRoom> rooms, IReadOnlyList<CompassExit> exits)
	{
		var layout = new CompassLayout(rooms, exits);
		layout.Run(rooms);
		return [.. Enumerable.Range(0, rooms.Count).Select(room => (layout._cell[X][room], layout._cell[Y][room], layout._cell[Z][room]))];
	}

	/// <summary>
	/// Whether every exit already leads the way it says, no two rooms share a cell and no exit runs through a room: such a
	/// map needs no stretching.
	/// </summary>
	public static bool Fits(IReadOnlyList<CompassRoom> rooms, IReadOnlyList<CompassExit> exits, IReadOnlyList<(int X, int Y, int Z)> cells)
	{
		if (!exits.All(exit => Leads(exit.Step, cells[exit.From], cells[exit.To]))) return false;
		var layout = new CompassLayout(rooms, exits);
		for (var room = 0; room < cells.Count; room++) (layout._cell[X][room], layout._cell[Y][room], layout._cell[Z][room]) = cells[room];
		return layout.Clashes([.. Enumerable.Range(0, rooms.Count)], layout._links).Count == 0;
	}

	/// <summary>
	/// Whether going from <paramref name="from"/> to <paramref name="to"/> is the way <paramref name="step"/> says, at any
	/// distance. An exit up or down only has to change the level that way.
	/// </summary>
	public static bool Leads((int X, int Y, int Z) step, (int X, int Y, int Z) from, (int X, int Y, int Z) to) =>
		to.Z.CompareTo(from.Z) == step.Z
		&& (step.Z != 0 || to.X.CompareTo(from.X) == step.X && to.Y.CompareTo(from.Y) == step.Y);

	private CompassLayout(IReadOnlyList<CompassRoom> rooms, IReadOnlyList<CompassExit> exits)
	{
		_count = rooms.Count;
		_width = [.. rooms.Select(room => room.Width)];
		_height = [.. rooms.Select(room => room.Height)];
		_fixed = new bool[_count];
		_placed = new bool[_count];
		_part = new int[_count];
		_cell = [new int[_count], new int[_count], new int[_count]];
		_beyond = [Arcs(), Arcs(), Arcs()];
		_short = [Arcs(), Arcs(), Arcs()];
		(_mark, _next, _queue, _queued) = (new int[_count], new int[_count], new int[_count + 1], new bool[_count]);

		var all = exits.ToHashSet();
		var seen = new HashSet<CompassExit>();
		foreach (var exit in exits)
		{
			var back = new CompassExit(exit.To, exit.From, (-exit.Step.X, -exit.Step.Y, -exit.Step.Z));
			if (seen.Contains(back) || !seen.Add(exit)) continue;
			_links.Add(new(exit.From, exit.To, exit.Step, all.Contains(back), _links.Count));
		}
		_seenLink = new int[_links.Count];
		_at = [.. Enumerable.Range(0, _count).Select(_ => new List<int>())];
		foreach (var link in _links.OrderBy(link => !link.BothWays).ThenBy(link => link.Step(Z) != 0).ThenBy(link => link.Rank))
		{
			_at[link.From].Add(link.Rank);
			_at[link.To].Add(link.Rank);
		}

		List<Arc>[] Arcs() => [.. Enumerable.Range(0, _count).Select(_ => new List<Arc>())];
	}

	private int Size(int axis, int room) => axis switch { X => _width[room], Y => _height[room], _ => 1 };

	private void Run(IReadOnlyList<CompassRoom> rooms)
	{
		var aside = OddLinks();
		var walk = new Queue<int>();
		var oneWay = new Queue<int>();
		var used = new bool[_links.Count];
		var stored = new HashSet<(int, int, int)>();
		for (var room = 0; room < _count; room++)
		{
			if (rooms[room].Stored is not { } at) continue;
			(_cell[X][room], _cell[Y][room], _cell[Z][room]) = at;
			_fixed[room] = stored.Add(at);
			_placed[room] = true;
			walk.Enqueue(room);
		}
		if (walk.Count > 0) _parts = 1;
		foreach (var room in walk) Close(room, bothWays: true);
		Walk();
		for (var room = 0; room < _count; room++)
		{
			if (_placed[room]) continue;
			(_placed[room], _part[room]) = (true, _parts++);
			walk.Enqueue(room);
			Walk();
		}
		foreach (var link in _links.Where(link => aside[link.Rank])) link.Broken = !TryHold(link, mayStretch: false);

		var parts = Enumerable.Range(0, _count).GroupBy(room => _part[room]).OrderBy(part => part.Key).Select(part => part.ToArray()).ToList();
		foreach (var part in parts)
		{
			Separate(part);
			Tighten(part);
		}
		SetApart(parts);
		MoveOut();

		// Places each room an exit reaches one cell from the room it leaves, then fits in the exits to the rooms already
		// there. Exits with a way back come first throughout: one without is the likelier to lead nowhere in particular.
		void Walk()
		{
			while (true)
			{
				if (walk.TryDequeue(out var room))
				{
					Spread(room, bothWays: true);
					oneWay.Enqueue(room);
				}
				else if (oneWay.TryDequeue(out room))
				{
					Close(room, bothWays: false);
					Spread(room, bothWays: false);
				}
				else return;
			}
		}

		void Spread(int from, bool bothWays)
		{
			foreach (var index in _at[from])
			{
				var link = _links[index];
				var to = link.Other(from);
				if (link.BothWays != bothWays || aside[index] || _placed[to]) continue;
				var way = link.From == from ? 1 : -1;
				for (var axis = X; axis <= Z; axis++)
				{
					_cell[axis][to] = _cell[axis][from] + (link.Step(axis) * way) switch
					{
						> 0 => Size(axis, from),
						< 0 => -Size(axis, to),
						_ => 0,
					};
				}
				(_placed[to], _part[to]) = (true, _part[from]);
				walk.Enqueue(to);
				Hold(index);
				Close(to, bothWays: true);
			}
		}

		void Close(int room, bool bothWays)
		{
			foreach (var index in _at[room].Where(index =>
				_links[index].BothWays == bothWays && !aside[index] && !used[index] && _placed[_links[index].Other(room)]))
			{
				Hold(index);
			}
		}

		void Hold(int index)
		{
			used[index] = true;
			_links[index].Broken = !TryHold(_links[index], mayStretch: true);
		}
	}

	/// <summary>Draws the parts no exit joins side by side, from west to east; one with a stored cell stays where it is.</summary>
	private void SetApart(List<int[]> parts)
	{
		int? east = null;
		foreach (var part in parts)
		{
			if (east is { } edge && !part.Any(room => _fixed[room]))
			{
				var shift = edge + PartGap - part.Min(room => _cell[X][room]);
				foreach (var room in part) _cell[X][room] += shift;
			}
			east = Math.Max(east ?? int.MinValue, part.Max(room => _cell[X][room] + _width[room]));
		}
	}

	/// <summary>
	/// Moves a room that still stands on another, on a map too tangled to finish, to a free column east of everything: a
	/// room is never hidden under another. Rooms whose stored cells overlap stay where they were put.
	/// </summary>
	private void MoveOut()
	{
		foreach (var (other, later, _) in Clashes([.. Enumerable.Range(0, _count)], []))
		{
			var room = _fixed[later] ? other : later;
			if (!_fixed[room]) _cell[X][room] = Enumerable.Range(0, _count).Max(each => _cell[X][each] + _width[each]) + PartGap;
		}
	}

	/// <summary>The most exits a short way round may have.</summary>
	private const int ShortWay = 10;

	/// <summary>
	/// How far, in cells per exit, a way round may end from where the exit it goes round ends, and the least that counts
	/// as far: streets of different lengths miss by a little, a wrong exit by a lot.
	/// </summary>
	private const double WayMiss = 0.18;
	private const int LeastMiss = 4;

	/// <summary>
	/// The links that disagree with the rest of the map, to be fitted in last. A link is borne out when a short way round
	/// between its rooms ends about where it does, and so is every link on that way. Of those left whose ways round all
	/// miss by far, the one on the most such ways is set aside, until none is left.
	/// </summary>
	private bool[] OddLinks()
	{
		var aside = new bool[_links.Count];
		var (reached, seen, depth, queue) = (new int[_count], new int[_count], new int[_count], new int[_count]);
		var search = 0;
		var good = new bool[_links.Count];
		for (var index = 0; index < _links.Count; index++)
		{
			if (good[index] || WayRound(index, ShortWay) is not var (way, misses) || misses) continue;
			good[index] = true;
			foreach (var other in way) good[other] = true;
		}

		var ways = new List<int>?[_links.Count];
		var on = new int[_links.Count];
		var across = Enumerable.Range(0, _links.Count).Select(_ => new List<int>()).ToArray();
		for (var index = 0; index < _links.Count; index++) if (!good[index]) Find(index);
		while (true)
		{
			var odd = -1;
			for (var index = 0; index < _links.Count; index++)
			{
				if (!good[index] && !aside[index] && ways[index] is not null && (odd < 0 || on[index] > on[odd])) odd = index;
			}
			if (odd < 0) return aside;
			aside[odd] = true;
			Forget(odd);
			foreach (var index in across[odd].ToArray().Where(index => !aside[index] && ways[index]?.Contains(odd) == true))
			{
				Forget(index);
				Find(index);
			}
		}

		void Find(int index)
		{
			if (WayRound(index, _count) is not var (way, misses) || !misses) return;
			ways[index] = way;
			on[index]++;
			foreach (var other in way)
			{
				on[other]++;
				across[other].Add(index);
			}
		}

		void Forget(int index)
		{
			if (ways[index] is not { } way) return;
			on[index]--;
			foreach (var other in way) on[other]--;
			ways[index] = null;
		}

		// The shortest way between the link's rooms without it, and whether that ends far from where the link does.
		(List<int> Way, bool Misses)? WayRound(int index, int longest)
		{
			var link = _links[index];
			var (head, tail, found) = (0, 0, false);
			search++;
			(queue[tail++], seen[link.From], depth[link.From]) = (link.From, search, 0);
			while (head < tail && !found)
			{
				var room = queue[head++];
				if (depth[room] >= longest) break;
				foreach (var next in _at[room])
				{
					var to = _links[next].Other(room);
					if (next == index || aside[next] || seen[to] == search) continue;
					(seen[to], reached[to], depth[to]) = (search, next, depth[room] + 1);
					if (found = to == link.To) break;
					queue[tail++] = to;
				}
			}
			if (!found) return null;
			var way = new List<int>();
			var (x, y, z) = (-link.Step(X), -link.Step(Y), -link.Step(Z));
			for (var room = link.To; room != link.From;)
			{
				var step = _links[reached[room]];
				var sign = step.To == room ? 1 : -1;
				(x, y, z) = (x + sign * step.Step(X), y + sign * step.Step(Y), z + sign * step.Step(Z));
				way.Add(step.Rank);
				room = step.Other(room);
			}
			// Levels are never far apart, so one off counts double.
			var miss = Math.Max(Math.Max(Math.Abs(x), Math.Abs(y)), 2 * Math.Abs(z));
			return (way, miss > Math.Max(LeastMiss, (way.Count + 1) * WayMiss));
		}
	}
}
