using System.Numerics;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Walls: which places of the map join, and the pictures that show it.</summary>
public abstract partial class TileDrawing
{
	/// <summary>How many places wide a road may be and still go through a wall by a gate.</summary>
	private const int GateAcross = 2;

	/// <summary>How many places wide water may be and still run through a wall by a water gate.</summary>
	private const int WaterAcross = 3;

	/// <summary>The walls of the map.</summary>
	private sealed class Walls(TileDrawing d)
	{
		/// <summary>The steps to the north, east, south and west of a square place, in the order of <see cref="TileWallSpec.Pieces"/>.</summary>
		private static readonly (int X, int Y)[] Square = [(0, 1), (1, 0), (0, -1), (-1, 0)];

		/// <summary>The steps to the north-east, south-east, south-west and north-west corner, in the order of <see cref="TileWallSpec.DiagonalPieces"/>.</summary>
		private static readonly (int X, int Y)[] Corner = [(1, 1), (1, -1), (-1, -1), (-1, 1)];

		/// <summary>Where the kinds of pictures start among the diagonal ones.</summary>
		private const int FirstStraight = 4, FirstBend = 6, FirstGate = 14;

		private readonly bool _any = d._set.Spec.Grounds.Any(ground => ground.Wall is not null) || d._set.Loans.Any(loan => loan.Wall is not null);

		/// <summary>The part of a wall that a place is: its own, or a gate where a road or water goes through a wall there. Null for neither.</summary>
		public TileSet.WallPiece? At(int x, int y) => AcrossSides(x, y) ?? (_any && !d._lattice.Hex ? Crossed(x, y, Corner.Take(2)) ?? Turned(x, y) : null);

		/// <summary>The part of a wall that a place is without looking at the walls that run through its corners.</summary>
		private TileSet.WallPiece? AcrossSides(int x, int y) =>
			!_any || d._grid[x, y] < 0 ? null : Own(x, y) ?? Crossed(x, y, d._lattice.Around.Take(d._lattice.Sides / 2));

		/// <summary>The wall that a road or water at a place goes through: one on both sides of it that does not only run along it.</summary>
		private TileSet.WallPiece? Crossed(int x, int y, IEnumerable<(int X, int Y)> steps)
		{
			var code = d._grid[x, y];
			var water = d._set.IsWater(code);
			if (!water && !d._set.IsWay(code)) return null;
			var most = water ? WaterAcross : GateAcross;
			foreach (var (dx, dy) in steps)
			{
				var (there, back) = (Past(dx, dy), Past(-dx, -dy));
				if (there.Wall is not { } wall || wall.Family != back.Wall?.Family || there.Steps + back.Steps > most + 1) continue;
				if (Along(wall, x + there.Steps * dx, y + there.Steps * dy, dx, dy) && Along(wall, x - back.Steps * dx, y - back.Steps * dy, dx, dy)) continue;
				if (water && dx * dy == 0 && Turns(there.Steps, dx, dy) && Turns(back.Steps, -dx, -dy)) continue;
				if (dx * dy != 0 && !d._lattice.Hex && !(wall.Spec.Diagonal >= 0 && Meets(wall, there.Steps, dx, dy) && Meets(wall, back.Steps, -dx, -dy))) continue;
				if (Opened(wall, water) is { } opening) return opening;
			}

			return null;

			// The wall on from the place in one direction, over the places of the road or the water.
			(TileSet.WallPiece? Wall, int Steps) Past(int dx, int dy)
			{
				var steps = 1;
				while (steps < most && Goes(d._grid[x + steps * dx, y + steps * dy])) steps++;
				return (Own(x + steps * dx, y + steps * dy), steps);
			}

			// Whether the wall turns at the bank and goes on beside the water. Where it does on both banks, those are two walls with the water between them.
			bool Turns(int steps, int dx, int dy) => new[] { 1, -1 }.Any(side =>
				Own(x + steps * dx + side * dy, y + steps * dy + side * dx) is not null && Own(x + (steps + 1) * dx + side * dy, y + (steps + 1) * dy + side * dx) is null);

			bool Goes(int next) => water ? d._set.IsWater(next) : d._set.IsWay(next);

			// Whether every corner on the way to the wall is free of that wall beside it.
			bool Meets(TileSet.WallPiece wall, int count, int dx, int dy) => Enumerable.Range(0, count).All(step => IsOpen(wall, x + step * dx, y + step * dy, dx, dy));
		}

