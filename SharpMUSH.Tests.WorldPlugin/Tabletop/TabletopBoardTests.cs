using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Plugins.Tabletop;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Tests.WorldPlugin.Tabletop;

/// <summary>Where a token can walk and what it sees, on ground made by hand.</summary>
public class TabletopBoardTests
{
	private static readonly Func<string, bool> Nobody = _ => false;

	/// <summary>
	/// Ground drawn as text, north up, (0, 0) its south-west: <c>.</c> floor, <c>m</c> mud, <c>~</c> water nobody enters, <c>h</c> floor
	/// the map hides, a space nothing. A side is a place, the step through it, and what stands there.
	/// </summary>
	internal static WorldGround Ground(string space, string[] rows, params (int X, int Y, int Dx, int Dy, WorldGroundSide Side)[] sides)
	{
		var places = new Dictionary<(int X, int Y), WorldGroundPlace>();
		for (var row = 0; row < rows.Length; row++)
		{
			for (var column = 0; column < rows[row].Length; column++)
			{
				WorldGroundPlace? place = rows[row][column] switch
				{
					'.' => new("floor", "Floor", null, 0, false, "."),
					'm' => new("mud", "Mud", null, 0, false, "m"),
					'~' => new("water", "Deep water", "The water is too deep.", 0, false, "~"),
					'h' => new("floor", "Floor", null, 0, true, "."),
					_ => null,
				};
				if (place is not null) places[(column, rows.Length - 1 - row)] = place;
			}
		}
		var both = sides.SelectMany(side => new[] { side, (X: side.X + side.Dx, Y: side.Y + side.Dy, Dx: -side.Dx, Dy: -side.Dy, side.Side) })
			.ToDictionary(side => (side.X, side.Y, side.Dx, side.Dy), side => side.Side);
		return new WorldGround(space, places, both, new Dictionary<(string From, string To), WorldGroundLock>(), new Dictionary<(int X, int Y), MapSightPlace>());
	}

	internal static readonly WorldGroundSide Wall = new(WorldGroundSideKind.Wall, null, null, true);

	private static TabletopBoard Board(WorldGround ground, TabletopDiagonal diagonal = TabletopDiagonal.One, params TabletopDoor[] doors) =>
		new(ground, doors, new Dictionary<string, double> { ["mud"] = 2 }, diagonal);

	private static double? Cost(TabletopBoard board, int x, int y, int size = 1, Func<string, bool>? passes = null, bool told = false) =>
		board.Reach(0, 0, size, TabletopBoard.FurthestWalk, told, passes ?? Nobody).TryGetValue((x, y), out var step) ? step.Cost : null;

