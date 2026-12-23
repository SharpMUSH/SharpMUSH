using System.Runtime.InteropServices;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The order the exits and the pushes put the rooms in, and the moves that keep it.</summary>
internal sealed partial class CompassLayout
{
	/// <summary>
	/// On one axis, <paramref name="Room"/> stands at least <paramref name="Gap"/> cells away from the room that holds the
	/// arc. <paramref name="Reason"/> is the link or push that asked for it, so it can be taken back.
	/// </summary>
	private readonly record struct Arc(int Room, int Gap, object Reason);

	/// <summary>
	/// Rooms that move together along one axis, and where to.
	/// </summary>
	/// <param name="Stretch">How much longer the exits get in all; below 0 when they get shorter.</param>
	private sealed record Shift(int[] Rooms, int[] To, long Stretch)
	{
		public static readonly Shift None = new([], [], 0);

		/// <summary>What the shift costs the drawing: the length it adds, then the rooms it disturbs.</summary>
		public long Cost => Stretch * 1000 + Rooms.Length;
	}

	/// <summary>Each room's south-west cell, by axis.</summary>
	private readonly int[][] _cell;

	/// <summary>By axis and room, the rooms that stand at least so far beyond it, and those that stand at least so far short of it.</summary>
	private readonly List<Arc>[][] _beyond;
	private readonly List<Arc>[][] _short;

	/// <summary>The steps taken so far.</summary>
	private long _work;

	// Kept between pushes, so a push allocates nothing until it has worked: a room is part of the push when its mark is the push's number.
	private readonly int[] _mark;
	private readonly int[] _next;
	private readonly int[] _queue;
	private readonly bool[] _queued;
	private readonly List<int> _moved = [];
	private int _push;

	/// <summary>The most rooms a push may move while <see cref="Part"/> looks for a small one, and whether that stopped any.</summary>
	private int _mostMoved = int.MaxValue;
	private bool _stopped;

	private void Tie(int axis, int room, int beyond, int gap, object reason)
	{
		_beyond[axis][room].Add(new(beyond, gap, reason));
		_short[axis][beyond].Add(new(room, gap, reason));
	}

	private void Untie(int axis, int room, int beyond, object reason)
	{
		_beyond[axis][room].RemoveAll(arc => arc.Room == beyond && ReferenceEquals(arc.Reason, reason));
		_short[axis][beyond].RemoveAll(arc => arc.Room == room && ReferenceEquals(arc.Reason, reason));
	}

	/// <summary>What <paramref name="link"/> asks for: past the other room on an axis it steps along, level with it on one it does not.</summary>
	private IEnumerable<(int Axis, int Room, int Beyond, int Gap)> Asks(Link link)
	{
		for (var axis = X; axis <= Z; axis++)
		{
			switch (link.Step(axis))
			{
				case > 0:
					yield return (axis, link.From, link.To, Size(axis, link.From));
					break;
				case < 0:
					yield return (axis, link.To, link.From, Size(axis, link.To));
					break;
				default:
					yield return (axis, link.From, link.To, 0);
					yield return (axis, link.To, link.From, 0);
					break;
			}
		}
	}

	/// <summary>
	/// Moves rooms until <paramref name="link"/> leads the way it says, and keeps it so. False, with nothing moved, when no
	/// move does, or when only one that makes other exits longer does and it may not (<paramref name="mayStretch"/>).
	/// </summary>
	private bool TryHold(Link link, bool mayStretch)
	{
		int[][] before = [[.. _cell[X]], [.. _cell[Y]], [.. _cell[Z]]];
		var held = new List<(int Axis, int Room, int Beyond)>();
		var stretch = 0L;
		foreach (var (axis, room, beyond, gap) in Asks(link))
		{
			if (Cheapest(axis, room, beyond, gap) is { } shift && ((stretch += shift.Stretch) <= 0 || mayStretch))
			{
				Apply(axis, shift);
				Tie(axis, room, beyond, gap, link);
				held.Add((axis, room, beyond));
				continue;
			}
			foreach (var (heldAxis, heldRoom, heldBeyond) in held) Untie(heldAxis, heldRoom, heldBeyond, link);
			for (var each = X; each <= Z; each++) before[each].CopyTo(_cell[each], 0);
			return false;
		}
		return true;
	}

