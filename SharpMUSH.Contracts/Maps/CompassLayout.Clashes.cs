using System.Numerics;

namespace SharpMUSH.Library.Maps;

/// <summary>Rooms on one cell and exits that run through a room: finding them, pushing them apart, and closing up again.</summary>
internal sealed partial class CompassLayout
{
	/// <summary>The steps <see cref="Separate"/> may take on one map. A map of 2,000 rooms with 40 wrong exits needs about that many.</summary>
	private const long SeparateWork = 15_000_000;

	/// <summary>The steps <see cref="Tighten"/> may take on one part of a map: past it, the drawing is only a little wider.</summary>
	private const long TightenWork = 300_000;

	/// <summary>The most rooms a push may move at first, before a push of any size is tried.</summary>
	private const int SmallPush = 60;

	/// <summary>How far in from its sides a room is drawn, as a part of a cell: a line that only touches its corner does not run through it.</summary>
	private const double Inset = 0.12;

	/// <summary>The longest exit, in cells, checked for rooms in its way: only stored cells can be further apart.</summary>
	private const int LongestChecked = 256;

	/// <summary>How many cells more than it needs a slanting exit may reach one way to clear a room beside it.</summary>
	private const int MostSlant = 2;

	/// <summary>How many times each clash may take back earlier pushes, so that two do not undo each other's for ever.</summary>
	private const int Again = 3;

	/// <summary>On one axis, what a push asks for: <paramref name="Beyond"/> at least <paramref name="Gap"/> cells past <paramref name="Room"/>.</summary>
	private readonly record struct Ask(int Axis, int Room, int Beyond, int Gap);

	private readonly CellIndex _cells = new();
	private readonly List<long> _line = [];
	private readonly Dictionary<(int, int, Link?), int> _again = [];

	/// <summary>Pushes rooms apart until no two share a cell and no exit runs through one, or the steps run out.</summary>
	private void Separate(int[] rooms)
	{
		var inPart = rooms.ToHashSet();
		var links = _links.Where(link => inPart.Contains(link.From)).ToList();
		var stuck = new HashSet<(int, int, Link?)>();
		for (var changed = true; changed && _work < SeparateWork;)
		{
			changed = false;
			foreach (var clash in Clashes(rooms, links))
			{
				var (room, other, link) = clash;
				// An earlier push may have parted these already.
				if (stuck.Contains(clash) || !(link is null ? Overlap(room, other) : !link.Broken && Crosses(link, room))) continue;
				if (_work >= SeparateWork) return;
				if (Part(clash) || PartAgain(clash) || LetOneLean(clash)) changed = true;
				else stuck.Add(clash);
			}
		}
	}

	/// <summary>Parts two rooms on one cell, or a room and the exit that runs through it, the cheapest way. False when the order allows none.</summary>
	private bool Part((int Room, int Other, Link? Link) clash)
	{
		var ways = Ways(clash);
		// Most clashes part with a small push, and finding out what a large one costs is most of the work.
		(_mostMoved, _stopped) = (SmallPush, false);
		var parted = PartBy(ways);
		_mostMoved = int.MaxValue;
		return parted || _stopped && PartBy(ways);
	}

	/// <summary>What would part a clash: either of the two to either side of the other, on either axis, or a slanting exit made steeper or flatter.</summary>
	private Ask[][] Ways((int Room, int Other, Link? Link) clash)
	{
		var (room, other, link) = clash;
		if (link is null) return [[Past(X, room, other)], [Past(X, other, room)], [Past(Y, room, other)], [Past(Y, other, room)]];
		Ask[][] aside =
		[
			[Past(X, room, link.From), Past(X, room, link.To)], [Past(X, link.From, room), Past(X, link.To, room)],
			[Past(Y, room, link.From), Past(Y, room, link.To)], [Past(Y, link.From, room), Past(Y, link.To, room)],
		];
		return link.Diagonal ? [.. aside, .. Steeper(X), .. Steeper(Y)] : aside;

		Ask Past(int axis, int behind, int beyond) => new(axis, behind, beyond, Size(axis, behind));

		// A slanting exit clears a room beside it by reaching further one way only.
		IEnumerable<Ask[]> Steeper(int axis)
		{
			var (near, far) = link.Step(axis) > 0 ? (link.From, link.To) : (link.To, link.From);
			var gap = _cell[axis][far] - _cell[axis][near] + 1;
			if (gap <= Size(axis, near) + MostSlant) yield return [new(axis, near, far, gap)];
		}
	}

