using SharpMUSH.Library.API;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The pictures of a high bridge on one place, for a view that raises the ground.</summary>
/// <param name="Deck">The road, seen from above.</param>
/// <param name="Edge">The edge of the bridge below the road, one tile long.</param>
/// <param name="Pier">The side of a pier, one tile wide.</param>
/// <param name="Half">Half the width of the road, in tiles.</param>
internal sealed record SpanCovers(TileSet.Cover Deck, TileSet.Cover Edge, TileSet.Cover Pier, float Half)
{
	public static SpanCovers Of(TileSet set, TileLattice lattice, TileSpan span)
	{
		var opposite = lattice.Sides / 2;
		// The same road that goes straight on, which has the edge and the width of every other piece of it.
		if (span.Leads != (1 | 1 << opposite) || span.Lanes != 0)
			return set.SpanOf(lattice, span with { Leads = 1 | 1 << opposite, Lanes = 0 }) with { Deck = Cover("deck", set.Deck(lattice, span)) };
		var (side, deck) = (set.Side, set.Deck(lattice, span));
		var (tx, ty) = lattice.Centre(lattice.Around[0].X, lattice.Around[0].Y);
		var length = MathF.Sqrt(tx * tx + ty * ty);
		var (ux, uy) = (tx / length, ty / length);
		var (rows, half) = (Math.Max(2, (int)MathF.Round(TileDrawing.SpanEdge * side)), 0f);
		var edge = new TileSet.Art(side, rows, new int[side * rows]);
		var pier = new TileSet.Art(side, side, new int[side * side]);
		while (At(0, half) != 0) half++;
		for (var x = 0; x < side; x++)
		{
			// The middle of the place is where the picture starts, as the pictures of cliffs do.
			var along = x < length / 2 ? x : x - side;
			// The edge has the colours of the side of the road, and the piers those half way to its middle, where no line is painted.
			var (outer, inner) = (Enumerable.Range(0, (int)half + 2).Select(away => At(along, away)).LastOrDefault(pixel => pixel != 0), At(along, half / 2));
			for (var y = 0; y < rows; y++) edge.Pixels[y * side + x] = outer != 0 ? set.Shaded(outer) : x > 0 ? edge.Pixels[y * side + x - 1] : 0;
			for (var y = 0; y < side; y++) pier.Pixels[y * side + x] = inner != 0 ? set.Shaded(inner) : x > 0 ? pier.Pixels[y * side + x - 1] : 0;
		}

		return new(Cover("deck", deck), Cover("edge", edge), Cover("pier", pier), half / side);

		// The pixel so far along the road from the middle of the place, and so far to its side.
		int At(float along, float away)
		{
			var (x, y) = (deck.Width / 2 + (int)MathF.Floor(along * ux - away * uy), deck.Height / 2 + (int)MathF.Floor(along * uy + away * ux));
			return x < 0 || y < 0 || x >= deck.Width || y >= deck.Height ? 0 : deck.At(x, y);
		}

		static TileSet.Cover Cover(string name, TileSet.Art art) => new(new(name), art);
	}
}

/// <summary>What a view that raises the ground draws besides it: where roads climb, where a liquid falls down a cliff, and the high bridges.</summary>
internal sealed class TileRelief
{
	private readonly HashSet<TileSlope> _slopes = [];
	private readonly Dictionary<((int X, int Y) From, (int X, int Y) To), int> _falls = [];
	private readonly Dictionary<(int X, int Y), TileSpan> _spans = [];

	public IReadOnlyCollection<TileSlope> Slopes => _slopes;

	/// <summary>The layer of the liquid that falls from one place to another beside it.</summary>
	public IReadOnlyDictionary<((int X, int Y) From, (int X, int Y) To), int> Falls => _falls;

	public IReadOnlyDictionary<(int X, int Y), TileSpan> Spans => _spans;

	public void Add(IEnumerable<TileSlope> slopes, IEnumerable<((int X, int Y) From, (int X, int Y) To, int Layer)> falls, IEnumerable<((int X, int Y) Place, TileSpan Span)> spans)
	{
		_slopes.UnionWith(slopes);
		foreach (var (from, to, layer) in falls) _falls[(from, to)] = layer;
		foreach (var (place, span) in spans) _spans[place] = span;
	}

