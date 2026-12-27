namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Roads that go up and down between places of different heights.</summary>
public abstract partial class TileDrawing
{
	/// <summary>
	/// How far from the middle of a road the ground beside it slopes, in tiles: on a square map to the sides of its places, and a little less where
	/// it goes across a corner; on a hex map to the middle of the road next to it.
	/// </summary>
	private const float SquareReach = 0.5f, CornerReach = 0.45f, HexReach = 0.43f;

	/// <summary>How many steps of height a road climbs in one place where it has room to start further away, and in how many places at the most.</summary>
	private const int RiseInPlace = 2, MostPlaces = 2;

	/// <summary>How many tiles a road rises for each step of height, for the light on the ground beside it, and how dark the steepest part of that is.</summary>
	private const float SlopeRise = 0.25f, SlopeDusk = 0.6f;

	/// <summary>How many lines there are across a place of a sloping road, for the least and the greatest rise.</summary>
	private const int LeastSteps = 4, MostSteps = 7;

	/// <summary>How wide the bank beside a sloping road is where it faces left or right, as a share of one that faces the reader.</summary>
	private const float SideBank = 0.4f;

	/// <summary>How much lower a cliff is at each pixel because a road goes through it, 0 to 1. Empty when no road slopes.</summary>
	private float[] _gap = [];

	/// <summary>The slopes of the roads between the places in a rectangle, those that go in and out of it included.</summary>
	public static IEnumerable<TileSlope> Slopes(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		var relief = new TileRelief();
		Relief(relief, set, lattice, grid, seed, left, top, width, height);
		return relief.Slopes;
	}

	/// <summary>
	/// Works out where roads slope: how much lower the cliffs beside them are, lines across the road where it climbs, and the shadow on ground beside it
	/// that slopes away from the light, which comes from the top left as it does on the cliffs. On the flat map the road has banks as well.
	/// </summary>
	private void Slope(Ways ways)
	{
		var slopes = ways.Slopes().ToList();
		if (slopes.Count == 0) return;
		_gap = new float[_layer.Length];
		var risen = new float[_layer.Length];
		var lines = slopes.Exists(slope => slope is { Hex: true, Left: true } or { Hex: true, Right: true }) ? new float[_layer.Length] : null;
		foreach (var slope in slopes) Slope(ways, slope, risen, lines);
		if (lines is not null) Contours(risen, lines);
		for (var y = 1; y < _h - 1; y++)
		{
			for (var x = 1; x < _w - 1; x++)
			{
				var at = y * _w + x;
				if (_gap[at] <= 0 || _cliff[at] != 0 || ways.On(at)) continue;
				var falls = Slant(at, 1) + Slant(at, _w);
				if (falls < 0) _dusk[at] = Math.Max(_dusk[at], Math.Min(SlopeDusk, -falls * SlopeRise * _side));
			}
		}

		// How much the ground rises from one pixel to the next, over ground of one height.
		float Slant(int at, int step) => Level(at - step, at + step) && Level(at, at + step) ? (risen[at + step] - risen[at - step]) / 2 : 0;
	}

	/// <summary>The lines on a slope between three places of a hex map, which run where the ground has the same height.</summary>
	/// <param name="lines">How many there are for each step of height at a pixel; 0 for none.</param>
	private void Contours(float[] risen, float[] lines)
	{
		var line = Math.Max(1, _side / 16);
		for (var y = line; y < _h; y++)
		{
			for (var x = line; x < _w; x++)
			{
				var at = y * _w + x;
				if (lines[at] > 0 && (Crosses(at - line) || Crosses(at - line * _w))) _dusk[at] = 1;

				bool Crosses(int other) => lines[other] > 0 && Count(other) != Count(at);

				int Count(int pixel) => (int)MathF.Floor((_tall![pixel] + risen[pixel]) * lines[at] + 0.5f);
			}
		}
	}

