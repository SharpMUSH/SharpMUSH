using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>Copying places and rooms of a map, turning and flipping the copy, and pasting it into the plan.</summary>
public class MapStampTests
{
	/// <summary>
	/// Two places of a village at 0,0 and 1,0: a named gate with a well on it, and a yard. A window is north of the gate, and a one-way door leads
	/// from the yard east. A field at 5,0 has a wall on its west side.
	/// </summary>
	private static readonly MapCellsDto Stored = new(0, -20, -20, 20, 20,
		[new(0, 0, "grass") { Name = "Gate [1]", Tile = "land/overworld/well", TileSize = 1.5, Ground = "sand" }, new(1, 0, "road"), new(5, 0, "field") { Name = "Field" }], [
			new(0, 0, "n", MapWallKinds.Wall, "Too high [ansi(h,now)]"), new(1, 0, "e", MapWallKinds.OneWay, null), new(5, 0, "w", MapWallKinds.Wall, null)], false)
	{ Panes = [new(0, 0, "n", MapSight.Clear)] };

	private static MapDto World(string space, string id = "#50") => new(new(id, "Wilds", MapKinds.Coordinates, null), null, [], [], null, false) { Space = new(space, 0, 0, 5, 5, [0]) };

	private static MapPlan Plan(string space = MapSpaces.Square, MapCellsDto? stored = null, string id = "#50") => new(World(space, id)) { Stored = stored ?? Stored };

	private static MapStamp Copy(MapPlan plan, params (int, int)[] places) => MapStamp.Copy(new(plan.Preview()), plan.Preview(plan.Stored!), places.ToHashSet())!;

	private static string[] Commands(MapPlan plan) => [.. plan.Changes.SelectMany(change => change.Steps).Select(step => step.Command)];

	private static MapCellDto? At(MapPlan plan, int x, int y) => plan.Preview(plan.Stored!).Cells.FirstOrDefault(cell => (cell.X, cell.Y) == (x, y));

	private static string Walls(MapPlan plan) => string.Join(' ', plan.Preview(plan.Stored!).Walls.OrderBy(wall => wall.X).ThenBy(wall => wall.Y).ThenBy(wall => wall.Side, StringComparer.Ordinal).Select(wall => $"{wall.X},{wall.Y}/{wall.Side}={wall.Kind}"));

	[Test]
	[Arguments(MapSpaces.Square, 4)]
	[Arguments(MapSpaces.Hex, 6)]
	[Arguments(MapSpaces.PointyHex, 6)]
	public async Task ATurnGoesOnceRoundAndAFlipIsUndoneByAnother(string space, int turns)
	{
		var layout = new MapLayout(World(space));
		foreach (var side in MapSides.Of(space))
		{
			var turned = side;
			for (var turn = 1; turn <= turns; turn++)
			{
				turned = MapTurn.Right(space).Side(space, turned);
				await Assert.That(turned == side).IsEqualTo(turn == turns).Because($"{side} after {turn} turns");
			}
			await Assert.That(MapTurn.FlipAcross(space).Side(space, MapTurn.FlipAcross(space).Side(space, side))).IsEqualTo(side);
			await Assert.That(MapTurn.FlipDown(space).Side(space, MapTurn.FlipDown(space).Side(space, side))).IsEqualTo(side);
		}

		// On the drawing a right turn goes clockwise by one side, and a flip mirrors.
		var (zeroX, zeroY) = layout.PlaceCentre(0, 0);
		(double X, double Y) Drawn((int X, int Y) place) => layout.PlaceCentre(place.X, place.Y) is var (x, y) ? (x - zeroX, y - zeroY) : default;
		foreach (var place in new[] { (1, 0), (0, 1), (2, -1), (3, 2) })
		{
			var (x, y) = Drawn(place);
			var angle = 2 * Math.PI / turns;
			var right = Drawn(MapTurn.Right(space).Of(place.Item1, place.Item2));
			await Assert.That(right.X).IsEqualTo(x * Math.Cos(angle) - y * Math.Sin(angle)).Within(0.001);
			await Assert.That(right.Y).IsEqualTo(x * Math.Sin(angle) + y * Math.Cos(angle)).Within(0.001);
			var across = Drawn(MapTurn.FlipAcross(space).Of(place.Item1, place.Item2));
			await Assert.That(across.X).IsEqualTo(-x).Within(0.001);
			await Assert.That(across.Y).IsEqualTo(y).Within(0.001);
			var down = Drawn(MapTurn.FlipDown(space).Of(place.Item1, place.Item2));
			await Assert.That(down.X).IsEqualTo(x).Within(0.001);
			await Assert.That(down.Y).IsEqualTo(-y).Within(0.001);
		}
	}