	/// <summary>
	/// Parts a clash that only earlier pushes keep from being parted: takes back the fewest of them that are in the way.
	/// The rooms those kept apart are parted another way if they meet again. False when the exits themselves are in the way.
	/// </summary>
	private bool PartAgain((int Room, int Other, Link? Link) clash)
	{
		var times = _again.GetValueOrDefault(clash);
		if (times >= Again) return false;
		_again[clash] = times + 1;
		var choices = new List<(Ask[] Way, List<Ask[]> Undone)>();
		foreach (var way in Ways(clash))
		{
			var undone = new List<Ask[]>();
			var open = way.All(ask => Clear(ask, undone));
			foreach (var push in undone) Redo(push);
			if (open && undone.Count > 0) choices.Add((way, undone));
		}
		foreach (var (way, undone) in choices.OrderBy(choice => choice.Undone.Count))
		{
			foreach (var push in undone) Undo(push);
			if (PartBy([way])) return true;
			foreach (var push in undone) Redo(push);
		}
		return false;

		// Takes back pushes until nothing asks for the one room to stay short of the other.
		bool Clear(Ask ask, List<Ask[]> undone)
		{
			while (InTheWay(ask.Axis, ask.Beyond, ask.Room) is var (blocked, push) && blocked)
			{
				if (push is null) return false;
				Undo(push);
				undone.Add(push);
			}
			return true;
		}

		void Undo(Ask[] push)
		{
			foreach (var ask in push) Untie(ask.Axis, ask.Room, ask.Beyond, push);
		}

		void Redo(Ask[] push)
		{
			foreach (var ask in push) Tie(ask.Axis, ask.Room, ask.Beyond, ask.Gap, push);
		}
	}

	/// <summary>
	/// Whether the order keeps <paramref name="to"/> from being short of <paramref name="from"/>, and a push that has a part
	/// in it: null when the exits alone do.
	/// </summary>
	private (bool Blocked, Ask[]? Push) InTheWay(int axis, int from, int to)
	{
		// The way with the fewest pushes, so one of exits alone is found first.
		var fewest = new Dictionary<int, int> { [from] = 0 };
		var by = new Dictionary<int, (int Room, object Reason)>();
		var walk = new LinkedList<(int Room, int Pushes)>([(from, 0)]);
		while (walk.First is { Value: var (room, pushes) })
		{
			walk.RemoveFirst();
			if (pushes > fewest[room]) continue;
			if (room == to) break;
			_work += _beyond[axis][room].Count + 1;
			foreach (var arc in _beyond[axis][room])
			{
				var count = pushes + (arc.Reason is Link ? 0 : 1);
				if (fewest.TryGetValue(arc.Room, out var known) && known <= count) continue;
				fewest[arc.Room] = count;
				by[arc.Room] = (room, arc.Reason);
				if (count == pushes) walk.AddFirst((arc.Room, count));
				else walk.AddLast((arc.Room, count));
			}
		}
		if (!fewest.ContainsKey(to)) return (false, null);
		for (var room = to; room != from; room = by[room].Room)
		{
			if (by[room].Reason is Ask[] push) return (true, push);
		}
		return (true, null);
	}