	[Test]
	public async Task CornerStepsArePaidForAsTheRulesSay()
	{
		string[] open = [".....", ".....", ".....", ".....", "....."];
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, open)), 4, 4)).IsEqualTo(4);
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, open), TabletopDiagonal.Alternate), 4, 4)).IsEqualTo(6);
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, open), TabletopDiagonal.Alternate), 1, 1)).IsEqualTo(1);
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, open), TabletopDiagonal.None), 4, 4)).IsEqualTo(8);
		foreach (var diagonal in Enum.GetValues<TabletopDiagonal>())
			await Assert.That(TabletopBoard.Distance(MapSpaces.Square, diagonal, 4, 4)).IsEqualTo(Cost(Board(Ground(MapSpaces.Square, open), diagonal), 4, 4)!.Value)
				.Because("on open ground a walk costs the distance");
	}

	[Test]
	public async Task AWalkGoesRoundWallsAndPaysForTheLand()
	{
		// A wall north of the two western squares: the way up goes round its east end.
		var walled = Board(Ground(MapSpaces.Square, ["...", "..."], (0, 0, 0, 1, Wall), (1, 0, 0, 1, Wall)), TabletopDiagonal.None);
		await Assert.That(Cost(walled, 0, 1)).IsEqualTo(5);
		await Assert.That(walled.Blocked(0, 0, 0, 1, 1, false, Nobody)).IsEqualTo("There is a wall in the way.");

		await Assert.That(Cost(Board(Ground(MapSpaces.Square, [".m."])), 2, 0)).IsEqualTo(3).Because("mud counts as two");
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, ["...", ".m."])), 2, 0)).IsEqualTo(2).Because("round the mud is shorter");
		var shore = Board(Ground(MapSpaces.Square, [".~."]));
		await Assert.That((Cost(shore, 1, 0), Cost(shore, 2, 0))).IsEqualTo((null, null));
		await Assert.That(shore.Blocked(0, 0, 1, 0, 1, false, Nobody)).IsEqualTo("The water is too deep.");
		await Assert.That(shore.Blocked(0, 0, 0, 1, 1, false, Nobody)).IsEqualTo("There is nothing there to stand on.");
	}

	[Test]
	public async Task ACornerIsCutOnlyWhereOneWayRoundItIsFree()
	{
		string[] rows = ["..", ".."];
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, rows, (0, 0, 0, 1, Wall))), 1, 1)).IsEqualTo(1);
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, rows, (0, 0, 0, 1, Wall), (0, 0, 1, 0, Wall))), 1, 1)).IsNull();
		await Assert.That(Cost(Board(Ground(MapSpaces.Square, rows, (0, 0, 0, 1, Wall), (1, 0, 0, 1, Wall))), 1, 1)).IsNull();
	}

	[Test]
	public async Task HiddenPlacesStopOnlyThoseWhoMayNotKnowOfThem()
	{
		var board = Board(Ground(MapSpaces.Square, [".h."]));
		await Assert.That(Cost(board, 2, 0)).IsNull();
		await Assert.That(Cost(board, 2, 0, told: true)).IsEqualTo(2);
	}

	[Test]
	public async Task ALargeTokenNeedsRoomForAllOfIt()
	{
		// A gap of one square in a wall lets a token of one through, and none of two.
		var gap = Board(Ground(MapSpaces.Square, ["....", "....", "....", "...."], (0, 1, 0, 1, Wall), (1, 1, 0, 1, Wall), (3, 1, 0, 1, Wall)));
		await Assert.That(Cost(gap, 0, 2)).IsNotNull();
		await Assert.That(Cost(gap, 0, 2, size: 2)).IsNull();
		await Assert.That(Cost(gap, 2, 0, size: 2)).IsEqualTo(2);

		// Nor does it slide over the end of a wall that would then run through it.
		var end = Board(Ground(MapSpaces.Square, ["...", "..."], (2, 0, 0, 1, Wall)));
		await Assert.That(end.Blocked(0, 0, 1, 0, 2, false, Nobody)).IsEqualTo("There is no room for it there.");
		await Assert.That(end.Blocked(0, 0, 1, 0, 1, false, Nobody)).IsNull();
		await Assert.That(Cost(gap, 3, 0, size: 2)).IsNull().Because("half of it would be off the map");
	}

	[Test]
	[Arguments(TabletopDoorState.Closed, "The door is closed.")]
	[Arguments(TabletopDoorState.Locked, "The door is locked.")]
	[Arguments(TabletopDoorState.Secret, "There is a wall in the way.")]
	public async Task AShutDoorStopsWalkingAndSeeingFromBothSides(TabletopDoorState state, string told)
	{
		var ground = Ground(MapSpaces.Square, ["..."]);
		var board = Board(ground, doors: new TabletopDoor(0, 0, 1, 0, state));
		await Assert.That(board.Blocked(0, 0, 1, 0, 1, false, Nobody)).IsEqualTo(told);
		await Assert.That(board.Blocked(1, 0, -1, 0, 1, false, Nobody)).IsEqualTo(told);
		await Assert.That(board.Seen(new TabletopToken("1", "Ann", 0, 0), 10)).IsEquivalentTo([(0, 0)]);
	}

	[Test]
	public async Task AnOpenDoorIsAHoleInTheWallItStandsIn()
	{
		var ground = Ground(MapSpaces.Square, ["..."], (0, 0, 1, 0, Wall));
		var shut = Board(ground);
		var open = Board(ground, doors: new TabletopDoor(0, 0, 1, 0, TabletopDoorState.Open));
		await Assert.That((Cost(shut, 2, 0), Cost(open, 2, 0))).IsEqualTo((null, 2d));
		await Assert.That(shut.Seen(new TabletopToken("1", "Ann", 0, 0), 10)).IsEquivalentTo([(0, 0)]);
		await Assert.That(open.Seen(new TabletopToken("1", "Ann", 0, 0), 10)).IsEquivalentTo([(0, 0), (1, 0), (2, 0)]);
	}

	[Test]
	public async Task ALockOfTheMapIsALockedDoorUntilSomebodyOpensIt()
	{
		var ground = Ground(MapSpaces.Square, [".."], (0, 0, 1, 0, new WorldGroundSide(WorldGroundSideKind.Lock, "The gate is barred.", "=#1", false)));
		var locked = Board(ground);
		await Assert.That(locked.Door(1, 0, -1, 0)).IsEqualTo(TabletopDoorState.Locked);
		await Assert.That(locked.Blocked(0, 0, 1, 0, 1, false, _ => true)).IsEqualTo("The gate is barred.");
		await Assert.That(locked.Seen(new TabletopToken("1", "Ann", 0, 0), 5)).Contains((1, 0)).Because("the map says this gate can be seen through");
		await Assert.That(Cost(Board(ground, doors: new TabletopDoor(0, 0, 1, 0, TabletopDoorState.Open)), 1, 0)).IsEqualTo(1);
	}

	[Test]
	public async Task ADoorOfTheMapStartsClosedAndASecretOneIsAWall()
	{
		var door = Ground(MapSpaces.Square, [".."], (0, 0, 1, 0, new WorldGroundSide(WorldGroundSideKind.Lock, null, WorldGround.AnyoneKey, true)));
		await Assert.That(Board(door).Door(0, 0, 1, 0)).IsEqualTo(TabletopDoorState.Closed);
		await Assert.That(Cost(Board(door, doors: new TabletopDoor(0, 0, 1, 0, TabletopDoorState.Open)), 1, 0)).IsEqualTo(1);

		var secret = Ground(MapSpaces.Square, [".."], (0, 0, 1, 0, new WorldGroundSide(WorldGroundSideKind.Wall, null, null, true) { Secret = true }));
		await Assert.That(Board(secret).Door(0, 0, 1, 0)).IsEqualTo(TabletopDoorState.Secret);
		await Assert.That(Cost(Board(secret, doors: new TabletopDoor(0, 0, 1, 0, TabletopDoorState.Open)), 1, 0)).IsEqualTo(1).Because("the storyteller can open it");
	}

	[Test]
	public async Task ALockBetweenKindsOfLandOpensForWhoeverPassesIt()
	{
		var plain = Ground(MapSpaces.Square, [".m"]);
		var ground = new WorldGround(MapSpaces.Square, plain.Places, plain.Sides,
			new Dictionary<(string From, string To), WorldGroundLock> { [("floor", "mud")] = new("BOOTS:1", null) }, new Dictionary<(int X, int Y), MapSightPlace>());
		await Assert.That(Board(ground).Blocked(0, 0, 1, 0, 1, false, Nobody)).IsEqualTo("You can't go into Mud from there.");
		await Assert.That(Cost(Board(ground), 1, 0, passes: key => key == "BOOTS:1")).IsEqualTo(2);
	}

	[Test]
	public async Task HexagonsHaveSixWaysOut()
	{
		var board = Board(Ground(MapSpaces.Hex, [".....", ".....", ".....", ".....", "....."]));
		var near = board.Reach(2, 2, 1, 1, false, Nobody).Keys;
		await Assert.That(near).IsEquivalentTo([(2, 2), (2, 3), (3, 2), (3, 1), (2, 1), (1, 2), (1, 3)]);
		await Assert.That(TabletopBoard.Distance(MapSpaces.Hex, TabletopDiagonal.One, 2, 2)).IsEqualTo(4);
	}

	[Test]
	public async Task TheDistanceBetweenLargeTokensIsBetweenTheirNearestSquares()
	{
		var ogre = new TabletopToken("1", "Ogre", 0, 0) { Size = 2 };
		await Assert.That(TabletopBoard.Distance(MapSpaces.Square, TabletopDiagonal.One, ogre, new TabletopToken("2", "Ann", 4, 0))).IsEqualTo(3);
		await Assert.That(TabletopBoard.Distance(MapSpaces.Square, TabletopDiagonal.One, ogre, new TabletopToken("2", "Ann", 1, 1))).IsEqualTo(0);
	}

	[Test]
	public async Task ADoorIsTheSameFromEitherOfItsSquares()
	{
		foreach (var (dx, dy) in TabletopBoard.Sides(MapSpaces.Square).Concat(TabletopBoard.Sides(MapSpaces.Hex)))
			await Assert.That(TabletopDoor.Key(3, 4, dx, dy)).IsEqualTo(TabletopDoor.Key(3 + dx, 4 + dy, -dx, -dy));
	}

	[Test]
	public async Task GroundThatCostsNothingLeadsNoFurtherThanTheFurthestWalk()
	{
		var board = new TabletopBoard(Ground(MapSpaces.Square, [new string('m', 90)]), [], new Dictionary<string, double> { ["mud"] = 0 }, TabletopDiagonal.One);
		var reach = board.Reach(0, 0, 1, TabletopBoard.FurthestWalk, false, Nobody);
		await Assert.That(reach.Keys.Max(at => at.X)).IsEqualTo((int)TabletopBoard.FurthestWalk);
	}
}
