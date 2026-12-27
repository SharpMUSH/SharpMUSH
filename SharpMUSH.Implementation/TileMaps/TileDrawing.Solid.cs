namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The walls of an indoor set as solid shapes, for a view that looks at them from a side.</summary>
/// <remarks>
/// On the flat map the top of a wall is as far up the screen as the wall is high, and its face fills the rows between the top and the floor. In the
/// 3D view a wall stands on its own part of the floor. So the ground's picture has the top of each wall on that part, for the view to lift, and
/// floor where the flat map shows the top.
/// </remarks>
public abstract partial class TileDrawing
{
	/// <summary>What a part of a wall is: its top, or the side that faces north, east, south or west.</summary>
	private enum Facing { Top, North, East, South, West }

	/// <summary>The height in pixels of the walls between rooms that <paramref name="set"/> draws; 0 when they have no face.</summary>
	internal static int Tall(TileSet set, TileLattice lattice) => lattice.Hex ? 0 : Math.Min(set.RoomWall?.Height ?? 0, set.Side);

	/// <summary>The ground without what stands on it, and with the top of each wall on the floor under the wall.</summary>
	private static TilePicture Lowered(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height, int tall)
	{
		// The floor next to a wall comes from the rows above it, which can be above the picture.
		var more = 2 * tall;
		var drawing = Of(set, lattice, grid, seed, left, top - more, width, height + more);
		var drawn = drawing.Painted(apart: true);
		var (across, down) = (drawn.Width / width, drawn.Height / (height + more));
		var picture = new TilePicture(drawn.Width, height * down, new byte[drawn.Width * height * down * 4]);
		for (var x = 0; x < width; x++)
		{
			// The rows since the flat map's last floor, the rows of that floor, and the last row of a wall's top.
			var (hidden, floor, last) = (0, 0, -tall - 1);
			for (var y = 0; y < height + more; y++)
			{
				var from = y;
				if (drawing.IsTop(x, y)) last = y;
				if (drawing.IsStanding(x, y - tall, tall)) (from, hidden, floor) = (y - tall, 0, 0);
				else if (y - last >= tall) (hidden, floor) = (0, floor + 1);
				else
				{
					// The flat map shows the wall here, in front of this floor. It gets a mirror image of the floor above it.
					if (floor > 0) from = y - hidden - 1 - (hidden % (2 * floor) is var step && step < floor ? step : 2 * floor - 1 - step);
					hidden++;
				}

				if (y < more || from < 0) continue;
				for (var frame = 0; frame < across * down; frame++)
				{
					var column = frame % across * width + x;
					drawn.Pixels.AsSpan(((frame / across * (height + more) + from) * drawn.Width + column) * 4, 4)
						.CopyTo(picture.Pixels.AsSpan(((frame / across * height + y - more) * drawn.Width + column) * 4));
				}
			}
		}

		return picture;
	}

	/// <summary>
	/// The parts of the walls of an indoor set inside a rectangle: five numbers for each part, in pixels of the map. They are its left, top, width and depth
	/// on the floor, and its <see cref="Facing"/>. A side has no width or no depth.
	/// </summary>
	/// <param name="edge">Where the land ends, in pixels of the map, and the walls with it.</param>
	public static IReadOnlyList<int> Solids(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height,
		(int Left, int Top, int Right, int Bottom)? edge = null)
	{
		if (Tall(set, lattice) is not (> 0 and var tall)) return [];
		var drawing = Of(set, lattice, grid, seed, left, top, width, height);
		if (!drawing._places.Contains(drawing._wall)) return [];
		drawing.Settle();
		var parts = new List<int>();
		// The rows of a top that have the same start and end are one part.
		var open = new Dictionary<(int From, int To), int>();
		for (var y = 0; y <= height; y++)
		{
			var here = y < height ? Runs(width, x => On(x, y)).ToHashSet() : [];
			foreach (var (run, first) in open.ToList())
			{
				if (here.Remove(run)) continue;
				Add(run.From, first, run.To - run.From, y - first, Facing.Top);
				open.Remove(run);
			}

			foreach (var run in here) open[run] = y;
			if (y == height) break;
			foreach (var (from, to) in Runs(width, x => On(x, y) && !On(x, y - 1))) Add(from, y, to - from, 0, Facing.North);
			foreach (var (from, to) in Runs(width, x => On(x, y) && !On(x, y + 1))) Add(from, y + 1, to - from, 0, Facing.South);
		}

		for (var x = 0; x < width; x++)
		{
			foreach (var (from, to) in Runs(height, y => On(x, y) && !On(x + 1, y))) Add(x + 1, from, 0, to - from, Facing.East);
			foreach (var (from, to) in Runs(height, y => On(x, y) && !On(x - 1, y))) Add(x, from, 0, to - from, Facing.West);
		}

		return parts;

		bool On(int x, int y) => drawing.IsStanding(x, y - tall, tall)
			&& (edge is not { } land || left + x >= land.Left && left + x < land.Right && top + y >= land.Top && top + y < land.Bottom);
		void Add(int x, int y, int wide, int deep, Facing facing) => parts.AddRange([left + x, top + y, wide, deep, (int)facing]);
	}

