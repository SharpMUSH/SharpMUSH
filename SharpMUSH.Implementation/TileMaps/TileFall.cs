namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// A liquid that falls down a cliff, in the colours of its own picture and its foam: streaks that move down, a bright line at the top, and spray at the foot.
/// It repeats from left to right and from top to bottom. In a smooth set its colours run into each other, as those of the set's pictures do.
/// </summary>
/// <param name="Streaks">One tile of the streaks as they are in the first frame.</param>
/// <param name="Bright">The brightest colour of the liquid.</param>
/// <param name="Frames">In how many frames the streaks move down by a tile.</param>
/// <param name="Smooth">Whether it is for a smooth set.</param>
internal sealed record TileFall(TileSet.Art Streaks, int Bright, int Frames, bool Smooth)
{
	/// <summary>How many streaks a tile has across, and how many bright and dark parts there are down each.</summary>
	private const int Across = 16, Parts = 2;

	/// <summary>How much of a fall is spray at its foot, at the most, in tiles.</summary>
	private const float Spray = 0.25f;

	/// <summary>How many streaks a tile of a smooth set has.</summary>
	private const int SoftStreaks = 40;

	public static TileFall Of(TileSet set, TileSet.Layer layer)
	{
		var side = set.Side;
		var colours = Sorted(layer.Tiles.Pixels.AsSpan(0, layer.Tiles.Pixels.Length / layer.Frames));
		var bright = layer.Foam is { } foam && Sorted(foam.Pixels) is { Count: > 0 } spray ? spray[^1] : colours[^1];
		var (dark, body, light) = (colours[colours.Count / 10], colours[colours.Count / 2], colours[colours.Count * 9 / 10]);
		// A liquid in one colour has streaks of its foam.
		if (light == body) light = bright;
		if (set.Smooth) return new(Blended(side, dark, body, light, bright), bright, Math.Max(1, set.Frames), true);
		var streaks = new TileSet.Art(side, side, [.. Enumerable.Repeat(body, side * side)]);
		for (var column = 0; column < side; column++)
		{
			var streak = column * Across / side;
			for (var part = 0; part < 2 * Parts; part++)
			{
				var (start, long_) = (TileNoise.At(0, streak, part, TileNoise.Fall) % side, side / 8 + TileNoise.At(1, streak, part, TileNoise.Fall) % Math.Max(1, side / 3));
				for (var y = 0; y < long_; y++) streaks.Pixels[(start + y) % side * side + column] = part % 2 == 0 ? dark : TileNoise.At(2, streak, part, TileNoise.Fall) % 4 == 0 ? bright : light;
			}
		}

		return new(streaks, bright, Math.Max(1, set.Frames), false);

		List<int> Sorted(ReadOnlySpan<int> pixels) => [.. pixels.ToArray().Where(pixel => set.Smooth ? pixel >>> 24 > 127 : pixel != 0).Select(pixel => set.Smooth ? pixel | 255 << 24 : pixel).OrderBy(Light)];

		float Light(int pixel) => SmoothDrawing.Channels(set.Smooth ? pixel : set.Palettes[0].Colours[pixel]) is var colour ? 0.299f * colour.X + 0.587f * colour.Y + 0.114f * colour.Z : 0;
	}

