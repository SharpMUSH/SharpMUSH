namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What each place of a box of a map is drawn as (<see cref="TileSet.Code"/>), bottom row first; -1 where nothing is, and everywhere outside the box.</summary>
public sealed record TileGrid(int Left, int Bottom, int Width, int Height, short[] Codes)
{
	public static TileGrid Empty(int left, int bottom, int right, int top)
	{
		var codes = new short[(right - left + 1) * (top - bottom + 1)];
		Array.Fill(codes, (short)-1);
		return new(left, bottom, right - left + 1, top - bottom + 1, codes);
	}

	public int this[int x, int y]
	{
		get => (uint)(x - Left) < (uint)Width && (uint)(y - Bottom) < (uint)Height ? Codes[(y - Bottom) * Width + x - Left] : -1;
		set => Codes[(y - Bottom) * Width + x - Left] = (short)value;
	}

	/// <summary>The box of places a picture of <paramref name="set"/> needs: those in it, and those that reach into it.</summary>
	public static TileGrid Around(TileSet set, TileLattice lattice, int px, int py, int width, int height)
	{
		var (left, bottom, right, top) = lattice.Box(px - set.Reach, py - set.Reach, width + 2 * set.Reach, height + 2 * set.Reach);
		// Two places more: what a place is drawn as takes its neighbours, and a road's ground takes theirs.
		return Empty(left - 2, bottom - 2, right + 2, top + 2);
	}
}
