namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Ground of different heights: where the higher ends, the cliff under its edge and the shadow it throws.</summary>
public abstract partial class TileDrawing
{
	/// <summary>The height of a corner with no place, until the nearest place gives it one.</summary>
	private const int Nowhere = int.MinValue;

	/// <summary>How far down the picture a cliff goes for the least difference in height, and for any difference at the most, in tiles.</summary>
	private const float LeastCliff = 0.3f, MostCliff = 0.8f;

	/// <summary>The difference in height, past the least, at which a cliff is half way between the two.</summary>
	private const float HalfCliff = 2f;

	/// <summary>How wide the cliff at the left or right side of high ground is, and how far the shadow past its right side reaches, as a share of the cliff below it.</summary>
	private const float SideCliff = 0.25f, CliffShadow = 0.6f;

	/// <summary>How dark the shadow beside a cliff is.</summary>
	private const float CliffDusk = 0.75f;

	/// <summary>The height of each of <see cref="_places"/>; null when all the ground is level.</summary>
	private readonly int[]? _heights;

	/// <summary>The height of the ground at each pixel, padding included; null when all of it is level.</summary>
	private protected readonly int[]? _tall;

	/// <summary>The height <see cref="Shares"/> found for its pixel.</summary>
	private protected int _level;

	/// <summary>
	/// Whether the ground is for a view that raises it. High ground then ends exactly at the sides of its places, where that view puts the cliffs, and has none drawn on it.
	/// </summary>
	private bool _upright;

	/// <summary>The pixel of a cliff at each pixel, as the set's pictures have it, and 0 where there is none. Empty when all the ground is level.</summary>
	private protected int[] _cliff = [];

	/// <summary>How dark the shadow of a cliff is on each pixel, 0 to 1. Empty when all the ground is level.</summary>
	private protected float[] _dusk = [];

	/// <summary>How high the ground a thing stands on is: that of the place its foot is on, or past the end of the land that of the place it belongs to.</summary>
	private int HeightUnder(Thing thing)
	{
		var (x, y) = _lattice.At(thing.X, thing.Y - 1);
		return _grid.Lowest + (_spans.TryGetValue((x, y), out var span) ? span.Deck : _grid[x, y] >= 0 ? HeightAt(x, y) : thing.Height);
	}

	private int HeightAt(int x, int y) => _grid.Heights.GetValueOrDefault((x, y));

	/// <summary>
	/// Settles which height a pixel between places of different heights has, and leaves the ground there to the places of that height,
	/// so that no ground goes on across a cliff. Gives that height.
	/// </summary>
	private int Terrace(int px, int py, Span<int> kinds, Span<float> shares, Span<int> heights)
	{
		var nearest = 0;
		var straight = false;
		for (var k = 0; k < kinds.Length; k++)
		{
			if (shares[k] > shares[nearest]) nearest = k;
			straight |= _set.Layers[kinds[k]].Straight;
		}

		var level = true;
		for (var k = 0; k < heights.Length; k++)
		{
			if (heights[k] == Nowhere) heights[k] = heights[nearest];
			level &= heights[k] == heights[0];
		}

		if (level) return heights[0];
		var shown = heights[nearest];
		if (!_upright && !straight)
		{
			// The edge of high ground is as ragged as that of any ground laid over another.
			var stray = Ragged(_x0 + px, _y0 + py) * LandStray;
			var highest = Nowhere;
			for (var k = 0; k < heights.Length; k++)
			{
				var share = 0f;
				for (var other = 0; other < heights.Length; other++) if (heights[other] >= heights[k]) share += shares[other];
				if (shares[k] > 0 && heights[k] > highest && share - 0.5f + stray > 0) highest = heights[k];
			}

			var lowest = int.MaxValue;
			for (var k = 0; k < heights.Length; k++) if (shares[k] > 0) lowest = Math.Min(lowest, heights[k]);
			shown = highest == Nowhere ? lowest : highest;
		}

		var (of, all) = (-1, 0f);
		for (var k = 0; k < heights.Length; k++)
		{
			if (heights[k] != shown) continue;
			all += shares[k];
			if (of < 0 || shares[k] > shares[of]) of = k;
		}

		for (var k = 0; k < heights.Length; k++) (kinds[k], shares[k]) = heights[k] == shown ? (kinds[k], shares[k] / all) : (kinds[of], 0);
		return shown;
	}

	/// <summary>Whether two pixels are on ground of the same height.</summary>
	private protected bool Level(int at, int other) => _tall is null || _tall[at] == _tall[other];

	/// <summary>How far down the picture a cliff goes, in pixels, where the ground above it is <paramref name="higher"/> than that below.</summary>
	private int Cliff(int higher) => Math.Max(2, (int)Math.Round(_side * (LeastCliff + (MostCliff - LeastCliff) * (higher - 1) / (higher - 1 + HalfCliff))));

	/// <summary>How far down a cliff goes that starts at pixel <paramref name="edge"/> of the higher ground: less beside a road through it, and not at all on the road.</summary>
	private int Cliff(int higher, int edge) => _gap.Length == 0 ? Cliff(higher) : (int)MathF.Round(Cliff(higher) * (1 - _gap[edge]));

	/// <summary>
	/// The falling water at each pixel of a cliff that a liquid runs down: its layer plus 1, and in the next bits how high it is and how far down the pixel is.
	/// 0 for none, and empty when nothing falls anywhere.
	/// </summary>
	private int[] _falls = [];

	/// <summary>Whether a liquid falls somewhere.</summary>
	private protected bool Falling => _falls.Length > 0;

