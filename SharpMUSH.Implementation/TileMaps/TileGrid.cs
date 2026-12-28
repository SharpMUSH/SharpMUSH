namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What each place of a box of a map is drawn as (<see cref="TileSet.Code"/>), bottom row first; -1 where nothing is, and everywhere outside the box.</summary>
public sealed record TileGrid(int Left, int Bottom, int Width, int Height, short[] Codes)
{
	/// <summary>What stands on single places instead of what their ground has, by the number of its loan (<see cref="TileSet.Loans"/>).</summary>
	public Dictionary<(int X, int Y), int> Items { get; } = [];

	/// <summary>
	/// The ground under what single places are drawn as, by its <see cref="TileSet.Code"/>, where the map names it: water under a bridge,
	/// snow under an inn. A place that is itself a ground with tiles of its own has no other under it.
	/// </summary>
	public Dictionary<(int X, int Y), int> Under { get; } = [];

	/// <summary>The places drawn as ground alone, with nothing standing on them.</summary>
	public HashSet<(int X, int Y)> Bare { get; } = [];

	/// <summary>How far to the right of the middle of its place, and below it, an item stands, in tiles.</summary>
	public Dictionary<(int X, int Y), (float Across, float Down)> Off { get; } = [];

	/// <summary>How high the ground of single places is; 0 for one that is not listed. Only the differences between places show.</summary>
	public Dictionary<(int X, int Y), int> Heights { get; } = [];

	/// <summary>Gives a place a height. A place at 0 is not kept in <see cref="Heights"/>.</summary>
	internal void Raise((int X, int Y) place, int height)
	{
		Heights.Remove(place);
		if (height != 0) Heights[place] = height;
	}

	/// <summary>What has been taken off every one of <see cref="Heights"/>, so that level ground is drawn the same at any height.</summary>
	public int Lowest { get; set; }

	/// <summary>
	/// Whether an empty place is the air beside a floor above the ground: what ends there has its rim and the face of its cliff, as it does beside
	/// lower ground. Otherwise the drawing just stops there.
	/// </summary>
	public bool Open { get; init; }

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
		var (left, bottom, right, top) = lattice.Near(set, px, py, width, height);
		return Empty(left, bottom, right, top);
	}
}
