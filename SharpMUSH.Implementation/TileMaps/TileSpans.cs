namespace SharpMUSH.Implementation.TileMaps;

/// <summary>A place where a road runs high over lower ground.</summary>
/// <param name="Deck">The height of the road.</param>
/// <param name="Under">The height of the ground below it.</param>
/// <param name="Code">What the road is, by its <see cref="TileSet.Code"/>.</param>
/// <param name="Leads">Where it goes: a bit for each of <see cref="TileLattice.Around"/> that is across a side.</param>
/// <param name="Lanes">Where another lane of it is beside this one, in the same bits.</param>
/// <param name="Passed">Whether another road goes through below, so that no pier is in its way.</param>
public sealed record TileSpan(int Deck, int Under, int Code, int Leads, int Lanes, bool Passed)
{
	/// <summary>Whether the road goes on that way (<see cref="Leads"/>).</summary>
	public bool Goes(int side) => side >= 0 && (Leads >> side & 1) != 0;
}

/// <summary>
/// The high bridges of a map: the places of roads that have ground at least <see cref="Drop"/> lower on both sides. The ground goes on under those,
/// and the road is laid over it on its own.
/// </summary>
/// <param name="Ground">The map with the ground under each bridge in place of the road.</param>
/// <param name="Places">The bridges.</param>
internal sealed record TileSpans(TileGrid Ground, IReadOnlyDictionary<(int X, int Y), TileSpan> Places)
{
	/// <summary>How much lower the ground on both sides of a road is at the least when the road is a bridge. A road that is less high has banks.</summary>
	public const int Drop = 2;

	private static readonly Dictionary<(int X, int Y), TileSpan> None = [];

	public static TileSpans Of(TileSet set, TileLattice lattice, TileGrid grid)
	{
		if (set.WayKinds.Count == 0 || !grid.Heights.Values.Any(height => height >= Drop)) return new(grid, None);
		var found = new Dictionary<(int X, int Y), (TileSpan Span, int Ground)>();
		foreach (var place in grid.Heights.Keys) if (At(set, lattice, grid, place) is { } span) found[place] = span;
		// A bridge is level. Where the road on it would change height, it is on solid ground.
		var level = found.Where(entry => Enumerable.Range(0, lattice.Sides).All(side => !entry.Value.Span.Goes(side) || !found.TryGetValue(Step(lattice, entry.Key, side), out var next) || next.Span.Deck == entry.Value.Span.Deck)).ToList();
		if (level.Count == 0) return new(grid, None);
		var ground = Copy(grid);
		foreach (var (place, (span, code)) in level)
		{
			ground[place.X, place.Y] = code;
			ground.Under.Remove(place);
			if (span.Under == 0) ground.Heights.Remove(place);
			else ground.Heights[place] = span.Under;
		}

		return new(ground, level.ToDictionary(entry => entry.Key, entry => entry.Value.Span));
	}

	private static (int X, int Y) Step(TileLattice lattice, (int X, int Y) place, int side) => (place.X + lattice.Around[side].X, place.Y + lattice.Around[side].Y);

	private static TileGrid Copy(TileGrid grid)
	{
		var copy = new TileGrid(grid.Left, grid.Bottom, grid.Width, grid.Height, [.. grid.Codes]) { Lowest = grid.Lowest, Open = grid.Open };
		foreach (var (place, item) in grid.Items) copy.Items[place] = item;
		foreach (var (place, under) in grid.Under) copy.Under[place] = under;
		foreach (var (place, off) in grid.Off) copy.Off[place] = off;
		foreach (var (place, height) in grid.Heights) copy.Heights[place] = height;
		copy.Bare.UnionWith(grid.Bare);
		return copy;
	}