	[Test]
	public async Task PlacesArePastedWithTheirNamesItemsGroundAndWalls()
	{
		var plan = Plan();
		var stamp = Copy(plan, (0, 0), (1, 0), (9, 9));
		await Assert.That(stamp.Count).IsEqualTo(2);
		await Assert.That(stamp.Partial).IsFalse();

		// The middle of two places side by side is the eastern one.
		await Assert.That(plan.PastePlaces(stamp, plan.Preview(Stored), 6, 3)).IsTrue();

		await Assert.That(plan.Changes[0].Kind).IsEqualTo(MapChangeKind.Paste);
		await Assert.That(plan.Changes[0].Other).IsEqualTo("2");
		await Assert.That(At(plan, 5, 3)).IsNotNull();
		var gate = At(plan, 5, 3)!;
		await Assert.That((gate.Type, gate.Name, gate.Tile, gate.TileSize, gate.Ground)).IsEqualTo(("grass", "Gate [1]", "land/overworld/well", (double?)1.5, "sand"));
		await Assert.That(At(plan, 6, 3)!.Type).IsEqualTo("road");
		await Assert.That(Walls(plan)).IsEqualTo("0,0/n=wall 1,0/e=oneway 5,0/w=wall 5,3/n=wall 6,3/e=oneway");
		await Assert.That(plan.Preview(Stored).Panes).Contains(new MapPaneDto(5, 3, "n", MapSight.Clear));
		await Assert.That(Commands(plan)).Contains("@world/place #50/5,3,0=Gate \\[1\\]").Because("a name read from the map is not softcode to work out");
		await Assert.That(Commands(plan)).Contains("@world/wall #50/5,3,0/n=wall,Too high \\[ansi\\(h,now\\)\\]");
	}

	[Test]
	public async Task PastingReplacesWhatWasThereAndASecondTimeChangesNothing()
	{
		var plan = Plan();
		var stamp = Copy(plan, (1, 0), (0, 0));

		plan.PastePlaces(stamp, plan.Preview(Stored), 6, 0);

		// The gate covers the field, and its name replaces that of the field.
		await Assert.That(At(plan, 5, 0)!.Name).IsEqualTo("Gate [1]");
		await Assert.That(Walls(plan)).Contains("5,0/w=wall").Because("the copy has nothing on that side, and it is an outer one");
		var before = plan.Changes.Count;
		await Assert.That(plan.PastePlaces(stamp, plan.Preview(Stored), 6, 0)).IsFalse();
		await Assert.That(plan.Changes.Count).IsEqualTo(before);

		plan.PastePlaces(Copy(plan, (5, 0), (6, 0)), plan.Preview(Stored), 5, 0);
		await Assert.That(Walls(plan)).DoesNotContain("5,0/w=wall").Because("that side is now between two places that were open to each other");
		await Assert.That(At(plan, 5, 0)!.Name).IsNull();
	}

	[Test]
	public async Task ThePlacesOfACopyKeepTheirHeight()
	{
		var stored = Stored with { Cells = [new(0, 0, "road") { Height = 3 }, new(1, 0, "grass"), new(5, 0, "grass"), new(6, 0, "grass") { Height = 2 }], Walls = [], Panes = [] };
		var plan = Plan(stored: stored);

		await Assert.That(plan.PastePlaces(Copy(plan, (0, 0), (1, 0)), plan.Preview(stored), 6, 0)).IsTrue();

		await Assert.That((At(plan, 5, 0)!.Height, At(plan, 6, 0)!.Height)).IsEqualTo((3, null));
		await Assert.That(Commands(plan)).Contains("""@world/data/merge #50/5,0,0={"render":{"height":3}}""").And.Contains("""@world/data/merge #50/6,0,0={"render":{"height":null}}""");
	}

