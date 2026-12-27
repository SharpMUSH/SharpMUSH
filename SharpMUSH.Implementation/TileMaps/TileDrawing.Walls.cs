using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Walls: which places of the map join, and the pictures that show it.</summary>
public abstract partial class TileDrawing
{
	/// <summary>How many places wide a road may be and still go through a wall by a gate.</summary>
	private const int GateAcross = 2;

	/// <summary>The walls of the map.</summary>
	private sealed class Walls(TileDrawing d)
	{
		/// <summary>The steps to the north, east, south and west of a square place, in the order of <see cref="TileWallSpec.Pieces"/>.</summary>
		private static readonly (int X, int Y)[] Square = [(0, 1), (1, 0), (0, -1), (-1, 0)];

		private readonly bool _any = d._set.Spec.Grounds.Any(ground => ground.Wall is not null) || d._set.Loans.Any(loan => loan.Wall is not null);

		/// <summary>The part of a wall that a place is: its own, or a gate where a road crosses a wall there. Null for neither.</summary>
		public TileSet.WallPiece? At(int x, int y)
		{
			if (!_any || d._grid[x, y] is not (>= 0 and var code)) return null;
			return d._set.WallOf(code) ?? (d._set.IsWay(code) ? Crossed(x, y) : null);
		}

		/// <summary>The wall that a road at a place goes through: one on both sides of it that does not only run along the road.</summary>
		private TileSet.WallPiece? Crossed(int x, int y)
		{
			foreach (var (dx, dy) in d._lattice.Around.Take(d._lattice.Sides / 2))
			{
				var (there, back) = (Past(dx, dy), Past(-dx, -dy));
				if (there.Wall is not { } wall || wall.Family != back.Wall?.Family || there.Steps + back.Steps > GateAcross + 1) continue;
				if (Along(wall, x + there.Steps * dx, y + there.Steps * dy, dx, dy) && Along(wall, x - back.Steps * dx, y - back.Steps * dy, dx, dy)) continue;
				if (wall.Spec.Gate >= 0 || d._lattice.Hex && Hex(wall) is not null) return wall with { Part = TileWallPart.Gate };
			}

			return null;

			// The wall on from the place in one direction, over the places of the road.
			(TileSet.WallPiece? Wall, int Steps) Past(int dx, int dy)
			{
				var steps = 1;
				while (steps < GateAcross && d._set.IsWay(d._grid[x + steps * dx, y + steps * dy])) steps++;
				return (Own(x + steps * dx, y + steps * dy), steps);
			}
		}

		/// <summary>Whether a wall goes by a place in a line that is not the one along <paramref name="dx"/>, <paramref name="dy"/>.</summary>
		private bool Along(TileSet.WallPiece wall, int x, int y, int dx, int dy) => d._lattice.Around.Take(d._lattice.Sides / 2)
			.Any(step => step != (dx, dy) && step != (-dx, -dy) && Own(x + step.X, y + step.Y)?.Family == wall.Family && Own(x - step.X, y - step.Y)?.Family == wall.Family);

		/// <summary>The wall whose terrain a place has; null for none.</summary>
		private TileSet.WallPiece? Own(int x, int y) => d._set.WallOf(d._grid[x, y]);

		private bool Joins(TileSet.WallPiece wall, int x, int y) => At(x, y)?.Family == wall.Family || d._set.RunsUpTo(wall, d._grid[x, y]);

		private static TileSet.Cover? Picture(TileSet.WallPiece wall, int number) => number < 0 ? null : wall.Ground.Cover[number];

		private TileSet.Cover? Hex(TileSet.WallPiece wall) => Picture(wall, d._lattice.Ay == 0 ? wall.Spec.Pointy : wall.Spec.Hex);

		/// <summary>The pictures of a place that is a part of <paramref name="wall"/>, the furthest back first.</summary>
		public IEnumerable<Thing> Pieces(TileSet.WallPiece wall, int x, int y)
		{
			var (cx, cy) = d._lattice.Centre(x, y);
			var foot = cy + d._side / 2;
			if (d._lattice.Hex)
			{
				// A set with no pictures for these hexes has a tower at each place.
				if (Hex(wall) is not { } six) return [Piece(Picture(wall, wall.Spec.Tower) ?? Look(), 0)];
				return Six(wall, x, y).Select(part => Piece(six, part.Number, part.Order));
			}

			var sides = Sides(wall, x, y);
			if (wall.Part == TileWallPart.Gate && Picture(wall, wall.Spec.Gate) is { } gate) return [Piece(gate, (sides & 5) != 0 && (sides & 10) == 0 ? 1 : 0)];
			if (Picture(wall, wall.Spec.Tower) is { } tower && IsTower(wall, x, y, sides)) return [Piece(tower, sides)];
			return [Piece(Look(), sides)];

			TileSet.Cover Look() => wall.Ground.Cover[TileNoise.At(d._seed, x, y, TileNoise.Variant) % wall.Spec.Looks];

			Thing Piece(TileSet.Cover cover, int number, int order = 0) => new(cover, number, cx, foot, 0, d.HeightAt(x, y)) { Order = order };
		}

		/// <summary>The sides of a square place on which the wall goes on: 1 for the north, 2 for the east, 4 for the south and 8 for the west, added up.</summary>
		private int Sides(TileSet.WallPiece wall, int x, int y) => Enumerable.Range(0, Square.Length).Sum(side => Joins(wall, x + Square[side].X, y + Square[side].Y) ? 1 << side : 0);

		/// <summary>Whether a tower stands at a place: where the map has one, where the wall does not run straight on, and now and then where it does.</summary>
		private bool IsTower(TileSet.WallPiece wall, int x, int y, int sides)
		{
			if (wall.Part == TileWallPart.Tower || sides is not (5 or 10)) return true;
			if (wall.Spec.Every == 0) return false;
			var (dx, dy) = sides == 10 ? (1, 0) : (0, 1);
			return TileNoise.Mod(sides == 10 ? x : y, wall.Spec.Every) == 0 && IsPlain(x + dx, y + dy) && IsPlain(x - dx, y - dy);

			// Whether the wall runs straight on there too, with no gate or tower.
			bool IsPlain(int atX, int atY) => At(atX, atY) is { Part: TileWallPart.Wall } next && next.Family == wall.Family && Sides(wall, atX, atY) == sides;
		}

		/// <summary>The pictures of a hex place, by their number in <see cref="TileWallSpec.HexPieces"/>: the wall behind its tower, the tower, and the wall in front.</summary>
		private IEnumerable<(int Number, int Order)> Six(TileSet.WallPiece wall, int x, int y)
		{
			const int firstArm = 2, firstStraight = 8;
			var around = d._lattice.Around;
			int[] sides = [.. Enumerable.Range(0, around.Count).Where(side => Joins(wall, x + around[side].X, y + around[side].Y))];
			if (wall.Part == TileWallPart.Wall && sides is [var one, var other] && other - one == around.Count / 2) return [(firstStraight + one, 0)];
			return [.. sides.Select(side => (firstArm + side, d._lattice.Centre(around[side].X, around[side].Y).Y > 0 ? 2 : 0)), (wall.Part == TileWallPart.Gate ? 1 : 0, 1)];
		}
	}
}
