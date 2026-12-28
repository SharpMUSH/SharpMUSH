using System.Globalization;
using System.Text;
using SharpMUSH.Library.API;

namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>Where a map's squares or hexagons are in the units the World map is drawn in (<c>MapViewRoom</c>), as SVG.</summary>
public sealed class TabletopShapes(string space)
{
	/// <summary>The side of a square, and the width of a hexagon from corner to corner.</summary>
	public const double Cell = 96;

	private const double HexSide = Cell / 2;
	private static readonly double Root3 = Math.Sqrt(3);

	private bool IsHex => space is MapSpaces.Hex or MapSpaces.PointyHex;

	/// <summary>The middle of a square.</summary>
	public (double X, double Y) Centre(int x, int y) => space switch
	{
		MapSpaces.Hex => (1.5 * HexSide * x, -(y + x / 2.0) * Root3 * HexSide),
		MapSpaces.PointyHex => (Root3 * HexSide * (x + y / 2.0), -1.5 * HexSide * y),
		_ => ((x + 0.5) * Cell, -(y + 0.5) * Cell),
	};

	/// <summary>The middle of a token that is <paramref name="size"/> squares wide and has its lowest, leftmost square at x, y.</summary>
	public (double X, double Y) Centre(int x, int y, int size)
	{
		var (left, bottom) = Centre(x, y);
		var (right, top) = Centre(x + size - 1, y + size - 1);
		return ((left + right) / 2, (bottom + top) / 2);
	}

	/// <summary>The square a token of that size stands on when its middle is dropped at a point.</summary>
	public (int X, int Y) At(double pointX, double pointY, int size = 1)
	{
		var (middleX, middleY) = Centre(0, 0, size);
		var (firstX, firstY) = Centre(0, 0);
		var (x, y) = (pointX - middleX + firstX, pointY - middleY + firstY);
		return space switch
		{
			MapSpaces.Hex => Nearest(x / (1.5 * HexSide), -y / (Root3 * HexSide) - x / (3 * HexSide)),
			MapSpaces.PointyHex => Nearest(x / (Root3 * HexSide) + y / (3 * HexSide), -y / (1.5 * HexSide)),
			_ => ((int)Math.Floor(x / Cell), (int)Math.Floor(-y / Cell)),
		};
	}

	/// <summary>The hexagon a point is in: the three coordinates of a hexagon add up to nothing, so the one rounded furthest is the other two's.</summary>
	private static (int X, int Y) Nearest(double x, double y)
	{
		var third = -x - y;
		var (nearX, nearY, nearThird) = (Math.Round(x), Math.Round(y), Math.Round(third));
		var (offX, offY, offThird) = (Math.Abs(nearX - x), Math.Abs(nearY - y), Math.Abs(nearThird - third));
		if (offX > offY && offX > offThird) nearX = -nearY - nearThird;
		else if (offY > offThird) nearY = -nearX - nearThird;
		return ((int)nearX, (int)nearY);
	}

	/// <summary>The squares under a token of that size.</summary>
	public static IEnumerable<(int X, int Y)> Under(int x, int y, int size) => Enumerable.Range(0, size * size).Select(at => (x + at % size, y + at / size));

