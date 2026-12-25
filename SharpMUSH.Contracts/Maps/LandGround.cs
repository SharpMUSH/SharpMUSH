using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The grid of places the land maker works on. It holds the area plus at least <see cref="LandMaker.Rim"/> places on every side, so that every
/// place of the area has all its neighbours in the grid. Places are numbered row by row. This class finds neighbours, distances, groups and paths.
/// </summary>
/// <remarks>
/// On a hex map the coordinates run at a slant, so the rectangle of x and y around a wide area is far larger than the area. The grid of a hex map
/// is therefore numbered by <see cref="MapSpaceDto.Lean"/> in place of y (flat top) or x (pointed top). Its size stays about twice the area's,
/// because every second number has no place.
/// </remarks>
internal sealed class LandGround
{
	private readonly bool _hex, _pointy;
	private readonly int _left, _bottom, _width, _height;

	/// <summary>The numbers to add to a place's number to get its neighbours. The neighbour in the opposite direction is half the list further on.</summary>
	public int[] Beside { get; }

	/// <summary>The number of places in the grid. Numbers run from 0 up to, but not including, this.</summary>
	public int Count { get; }

	/// <summary>The numbers of the places in the area, in ascending order.</summary>
	public int[] Area { get; }

	/// <summary>Whether each place is in the area.</summary>
	public bool[] Inside { get; }

	public LandGround(string space, IReadOnlyCollection<(int X, int Y)> area)
	{
		(_hex, _pointy) = (MapSpaces.IsHex(space), space == MapSpaces.PointyHex);
		var cells = area.Select(place => Cell(place.X, place.Y)).ToList();
		// Moving one place in x and one in y changes the lean by 3.
		var (across, up) = !_hex ? (LandMaker.Rim, LandMaker.Rim) : _pointy ? (3 * LandMaker.Rim, LandMaker.Rim) : (LandMaker.Rim, 3 * LandMaker.Rim);
		(_left, _bottom) = (cells.Min(cell => cell.Column) - across, cells.Min(cell => cell.Row) - up);
		(_width, _height) = (cells.Max(cell => cell.Column) + across + 1 - _left, cells.Max(cell => cell.Row) + up + 1 - _bottom);
		Count = _width * _height;
		Beside = _hex ? [Step(1, 0), Step(0, 1), Step(-1, 1), Step(-1, 0), Step(0, -1), Step(1, -1)] : [Step(1, 0), Step(0, 1), Step(-1, 0), Step(0, -1)];
		Inside = new bool[Count];
		foreach (var (x, y) in area) Inside[At(x, y)] = true;
		Area = [.. Enumerable.Range(0, Count).Where(place => Inside[place])];

		int Step(int x, int y) => Cell(x, y) is var (column, row) ? row * _width + column : 0;
	}

	/// <summary>The column and row of the grid a place is in, before the grid's corner is taken off.</summary>
	private (int Column, int Row) Cell(int x, int y) =>
		!_hex ? (x, y) : _pointy ? (MapSpaceDto.Lean(MapSpaces.PointyHex, x, y), y) : (x, MapSpaceDto.Lean(MapSpaces.Hex, x, y));

	public int At(int x, int y) => Cell(x, y) is var (column, row) ? (row - _bottom) * _width + column - _left : -1;

	public (int X, int Y) Place(int at)
	{
		var (column, row) = (at % _width + _left, at / _width + _bottom);
		return !_hex ? (column, row) : _pointy ? ((column - row) / 2, row) : (column, (row - column) / 2);
	}

	/// <summary>Whether (x, y) is in the grid, including the extra places around the area.</summary>
	public bool Holds(int x, int y) => Cell(x, y) is var (column, row) && column >= _left && column < _left + _width && row >= _bottom && row < _bottom + _height;

	/// <summary>The neighbours of a place in the area.</summary>
	public IEnumerable<int> Around(int at) => Beside.Select(step => at + step);

	/// <summary>The position of a place's middle on the map. Neighbouring places are 1 apart.</summary>
	public (double X, double Y) Middle(int at)
	{
		var (x, y) = Place(at);
		return !_hex ? (x, y) : _pointy ? (x + y / 2d, y * 0.8660254) : (x * 0.8660254, y + x / 2d);
	}

	public double Apart(int a, int b)
	{
		var ((ax, ay), (bx, by)) = (Middle(a), Middle(b));
		return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
	}

