namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// A liquid that falls down a cliff, in the colours of its own picture and its foam: streaks that move down, a bright line at the top, and spray at the foot.
/// It repeats from left to right and from top to bottom.
/// </summary>
/// <param name="Streaks">One tile of the streaks as they are in the first frame.</param>
/// <param name="Bright">The brightest colour of the liquid.</param>
/// <param name="Frames">In how many frames the streaks move down by a tile.</param>
internal sealed record TileFall(TileSet.Art Streaks, int Bright, int Frames)
{
	/// <summary>How many streaks a tile has across, and how many bright and dark parts there are down each.</summary>
	private const int Across = 16, Parts = 2;

	/// <summary>How much of a fall is spray at its foot, at the most, in tiles.</summary>
	private const float Spray = 0.25f;

	public static TileFall Of(TileSet set, TileSet.Layer layer)
	{
		var side = set.Side;
		var colours = Sorted(layer.Tiles.Pixels.AsSpan(0, layer.Tiles.Pixels.Length / layer.Frames));
		var bright = layer.Foam is { } foam && Sorted(foam.Pixels) is { Count: > 0 } spray ? spray[^1] : colours[^1];
		var (dark, body, light) = (colours[colours.Count / 10], colours[colours.Count / 2], colours[colours.Count * 9 / 10]);
		// A liquid in one colour has streaks of its foam.
		if (light == body) light = bright;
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

		return new(streaks, bright, Math.Max(1, set.Frames));

		List<int> Sorted(ReadOnlySpan<int> pixels) => [.. pixels.ToArray().Where(pixel => set.Smooth ? pixel >>> 24 > 127 : pixel != 0).Select(pixel => set.Smooth ? pixel | 255 << 24 : pixel).OrderBy(Light)];

		float Light(int pixel) => SmoothDrawing.Channels(set.Smooth ? pixel : set.Palettes[0].Colours[pixel]) is var colour ? 0.299f * colour.X + 0.587f * colour.Y + 0.114f * colour.Z : 0;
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
					if (At(x, row, 4 * side, frame) is var pixel && (y < side || pixel == Bright)) strip.Pixels[(frame * (side + spray) + y) * side + x] = pixel;
			}
		}

		return new(new("fall") { Frames = frames }, strip);
	}

	/// <summary>The pixel in a column, <paramref name="row"/> rows down a fall that is <paramref name="rows"/> high.</summary>
	public int At(int column, int row, int rows, int frame)
	{
		var side = Streaks.Width;
		column = TileNoise.Mod(column, side);
		if (row < Math.Max(1, side / 24)) return Bright;
		// The spray is higher in some columns than in others, and in every frame in other ones.
		var spray = Math.Min(rows / 2f, Spray * side) * (float)TileNoise.Share(frame % Frames, column * Across / side, 0, TileNoise.Fall);
		return rows - row <= Math.Max(1, spray) ? Bright : Streaks.At(column, TileNoise.Mod(row - side * (frame % Frames) / Frames, side));
	}
}