	[Test]
	public async Task AWallCopiedWithoutAReasonTakesAwayTheReasonOfTheWallItReplaces()
	{
		var stored = Stored with { Cells = [new(0, 0, "grass"), new(5, 0, "grass")], Walls = [new(0, 0, "n", MapWallKinds.Wall, null), new(5, 0, "n", MapWallKinds.Wall, "A cliff.")], Panes = [] };
		var plan = Plan(stored: stored);
		var stamp = Copy(plan, (0, 0));

		await Assert.That(plan.PastePlaces(stamp, plan.Preview(stored), 5, 0)).IsTrue();

		await Assert.That(plan.Preview(stored).Walls.Single(wall => wall.X == 5).Reason).IsNull();
		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/wall #50/5,0,0/n=wall"]).Because("the command without a reason removes the one that is there");
		await Assert.That(plan.PastePlaces(stamp, plan.Preview(stored), 5, 0)).IsFalse();
	}

	[Test]
	public async Task ATurnedCopyTakesItsWallsAndOneWayDoorsAlong()
	{
		var plan = Plan();

		plan.PastePlaces(Copy(plan, (0, 0), (1, 0)).Turned(MapTurn.Right), plan.Preview(Stored), 10, 10);

		await Assert.That(plan.Preview(Stored).Cells.Where(cell => cell.X >= 9).Select(cell => (cell.Y, cell.Type)).OrderByDescending(cell => cell.Y).Select(cell => cell.Type)).IsEquivalentTo(["grass", "road"]);
		var gate = plan.Preview(Stored).Cells.Single(cell => cell.X >= 9 && cell.Type == "grass");
		await Assert.That(Walls(plan)).Contains($"{gate.X},{gate.Y}/e=wall").And.Contains($"{gate.X},{gate.Y - 1}/s=oneway");
	}

	[Test]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task AHexCopyIsTheSameAfterSixTurns(string space)
	{
		var side = MapSides.Of(space)[0];
		var plan = Plan(space, new(0, -20, -20, 20, 20, [new(0, 0, "a"), new(1, 0, "b"), new(2, -1, "c")], [new(0, 0, side, MapWallKinds.Wall, null)], false));
		var stamp = Copy(plan, (0, 0), (1, 0), (2, -1));

		var turned = stamp;
		for (var turn = 0; turn < 6; turn++) turned = turned.Turned(MapTurn.Right);

		await Assert.That(turned.Places).IsEquivalentTo(stamp.Places);
		await Assert.That(turned.Sides.Where(found => found.State == MapWallKinds.Wall).Select(found => found.At)).IsEquivalentTo(stamp.Sides.Where(found => found.State == MapWallKinds.Wall).Select(found => found.At));
	}

	[Test]
	public async Task AnotherMapDoesNotGetPicturesThatOnlyTheFirstOneHas()
	{
		var from = Plan(stored: Stored with { Cells = [new(0, 0, "grass") { Tile = "own/balloon" }], Walls = [], Panes = [] });
		var stamp = Copy(from, (0, 0));

		var same = Plan();
		same.PastePlaces(stamp, same.Preview(Stored), 9, 9);
		var other = Plan(id: "#51");
		other.PastePlaces(stamp, other.Preview(Stored), 9, 9);

		await Assert.That(At(same, 9, 9)!.Tile).IsEqualTo("own/balloon");
		await Assert.That(At(other, 9, 9)!.Tile).IsNull();
		await Assert.That(other.Changes.All(change => change.Kind == MapChangeKind.Paste)).IsTrue();
	}

	[Test]
	public async Task ErasingTakesNamesItemsAndWallsWithThePlaces()
	{
		var plan = Plan();

		plan.ErasePlacesAndSides(plan.Preview(Stored), new HashSet<(int, int)> { (0, 0), (1, 0) });

		await Assert.That(plan.Preview(Stored).Cells.Select(cell => cell.Name)).IsEquivalentTo(["Field"]);
		await Assert.That(Walls(plan)).IsEqualTo("5,0/w=wall");
		await Assert.That(Commands(plan)).Contains("@world/place #50/0,0,0=");
		await Assert.That(Commands(plan)[^1]).StartsWith("@world/paint").Because("the names and items go while the places are still there");
	}