	/// <summary>One tile of streaks that are brightest or darkest in their middle and fade out all around.</summary>
	private static TileSet.Art Blended(int side, int dark, int body, int light, int bright)
	{
		var tones = new float[side * side];
		for (var streak = 0; streak < SoftStreaks; streak++)
		{
			var (middle, start) = (Share(0) * side, (int)(Share(1) * side));
			var (half, rows) = (side * (0.02f + 0.04f * Share(2)), (int)(side * (0.3f + 0.6f * Share(3))));
			var tone = streak % 2 == 0 ? -1f : streak % 8 == 1 ? 1.8f : 1f;
			for (var column = (int)MathF.Ceiling(middle - half); column <= middle + half; column++)
			{
				var across = MathF.Cos((column - middle) / half * MathF.PI / 2);
				for (var row = 0; row < rows; row++)
					tones[(start + row) % side * side + TileNoise.Mod(column, side)] += tone * across * MathF.Sin((row + 0.5f) / rows * MathF.PI);
			}

			float Share(int what) => (float)TileNoise.Share(what, streak, 0, TileNoise.Fall);
		}

		return new(side, side, [.. tones.Select(tone => tone < 0 ? Blend(body, dark, Math.Min(1, -tone)) : tone <= 1 ? Blend(body, light, tone) : Blend(light, bright, Math.Min(1, tone - 1)))]);
	}

	private static int Blend(int from, int to, float share)
	{
		var colour = System.Numerics.Vector3.Lerp(SmoothDrawing.Channels(from), SmoothDrawing.Channels(to), share);
		return 255 << 24 | (int)MathF.Round(colour.X) << 16 | (int)MathF.Round(colour.Y) << 8 | (int)MathF.Round(colour.Z);
	}

	/// <summary>
	/// The fall for a view that raises the ground, one tile wide, with its frames one below another. The first tile of each is the streaks, which go on
	/// for as far down as the fall is high. The last quarter is the spray over the foot of it, and its lowest row the bright line at the top.
	/// </summary>
	public TileSet.Cover Strip()
	{
		var side = Streaks.Width;
		var (spray, frames) = (side / 4, Math.Min(4, Frames));
		var strip = new TileSet.Art(side, (side + spray) * frames, new int[side * (side + spray) * frames]);
		for (var frame = 0; frame < frames; frame++)
		{
			for (var y = 0; y < side + spray; y++)
			{
				// The middle of a fall that is high enough for none of the rest to reach it, and its lowest rows.
				var row = y < side ? 2 * side + y : 4 * side - spray + y - side;
				for (var x = 0; x < side; x++)
				{
					strip.Pixels[(frame * (side + spray) + y) * side + x] = y < side ? At(x, row, 4 * side, frame)
						: White(x, row, 4 * side, frame) is > 0 and var white ? Smooth ? Bright & 0xffffff | (int)(255 * white) << 24 : Bright : 0;
				}
			}
		}

		return new(new("fall") { Frames = frames }, strip);
	}

	/// <summary>The pixel in a column, <paramref name="row"/> rows down a fall that is <paramref name="rows"/> high.</summary>
	public int At(int column, int row, int rows, int frame)
	{
		var (side, white) = (Streaks.Width, White(column, row, rows, frame));
		if (white >= 1) return Bright;
		var streak = Streaks.At(TileNoise.Mod(column, side), TileNoise.Mod(row - side * (frame % Frames) / Frames, side));
		return white > 0 ? Blend(streak, Bright, white) : streak;
	}

	/// <summary>How much of a pixel is the bright line at the top or the spray at the foot, 0 to 1; one or the other in a pixel set.</summary>
	private float White(int column, int row, int rows, int frame)
	{
		var (side, up) = (Streaks.Width, rows - row);
		column = TileNoise.Mod(column, side);
		// The spray is higher in some columns than in others, and in every frame in other ones.
		var highest = Math.Min(rows / 2f, Spray * side);
		if (!Smooth) return row < Math.Max(1, side / 24) || up <= Math.Max(1, highest * Height(column * Across / side)) ? 1 : 0;
		var (knot, line) = ((float)column * Across / side, side / 16f);
		var (first, part) = ((int)knot, knot - (int)knot);
		var spray = highest * (0.4f + 0.6f * (Height(first) * (1 - part) + Height((first + 1) % Across) * part));
		return Math.Clamp(Math.Max(1 - row / line, 1.2f - up / spray), 0, 1);

		float Height(int at) => (float)TileNoise.Share(frame % Frames, at, 0, TileNoise.Fall);
	}
}
