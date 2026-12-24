using SharpMUSH.Library.API;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Where the places of a map fall in its picture, in pixels: place (x, y) is centred at x·A + y·B, with north up and so
/// B pointing up the picture. Square places are 16 by 16. Hexagons are 16 wide or high with rows 14 apart, which is
/// within a hundredth of regular and keeps every centre on a whole pixel.
/// </summary>
public sealed record TileLattice(int Ax, int Ay, int Bx, int By, bool Hex)
{
	public static readonly TileLattice Square = new(16, 0, 0, -16, false);
	public static readonly TileLattice FlatHex = new(14, -8, 0, -16, true);
	public static readonly TileLattice PointyHex = new(16, 0, 8, -14, true);

	/// <summary>The lattice of a <see cref="MapSpaces"/> kind; null for one whose places do not touch.</summary>
	public static TileLattice? For(string space) => space switch
	{
		MapSpaces.Square => Square,
		MapSpaces.Hex => FlatHex,
		MapSpaces.PointyHex => PointyHex,
		_ => null,
	};

	/// <summary>The steps to the places that touch one: across a side, and on a square map across a corner too.</summary>
	public IReadOnlyList<(int X, int Y)> Around { get; } = Hex
		? [(1, 0), (0, 1), (-1, 1), (-1, 0), (0, -1), (1, -1)]
		: [(1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1)];

	/// <summary>How many of <see cref="Around"/>, from the first, are across a side.</summary>
	public int Sides { get; } = Hex ? 6 : 4;

	public (int X, int Y) Centre(int x, int y) => (x * Ax + y * Bx, x * Ay + y * By);

	/// <summary>The place coordinates of a point in the picture.</summary>
	public (double X, double Y) Place(double px, double py)
	{
		double area = Ax * By - Ay * Bx;
		return ((px * By - py * Bx) / area, (py * Ax - px * Ay) / area);
	}

	/// <summary>The box of places whose centres may lie in a rectangle of the picture.</summary>
	public (int Left, int Bottom, int Right, int Top) Box(int px, int py, int width, int height)
	{
		var corners = new[] { Place(px, py), Place(px + width, py), Place(px, py + height), Place(px + width, py + height) };
		return ((int)Math.Floor(corners.Min(c => c.X)), (int)Math.Floor(corners.Min(c => c.Y)),
			(int)Math.Ceiling(corners.Max(c => c.X)), (int)Math.Ceiling(corners.Max(c => c.Y)));
	}
}
