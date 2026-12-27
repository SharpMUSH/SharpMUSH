namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Roads on high bridges. The ground under them is drawn first, then the bridge is laid over it.</summary>
public abstract partial class TileDrawing
{
	/// <summary>How thick the edge of a bridge is that faces the reader, how wide half a pier is, and how far the arch beside a pier reaches, in tiles.</summary>
	internal const float SpanEdge = 0.12f;
	private const float HalfPier = 0.11f, SpanArch = 0.3f;

	/// <summary>How dark the shadow of a bridge is.</summary>
	private const float SpanDusk = 0.7f;

	/// <summary>How far inside its usual edge a road with a ragged edge ends on a bridge, in tiles.</summary>
	private const float Trimmed = 0.09f;

	/// <summary>The high bridges in and around the picture. <see cref="_grid"/> has the ground under them.</summary>
	private protected IReadOnlyDictionary<(int X, int Y), TileSpan> _spans = new Dictionary<(int X, int Y), TileSpan>();

	/// <summary>The bridge that a road goes onto a step from a place on solid ground; null when it goes onto none.</summary>
	private TileSpan? Onto((int X, int Y) from, (int X, int Y) step) => _spans.Count > 0 && !_spans.ContainsKey(from) && _spans.TryGetValue((from.X + step.X, from.Y + step.Y), out var span)
		&& span.Goes(Side((-step.X, -step.Y))) && _set.IsWay(_grid[from.X, from.Y]) ? span : null;

	/// <summary>Whether one of two places beside each other is under a bridge and the other is not low ground, so that no road under the bridge goes there.</summary>
	private bool Below((int X, int Y) from, (int X, int Y) step)
	{
		if (_spans.Count == 0) return false;
		var to = (X: from.X + step.X, Y: from.Y + step.Y);
		return (_spans.TryGetValue(from, out var here), _spans.TryGetValue(to, out var there)) switch
		{
			(true, false) => HeightAt(to.X, to.Y) > here!.Deck - TileSpans.Drop,
			(false, true) => HeightAt(from.X, from.Y) > there!.Deck - TileSpans.Drop,
			_ => false,
		};
	}

	private int Side((int X, int Y) step)
	{
		for (var side = 0; side < _lattice.Sides; side++) if (_lattice.Around[side] == step) return side;
		return -1;
	}