	/// <summary>How many squares apart two are, with corner steps counted as the stage counts them: <c>one</c>, <c>alternate</c> or <c>none</c>.</summary>
	public double Distance((int X, int Y) from, (int X, int Y) to, string diagonal)
	{
		var (across, along) = (Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
		if (IsHex) return (across + along + Math.Abs(to.X - from.X + to.Y - from.Y)) / 2d;
		return diagonal switch
		{
			"none" => across + along,
			"alternate" => Math.Max(across, along) + Math.Floor(Math.Min(across, along) / 2d),
			_ => Math.Max(across, along),
		};
	}

	/// <summary>The wall nearest to a point; null when none is within a third of a square.</summary>
	public WallView? Wall(double pointX, double pointY, IReadOnlyList<WallView> walls)
	{
		var near = walls.Select(wall => (Wall: wall, Off: Off(Side(wall.X, wall.Y, wall.Dx, wall.Dy)))).DefaultIfEmpty((null!, double.MaxValue)).MinBy(each => each.Item2);
		return near.Item2 < Cell / 3 ? near.Item1 : null;

		double Off((double X1, double Y1, double X2, double Y2) line)
		{
			var (east, south) = (line.X2 - line.X1, line.Y2 - line.Y1);
			var along = Math.Clamp(((pointX - line.X1) * east + (pointY - line.Y1) * south) / (east * east + south * south), 0, 1);
			return Math.Sqrt(Math.Pow(pointX - line.X1 - along * east, 2) + Math.Pow(pointY - line.Y1 - along * south, 2));
		}
	}

	/// <summary>The outlines of squares, as one path.</summary>
	public string Outlines(IEnumerable<(int X, int Y)> squares)
	{
		var path = new StringBuilder();
		foreach (var (x, y) in squares)
		{
			var (middleX, middleY) = Centre(x, y);
			if (!IsHex)
			{
				path.Append('M').Append(Text(middleX - Cell / 2)).Append(' ').Append(Text(middleY - Cell / 2)).Append("h96v96h-96z");
				continue;
			}
			for (var corner = 0; corner < 6; corner++)
			{
				var angle = Math.PI / 3 * corner + (space == MapSpaces.PointyHex ? Math.PI / 6 : 0);
				path.Append(corner == 0 ? 'M' : 'L').Append(Text(middleX + HexSide * Math.Cos(angle))).Append(' ').Append(Text(middleY + HexSide * Math.Sin(angle)));
			}
			path.Append('z');
		}
		return path.ToString();
	}

	/// <summary>The outlines of runs of a row, <c>[row, first, last]</c>.</summary>
	public string Outlines(IEnumerable<int[]> runs)
	{
		if (IsHex) return Outlines(runs.SelectMany(run => Enumerable.Range(run[1], run[2] - run[1] + 1).Select(x => (x, run[0]))));
		var path = new StringBuilder();
		foreach (var run in runs)
		{
			var width = Text((run[2] - run[1] + 1) * Cell);
			path.Append('M').Append(Text(run[1] * Cell)).Append(' ').Append(Text(-(run[0] + 1) * Cell)).Append('h').Append(width).Append("v96h-").Append(width).Append('z');
		}
		return path.ToString();
	}

	/// <summary>The ends of the side between a square and the neighbour a step leads to.</summary>
	public (double X1, double Y1, double X2, double Y2) Side(int x, int y, int dx, int dy)
	{
		var (fromX, fromY) = Centre(x, y);
		var (toX, toY) = Centre(x + dx, y + dy);
		var length = Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY));
		var half = (IsHex ? HexSide : Cell) / 2;
		var (acrossX, acrossY) = (-(toY - fromY) / length * half, (toX - fromX) / length * half);
		var (middleX, middleY) = ((fromX + toX) / 2, (fromY + toY) / 2);
		return (middleX - acrossX, middleY - acrossY, middleX + acrossX, middleY + acrossY);
	}

	/// <summary>A box around every square of an area, and no wider than squares need.</summary>
	public (double Left, double Top, double Width, double Height) Box(int left, int bottom, int right, int top)
	{
		var corners = new[] { Centre(left, bottom), Centre(left, top), Centre(right, bottom), Centre(right, top) };
		var (west, north) = (corners.Min(at => at.X) - Cell / 2, corners.Min(at => at.Y) - Cell / 2);
		return (west, north, corners.Max(at => at.X) + Cell / 2 - west, corners.Max(at => at.Y) + Cell / 2 - north);
	}

	public static string Text(double number) => Math.Round(number, 2).ToString(CultureInfo.InvariantCulture);
}
