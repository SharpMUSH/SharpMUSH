using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The wall around a town.</summary>
public sealed partial class RoomPlan
{
	/// <summary>How far from the outermost rooms of the town its wall stands: as far as the room next to them is, so that a gate is a room in the wall.</summary>
	private int Ring => _spacing;

	/// <summary>The places of the town's wall.</summary>
	private readonly HashSet<(int X, int Y)> _wall = [];

	/// <summary>The gates that are inside the wall and drawn as street.</summary>
	private readonly HashSet<string> _opened = [];

	/// <summary>The type that draws the wall; null for a map with none.</summary>
	private string? _walled;

	/// <summary>Whether a room is drawn as a gate of the wall that the set has for towns.</summary>
	private bool IsGate(Room room) => _spec.Wall is { } wall && room.Own is { } own
		&& _set.Spec.Grounds.Any(ground => ground.Wall is { Part: TileWallPart.Gate, Of: var of } && of == wall && ground.Types.Contains(own));

	/// <summary>
	/// Lays a wall around the town when one of its rooms is a gate. What the gates close off from the rest of the map is inside: the group of rooms that
	/// exits join without going through a gate, and of those groups the one with the most of the town in it. The wall fills hollows between the
	/// rooms, and leaves a gap at water and at a room beside the town that is not a part of it. A room of water at the edge of the town is outside, so
	/// that a river goes out through the wall and a harbour is in front of it. A gate with rooms of the town on two sides of it is
	/// not in the line of the wall: the street through it has a gate where it crosses the wall. When no exit leads out of such a gate, a street does.
	/// Where the edge of the town goes down in steps from room to room, the wall runs straight past them from corner to corner, if the set has
	/// pictures for that.
	/// </summary>
	private void Enclose(IReadOnlyList<(Room From, Room To)> exits)
	{
		var gates = _rooms.Where(IsGate).Select(room => room.Id).ToHashSet();
		if (gates.Count == 0 || Ground(ground => ground.Id == _spec.Wall) is not { } type) return;
		var town = Groups(exits, gates).MaxBy(group => group.Count(room => room.Land == _built));
		if (town is null || town.All(room => room.Land != _built)) return;
		var water = town.ToLookup(room => _waters.Contains(room.Land));
		var inside = Filled(water[false].SelectMany(CellsOf));
		inside = Filled(inside.Concat(water[true].Where(room => CellsOf(room).All(cell => IsBetween(inside, cell))).SelectMany(CellsOf)));
		var within = _rooms.Where(room => gates.Contains(room.Id) && (CellsOf(room).All(cell => IsBetween(inside, cell)) || Steps.Count(step => Beyond(room, step).Any(inside.Contains)) > 1)).ToList();
		_opened.UnionWith(within.Select(room => room.Id));
		inside = Filled(inside.Concat(within.SelectMany(CellsOf)));
		var past = exits.SelectMany(exit => ((Room, Room)[])[(exit.From, exit.To), (exit.To, exit.From)]).Where(exit => gates.Contains(exit.Item1.Id)).Select(exit => exit.Item2.Id).ToHashSet();
		var others = _rooms.Except(town).Where(room => !gates.Contains(room.Id) && !past.Contains(room.Id)).ToList();
		var slopes = _set.Spec.Grounds.First(ground => ground.Id == _spec.Wall).Wall is { Diagonal: >= 0 } ? Slopes(inside) : [];
		foreach (var (x, y) in slopes.SelectMany(slope => slope.Places())) Raise(x, y);
		foreach (var (cellX, cellY) in inside)
		{
			for (var along = -Ring; along <= Ring; along++)
				foreach (var (x, y) in ((int, int)[])[(along, Ring), (along, -Ring), (Ring, along), (-Ring, along)]) Raise(cellX * _spacing + x, cellY * _spacing + y);
		}

		if (_wall.Count == 0) return;
		_walled = type;
		var ways = exits.Concat(exits.Select(exit => (From: exit.To, To: exit.From))).ToLookup(exit => exit.From.Id, exit => exit.To);
		foreach (var gate in within.Where(gate => ways[gate.Id].All(to => gates.Contains(to.Id) || town.Contains(to)))) LeadOut(gate, inside);

		void Raise(int x, int y)
		{
			if (!IsInside(x, y) && !(Outside(x, y) is { } land && _waters.Contains(land)) && !others.Any(room => room.Holds(x, y, 1))) _wall.Add((x, y));
		}

		bool IsInside(int x, int y)
		{
			var (left, bottom) = ((int)Math.Floor((double)x / _spacing), (int)Math.Floor((double)y / _spacing));
			for (var atY = bottom; atY <= bottom + 1; atY++)
				for (var atX = left; atX <= left + 1; atX++)
					if (inside.Contains((atX, atY)) && Math.Max(Math.Abs(atX * _spacing - x), Math.Abs(atY * _spacing - y)) < Ring) return true;
			return slopes.Any(slope => slope.Holds(x, y));
		}
	}