	/// <summary>The bridge at a place and what the ground under it is; null when the road there is on the ground.</summary>
	private static (TileSpan, int)? At(TileSet set, TileLattice lattice, TileGrid grid, (int X, int Y) place)
	{
		var code = grid[place.X, place.Y];
		if (!set.IsWay(code) || grid.Bare.Contains(place)) return null;
		var deck = Height(place);
		var goes = Enumerable.Range(0, lattice.Sides).Where(side => Road(Step(lattice, place, side)) && !Low(Step(lattice, place, side))).ToList();
		return Straight() ?? Single();

		int Height((int X, int Y) at) => grid.Heights.GetValueOrDefault(at);
		bool Road((int X, int Y) at) => grid[at.X, at.Y] is var other && set.IsWay(other) && set.RunsInto(code, other) && !grid.Bare.Contains(at);
		bool Low((int X, int Y) at) => grid[at.X, at.Y] >= 0 && !grid.Bare.Contains(at) && Height(at) <= deck - Drop;

		// On a square map, a road that goes straight on, with any other lanes of it beside this one.
		(TileSpan, int)? Straight()
		{
			if (lattice.Hex) return null;
			foreach (var ahead in goes.Where(side => side < 2 && goes.Contains(side + 2)))
			{
				var (left, right) = (Beside(ahead + 1), Beside((ahead + 3) % 4));
				if (left is not { } one || right is not { } other || one.Lanes + other.Lanes >= TileDrawing.Broadest) continue;
				var lanes = (one.Lanes > 0 ? 1 << ahead + 1 : 0) | (other.Lanes > 0 ? 1 << (ahead + 3) % 4 : 0);
				return Made([one.Place, other.Place], 1 << ahead | 1 << ahead + 2, lanes, one.Lanes + other.Lanes == 0);
			}

			return null;

			((int X, int Y) Place, int Lanes)? Beside(int side)
			{
				var at = Step(lattice, place, side);
				for (var lanes = 0; lanes < TileDrawing.Broadest; lanes++, at = Step(lattice, at, side))
				{
					if (Low(at)) return (at, lanes);
					if (!Road(at) || Height(at) != deck) return null;
				}

				return null;
			}
		}

		// A single road, which may bend and meet others: between any two ways it goes the ground is low.
		(TileSpan, int)? Single()
		{
			if (goes.Count < 2) return null;
			var low = new List<(int X, int Y)>();
			for (var i = 0; i < goes.Count; i++)
			{
				var (from, to) = (goes[i], goes[(i + 1) % goes.Count]);
				var between = Enumerable.Range(1, (to - from + lattice.Sides - 1) % lattice.Sides).Select(step => Step(lattice, place, (from + step) % lattice.Sides)).ToList();
				if (lattice.Hex ? !between.Exists(Low) : !between.TrueForAll(Low)) return null;
				if (between.Count == 0)
				{
					var ((ax, ay), (bx, by)) = (lattice.Around[from], lattice.Around[to]);
					if (!Low((place.X + ax + bx, place.Y + ay + by))) return null;
					between.Add((place.X + ax + bx, place.Y + ay + by));
				}

				low.AddRange(between.Where(Low));
			}

			return Made(low, goes.Sum(side => 1 << side), 0, true);
		}

		(TileSpan, int) Made(List<(int X, int Y)> low, int leads, int lanes, bool alone)
		{
			var under = low.Min(Height);
			var ground = Ground(low, under, alone);
			return (new(deck, under, code, leads, lanes, set.IsWay(ground)), ground);
		}

		// What the ground below is: the road or the water that goes through under the bridge, else what most of the ground beside it is.
		int Ground(List<(int X, int Y)> low, int under, bool alone)
		{
			if (grid.Under.TryGetValue(place, out var named) && set.IsOwnGround(named)) return named;
			var beside = low.Select(at => (At: at, Code: grid[at.X, at.Y])).ToList();
			foreach (var ((x, y), other) in beside)
			{
				// With other lanes beside this one, the two places are not as far away on both sides.
				var far = alone ? beside.Exists(one => one == ((2 * place.X - x, 2 * place.Y - y), other)) : beside.TrueForAll(one => one.Code == other);
				if (far && beside.TrueForAll(one => one.Code != other || Height(one.At) == under) && (set.IsWay(other) || Liquid(other))) return other;
			}

			var grounds = beside.Select(one => Land(one.Code)).Where(ground => ground >= 0).ToList();
			var dry = grounds.Where(ground => !Liquid(ground)).ToList();
			return (dry.Count > 0 ? dry : grounds).CountBy(ground => ground).OrderByDescending(count => count.Value).ThenBy(count => count.Key).Select(count => count.Key).FirstOrDefault(set.OpenGround);
		}

		bool Liquid(int ground) => set.IsOwnGround(ground) && set.Layers[set.Grounds[ground].Layer].Liquid;
		int Land(int other) => set.IsOwnGround(other) ? other : other >= 0 && other < set.Grounds.Count && !set.Grounds[other].Anywhere ? set.GroundOf(set.Grounds[other].Layer) : -1;
	}
}
