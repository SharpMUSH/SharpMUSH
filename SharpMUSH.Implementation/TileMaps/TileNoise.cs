namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// The chances a drawing takes. Each comes from the map's seed, a place and what it decides, never from a sequence, so a
/// place is drawn the same whatever is drawn before it and whichever picture it falls in.
/// </summary>
internal static class TileNoise
{
	/// <summary>What a chance decides: two that ask about the same place get answers of their own.</summary>
	internal const int Tile = 1, Patch = 2, PatchTile = 3, Variant = 4, Phase = 5, Edge = 7, Stray = 8, Worn = 9, Overlay = 12, Fall = 14, Cover = 16;

	/// <summary>What decides the clumps, the kinds and the small things of a ground: the first for its first picture, and one more for each after that.</summary>
	internal const int Clump = 20000, Kind = 30000, Scatter = 40000;

	/// <summary>How many of the chances from <see cref="Scatter"/> on each entry has: one for the place, and three for each small thing on it.</summary>
	internal const int ScatterChances = 64;

	/// <summary>How far the ragged edges repeat, in pixels.</summary>
	private const int EdgePeriod = 128;

	private static readonly float[] Edges = EdgeTable();

	/// <summary>The patch noise at evenly spread chances, lowest first, so a share of the ground can be asked for exactly.</summary>
	private static readonly double[] PatchShares = Shares();

	/// <summary>A number from 0 to 65535.</summary>
	public static int At(int seed, int x, int y, int purpose)
	{
		var v = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u + (uint)purpose * 3266489917u;
		v = (v ^ (v >> 13)) * 1274126177u;
		v = (v ^ (v >> 15)) * 2654435761u;
		return (int)((v ^ (v >> 16)) & 0xffff);
	}

	/// <summary>A number from 0 up to 1.</summary>
	public static double Share(int seed, int x, int y, int purpose) => At(seed, x, y, purpose) / 65536.0;

	/// <summary>How far an edge strays at a pixel, about -0.5 to 0.5.</summary>
	public static float Ragged(int seed, int x, int y)
	{
		var shift = At(seed, 0, 0, Edge);
		return Edges[Mod(y + (shift >> 8), EdgePeriod) * EdgePeriod + Mod(x + (shift & 0xff), EdgePeriod)];
	}

	/// <summary><see cref="Ragged(int,int,int)"/> between whole pixels.</summary>
	public static float Ragged(int seed, float x, float y)
	{
		var (i, j) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
		var (fx, fy) = (x - i, y - j);
		return (Ragged(seed, i, j) * (1 - fx) + Ragged(seed, i + 1, j) * fx) * (1 - fy)
			+ (Ragged(seed, i, j + 1) * (1 - fx) + Ragged(seed, i + 1, j + 1) * fx) * fy;
	}

	/// <summary>How far inside a patch a point is, in noise; below 0 outside. As <see cref="InPatch"/>, with places between tiles.</summary>
	public static float PatchDepth(int seed, double x, double y, int size, double share, int purpose) => share <= 0 ? -1 : share >= 1 ? 1
		: (float)(PatchShares[(int)(share * PatchShares.Length)] - Smooth(seed, x / size, y / size, purpose));

	/// <summary>Whether the tile at <paramref name="x"/>, <paramref name="y"/> is in a patch, of patches about <paramref name="size"/> tiles across that take up <paramref name="share"/> of the ground.</summary>
	public static bool InPatch(int seed, int x, int y, int size, double share, int purpose)
	{
		if (share <= 0) return false;
		if (share >= 1) return true;
		return Smooth(seed, (double)x / size, (double)y / size, purpose) < PatchShares[(int)(share * PatchShares.Length)];
	}

	/// <summary>
	/// Which of <paramref name="kinds"/> grows at a point: the same over a stretch of land about <paramref name="size"/> tiles across, with a clear
	/// line to the next stretch.
	/// </summary>
	public static int KindAt(int seed, double x, double y, int size, int kinds, int purpose)
	{
		if (kinds <= 1) return 0;
		var (u, v) = (x / size, y / size);
		var (i, j) = ((int)Math.Floor(u), (int)Math.Floor(v));
		var (kind, nearest) = (0, double.MaxValue);
		for (var b = j - 1; b <= j + 1; b++)
		{
			for (var a = i - 1; a <= i + 1; a++)
			{
				var (dx, dy) = (a + Share(seed, a, b, purpose + 1) - u, b + Share(seed, a, b, purpose + 2) - v);
				var distance = dx * dx + dy * dy;
				if (distance < nearest) (kind, nearest) = (At(seed, a, b, purpose) % kinds, distance);
			}
		}

		return kind;
	}

	public static int Mod(int value, int by)
	{
		var left = value % by;
		return left < 0 ? left + by : left;
	}

	private static double Smooth(int seed, double x, double y, int purpose)
	{
		var (i, j) = ((int)Math.Floor(x), (int)Math.Floor(y));
		var (fx, fy) = (Ease(x - i), Ease(y - j));
		return (Share(seed, i, j, purpose) * (1 - fx) + Share(seed, i + 1, j, purpose) * fx) * (1 - fy)
			+ (Share(seed, i, j + 1, purpose) * (1 - fx) + Share(seed, i + 1, j + 1, purpose) * fx) * fy;
	}

	private static double Ease(double t) => t * t * (3 - 2 * t);

	private static double[] Shares()
	{
		var values = new double[4096];
		for (var i = 0; i < values.Length; i++) values[i] = Smooth(0, i % 64 * 0.39 + 0.17, i / 64 * 0.43 + 0.29, Patch);
		Array.Sort(values);
		return values;
	}

	/// <summary>Two layers of soft noise that repeat every <see cref="EdgePeriod"/> pixels either way: bends 16 pixels long, with smaller ones on them.</summary>
	private static float[] EdgeTable()
	{
		var table = new float[EdgePeriod * EdgePeriod];
		foreach (var (cells, weight, purpose) in new[] { (8, 1.0, 5), (4, 0.6, 6) }.Select(layer => (EdgePeriod / (layer.Item1 * 2), layer.Item2, layer.Item3)))
		{
			for (var y = 0; y < EdgePeriod; y++)
			{
				for (var x = 0; x < EdgePeriod; x++)
				{
					var (u, v) = ((double)x * cells / EdgePeriod, (double)y * cells / EdgePeriod);
					var (i, j) = ((int)u, (int)v);
					var (fx, fy) = (Ease(u - i), Ease(v - j));
					double Corner(int a, int b) => Share(0, a % cells, b % cells, 100 + purpose);
					var value = (Corner(i, j) * (1 - fx) + Corner(i + 1, j) * fx) * (1 - fy)
						+ (Corner(i, j + 1) * (1 - fx) + Corner(i + 1, j + 1) * fx) * fy;
					table[y * EdgePeriod + x] += (float)(weight * (value - 0.5) / 1.6);
				}
			}
		}

		return table;
	}
}