	/// <summary>
	/// The doors on the street side of buildings whose rooms <paramref name="set"/> draws, for walls that stand on their own places. None for a set
	/// without solid walls. The flat map looks down on those walls and does not show that side.
	/// </summary>
	/// <param name="places">The places in the southern wall with a door.</param>
	public static IEnumerable<TileThing> StreetDoors(TileSet set, TileLattice lattice, IEnumerable<(int X, int Y)> places)
	{
		if (Tall(set, lattice) == 0 || set.Covers.FirstOrDefault(cover => TileSet.PictureOf(cover) == set.Spec.Rooms?.Door) is not { } door) return [];
		// As every door on a wall, it is a pixel in front of it.
		return places.Select(place => lattice.Centre(place.X, place.Y)).Select(at => new TileThing(set.Sheet.Number(door), 0, at.X, at.Y + set.Side / 2 + 1, 0, 0, TileThing.OnWall));
	}

	/// <summary>The parts of a line of pixels that <paramref name="holds"/> is true for, each from its first pixel to the one after its last.</summary>
	private static IEnumerable<(int From, int To)> Runs(int length, Func<int, bool> holds)
	{
		for (var at = 0; at < length; at++)
		{
			if (!holds(at)) continue;
			var from = at;
			while (at < length && holds(at)) at++;
			yield return (from, at);
		}
	}

	/// <summary>
	/// How much more of the floor behind it a wall hides in the slanted view than on the flat map, as a part of its height. That view looks down at
	/// 0.62 radians (`SLANT` in map3d.js), so a wall hides 1 / sin(0.62) of its height.
	/// </summary>
	private const float Hides = 0.72f;

	/// <summary>
	/// Whether the wall whose top a pixel shows is there in the 3D view. A wall that runs up the screen starts further south of an opening in that view,
	/// so that it does not hide the path through the opening. A wall that crosses it there stays whole.
	/// </summary>
	private bool IsStanding(int x, int y, int tall)
	{
		if (!IsTop(x, y)) return false;
		if (_parts.Length == 0) return true;
		var (u, v) = _lattice.Place(_left + x + 0.5, _top + y + 0.5);
		var (atX, atY) = ((int)Math.Floor(u + 0.5), (int)Math.Floor(v + 0.5));
		var past = (atY - v + 0.5) * _side - (1 - Sill) * _side;
		if (PartAt(atX, atY) != Part.Along)
		{
			if (PartAt(atX, atY + 1) != Part.Along || PartAt(atX - 1, atY) == Part.Wall || PartAt(atX + 1, atY) == Part.Wall) return true;
			past += _side;
		}

		return past < 0 || past >= Hides * tall;
	}

	/// <summary>Whether a pixel of the picture, or one close to it, shows the top of a wall.</summary>
	private bool IsTop(int x, int y) => y >= -_pad && _layer[(y + _pad) * _w + x + _pad] == _wall;
}
