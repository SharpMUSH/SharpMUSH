using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Tests.WorldPlugin;

/// <summary>What can be seen from a place, over walls, windows, woods and hills.</summary>
public class MapSightTests
{
	/// <summary>
	/// A square map drawn as text, north up, (0, 0) its south-west: <c>.</c> plain, <c>t</c> wood seen but not past, <c>#</c> fog, a digit the height
	/// of plain ground. A <paramref name="walls">wall</paramref> is a place and the step through its side.
	/// </summary>
	private static MapSight Square(string[] rows, params (int X, int Y, int Dx, int Dy)[] walls)
	{
		var sides = walls.SelectMany(wall => new[] { wall, (X: wall.X + wall.Dx, Y: wall.Y + wall.Dy, Dx: -wall.Dx, Dy: -wall.Dy) }).ToHashSet();
		return new(MapSpaces.Square, (x, y) => y < 0 || y >= rows.Length || x < 0 || x >= rows[0].Length ? default : rows[rows.Length - 1 - y][x] switch
		{
			't' => new(MapSightKind.Near, 0),
			'#' => new(MapSightKind.Blocked, 0),
			var digit and >= '0' and <= '9' => new(MapSightKind.Clear, digit - '0'),
			_ => default,
		}, (x, y, dx, dy) => sides.Contains((x, y, dx, dy)));
	}

	/// <summary>The rows with <c>*</c> on each place the one at x and y sees.</summary>
	private static string Seen(MapSight sight, string[] rows, int x, int y)
	{
		var seen = sight.From(x, y, 20);
		return string.Join("\n", rows.Select((row, index) =>
			string.Concat(row.Select((_, column) => seen.Contains((column, rows.Length - 1 - index)) ? '*' : '-'))));
	}

	[Test]
	public async Task AWoodIsSeenAtItsEdgeAndNotPast()
	{
		string[] rows = [".......", "..ttt..", "..ttt..", ".......", "......."];
		await Assert.That(Seen(Square(rows), rows, 3, 0)).IsEqualTo("""
			-------
			*-----*
			*******
			*******
			*******
			""");
		await Assert.That(Square(rows).Sees(3, 2, 3, 0)).IsTrue().Because("whoever stands at the edge looks out of it");
		await Assert.That(Square(rows).Sees(3, 3, 3, 0)).IsFalse();
	}

	[Test]
	public async Task FogIsNeitherSeenNorSeenPast()
	{
		var sight = Square(["..#.."]);
		await Assert.That((sight.Sees(0, 0, 1, 0), sight.Sees(0, 0, 2, 0), sight.Sees(0, 0, 3, 0))).IsEqualTo((true, false, false));
		await Assert.That((sight.Sees(2, 0, 1, 0), sight.Sees(2, 0, 2, 0))).IsEqualTo((false, true)).Because("inside it one sees only one's own place");
	}

	[Test]
	public async Task ACornerIsSeenRoundWhereEitherWayIsClear()
	{
		string[] rows = ["..", ".."];
		await Assert.That(Square(rows).Sees(0, 0, 1, 1)).IsTrue();
		await Assert.That(Square(rows, (0, 0, 1, 0)).Sees(0, 0, 1, 1)).IsTrue();
		await Assert.That(Square(rows, (0, 0, 1, 0), (0, 0, 0, 1)).Sees(0, 0, 1, 1)).IsFalse();
		await Assert.That(Square(["#.", ".#"]).Sees(0, 0, 1, 1)).IsFalse();
	}

	[Test]
	public async Task HighGroundHidesWhatIsBehindItAndIsSeenFrom()
	{
		await Assert.That(Square(["0100"]).Sees(0, 0, 3, 0)).IsTrue().Because("a low rise is under eye level");
		await Assert.That(Square(["0200"]).Sees(0, 0, 3, 0)).IsFalse();
		await Assert.That(Square(["0200"]).Sees(0, 0, 1, 0)).IsTrue();
		await Assert.That(Square(["0205"]).Sees(0, 0, 3, 0)).IsTrue().Because("a mountain shows over the hill in front of it");
		await Assert.That(Square(["5t00"]).Sees(0, 0, 3, 0)).IsTrue().Because("from high up one looks over the trees");
		await Assert.That(Square(["0t00"]).Sees(0, 0, 3, 0)).IsFalse();
	}

	[Test]
	public async Task ALineTellsWhatItCrossesAndWhereItEnds()
	{
		var line = Square(["..t.."]).Line(0, 0, 4, 0);
		await Assert.That(line.Clear).IsFalse();
		await Assert.That(line.Places).IsEquivalentTo([(1, 0), (2, 0), (3, 0), (4, 0)]);
		await Assert.That(line.Stop).IsEqualTo((2, 0));
		await Assert.That(Square(["....."], (1, 0, 1, 0)).Line(0, 0, 4, 0).Stop).IsEqualTo((2, 0)).Because("the wall keeps it out of that place");
		await Assert.That(Square(["....."]).Line(0, 0, 4, 0).Stop).IsNull();
	}