	/// <summary>The sheet with the pictures this needs, and what the portal reads to draw them.</summary>
	/// <param name="types">What a place of each terrain type is, by its <see cref="TileSet.Code"/>.</param>
	/// <param name="address">Gives the address the sheet is served at.</param>
	public MapCliffsDto Drawn(TileSet set, TileLattice lattice, IReadOnlyDictionary<string, int> types, Func<TileSheet, string, string> address)
	{
		var falls = _falls.OrderBy(fall => fall.Key).Select(fall => (fall.Key.From, fall.Key.To, Strip: set.FallStrip(fall.Value))).ToList();
		var spans = _spans.OrderBy(span => span.Key).Select(span => (Place: span.Key, Span: span.Value, Covers: set.SpanOf(lattice, span.Value))).ToList();
		// The address names the pictures in the order they are on the sheet.
		var (liquids, kinds) = (_falls.Values.Distinct().Order().ToList(), _spans.Values.DistinctBy(Kind).OrderBy(Kind).ToList());
		var sheet = falls.Count + spans.Count == 0 ? set.CliffSheet : set.SheetOf([.. liquids.Select(set.FallStrip), .. kinds.Select(span => set.SpanOf(lattice, span)).SelectMany(covers => (TileSet.Cover[])[covers.Deck, covers.Edge, covers.Pier])]);
		var name = string.Concat([.. liquids.Select(layer => $"|fall {layer}"), .. kinds.Select(span => $"|bridge {lattice.Slant} {Kind(span)}")]);
		return new(address(sheet, $"cliffs{name}"), sheet.Cuts, types.ToDictionary(type => type.Key, type => set.CliffUnder(type.Value)))
		{
			Slopes = _slopes.Count == 0 ? null : [.. _slopes.OrderBy(slope => (slope.From, slope.To)).SelectMany(slope =>
				(int[])[slope.From.X, slope.From.Y, slope.To.X, slope.To.Y, (int)(2 * slope.Start), (int)(2 * slope.Length), Thousandths(slope.Half), (slope.Left ? 1 : 0) + (slope.Right ? 2 : 0)])],
			Falls = falls.Count == 0 ? null : [.. falls.SelectMany(fall => (int[])[fall.From.X, fall.From.Y, fall.To.X, fall.To.Y, sheet.Number(fall.Strip)])],
			Bridges = spans.Count == 0 ? null : [.. spans.SelectMany(span => (int[])[span.Place.X, span.Place.Y, span.Span.Under, span.Span.Leads, span.Span.Lanes, Thousandths(span.Covers.Half),
				sheet.Number(span.Covers.Deck), sheet.Number(span.Covers.Edge), span.Span.Passed ? -1 : sheet.Number(span.Covers.Pier)])],
		};

		static (int, int, int) Kind(TileSpan span) => (span.Code, span.Leads, span.Lanes);
		static int Thousandths(float tiles) => (int)Math.Round(tiles * 1000);
	}
}

public abstract partial class TileDrawing
{
	/// <summary>Adds what a view that raises the ground draws in a rectangle; roads that climb into it or out of it too.</summary>
	internal static void Relief(TileRelief relief, TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		if (grid.Heights.Count == 0) return;
		var drawing = Of(set, lattice, grid, seed, left, top, width, height);
		relief.Add(new Ways(drawing).Slopes().Where(slope => Inside(slope.From) || Inside(slope.To)), drawing.Falls().Where(fall => Inside(fall.From)),
			drawing._spans.Where(span => Inside(span.Key)).Select(span => (span.Key, span.Value with { Deck = grid.Lowest + span.Value.Deck, Under = grid.Lowest + span.Value.Under })));

		bool Inside((int X, int Y) place)
		{
			var (x, y) = lattice.Centre(place.X, place.Y);
			return x >= left && x < left + width && y >= top && y < top + height;
		}
	}

	/// <summary>Where a liquid falls from a place to a lower one beside it that has a liquid too, and the layer of it.</summary>
	private IEnumerable<((int X, int Y) From, (int X, int Y) To, int Layer)> Falls()
	{
		for (var y = _grid.Bottom; y < _grid.Bottom + _grid.Height; y++)
		{
			for (var x = _grid.Left; x < _grid.Left + _grid.Width; x++)
			{
				if (HeightAt(x, y) == 0 || BaseLayer(x, y) is not (>= 0 and var layer) || !_set.Layers[layer].Falls) continue;
				foreach (var (dx, dy) in _lattice.Around.Take(_lattice.Sides))
				{
					var to = (X: x + dx, Y: y + dy);
					if (HeightAt(to.X, to.Y) < HeightAt(x, y) && BaseLayer(to.X, to.Y) is >= 0 and var below && _set.Layers[below] is { Liquid: true } or { Falls: true }) yield return ((x, y), to, layer);
				}
			}
		}
	}
}
