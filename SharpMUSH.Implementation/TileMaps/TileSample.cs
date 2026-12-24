namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Made-up land that shows what a tile set holds: its grounds from the lowest at the shore to the highest inland, and a way across.</summary>
public static class TileSample
{
	/// <summary>Land for a picture whose bottom left corner is the middle of place 0, 0.</summary>
	public static TileGrid Land(TileSet set, int width, int height)
	{
		var grid = TileGrid.Around(set, TileLattice.Square(set.Side), 0, -height, width, height);
		var (across, up) = (width / set.Side, height / set.Side);
		var grounds = set.Grounds.Count;
		if (grounds == 0) return grid;
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
		{
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
			{
				// Height climbs from the left, with bends in it, and each ground has a band as wide as the next.
				var climb = (double)(x + 1) / (across + 2) + Math.Sin(y * 0.55 + 0.6) * 0.07 + Math.Sin(x * 0.8 + y * 0.35) * 0.04;
				grid[x, y] = Math.Clamp((int)(climb * grounds), 0, grounds - 1);
			}
		}

		if (set.WayKinds.Count == 0) return grid;
		for (var x = grid.Left; x < grid.Left + grid.Width; x++) grid[x, up / 3] = grounds;
		return grid;
	}
}