	[Test]
	public async Task JoinedPlacesArePastedWithTheWaysBetweenThemOnlyWhereNoneIs()
	{
		var stored = new MapCellsDto(0, -20, -20, 20, 20, [new(0, 0, "grass") { Name = "Camp" }, new(2, 0, "water") { Name = "Ford" }, new(4, 0, "rock")], [], false)
		{
			Links = [new(0, 0, "east", "East;e", 2, 0, 0, null, null), new(2, 0, "west", "West;w", 0, 0, 0, MapWallKinds.Wall, "Too deep"), new(2, 0, "east", "East;e", 4, 0, 0, null, null)],
		};
		var plan = Plan(MapSpaces.Graph, stored);
		var stamp = Copy(plan, (0, 0), (2, 0));
		await Assert.That(stamp.Ways.Count).IsEqualTo(2).Because("a way out of the copy is not in it");

		await Assert.That(plan.PasteSpots(stamp, plan.Preview(stored), 3, 0)).IsFalse();
		await Assert.That(plan.Changes).IsEmpty();
		await Assert.That(plan.PasteSpots(stamp.Turned(MapTurn.Right), plan.Preview(stored), 0, 8)).IsTrue();

		var shown = plan.Preview(stored);
		var camp = shown.Cells.Single(cell => cell.Name == "Camp" && cell.Y > 0);
		var ford = shown.Cells.Single(cell => cell.Name == "Ford" && cell.Y > 0);
		await Assert.That((ford.X, ford.Y)).IsEqualTo((camp.X, camp.Y - 2));
		await Assert.That(shown.Links.Where(link => link.Y > 0).Select(link => (link.X, link.Y, link.Names, link.Kind))).IsEquivalentTo([
			(camp.X, camp.Y, "South;s", (string?)null), (ford.X, ford.Y, "North;n", MapWallKinds.Wall)]);
	}

	private static MapRoomDto Room(string id, string name, double[] position) => new(id, name, position, null) { Editable = true };

	/// <summary>A hall two cells wide with a shop east of it, joined both ways, and a yard they are both apart from.</summary>
	private static MapDto Town => new(new("#60", "Town", MapKinds.Coordinates, null), null, [
			Room("#10", "Hall", [0, 0, 0]) with { Size = [2, 1], Environment = "stone" },
			Room("#11", "Shop", [2, 0, 0]) with { Landmark = "shop", Tile = "inn", Marks = [new("Open") { Icon = "food", Tone = "green" }, new("Regatta") { Package = "scene-map" }] },
			Room("#12", "Yard", [9, 9, 0])],
		[new("#20", "East", ["e"], "#10", "#11", null), new("#21", "West", ["w"], "#11", "#10", null), new("#22", "Gate", [], "#11", "#12", null)], null, false)
	{ CanEdit = true };

	[Test]
	public async Task RoomsArePastedAsNewRoomsWithTheExitsBetweenThem()
	{
		var plan = new MapPlan(Town);
		var layout = new MapLayout(plan.Preview());
		var stamp = MapStamp.Copy(layout, 0, new HashSet<string> { "#10", "#11" })!;
		await Assert.That(stamp.Ways.Count).IsEqualTo(2);

		await Assert.That(plan.PasteRooms(stamp, layout, 2, 0, 0)).IsNull().Because("the hall and the shop stand there");
		await Assert.That(plan.Changes).IsEmpty();
		var keys = plan.PasteRooms(stamp.Turned(MapTurn.Right), layout, 5, 5, 0)!;

		var map = plan.Preview();
		var rooms = keys.Select(key => map.Rooms.Single(room => room.Id == key)).ToDictionary(room => room.Name);
		await Assert.That(rooms["Hall"].Size!).IsEquivalentTo([1.0, 2.0]);
		await Assert.That(rooms["Hall"].Environment).IsEqualTo("stone");
		await Assert.That((rooms["Shop"].Landmark, rooms["Shop"].Tile)).IsEqualTo(("shop", "inn"));
		await Assert.That(rooms["Shop"].Marks).IsEquivalentTo([new MapMarkDto("Open") { Icon = "food", Tone = "green" }]).Because("a mark of a package is the package's to put there");
		await Assert.That(rooms["Shop"].Position!).IsEquivalentTo([rooms["Hall"].Position![0], rooms["Hall"].Position![1] - 1, 0.0]);
		await Assert.That(map.Exits.Where(exit => keys.Contains(exit.Source)).Select(exit => (exit.Name, map.Rooms.Single(room => room.Id == exit.Destination).Name))).IsEquivalentTo([("South", "Shop"), ("North", "Hall")]);
		await Assert.That(Commands(plan).Count(command => command.Contains("MAP`MARK"))).IsEqualTo(3);
		await Assert.That(Commands(plan).Count(command => command.Contains("MAP`TILE"))).IsEqualTo(1);
	}