	/// <param name="risen">Takes how much higher the ground at each pixel is than the rest of its place.</param>
	/// <param name="lines">Takes how many lines there are for each step of height where the ground is an even slope between three places of a hex map.</param>
	private void Slope(Ways ways, TileSlope slope, float[] risen, float[]? lines)
	{
		var ((cx, cy), (tx, ty)) = (_lattice.Centre(slope.From.X, slope.From.Y), _lattice.Centre(slope.To.X, slope.To.Y));
		// The ground under a bridge stays level.
		var bridged = false;
		var (low, high) = (Road(slope.From, slope.To), Road(slope.To, slope.From));
		var (start, end) = (Math.Min(0, slope.Start), Math.Max(1, slope.Start + slope.Length));
		var length = MathF.Sqrt((tx - cx) * (tx - cx) + (ty - cy) * (ty - cy));
		var (ux, uy) = ((tx - cx) / length, (ty - cy) / length);
		// The lines are counted from the side between the places, so that one is on it.
		var line = Math.Max(1, _side / 16);
		var steps = Math.Min(MostSteps, LeastSteps - 1 + Math.Abs(high - low));
		var apart = Math.Max(line + 1, (int)MathF.Round(Math.Min(1, slope.Length) * length / steps));
		var (reach, x0, y0) = ((slope.Hex && (slope.Left || slope.Right) ? _side : _side / 2) + 1, cx - _x0 + 0.5f, cy - _y0 + 0.5f);
		var ((left, right), (top, bottom)) = (Range(cx - _x0, tx - cx, _w), Range(cy - _y0, ty - cy, _h));
		for (var py = top; py < bottom; py++)
		{
			for (var px = left; px < right; px++)
			{
				var (x, y, at) = (px + 1 - x0, py + 1 - y0, py * _w + px);
				var (along, across) = ((x * ux + y * uy) / length, (y * ux - x * uy) / _side);
				if (_layer[at] < 0 || along < start || along > end || bridged && _spans.ContainsKey(_lattice.At(_x0 + px, _y0 + py))) continue;
				var (follows, done) = slope.At(along, across);
				if (follows <= 0) continue;
				_gap[at] = Math.Max(_gap[at], follows);
				var above = low + (high - low) * done - _tall![at];
				risen[at] += follows * above;
				if (lines is not null && slope.Hex && (across < 0 ? slope.Left : slope.Right))
				{
					lines[at] = Math.Max(lines[at], (float)steps / Math.Abs(high - low));
				}
				else if (ways.On(at))
				{
					if (done is > 0 and < 1 && TileNoise.Mod((int)MathF.Floor((along - 0.5f) * length), apart) < line) _dusk[at] = 1;
				}
				else if (!_upright)
				{
					// A road through higher ground has walls that face it; on lower ground its banks face away from it.
					var side = across < 0 == above < 0 ? 1 : -1;
					Bank(at, -uy * side, ux * side, Cliff(Math.Abs(high - low)) * Math.Abs(above / (high - low)), (int)MathF.Floor((Math.Abs(across) - slope.Half) * _side), above < 0);
				}
			}
		}

		// A road may be the one on a bridge or one that goes through under it.
		int Road((int X, int Y) place, (int X, int Y) other)
		{
			if (!_spans.TryGetValue(place, out var span) || !span.Goes(Side((other.X - place.X, other.Y - place.Y)))) return HeightAt(place.X, place.Y);
			bridged = true;
			return span.Deck;
		}

		(int From, int To) Range(int centre, int step, int size)
		{
			var (first, last) = (centre + start * step, centre + end * step);
			return (Math.Max(0, (int)MathF.Floor(Math.Min(first, last)) - reach), Math.Min(size, (int)MathF.Ceiling(Math.Max(first, last)) + reach));
		}
	}

	/// <summary>Draws a pixel of the bank beside a road, <paramref name="row"/> pixels from its edge. It is as deep as a cliff where it faces the reader, and narrow at the sides.</summary>
	/// <param name="faceX">Which way it faces, across the map.</param>
	/// <param name="faceY">Which way it faces, down the map.</param>
	/// <param name="deep">How deep it is where it faces the reader.</param>
	/// <param name="up">Whether it goes up from the road.</param>
	private void Bank(int at, float faceX, float faceY, float deep, int row, bool up)
	{
		var rows = (int)MathF.Round(deep * (SideBank + (faceY > 0 ? 1 - SideBank : SideBank) * faceY));
		row = Math.Max(0, row);
		if (row >= rows) return;
		var face = Face(at, Along(faceX, faceY, _x0 + at % _w, _y0 + at / _w), up ? rows - 1 - row : row, rows);
		_cliff[at] = faceX > 0.5f ? _set.Shaded(face) : face;
	}
}