		/// <summary>
		/// The wall that a road or water one place wide goes through where the wall turns from a side to a corner. Two places of the road are then between
		/// the same ends of the wall, and the opening is at the more southern or western one.
		/// </summary>
		private TileSet.WallPiece? Turned(int x, int y)
		{
			var code = d._grid[x, y];
			var water = d._set.IsWater(code);
			if (!water && !d._set.IsWay(code)) return null;
			for (var side = 0; side < Square.Length; side++)
			{
				var (sideX, sideY) = Square[side];
				if (Own(x + sideX, y + sideY) is not { Spec.Diagonal: >= 0 } wall) continue;
				foreach (var (dx, dy) in new[] { Corner[(side + 1) % Corner.Length], Corner[(side + 2) % Corner.Length] })
				{
					var other = d._grid[x + sideX + dx, y + sideY + dy];
					if (sideX + dx + sideY + dy < 0 && (water ? d._set.IsWater(other) : d._set.IsWay(other))) continue;
					if (Along(wall, x + sideX, y + sideY) && Along(wall, x + dx, y + dy)) continue;
					if (Own(x + dx, y + dy)?.Family == wall.Family && IsOpen(wall, x, y, dx, dy) && Opened(wall, water) is { } opening) return opening;
				}
			}

			return null;
		}

		/// <summary>The gate or the water gate of a wall; null when it has no picture for one.</summary>
		private TileSet.WallPiece? Opened(TileSet.WallPiece wall, bool water)
		{
			if (water) return wall.Spec.Water >= 0 && !d._lattice.Hex ? wall with { Part = TileWallPart.Water } : null;
			return wall.Spec.Gate >= 0 || d._lattice.Hex && Hex(wall) is not null ? wall with { Part = TileWallPart.Gate } : null;
		}

		/// <summary>Whether a wall goes by a place in a line that is not the one along <paramref name="dx"/>, <paramref name="dy"/>, if those are given.</summary>
		private bool Along(TileSet.WallPiece wall, int x, int y, int dx = 0, int dy = 0)
		{
			var steps = d._lattice.Around.Take(d._lattice.Sides / 2);
			if (wall.Spec.Diagonal >= 0 && !d._lattice.Hex) steps = steps.Concat(Corner.Take(2).Where(step => IsClear(step.X, step.Y) && IsClear(-step.X, -step.Y)));
			return steps.Any(step => step != (dx, dy) && step != (-dx, -dy) && IsWall(step.X, step.Y) && IsWall(-step.X, -step.Y));

			bool IsWall(int atX, int atY) => Own(x + atX, y + atY)?.Family == wall.Family;

			// Whether a wall can run through a corner: it does not when a place beside the corner is a part of it.
			bool IsClear(int atX, int atY) => !IsWall(atX, 0) && !IsWall(0, atY);
		}

		/// <summary>Whether neither of the two places beside a corner of a place is a part of <paramref name="wall"/>. It runs through the corner only then.</summary>
		private bool IsOpen(TileSet.WallPiece wall, int x, int y, int dx, int dy) => AcrossSides(x + dx, y)?.Family != wall.Family && AcrossSides(x, y + dy)?.Family != wall.Family;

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
			// A set with no pictures for these hexes has a tower at each place.
			if (d._lattice.Hex) return Hex(wall) is { } six ? Six(wall, x, y).Select(part => Piece(six, part.Number, part.Order)) : [Piece(Tower() ?? Look(), 0)];

			var (sides, corners) = (Sides(wall, x, y), Corners(wall, x, y));
			// Through two corners across from each other, and nowhere else.
			var slants = sides == 0 && corners is 5 or 10;
			var slanted = Picture(wall, wall.Spec.Diagonal);
			return WaterGate() ?? SlantingGate() ?? SlantingWall() ?? [.. Arms(), Gate() ?? Post() ?? Piece(Look(), sides)];

			IEnumerable<Thing>? WaterGate()
			{
				if (wall.Part != TileWallPart.Water || Picture(wall, wall.Spec.Water) is not { } arch) return null;
				return slants ? [Below(arch, corners == 5 ? 2 : 3)] : [.. Arms(), Below(arch, (sides & 10) != 0 ? 0 : 1)];
			}

			IEnumerable<Thing>? SlantingGate() => slants && slanted is not null && wall.Part == TileWallPart.Gate
				? [Below(slanted, FirstGate + (IsRoadAcross(x, y) ? 2 : 0) + (corners == 5 ? 0 : 1))] : null;

			// One picture, where the wall has no tower.
			IEnumerable<Thing>? SlantingWall() => corners != 0 && slanted is not null && wall.Part == TileWallPart.Wall && Slant(sides, corners) is { } number
				&& !(Tower() is not null && IsTower(wall, x, y, sides, corners)) ? [Below(slanted, number)] : null;

			// The wall from here through each corner where it goes on.
			IEnumerable<Thing> Arms() => slanted is null ? [] : Enumerable.Range(0, Corner.Length).Where(corner => (corners & 1 << corner) != 0).Select(corner => Below(slanted, corner));