	private bool PartBy(Ask[][] ways)
	{
		var lowest = long.MaxValue;
		Ask[]? best = null;
		Shift[] bestShifts = [];
		foreach (var way in ways)
		{
			var shifts = new List<Shift>();
			var cost = 0L;
			Shift? undo = null;
			foreach (var (axis, room, beyond, gap) in way)
			{
				if (Cheapest(axis, room, beyond, gap) is not { } shift || (cost += shift.Cost) >= lowest) break;
				shifts.Add(shift);
				if (shifts.Count == way.Length) break;
				// The second room is pushed as if the first already had been.
				undo = Back(axis, shift);
				Apply(axis, shift);
				Tie(axis, room, beyond, gap, way);
			}
			if (undo is not null)
			{
				Apply(way[0].Axis, undo);
				Untie(way[0].Axis, way[0].Room, way[0].Beyond, way);
			}
			if (shifts.Count < way.Length || cost >= lowest) continue;
			(lowest, best, bestShifts) = (cost, way, [.. shifts]);
		}
		if (best is null) return false;
		for (var i = 0; i < best.Length; i++)
		{
			var (axis, room, beyond, gap) = best[i];
			Apply(axis, bestShifts[i]);
			Tie(axis, room, beyond, gap, best);
		}
		return true;
	}

	/// <summary>
	/// Parts a clash the order does not allow to be parted, as two rooms that are both straight north of one: the latest
	/// exit at either room stops holding its rooms in line, and leans.
	/// </summary>
	private bool LetOneLean((int Room, int Other, Link? Link) clash)
	{
		var candidates = _at[clash.Room].Concat(_at[clash.Other]).Distinct().Select(index => _links[index])
			.Where(link => link is { Broken: false, Leans: false, Diagonal: false })
			.OrderBy(link => link.BothWays).ThenByDescending(link => link.Rank).ToList();
		foreach (var link in candidates)
		{
			var level = Asks(link).Where(ask => ask.Axis != Z && link.Step(ask.Axis) == 0).ToList();
			foreach (var (axis, room, beyond, _) in level) Untie(axis, room, beyond, link);
			link.Leans = true;
			if (Part(clash)) return true;
			link.Leans = false;
			foreach (var (axis, room, beyond, gap) in level) Tie(axis, room, beyond, gap, link);
		}
		return false;
	}

	/// <summary>
	/// The pairs of <paramref name="rooms"/> that share a cell, and each room with a link of <paramref name="links"/> that
	/// runs through it.
	/// </summary>
	private List<(int Room, int Other, Link? Link)> Clashes(int[] rooms, IReadOnlyList<Link> links)
	{
		var clashes = new List<(int, int, Link?)>();
		_cells.Reset(rooms.Sum(room => _width[room] * _height[room]));
		foreach (var room in rooms)
		{
			_work += _width[room] * _height[room];
			for (var x = 0; x < _width[room]; x++)
			{
				for (var y = 0; y < _height[room]; y++)
				{
					var other = _cells.Add(Key(_cell[X][room] + x, _cell[Y][room] + y, _cell[Z][room]), room);
					if (other != room && Overlap(other, room) && (clashes.Count == 0 || clashes[^1] != (other, room, null))) clashes.Add((other, room, null));
				}
			}
		}
		foreach (var link in links)
		{
			var last = -1;
			foreach (var cell in Line(link))
			{
				var room = _cells.At(cell);
				if (room < 0 || room == last || !Crosses(link, room)) continue;
				last = room;
				clashes.Add((room, room, link));
			}
		}
		return clashes;
	}

	private bool Overlap(int a, int b) => _cell[Z][a] == _cell[Z][b]
		&& _cell[X][a] < _cell[X][b] + _width[b] && _cell[X][b] < _cell[X][a] + _width[a]
		&& _cell[Y][a] < _cell[Y][b] + _height[b] && _cell[Y][b] < _cell[Y][a] + _height[a];

	private double Middle(int axis, int room) => _cell[axis][room] + Size(axis, room) / 2.0;

	/// <summary>Whether the straight line <paramref name="link"/> is drawn as runs through <paramref name="room"/>, which is not one of its own.</summary>
	private bool Crosses(Link link, int room)
	{
		if (room == link.From || room == link.To || _cell[Z][room] != _cell[Z][link.From] || _cell[Z][room] != _cell[Z][link.To]) return false;
		var (x, y) = (Middle(X, link.From), Middle(Y, link.From));
		var (dx, dy) = (Middle(X, link.To) - x, Middle(Y, link.To) - y);
		var (from, to) = (0.0, 1.0);
		return Clip(dx, _cell[X][room] + Inset - x, _cell[X][room] + _width[room] - Inset - x)
			&& Clip(dy, _cell[Y][room] + Inset - y, _cell[Y][room] + _height[room] - Inset - y)
			&& to - from > 1e-9;

		// Keeps the part of the line, from 0 to 1 along it, that is between two sides of the room.
		bool Clip(double step, double low, double high)
		{
			if (step == 0) return low < 0 && high > 0;
			var (enter, leave) = step > 0 ? (low / step, high / step) : (high / step, low / step);
			(from, to) = (Math.Max(from, enter), Math.Min(to, leave));
			return from < to;
		}
	}

