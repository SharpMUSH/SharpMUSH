namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The land on a tile set's small picture: its own sample, or made-up land that shows what a tile set holds: its grounds from the lowest at the shore to the highest inland, and a way across.</summary>
public static class TileSample
{
	/// <summary>The set's own sample for a picture of just its places, with the bare ground at its sides going on past them.</summary>
	public static (TileGrid Grid, int Left, int Top, int Width, int Height) Own(TileSet set)
	{
		var rows = set.Spec.Sample;
		var (width, height) = (rows[0].Count * set.Side, rows.Count * set.Side);
		var (left, top) = (-set.Side / 2, set.Side / 2 - height);
		var grid = TileGrid.Around(set, TileLattice.Square(set.Side), left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
		{
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
			{
				var (column, line) = (Math.Clamp(x, 0, rows[0].Count - 1), Math.Clamp(y, 0, rows.Count - 1));
				var code = set.Code(rows[rows.Count - 1 - line][column]);
				grid[x, y] = (x, y) == (column, line) ? code : Bare(set, code);
			}
		}

		return (grid, left, top, width, height);
	}

	/// <summary>The ground <paramref name="code"/> stands on, when it stands on another.</summary>
	private static int Bare(TileSet set, int code) =>
		code < 0 || code >= set.Grounds.Count ? code : set.Grounds.TakeWhile(ground => ground.Layer != set.Grounds[code].Layer).Count();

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
