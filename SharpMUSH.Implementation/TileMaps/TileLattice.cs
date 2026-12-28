using SharpMUSH.Library.API;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Where the places of a map fall in its picture, in pixels: place (x, y) is centred at x·A + y·B, with north up and so
/// B pointing up the picture. A square place is as large as a tile. A hexagon is as wide or high as one with rows seven
/// eighths of that apart, which is within a hundredth of regular and keeps every centre on a whole pixel.
/// </summary>
public sealed record TileLattice(int Ax, int Ay, int Bx, int By, bool Hex)
{
	/// <summary>The lattice of a <see cref="MapSpaces"/> kind for tiles <paramref name="side"/> pixels each way; null for one whose places do not touch.</summary>
	public static TileLattice? For(string space, int side) => space switch
	{
		MapSpaces.Square => Square(side),
		MapSpaces.Hex => new(side * 7 / 8, -side / 2, 0, -side, true),
		MapSpaces.PointyHex => new(side, 0, side / 2, -side * 7 / 8, true),
		_ => null,
	};

	public static TileLattice Square(int side) => new(side, 0, 0, -side, false);

	/// <summary>The steps to the places that touch one: across a side, and on a square map across a corner too.</summary>
	public IReadOnlyList<(int X, int Y)> Around { get; } = Hex
		? [(1, 0), (0, 1), (-1, 1), (-1, 0), (0, -1), (1, -1)]
		: [(1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1)];

	/// <summary>How many of <see cref="Around"/>, from the first, are across a side.</summary>
	public int Sides { get; } = Hex ? 6 : 4;

	/// <summary>The places that share a corner, as steps from the lower left one: also the places around any point between their middles, and those a picture for a group of places takes.</summary>
	internal IReadOnlyList<(int X, int Y)> Group { get; } = Hex ? [(0, 0), (1, 0), (0, 1)] : [(0, 0), (1, 0), (0, 1), (1, 1)];

	/// <summary>The blocks of places that all touch each other, in order around each, as steps from the lower left one. The first starts at that place.</summary>
	internal IReadOnlyList<(int X, int Y)[]> Blocks { get; } = Hex ? [[(0, 0), (1, 0), (0, 1)], [(1, 0), (1, 1), (0, 1)]] : [[(0, 0), (1, 0), (1, 1), (0, 1)]];

	/// <summary>The first place of the <see cref="Group"/> a place is in, when the map is divided into them.</summary>
	internal (int X, int Y) GroupOf(int x, int y)
	{
		if (Hex) return TileNoise.Mod(x - y, 3) switch { 0 => (x, y), 1 => (x - 1, y), _ => (x, y - 1) };
		// Two columns at a time, every other pair of columns set down by one, so groups do not stand in bands across the map.
		var pair = (int)Math.Floor(x / 2.0);
		var down = pair & 1;
		return (pair * 2, (int)Math.Floor((y + down) / 2.0) * 2 - down);
	}

	/// <summary>How its rows and columns slant, which is different for each shape of place on tiles of one size.</summary>
	public (int Row, int Column) Slant => (Ay, Bx);

	public (int X, int Y) Centre(int x, int y) => (x * Ax + y * Bx, x * Ay + y * By);

	/// <summary>The place coordinates of a point in the picture.</summary>
	public (double X, double Y) Place(double px, double py)
	{
		double area = Ax * By - Ay * Bx;
		return ((px * By - py * Bx) / area, (py * Ax - px * Ay) / area);
	}

	/// <summary>The place that the pixel (px, py) of the picture is on: the one with the nearest centre.</summary>
	public (int X, int Y) At(int px, int py)
	{
		var (x, y) = Place(px + 0.5, py + 0.5);
		var (left, bottom) = ((int)Math.Floor(x), (int)Math.Floor(y));
		return new[] { (X: left, Y: bottom), (X: left + 1, Y: bottom), (X: left, Y: bottom + 1), (X: left + 1, Y: bottom + 1) }.MinBy(Away);

		double Away((int X, int Y) place)
		{
			var (cx, cy) = Centre(place.X, place.Y);
			return (px + 0.5 - cx) * (px + 0.5 - cx) + (py + 0.5 - cy) * (py + 0.5 - cy);
		}
	}