	/// <summary>
	/// The cells the line of <paramref name="link"/> goes over, column by column; none for a link between neighbours, which
	/// has no room to run through. The list is reused by the next call.
	/// </summary>
	private List<long> Line(Link link)
	{
		_line.Clear();
		var (from, to) = (link.From, link.To);
		if (link.Broken || _cell[Z][from] != _cell[Z][to]) return _line;
		var (x1, y1, x2, y2) = (Middle(X, from), Middle(Y, from), Middle(X, to), Middle(Y, to));
		var length = Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
		if (length <= 1 && Size(X, from) * Size(Y, from) * Size(X, to) * Size(Y, to) == 1 || length > LongestChecked) return _line;
		if (x1 > x2) (x1, y1, x2, y2) = (x2, y2, x1, y1);
		var slope = x2 > x1 ? (y2 - y1) / (x2 - x1) : 0;
		for (var x = (int)Math.Floor(x1); x <= (int)Math.Floor(x2); x++)
		{
			var (low, high) = x2 > x1 ? (y1 + slope * (Math.Max(x, x1) - x1), y1 + slope * (Math.Min(x + 1, x2) - x1)) : (y1, y2);
			if (low > high) (low, high) = (high, low);
			for (var y = (int)Math.Floor(low); y <= (int)Math.Floor(high); y++) _line.Add(Key(x, y, _cell[Z][from]));
		}
		_work += _line.Count;
		return _line;
	}

	// ---- closing up -----------------------------------------------------------------------------------------------

	private readonly Dictionary<long, int> _roomOn = [];
	private readonly Dictionary<long, List<int>> _linesOn = [];
	private readonly int[] _seenLink;
	private readonly List<int> _own = [];
	private int _ownSearch;

	/// <summary>Moves each room a cell at a time toward its neighbours, with the rooms that must go along, while that makes the exits shorter and nothing clashes.</summary>
	private void Tighten(int[] rooms)
	{
		if (rooms.Length < 3) return;
		_roomOn.Clear();
		_linesOn.Clear();
		PutDown(rooms);
		var end = _work + TightenWork;
		var queue = new Queue<int>(rooms);
		var waiting = new bool[_count];
		var turns = new int[_count];
		foreach (var room in rooms) waiting[room] = true;
		while (_work < end && queue.TryDequeue(out var room))
		{
			waiting[room] = false;
			if (_fixed[room] || turns[room]++ > 12) continue;
			for (var axis = X; axis <= Y; axis++)
			{
				foreach (var step in (ReadOnlySpan<int>)[-1, 1])
				{
					if (Push(axis, room, _cell[axis][room] + step, stop: -1, up: step > 0) is { Cost: < 0 } shift && Shifted(axis, shift)) Wake(shift.Rooms);
				}
			}
		}

		// Applies the shift unless its rooms and their exits clash more where it takes them.
		bool Shifted(int axis, Shift shift)
		{
			PickUp(shift.Rooms);
			var before = PutDown(shift.Rooms);
			PickUp(shift.Rooms);
			var back = Back(axis, shift);
			Apply(axis, shift);
			if (PutDown(shift.Rooms) <= before) return true;
			PickUp(shift.Rooms);
			Apply(axis, back);
			PutDown(shift.Rooms);
			return false;
		}

		void Wake(int[] moved)
		{
			foreach (var room in moved)
			{
				Queue(room);
				foreach (var index in _at[room]) Queue(_links[index].Other(room));
			}
		}

		void Queue(int room)
		{
			if (waiting[room]) return;
			waiting[room] = true;
			queue.Enqueue(room);
		}
	}