	[Test]
	public async Task ASideDecidesBeforeTheRuleOfWhatStandsThere()
	{
		await Assert.That(MapSight.Shut(MapWallKinds.Wall, null, null, null)).IsTrue();
		await Assert.That(MapSight.Shut(MapWallKinds.Lock, null, null, null)).IsTrue();
		await Assert.That(MapSight.Shut(MapWallKinds.OneWay, null, null, null)).IsFalse();
		await Assert.That(MapSight.Shut(null, null, "blocked", "blocked")).IsFalse();
		await Assert.That(MapSight.Shut(MapWallKinds.Wall, null, "clear", null)).IsFalse();
		await Assert.That(MapSight.Shut(MapWallKinds.Lock, null, "clear", null)).IsTrue();
		await Assert.That(MapSight.Shut(MapWallKinds.Wall, "clear", "blocked", null)).IsFalse().Because("it is a window");
		await Assert.That(MapSight.Shut(null, "blocked", "clear", null)).IsTrue().Because("it is a curtain");
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task WhoeverIsSeenSees(string space)
	{
		var random = new Random(20261224);
		(int X, int Y)[] steps = MapSpaces.IsHex(space) ? [(0, 1), (1, 0), (1, -1)] : [(0, 1), (1, 0)];
		var (lopsided, clear, pairs) = (0, 0, 0);
		for (var world = 0; world < 60; world++)
		{
			var places = new Dictionary<(int, int), MapSightPlace>();
			var walls = new HashSet<(int, int, int, int)>();
			for (var x = -1; x <= 25; x++)
			{
				for (var y = -1; y <= 25; y++)
				{
					places[(x, y)] = new((MapSightKind)(random.Next(8) is var kind && kind < 7 ? kind / 6 : 2), random.Next(5) == 0 ? random.Next(-1, 5) : 0);
					foreach (var (dx, dy) in steps)
						if (random.Next(12) == 0) walls.UnionWith([(x, y, dx, dy), (x + dx, y + dy, -dx, -dy)]);
				}
			}
			for (var pair = 0; pair < 1500; pair++)
			{
				var (x, y, toX, toY) = (random.Next(25), random.Next(25), random.Next(25), random.Next(25));
				// Each way on a reader of its own, so neither answers from what the other worked out.
				var there = Sight().Sees(x, y, toX, toY);
				if (there != Sight().Sees(toX, toY, x, y) || there != Sight().Line(x, y, toX, toY).Clear || there != Sight().Line(toX, toY, x, y).Clear) lopsided++;
				if (there) clear++;
				pairs++;
			}

			MapSight Sight() => new(space, (x, y) => places.GetValueOrDefault((x, y)), (x, y, dx, dy) => walls.Contains((x, y, dx, dy)));
		}
		await Assert.That(lopsided).IsEqualTo(0);
		await Assert.That(clear).IsBetween(pairs / 100, pairs / 2).Because("the worlds must be neither open nor shut for this to tell anything");
	}

	[Test]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task AHexLineAlongABorderPassesOnEitherSide(string space)
	{
		// (1, 1) is seen from (0, 0) along the border between (1, 0) and (0, 1).
		MapSight With(params (int, int)[] woods) => new(space, (x, y) => new(woods.Contains((x, y)) ? MapSightKind.Near : MapSightKind.Clear, 0), (_, _, _, _) => false);
		await Assert.That(With((1, 0)).Sees(0, 0, 1, 1)).IsTrue();
		await Assert.That(With((0, 1)).Sees(0, 0, 1, 1)).IsTrue();
		await Assert.That(With((1, 0), (0, 1)).Sees(0, 0, 1, 1)).IsFalse();
		await Assert.That(With().From(0, 0, 2)).Count().IsEqualTo(19);
	}

	[Test]
	public async Task APlaceOnAGraphMapSeesItself()
	{
		var sight = new MapSight(MapSpaces.Graph, (_, _) => default, (_, _, _, _) => false);
		await Assert.That((sight.Sees(1, 1, 1, 1), sight.Sees(1, 1, 1, 2))).IsEqualTo((true, false));
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task TheEditorNamesSidesAsTheGameStoresThem(string space)
	{
		foreach (var side in WorldGrid.Sides(space))
		{
			var letter = WorldGrid.Letter(side);
			if (letter is "u" or "d") continue;
			var (x, y, _, owned, _) = WorldGrid.Owner(4, 5, 0, side);
			await Assert.That(MapSides.Owner(space, 4, 5, letter)).IsEqualTo((x, y, WorldGrid.Letter(owned)));
		}
		foreach (var (dx, dy) in new[] { (0, 1), (0, -1), (1, 0), (-1, 0), (1, -1), (-1, 1) })
		{
			if (space == MapSpaces.Square && dx != 0 && dy != 0) continue;
			await Assert.That(MapSides.Toward(space, dx, dy)).IsEqualTo(WorldGrid.Letter(WorldSight.Side(space, dx, dy)));
		}
	}
}