	[Test]
	public async Task AnAlleyIsCopiedAsAnAlley()
	{
		var map = Town with { Exits = [Town.Exits[0], Town.Exits[1] with { Environment = "alley" }] };
		var plan = new MapPlan(map);
		var layout = new MapLayout(plan.Preview());
		var stamp = MapStamp.Copy(layout, 0, new HashSet<string> { "#10", "#11" })!;

		var keys = plan.PasteRooms(stamp, layout, 5, 5, 0)!;

		await Assert.That(plan.Preview().Exits.Single(exit => exit.Source == keys[0]).Environment).IsEqualTo("alley");
		await Assert.That(plan.Changes[^1].Steps.Select(step => step.Command)).IsEquivalentTo([
			$"@open East;e={{{keys[1]}}},West;w,{{{keys[0]}}}", $"&ENVIRONMENT [first(lexits({{{keys[0]}}}))]=alley"]);

		var made = new Dictionary<string, string> { [keys[0]] = "#90:1", [keys[1]] = "#91:1" };
		MapExitDto there = new("#92", "East", ["e"], "#90", "#91", null) { Editable = true }, back = new("#93", "West", ["w"], "#91", "#90", null) { Editable = true };

		await Assert.That(LeftWith(there, back)).IsEquivalentTo(["&ENVIRONMENT #92=alley"]);
		await Assert.That(LeftWith(there)).IsEquivalentTo(["@open West;w=#90,,#91", "&ENVIRONMENT #92=alley"]).Because("the way back was not opened");

		// The commands that are left when the plan stopped once these exits were open.
		IEnumerable<string> LeftWith(params MapExitDto[] opened)
		{
			var now = map with { Rooms = [.. map.Rooms, Room("#90", "Hall", [5, 5, 0]), Room("#91", "Shop", [7, 5, 0])], Exits = [.. map.Exits, .. opened] };
			return plan.Left(now, made, new HashSet<string> { plan.Changes[^1].Key }).Changes.SelectMany(change => change.Steps).Select(step => step.Command);
		}
	}

	[Test]
	public async Task ASmallRoomAndTheShapeOfItsStreetsAreCopied()
	{
		var plan = new MapPlan(Town with { Rooms = [Room("#10", "Closet", [0, 0, 0]) with { Size = [0.25, 0.5], Streets = StreetShapes.Bending }] });
		var layout = new MapLayout(plan.Preview());
		var stamp = MapStamp.Copy(layout, 0, new HashSet<string> { "#10" })!;

		await Assert.That(plan.PasteRooms(stamp, layout, 0, 0, 0)).IsNull().Because("a small room takes its whole cell");
		var straight = plan.PasteRooms(stamp, layout, 3, 3, 0)!.Single();
		var turned = plan.PasteRooms(stamp.Turned(MapTurn.Right), layout, 5, 5, 0)!.Single();

		MapRoomDto Pasted(string key) => plan.Preview().Rooms.Single(room => room.Id == key);
		await Assert.That(Pasted(straight).Size!).IsEquivalentTo([0.25, 0.5]);
		await Assert.That(Pasted(turned).Size!).IsEquivalentTo([0.5, 0.25]);
		await Assert.That(Pasted(straight).Streets).IsEqualTo(StreetShapes.Bending);
		await Assert.That(Commands(plan).Count(command => command.Contains("MAP`STREETS"))).IsEqualTo(2);
	}

	[Test]
	public async Task RoomsPastedOnAPictureStayInsideIt()
	{
		var map = Town with { Map = new("#61", "Isle", MapKinds.Graph, null), Backdrop = "/isle.webp", Size = [400, 300], Rooms = [Room("#10", "Ford", [100, 100]), Room("#11", "Mill", [160, 120])] };
		var plan = new MapPlan(map);
		var layout = new MapLayout(plan.Preview());
		var stamp = MapStamp.Copy(layout, 0, new HashSet<string> { "#10", "#11" })!;
		await Assert.That(stamp.Turned(MapTurn.Right)).IsSameReferenceAs(stamp);

		var keys = plan.PasteRooms(stamp, layout, 1000, -50, 0)!;

		var places = keys.Select(key => plan.Preview().Rooms.Single(room => room.Id == key).Position!).ToList();
		await Assert.That(places.All(place => place[0] is >= 0 and <= 400 && place[1] is >= 0 and <= 300)).IsTrue();
		await Assert.That((places[1][0] - places[0][0], places[1][1] - places[0][1])).IsEqualTo((60.0, 20.0));
	}
}