	private void PickUp(int[] rooms)
	{
		foreach (var room in rooms)
		{
			foreach (var cell in Covers(room)) if (_roomOn.TryGetValue(cell, out var there) && there == room) _roomOn.Remove(cell);
		}
		foreach (var index in LinksOf(rooms))
		{
			foreach (var cell in Line(_links[index])) _linesOn[cell].Remove(index);
		}
	}

	/// <summary>Puts <paramref name="rooms"/> and their exits on the cells they stand on, and counts what they clash with there; a shared cell is far worse than a crossed room.</summary>
	private int PutDown(int[] rooms)
	{
		var clashes = 0;
		foreach (var room in rooms)
		{
			foreach (var cell in Covers(room))
			{
				_work += 2;
				if (!_roomOn.TryAdd(cell, room)) clashes += 100;
				if (_linesOn.TryGetValue(cell, out var lines)) clashes += lines.Count(index => Crosses(_links[index], room));
			}
		}
		foreach (var index in LinksOf(rooms))
		{
			foreach (var cell in Line(_links[index]))
			{
				if (_roomOn.TryGetValue(cell, out var room) && Crosses(_links[index], room)) clashes++;
				if (!_linesOn.TryGetValue(cell, out var lines)) _linesOn[cell] = lines = [];
				lines.Add(index);
			}
		}
		return clashes;
	}

	private IEnumerable<long> Covers(int room)
	{
		for (var x = 0; x < _width[room]; x++)
		{
			for (var y = 0; y < _height[room]; y++) yield return Key(_cell[X][room] + x, _cell[Y][room] + y, _cell[Z][room]);
		}
	}

	/// <summary>Each link at any of <paramref name="rooms"/>, once. The list is reused by the next call.</summary>
	private List<int> LinksOf(int[] rooms)
	{
		_ownSearch++;
		_own.Clear();
		foreach (var room in rooms)
		{
			foreach (var index in _at[room])
			{
				if (_seenLink[index] == _ownSearch || _links[index].Broken) continue;
				_seenLink[index] = _ownSearch;
				_own.Add(index);
			}
		}
		return _own;
	}

	/// <summary>A cell as one number. Cells millions apart may share one, so what is found by it is checked by its real cell.</summary>
	private static long Key(int x, int y, int z) => ((long)(x & 0x3FFFFFF) << 38) | ((long)(y & 0x3FFFFFF) << 12) | (long)(z & 0xFFF);

	/// <summary>
	/// Which room is on a cell, for a whole map at a time. The map is read again after every round of pushes, and a
	/// <see cref="Dictionary{TKey,TValue}"/> takes several times as long to empty and fill in a browser.
	/// </summary>
	private sealed class CellIndex
	{
		private long[] _keys = new long[1024];
		private int[] _rooms = new int[1024];
		private int[] _filled = new int[1024];
		private int _fill;

		/// <summary>Empties the index and makes room for <paramref name="cells"/>.</summary>
		public void Reset(int cells)
		{
			if (cells * 3 > _keys.Length)
			{
				var size = (int)BitOperations.RoundUpToPowerOf2((uint)cells * 4);
				(_keys, _rooms, _filled, _fill) = (new long[size], new int[size], new int[size], 0);
			}
			_fill++;
		}

		/// <summary>The room on <paramref name="key"/>: the one there already, else <paramref name="room"/>, which is put on it.</summary>
		public int Add(long key, int room)
		{
			var slot = Slot(key);
			if (_filled[slot] == _fill) return _rooms[slot];
			(_filled[slot], _keys[slot], _rooms[slot]) = (_fill, key, room);
			return room;
		}

		/// <summary>The room on <paramref name="key"/>, or -1.</summary>
		public int At(long key)
		{
			var slot = Slot(key);
			return _filled[slot] == _fill ? _rooms[slot] : -1;
		}

		private int Slot(long key)
		{
			var mask = _keys.Length - 1;
			var slot = (int)((ulong)(key * -7046029254386353131L) >> 40) & mask;
			while (_filled[slot] == _fill && _keys[slot] != key) slot = (slot + 1) & mask;
			return slot;
		}
	}
}