	private void Apply(int axis, Shift shift)
	{
		for (var i = 0; i < shift.Rooms.Length; i++) _cell[axis][shift.Rooms[i]] = shift.To[i];
	}

	/// <summary>The shift that takes the rooms of <paramref name="shift"/> back to where they stand now.</summary>
	private Shift Back(int axis, Shift shift) => shift with { To = [.. shift.Rooms.Select(room => _cell[axis][room])] };

	/// <summary>
	/// The cheaper way to have <paramref name="beyond"/> at least <paramref name="gap"/> past <paramref name="room"/>:
	/// push the one on, or the other back. Null when neither can move.
	/// </summary>
	private Shift? Cheapest(int axis, int room, int beyond, int gap)
	{
		if (_cell[axis][beyond] >= _cell[axis][room] + gap) return Shift.None;
		var on = Push(axis, beyond, _cell[axis][room] + gap, stop: room, up: true);
		var back = Push(axis, room, _cell[axis][beyond] - gap, stop: beyond, up: false);
		return (on, back) switch
		{
			(null, _) => back,
			(_, null) => on,
			_ => on.Cost <= back.Cost ? on : back,
		};
	}

	/// <summary>
	/// Takes <paramref name="start"/> to <paramref name="at"/> with every room the order makes go along. Null when that
	/// would move a stored cell, or <paramref name="stop"/> (-1 for none), which means the order contradicts itself.
	/// </summary>
	private Shift? Push(int axis, int start, int at, int stop, bool up)
	{
		if (_fixed[start]) return null;
		var cell = _cell[axis];
		var arcs = up ? _beyond[axis] : _short[axis];
		_push++;
		_moved.Clear();
		var (head, tail, waiting, possible) = (0, 0, 0, true);
		Take(start, at);
		while (waiting > 0 && possible)
		{
			var room = _queue[head];
			head = head == _count ? 0 : head + 1;
			waiting--;
			_queued[room] = false;
			_work += arcs[room].Count + 1;
			if (_moved.Count > _mostMoved)
			{
				(_stopped, possible) = (true, false);
				break;
			}
			foreach (ref readonly var arc in CollectionsMarshal.AsSpan(arcs[room]))
			{
				var need = up ? _next[room] + arc.Gap : _next[room] - arc.Gap;
				var now = _mark[arc.Room] == _push ? _next[arc.Room] : cell[arc.Room];
				if (up ? now >= need : now <= need) continue;
				if (arc.Room == stop || _fixed[arc.Room])
				{
					possible = false;
					break;
				}
				Take(arc.Room, need);
			}
		}
		for (; waiting > 0; waiting--)
		{
			_queued[_queue[head]] = false;
			head = head == _count ? 0 : head + 1;
		}
		return possible ? new([.. _moved], [.. _moved.Select(room => _next[room])], Stretch(cell)) : null;

		void Take(int room, int to)
		{
			if (_mark[room] != _push)
			{
				_mark[room] = _push;
				_moved.Add(room);
			}
			_next[room] = to;
			if (_queued[room]) return;
			_queued[room] = true;
			_queue[tail] = room;
			tail = tail == _count ? 0 : tail + 1;
			waiting++;
		}
	}

	/// <summary>How much longer the exits of the rooms in this push get in all.</summary>
	private long Stretch(int[] cell)
	{
		var stretch = 0L;
		foreach (var room in _moved)
		{
			foreach (var index in _at[room])
			{
				var link = _links[index];
				var other = link.Other(room);
				if (link.Broken || !_placed[other]) continue;
				var both = _mark[other] == _push;
				// Counted once, from the lower of two that both move.
				if (both && other < room) continue;
				stretch += Math.Abs(_next[room] - (both ? _next[other] : cell[other])) - Math.Abs(cell[room] - cell[other]);
			}
		}
		return stretch;
	}
}