	/// <summary>
	/// Lays a street from a gate at the edge of the town out through the wall, on a side with nothing beside it. It goes straight on from the rest of the town
	/// when it can, and is as wide as the street it goes on from.
	/// </summary>
	private void LeadOut(Room gate, HashSet<(int X, int Y)> inside)
	{
		var free = Steps.Where(step => Beyond(gate, step).All(cell => !inside.Contains(cell) && !_cells.ContainsKey(cell)))
			.OrderByDescending(step => Beyond(gate, (-step.X, -step.Y)).Any(inside.Contains)).ToList();
		if (free is not [var (stepX, stepY), ..]) return;
		var (x, y) = (stepX > 0 ? gate.Right : gate.Left, stepY > 0 ? gate.Top : gate.Bottom);
		var kind = _kinds.GetValueOrDefault((x, y), _spec.Exit);
		for (var step = 0; step <= Ring + 1; step++)
			if (_streets.Add((x + step * stepX, y + step * stepY))) _kinds[(x + step * stepX, y + step * stepY)] = kind;
	}

	/// <summary>The cells beside a room on one side of it.</summary>
	private static IEnumerable<(int X, int Y)> Beyond(Room room, (int X, int Y) step) => CellsOf(room).Select(cell => (X: cell.X + step.X, Y: cell.Y + step.Y)).Except(CellsOf(room));

	/// <summary>A place in the edge of a town where the wall cuts across the corner between two rooms that are diagonal to each other.</summary>
	/// <param name="X">The place in the corner, which the steps in the edge go around.</param>
	/// <param name="Right">On which side of the corner the town is: 1 for the east, -1 for the west.</param>
	/// <param name="Up">The same for the north and the south.</param>
	/// <param name="Length">How far from the corner the wall starts and ends.</param>
	private readonly record struct Slope(int X, int Y, int Right, int Up, int Length)
	{
		/// <summary>The places of the wall.</summary>
		public IEnumerable<(int X, int Y)> Places()
		{
			for (var step = 0; step <= Length; step++) yield return (X - step * Right, Y - (Length - step) * Up);
		}

		/// <summary>Whether a place is between the wall and the corner.</summary>
		public bool Holds(int x, int y) => ((X - x) * Right, (Y - y) * Up) is ( >= 0 and var across, >= 0 and var down) && across + down < Length;
	}

	/// <summary>The slopes around a town: at each empty cell with the town on two sides that touch at a corner, and not on the other two.</summary>
	private List<Slope> Slopes(HashSet<(int X, int Y)> inside) =>
	[
		.. from cell in inside.SelectMany(cell => Steps.Select(step => (X: cell.X + step.X, Y: cell.Y + step.Y))).Distinct()
			where !inside.Contains(cell) && !_cells.ContainsKey(cell)
			from side in ((int X, int Y)[])[(1, 1), (1, -1), (-1, 1), (-1, -1)]
			where inside.Contains((cell.X + side.X, cell.Y)) && inside.Contains((cell.X, cell.Y + side.Y))
				&& !inside.Contains((cell.X - side.X, cell.Y)) && !inside.Contains((cell.X, cell.Y - side.Y))
			select new Slope(cell.X * _spacing, cell.Y * _spacing, side.X, side.Y, Ring),
	];

	/// <summary>The groups of rooms that exits join, without those in <paramref name="apart"/>.</summary>
	private List<List<Room>> Groups(IReadOnlyList<(Room From, Room To)> exits, HashSet<string> apart)
	{
		var beside = exits.Concat(exits.Select(exit => (From: exit.To, To: exit.From))).ToLookup(exit => exit.From.Id, exit => exit.To);
		var (seen, groups) = (new HashSet<string>(apart), new List<List<Room>>());
		foreach (var first in _rooms)
		{
			if (!seen.Add(first.Id)) continue;
			var group = new List<Room> { first };
			for (var at = 0; at < group.Count; at++) group.AddRange(beside[group[at].Id].Where(next => seen.Add(next.Id)));
			groups.Add(group);
		}

		return groups;
	}

	/// <summary><paramref name="town"/> with every empty cell that has some of it on two opposite sides, one or two cells away.</summary>
	private HashSet<(int X, int Y)> Filled(IEnumerable<(int X, int Y)> town)
	{
		var cells = town.ToHashSet();
		for (var next = cells.ToList(); next.Count > 0;)
		{
			next = [.. next.SelectMany(cell => from step in Steps from far in (int[])[1, 2] select (X: cell.X + far * step.X, Y: cell.Y + far * step.Y)).Distinct()
				.Where(cell => !cells.Contains(cell) && !_cells.ContainsKey(cell) && IsBetween(cells, cell))];
			cells.UnionWith(next);
		}

		return cells;
	}

	private static readonly (int X, int Y)[] Steps = [(1, 0), (0, 1), (-1, 0), (0, -1)];

	/// <summary>Whether a cell has some of <paramref name="cells"/> on two opposite sides, one or two cells away.</summary>
	private static bool IsBetween(HashSet<(int X, int Y)> cells, (int X, int Y) cell)
	{
		return Steps.Take(2).Any(step => IsAt(step.X, step.Y) && IsAt(-step.X, -step.Y));

		bool IsAt(int dx, int dy) => cells.Contains((cell.X + dx, cell.Y + dy)) || cells.Contains((cell.X + 2 * dx, cell.Y + 2 * dy));
	}
}