	/// <summary>
	/// The road of a bridge on one place, seen from above, with nothing around it. The middle of the picture is that of the place. Where the set has a
	/// bridge over a liquid for this road, it is that.
	/// </summary>
	internal static TileSet.Art Deck(TileSet set, TileLattice lattice, TileSpan span)
	{
		var size = DeckSize(set.Side, lattice.Hex);
		var (code, over) = set.DeckOf(span.Code);
		var grid = TileGrid.Empty(-3, -3, 3, 3);
		Array.Fill(grid.Codes, (short)(over < 0 ? set.OpenGround : over));
		Put(0, 0);
		for (var side = 0; side < lattice.Sides; side++) if (((span.Leads | span.Lanes) >> side & 1) != 0) Put(lattice.Around[side].X, lattice.Around[side].Y);
		// A wide road goes further along than across, and its lanes go on as this one does.
		if (span.Lanes != 0)
			for (var side = 0; side < lattice.Sides; side++) if (span.Goes(side)) Put(2 * lattice.Around[side].X, 2 * lattice.Around[side].Y);
		for (var lane = 0; lane < lattice.Sides; lane++)
			for (var side = 0; side < lattice.Sides; side++)
				if ((span.Lanes >> lane & 1) != 0 && span.Goes(side)) Put(lattice.Around[lane].X + lattice.Around[side].X, lattice.Around[lane].Y + lattice.Around[side].Y);
		var drawing = Of(set, lattice, grid, 0, -size / 2, -size / 2, size, size);
		var picture = drawing.Painted(true);
		var ways = new Ways(drawing);
		var art = new TileSet.Art(size, size, new int[size * size]);
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				var at = (y + drawing._pad) * drawing._w + x + drawing._pad;
				if (ways.Distance is not { } distance || distance[at] == float.MaxValue || !Own(x - size / 2, y - size / 2)) continue;
				var way = set.Ways[ways.Way[at]].Spec;
				if (distance[at] > way.Width / 2f - (way.Turn ? 0 : Trimmed * set.Side)) continue;
				var from = (y * picture.Width + x) * 4;
				art.Pixels[y * size + x] = set.Smooth
					? 255 << 24 | picture.Pixels[from] << 16 | picture.Pixels[from + 1] << 8 | picture.Pixels[from + 2]
					: picture.Pixels[from] | picture.Pixels[from + 2] << 8;
			}
		}

		return art;

		// On a hex map it goes a little past the place, so that no gap shows between two at a slant.
		bool Own(int x, int y) => lattice.At(x, y) == (0, 0) || lattice.Hex && Enumerable.Range(0, 4).Any(way => lattice.At(x + (way - 1) % 2 * 2, y + (way - 2) % 2 * 2) == (0, 0));

		void Put(int x, int y)
		{
			grid[x, y] = code;
			if (over >= 0) grid.Under[(x, y)] = over;
		}
	}

	/// <summary>How many pixels wide and high the picture of <see cref="Deck"/> is: as large as a place, and a hexagon is a little larger than a tile.</summary>
	private static int DeckSize(int side, bool hex) => hex ? (int)Math.Ceiling(side * 0.6) * 2 : side;

	/// <summary>The bridges over the ground of the picture and <paramref name="around"/> pixels on each side of it, as pixels of the set's pictures: the road of each, and on the map its edge and piers.</summary>
	/// <param name="faced">Whether to add the edge and the piers that face the reader.</param>
	private (int[] Pixels, short[] Over) Bridges(int around, bool faced)
	{
		var (width, height) = (_width + 2 * around, _height + 2 * around);
		// What hangs from a bridge above the picture reaches into it.
		var above = _side;
		var (pixels, over, places) = (new int[width * (height + above)], new short[width * (height + above)], _spans.ToArray());
		for (var number = 0; number < places.Length; number++)
		{
			var ((placeX, placeY), span) = places[number];
			var deck = _set.Deck(_lattice, span);
			var (cx, cy) = _lattice.Centre(placeX, placeY);
			var (left, top) = (cx - deck.Width / 2 - _left + around, cy - deck.Height / 2 - _top + around + above);
			for (var y = Math.Max(0, -top); y < Math.Min(deck.Height, height + above - top); y++)
				for (var x = Math.Max(0, -left); x < Math.Min(deck.Width, width - left); x++)
					if (deck.At(x, y) is not 0 and var pixel) (pixels[(top + y) * width + left + x], over[(top + y) * width + left + x]) = (pixel, (short)(number + 1));
		}

		if (faced)
		{
			var (edge, half, arch) = (Math.Max(2, (int)MathF.Round(SpanEdge * _side)), HalfPier * _side, SpanArch * _side);
			for (var x = 0; x < width; x++)
			{
				for (var y = 0; y < height + above - 1; y++)
				{
					if (over[y * width + x] == 0 || over[(y + 1) * width + x] != 0) continue;
					var ((placeX, placeY), span) = places[over[y * width + x] - 1];
					var away = Math.Abs(_left - around + x + 0.5f - _lattice.Centre(placeX, placeY).X);
					var (pier, rows, from) = (_set.SpanOf(_lattice, span).Pier.Picture, Cliff(span.Deck - span.Under), pixels[y * width + x]);
					for (var row = 1; row <= rows && y + row < height + above && over[(y + row) * width + x] == 0; row++)
					{
						// On the ground at the end of a bridge there is nothing to hold it up.
						if (Ground(x, y + row) > span.Under) break;
						var into = row - edge;
						var bend = into > 0 && into < arch ? arch - MathF.Sqrt(arch * arch - (arch - into) * (arch - into)) : 0;
						if (into > 0 && (span.Passed || away > half + bend)) continue;
						pixels[(y + row) * width + x] = into <= 0 ? _set.Shaded(from) : pier.At(TileNoise.Mod(_left - around + x, _side), TileNoise.Mod(into, _side));
					}

					y++;
				}
			}
		}

		return (pixels[(above * width)..], over[(above * width)..]);

		int Ground(int x, int y)
		{
			var (px, py) = (Math.Clamp(x + _pad - around, 0, _w - 1), Math.Clamp(y - above + _pad - around, 0, _h - 1));
			return _tall is null ? 0 : _tall[py * _w + px];
		}
	}

	/// <summary>The bridges as they are laid over the ground of the flat map; empty when there are none.</summary>
	private protected int[] Bridges() => _spans.Count == 0 || _upright ? [] : Bridges(0, true).Pixels;

	/// <summary>Adds the shadows of the bridges, which fall to the right as those of everything else do.</summary>
	private void ShadeUnder(float[] shaded, bool slanted, int around)
	{
		if (_spans.Count == 0) return;
		var width = _width + 2 * around;
		var (reach, places) = (2 * _side, _spans.Values.ToArray());
		var over = Bridges(around + reach, false).Over;
		var wide = width + 2 * reach;
		for (var at = 0; at < over.Length; at++)
		{
			if (over[at] == 0) continue;
			var span = places[over[at] - 1];
			var drop = Cliff(span.Deck - span.Under);
			// On the flat map the ground under a bridge is drawn below it.
			var (x, y) = (at % wide - reach + (int)(drop * ShadowRight), at / wide - reach + (slanted ? 0 : drop) - (int)(drop * ShadowBack));
			if ((uint)x >= (uint)width || y < 0 || y * width + x >= shaded.Length) continue;
			var ground = _tall![(y + _pad - around) * _w + x + _pad - around];
			if (ground <= span.Under) shaded[y * width + x] = Math.Max(shaded[y * width + x], SpanDusk);
		}
	}
}