	/// <summary>The pictures, <paramref name="side"/> pixels each way and counted from the middle of place 0, 0, that hold any of the places in a window.</summary>
	public (int Left, int Top, int Right, int Bottom) Pictures(MapWindow window, int side)
	{
		var corners = new[] { Centre(window.Left, window.Bottom), Centre(window.Left, window.Top), Centre(window.Right, window.Bottom), Centre(window.Right, window.Top) };
		// A hexagon's corners reach a little past half a tile.
		var half = Hex ? Math.Max(Ax, -By) * 5 / 8 : Ax / 2;
		return (At(corners.Min(c => c.X) - half), At(corners.Min(c => c.Y) - half), At(corners.Max(c => c.X) + half - 1), At(corners.Max(c => c.Y) + half - 1));

		int At(int pixels) => (int)Math.Floor((double)pixels / side);
	}

	/// <summary>The box around every place of <paramref name="space"/>, and <paramref name="reach"/> places more each way, in pixels: its right and bottom are the first past it.</summary>
	public (int Left, int Top, int Right, int Bottom) Bounds(MapSpaceDto space, int reach)
	{
		var side = Hex ? Math.Max(Ax, -By) : Ax;
		// Half a hexagon from corner to corner, and half of one from side to side.
		var (point, half) = (side * 7 / 12, side / 2);
		var (least, most) = (space.LeanLeast ?? MapSpaceDto.Lean(space.Kind, space.Left, space.Bottom), space.LeanMost ?? MapSpaceDto.Lean(space.Kind, space.Right, space.Top));
		var box = space.Kind switch
		{
			MapSpaces.Hex => (Left: space.Left * Ax - point, Top: -most * half - half, Right: space.Right * Ax + point, Bottom: -least * half + half),
			MapSpaces.PointyHex => (Left: least * half - half, Top: space.Top * By - point, Right: most * half + half, Bottom: space.Bottom * By + point),
			_ => (Left: space.Left * side - half, Top: -space.Top * side - half, Right: space.Right * side + half, Bottom: -space.Bottom * side + half),
		};
		var more = reach * side;
		return (box.Left - more, box.Top - more, box.Right + more, box.Bottom + more);
	}

	/// <summary>The box of places a rectangle drawn with <paramref name="set"/> needs: those in it, and those that reach into it.</summary>
	public (int Left, int Bottom, int Right, int Top) Near(TileSet set, int px, int py, int width, int height) => Near(set.Reach, px, py, width, height);

	/// <param name="reach">How far places reach into it, in pixels.</param>
	public (int Left, int Bottom, int Right, int Top) Near(int reach, int px, int py, int width, int height)
	{
		var (left, bottom, right, top) = Box(px - reach, py - reach, width + 2 * reach, height + 2 * reach);
		// What a place is drawn as takes its neighbours, and a road's ground takes theirs, or those past a broad bridge or a water gate.
		const int more = 2 + TileDrawing.Broadest;
		return (left - more, bottom - more, right + more, top + more);
	}

	/// <summary>The box of places whose centres may lie in a rectangle of the picture.</summary>
	public (int Left, int Bottom, int Right, int Top) Box(int px, int py, int width, int height)
	{
		var corners = new[] { Place(px, py), Place(px + width, py), Place(px, py + height), Place(px + width, py + height) };
		return ((int)Math.Floor(corners.Min(c => c.X)), (int)Math.Floor(corners.Min(c => c.Y)),
			(int)Math.Ceiling(corners.Max(c => c.X)), (int)Math.Ceiling(corners.Max(c => c.Y)));
	}
}