	/// <summary>The pixel of a waterfall in a frame; 0 where there is none.</summary>
	private protected int Fall(int at, int frame) => _falls.Length == 0 || _falls[at] is 0 and var fall ? 0 : Fall(_falls[at], at, frame);

	private int Fall(int fall, int at, int frame) => _set.FallOf((fall & 0xff) - 1).At(fall >> 24 == 0 ? _x0 + at % _w : _y0 + at / _w, fall >> 16 & 0xff, fall >> 8 & 0xff, frame);

	/// <summary>
	/// Draws a pixel of a cliff: as falling water where a liquid at <paramref name="edge"/> comes to a liquid below it, which is <paramref name="step"/> further.
	/// </summary>
	private void Down(int at, int edge, int step, int column, int row, int rows, bool shaded = false)
	{
		var (from, to) = (_layer[edge], _layer[edge + step]);
		if (from >= 0 && to >= 0 && _set.Layers[from].Falls && _set.Layers[to] is { Liquid: true } or { Falls: true })
		{
			if (_falls.Length == 0) _falls = new int[_layer.Length];
			_falls[at] = _set.Whole(from) + 1 | rows << 8 | row << 16 | (Math.Abs(step) == 1 ? 1 << 24 : 0);
			_cliff[at] = Fall(at, 0);
			return;
		}

		var face = Face(edge, column, row, rows);
		_cliff[at] = shaded ? _set.Shaded(face) : face;
	}

	private int Beside(int cliff) => Math.Max(1, (int)Math.Round(cliff * SideCliff));

	/// <summary>
	/// Works out the cliffs and their shadows. The cliff on the lower side of high ground faces the reader and hides part of the ground below
	/// it. Those at its left and right are narrow, and behind it only a dark line shows.
	/// </summary>
	private protected void Raise(Ways ways)
	{
		if (_tall is null) return;
		(_cliff, _dusk) = (new int[_layer.Length], new float[_layer.Length]);
		Slope(ways);
		int[] heights = [.. _tall.Where((_, at) => _layer[at] >= 0).Distinct().Order()];
		if (heights.Length < 2) return;
		var line = Math.Max(1, _side / 16);
		// Where ground of each height was last met on the way along a row or a column.
		var last = new int[heights.Length];
		for (var x = 0; x < _w; x++)
		{
			Along(x, _w, _h, (at, from, higher) =>
			{
				var cliff = Cliff(higher, at - from * _w);
				if (from > cliff) return false;
				if (_upright) _dusk[at] = CliffDusk * (1 - (float)from / cliff);
				else Down(at, at - from * _w, _w, _x0 + at % _w, from - 1, cliff);
				return true;
			});
			Along(x + (_h - 1) * _w, -_w, _h, (at, from, _) =>
			{
				if (from > line || _upright || _cliff[at] != 0 || _gap.Length > 0 && _gap[at + from * _w] > 0.5f) return false;
				_dusk[at] = CliffDusk;
				return true;
			});
		}

		for (var y = 0; y < _h; y++)
		{
			Along(y * _w, 1, _w, (at, from, higher) =>
			{
				var cliff = Cliff(higher, at - from);
				if (cliff == 0) return false;
				var wide = _upright ? 0 : Beside(cliff);
				if (_cliff[at] != 0 || from > wide + cliff * CliffShadow) return false;
				if (from <= wide) Down(at, at - from, 1, _y0 + at / _w, from - 1, wide, shaded: true);
				else _dusk[at] = Math.Max(_dusk[at], CliffDusk * (1 - (from - wide) / (cliff * CliffShadow + 1)));
				return true;
			});
			Along(y * _w + _w - 1, -1, _w, (at, from, higher) =>
			{
				var cliff = Cliff(higher, at + from);
				if (cliff == 0) return false;
				var wide = Beside(cliff);
				if (_upright || _cliff[at] != 0 || from > wide) return false;
				Down(at, at + from, -1, _y0 + at / _w, from - 1, wide);
				return true;
			});
		}

		// Goes over pixels in a line, and at each tries the higher ground passed on the way, the nearest first: how far back it is, and how much higher.
		void Along(int start, int step, int count, Func<int, int, int, bool> found)
		{
			Array.Fill(last, -1);
			for (var i = 0; i < count; i++)
			{
				var at = start + i * step;
				if (_layer[at] < 0) continue;
				var own = Array.BinarySearch(heights, _tall[at]);
				last[own] = i;
				for (var before = int.MaxValue; ;)
				{
					var nearest = -1;
					for (var other = own + 1; other < heights.Length; other++)
						if (last[other] >= 0 && last[other] < before && (nearest < 0 || last[other] > last[nearest])) nearest = other;
					if (nearest < 0 || i - last[nearest] > _side || found(at, i - last[nearest], heights[nearest] - heights[own])) break;
					before = last[nearest];
				}
			}
		}
	}

	/// <summary>
	/// The pixel of the cliff under the ground at <paramref name="above"/>, <paramref name="row"/> rows down one that is <paramref name="rows"/> high. The top and the
	/// foot of the strip stay as they are, and its middle is repeated or left out to fit.
	/// </summary>
	private int Face(int above, int column, int row, int rows)
	{
		var strip = _set.FaceOf(_layer[above]);
		var (top, foot) = ((strip.Height + 1) / 2, strip.Height / 2);
		if (rows < strip.Height) (top, foot) = ((rows + 1) / 2, rows / 2);
		var from = row < top ? row : row >= rows - foot ? strip.Height - (rows - row) : strip.Height / 4 + (row - top) % Math.Max(1, strip.Height / 2);
		return strip.At(TileNoise.Mod(column, strip.Width), from);
	}
}