			// Where the wall goes on through a corner, the road tells which way the gate faces.
			Thing? Gate() => wall.Part == TileWallPart.Gate && Picture(wall, wall.Spec.Gate) is { } gate
				? Piece(gate, (corners != 0 ? IsRoadAcross(x, y) : (sides & 5) != 0 && (sides & 10) == 0) ? 1 : 0) : null;

			// Every place that has parts of the wall through its corners has a tower to join them.
			Thing? Post() => Tower() is { } tower && (corners != 0 || IsTower(wall, x, y, sides, corners)) ? Piece(tower, sides) : null;

			TileSet.Cover? Tower() => Picture(wall, wall.Spec.Tower);

			TileSet.Cover Look() => wall.Ground.Cover[TileNoise.At(d._seed, x, y, TileNoise.Variant) % wall.Spec.Looks];

			Thing Piece(TileSet.Cover cover, int number, int order = 0) => new(cover, number, cx, foot, 0, d.HeightAt(x, y)) { Order = order };

			// A wall that runs through a corner reaches past it.
			Thing Below(TileSet.Cover cover, int number) => new(cover, number, cx, foot + d._side / TileWallSpec.BelowPlace, 0, d.HeightAt(x, y));
		}

		/// <summary>The sides of a square place on which the wall goes on: 1 for the north, 2 for the east, 4 for the south and 8 for the west, added up.</summary>
		private int Sides(TileSet.WallPiece wall, int x, int y) => Enumerable.Range(0, Square.Length).Sum(side => Joins(wall, x + Square[side].X, y + Square[side].Y) ? 1 << side : 0);

		/// <summary>The corners through which the wall goes on: 1 for the north-east, 2 for the south-east, 4 for the south-west and 8 for the north-west, added up.</summary>
		private int Corners(TileSet.WallPiece wall, int x, int y) => wall.Spec.Diagonal < 0 ? 0 : Enumerable.Range(0, Corner.Length).Sum(corner =>
			Joins(wall, x + Corner[corner].X, y + Corner[corner].Y) && IsOpen(wall, x, y, Corner[corner].X, Corner[corner].Y) ? 1 << corner : 0);

		/// <summary>The one picture for a wall that goes on in just two directions, through a corner and straight on or a little to one side; null for any other.</summary>
		private static int? Slant(int sides, int corners)
		{
			if (sides == 0) return corners switch { 5 => FirstStraight, 10 => FirstStraight + 1, _ => null };
			if (BitOperations.PopCount((uint)sides) != 1 || BitOperations.PopCount((uint)corners) != 1) return null;
			// The corners across from the north side are the south-east and the south-west one, and so on around.
			var side = BitOperations.TrailingZeroCount(sides);
			return ((BitOperations.TrailingZeroCount(corners) - side + Corner.Length) % Corner.Length) switch { 1 => FirstBend + 2 * side, 2 => FirstBend + 2 * side + 1, _ => null };
		}

		/// <summary>Whether the road at a place runs east and west.</summary>
		private bool IsRoadAcross(int x, int y) => (d._set.IsWay(d._grid[x - 1, y]) || d._set.IsWay(d._grid[x + 1, y])) && !(d._set.IsWay(d._grid[x, y - 1]) && d._set.IsWay(d._grid[x, y + 1]));

		/// <summary>
		/// Whether a tower stands at a place: where the map has one, where the wall ends, branches or turns, and now and then where it runs straight on. A
		/// wall that only turns from a side to a corner needs one just between two straight stretches, so that it can go around in short steps.
		/// </summary>
		private bool IsTower(TileSet.WallPiece wall, int x, int y, int sides, int corners)
		{
			if (wall.Part == TileWallPart.Tower) return true;
			if (!IsStraight(sides, corners))
			{
				return Slant(sides, corners) is null || Enumerable.Range(0, Square.Length).All(at =>
					((sides & 1 << at) == 0 || IsPlain(x + Square[at].X, y + Square[at].Y)) && ((corners & 1 << at) == 0 || IsPlain(x + Corner[at].X, y + Corner[at].Y)));
			}

			if (wall.Spec.Every == 0) return false;
			var (dx, dy) = (sides, corners) switch { (10, _) => (1, 0), (5, _) => (0, 1), (_, 5) => (1, 1), _ => (1, -1) };
			return TileNoise.Mod(dx == 0 ? y : x, wall.Spec.Every) == 0 && IsPlain(x + dx, y + dy) && IsPlain(x - dx, y - dy);

			static bool IsStraight(int sides, int corners) => sides is 5 or 10 && corners == 0 || corners is 5 or 10 && sides == 0;

			// Whether the wall runs straight on there, with no gate or tower.
			bool IsPlain(int atX, int atY) => At(atX, atY) is { Part: TileWallPart.Wall } next && next.Family == wall.Family && IsStraight(Sides(wall, atX, atY), Corners(wall, atX, atY));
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