	/// <summary>
	/// The number of steps from the nearest of <paramref name="from"/> to each place, walking only inside the area; <see cref="int.MaxValue"/> for
	/// a place that can't be reached.
	/// </summary>
	public int[] Steps(IEnumerable<int> from)
	{
		var steps = new int[Count];
		Array.Fill(steps, int.MaxValue);
		var next = new Queue<int>();
		foreach (var at in from)
		{
			if (steps[at] == 0) continue;
			steps[at] = 0;
			next.Enqueue(at);
		}

		while (next.TryDequeue(out var at))
		{
			foreach (var step in Beside)
			{
				var to = at + step;
				if (to < 0 || to >= Count || !Inside[to] || steps[to] != int.MaxValue) continue;
				steps[to] = steps[at] + 1;
				next.Enqueue(to);
			}
		}

		return steps;
	}

	/// <summary>Groups of neighbouring places in the area for which <paramref name="alike"/> is true.</summary>
	public List<List<int>> Groups(Func<int, bool> alike)
	{
		var seen = new bool[Count];
		var groups = new List<List<int>>();
		foreach (var start in Area)
		{
			if (seen[start] || !alike(start)) continue;
			seen[start] = true;
			var group = new List<int> { start };
			for (var i = 0; i < group.Count; i++)
			{
				foreach (var step in Beside)
				{
					var to = group[i] + step;
					if (!Inside[to] || seen[to] || !alike(to)) continue;
					seen[to] = true;
					group.Add(to);
				}
			}

			groups.Add(group);
		}

		return groups;
	}

	/// <summary>
	/// The cheapest path through the area from one of <paramref name="from"/> to a place for which <paramref name="there"/> is true. Both ends are
	/// included and may be outside the area. Empty when there is no path.
	/// </summary>
	/// <param name="cost">The cost of a step, given the place before the current one (or -1), the current place and the next place. Infinity forbids the step.</param>
	public List<int> Way(IEnumerable<int> from, Func<int, bool> there, Func<int, int, int, double> cost)
	{
		var spent = new Dictionary<int, double>();
		var before = new Dictionary<int, int>();
		var next = new PriorityQueue<(int At, double Spent), (double, int)>();
		foreach (var at in from)
		{
			if (!spent.TryAdd(at, 0)) continue;
			before[at] = -1;
			next.Enqueue((at, 0), (0, at));
		}

		while (next.TryDequeue(out var reached, out _))
		{
			var (at, so) = reached;
			if (so > spent[at]) continue;
			if (before[at] >= 0 && there(at))
			{
				var way = new List<int> { at };
				while (before[way[^1]] >= 0) way.Add(before[way[^1]]);
				way.Reverse();
				return way;
			}

			// The path may start and end outside the area but not pass through places outside it.
			if (!Inside[at] && before[at] >= 0) continue;
			foreach (var step in Beside)
			{
				var to = at + step;
				if (to < 0 || to >= Count || !Inside[to] && (!Inside[at] || !there(to))) continue;
				var total = so + cost(before[at], at, to);
				if (double.IsInfinity(total) || spent.TryGetValue(to, out var known) && known <= total) continue;
				(spent[to], before[to]) = (total, at);
				next.Enqueue((to, total), (total, to));
			}
		}

		return [];
	}
}

/// <summary>
/// The random numbers of the land maker. Each one is worked out from the seed, the place and its purpose, not drawn in sequence, so a change in
/// one step does not change the others.
/// </summary>
internal static class LandChance
{
	/// <summary>A random number from 0 up to, but not including, 1.</summary>
	public static double Of(int seed, int x, int y, int purpose)
	{
		var v = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u + (uint)purpose * 3266489917u;
		v = (v ^ (v >> 13)) * 1274126177u;
		v = (v ^ (v >> 15)) * 2654435761u;
		return ((v ^ (v >> 16)) & 0xffffff) / 16777216d;
	}

	/// <summary>
	/// Smooth noise from 0 to 1. It adds three layers: the largest changes about once for each whole number of x and y, the others two and four
	/// times as often.
	/// </summary>
	public static double Soft(int seed, double x, double y, int purpose) =>
		(Smooth(seed, x, y, purpose) * 4 + Smooth(seed, x * 2 + 17.3, y * 2 + 5.1, purpose + 1) * 2 + Smooth(seed, x * 4 + 3.7, y * 4 + 29.9, purpose + 2)) / 7;

	private static double Smooth(int seed, double x, double y, int purpose)
	{
		var (i, j) = ((int)Math.Floor(x), (int)Math.Floor(y));
		var (fx, fy) = (Ease(x - i), Ease(y - j));
		return (Of(seed, i, j, purpose) * (1 - fx) + Of(seed, i + 1, j, purpose) * fx) * (1 - fy)
			+ (Of(seed, i, j + 1, purpose) * (1 - fx) + Of(seed, i + 1, j + 1, purpose) * fx) * fy;
	}

	public static double Ease(double t) => t * t * (3 - 2 * t);
}
