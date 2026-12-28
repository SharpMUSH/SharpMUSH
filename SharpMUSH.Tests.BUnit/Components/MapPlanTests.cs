using System.Text.Json.Nodes;
using SharpMUSH.Library.Maps;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.BUnit.Components;

public class MapPlanTests
{
	private static MapDto Grid(params MapRoomDto[] rooms) =>
		new(new("#50", "Harbour", MapKinds.Coordinates, null), null, rooms, [], null, false) { CanEdit = true };

	private static MapRoomDto Room(string id, string name, double[]? position) => new(id, name, position, null) { Editable = true };

	private static IEnumerable<string> Commands(MapChange change) => change.Steps.Select(step => step.Command);

	[Test]
	public async Task ANamePutBackIsNoChange()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		plan.Rename("#10", "Pier");
		plan.RenameMap("Docks");
		await Assert.That(plan.Changes.Count).IsEqualTo(2);

		plan.Rename("#10", "Quay");
		plan.RenameMap(plan.Map.Map.Name);

		await Assert.That(plan.Changes).IsEmpty();
	}

	[Test]
	public async Task PlacingARoomTwiceIsOneChange()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.Place("#10", 1, 1);
		plan.Place("#10", 2, 3);

		await Assert.That(plan.Changes).Count().IsEqualTo(1);
		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["&MAP`COORDS`X #10=2", "&MAP`COORDS`Y #10=3"]);
		await Assert.That(plan.Preview().Rooms.Single().Position).IsEquivalentTo([2.0, 3.0, 0.0]);
	}

	[Test]
	public async Task ThePreviewIsKeptUntilThePlanOrTheMapChanges()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		plan.Place("#10", 1, 1);
		var first = plan.Preview();
		await Assert.That(plan.Preview()).IsSameReferenceAs(first);

		plan.Place("#10", 2, 3);
		await Assert.That(plan.Preview().Rooms.Single().Position).IsEquivalentTo([2.0, 3.0, 0.0]);

		plan.Drop(plan.Changes[0].Key);
		await Assert.That(plan.Preview().Rooms.Single().Position).IsEquivalentTo([0.0, 0.0, 0.0]);

		plan.Turn(Grid(Room("#11", "Pier", [4, 4, 0])));
		await Assert.That(plan.Preview().Rooms.Single().Id).IsEqualTo("#11");
	}

	[Test]
	public async Task ARoomOnAPictureIsPlacedByItsPoint()
	{
		var map = Grid(Room("#10", "Ford", [10, 10])) with { Map = new("#53", "Isle", MapKinds.Graph, null) };
		var plan = new MapPlan(map);

		plan.Place("#10", 470.4, 390);

		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["&MAP`POS`X #10=470.4", "&MAP`POS`Y #10=390"]);
	}

	[Test]
	public async Task OneByOneClearsTheSize()
	{
		var plan = new MapPlan(Grid(new MapRoomDto("#10", "Hall", [0, 0, 0], [2, 2]) { Editable = true }));

		plan.Size("#10", 1, 1);

		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["&MAP`SIZE`W #10=", "&MAP`SIZE`H #10="]);
		await Assert.That(plan.Preview().Rooms.Single().Size).IsNull();
	}

	[Test]
	public async Task AMapInsideIsMovedAndGivenAPictureAsARoomIs()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Regions = [new("#60", "Harbour", [2, 0, 0], null) { Editable = true }] });

		plan.Move(new(plan.Preview()), "#60", 3, 1);
		plan.Size("#60", 2, 2);
		plan.SetRoomLandmark("#60", "castle");

		await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(plan.RoomTiles()), JsonNode.Parse("{\"#60/landmark\":\"castle\",\"#60/at\":\"3,1,0\",\"#60/size\":\"2,2\"}"))).IsTrue().Because(plan.RoomTiles());
		var shown = plan.Preview().Regions.Single();
		await Assert.That((shown.Position![0], shown.Size![0], shown.Landmark)).IsEqualTo((3d, 2d, "castle"));
		await Assert.That(plan.Changes.SelectMany(Commands)).Contains("&MAP`LANDMARK #60=castle").And.Contains("&MAP`COORDS`X #60=3");

		plan.Move(new(plan.Preview()), "#60", 2, 0);
		plan.Size("#60", 1, 1);
		plan.SetRoomLandmark("#60", "");
		await Assert.That(plan.RoomTiles()).IsEqualTo("");
	}

	[Test]
	public async Task ARoomIsDrawnAsChosenUntilItIsPutBack()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]) with { Tile = "shop" }, Room("#11", "Yard", [1, 0, 0])));

		plan.SetRoomTile("#10", "inn");
		plan.SetRoomTile("#11", "land/overworld/mill");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`TILE #10=inn", "&MAP`TILE #11=land/overworld/mill"]);
		await Assert.That(plan.RoomTiles()).IsEqualTo("{\"#10\":\"inn\",\"#11\":\"land/overworld/mill\"}");
		await Assert.That(plan.Preview().Rooms.Select(room => room.Tile)).IsEquivalentTo(["inn", "land/overworld/mill"]);

		plan.SetRoomTile("#10", "");
		plan.SetRoomTile("#11", "");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`TILE #10="]).Because("the second had none of its own");
		plan.SetRoomTile("#10", "shop");
		await Assert.That(plan.Changes).IsEmpty();
		await Assert.That(plan.RoomTiles()).IsEqualTo("");
	}

	[Test]
	public async Task ASignIsPutOnARoomChangedAndTakenAway()
	{
		var scene = new MapMarkDto("Regatta") { Package = "scene-map" };
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]) with { Marks = [new("shop") { Icon = "shop", Tone = "green" }, scene] }, Room("#11", "Yard", [1, 0, 0])));

		plan.SetRoomSign("#11", " Bakery ", "food", "");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`MARK #11=Bakery", "&MAP`MARK`ICON #11=food"]);
		await Assert.That(plan.Preview().Rooms[1].Sign).IsEqualTo(new MapMarkDto("Bakery") { Icon = "food" });
		plan.SetRoomSign("#11", "", "", "green");
		await Assert.That(plan.Changes).IsEmpty().Because("a colour alone is no sign");

		await Assert.That(MapPlan.Words(plan.Map.Rooms[0].Sign)).IsEqualTo("").Because("nothing is written on it: it is called by its icon's name");
		plan.SetRoomSign("#10", "", "anchor", "green");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`MARK`ICON #10=anchor"]);
		plan.SetRoomSign("#10", "", "", "green");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`MARK`ICON #10=", "&MAP`MARK`TONE #10="]);
		await Assert.That(plan.Preview().Rooms[0].Marks).IsEquivalentTo([scene]).Because("a package's sign is not the room's to change");
		plan.SetRoomSign("#10", "", "shop", "green");
		await Assert.That(plan.Changes).IsEmpty();
	}

	[Test]
	public async Task ADigMakesTheRoomZonesPlacesAndJoinsIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		var key = plan.Dig("Boathouse", 1, 0, 0, "#10", "East;e", "West;w");

		var dig = plan.Changes.Single();
		await Assert.That(Commands(dig)).IsEquivalentTo(
		[
			"@dig Boathouse",
			$"@chzone {{{key}}}=#50",
			$"&MAP`COORDS`X {{{key}}}=1",
			$"&MAP`COORDS`Y {{{key}}}=0",
			$"@open East;e={{{key}}},West;w,#10",
		]);
		await Assert.That(plan.Show(dig.Steps[^1].Command)).IsEqualTo("@open East;e=<Boathouse>,West;w,#10");
		await Assert.That(dig.Steps[^1].Check)
			.IsEqualTo($"and(strmatch(num(loc(%>)),num({{{key}}})),strmatch(num(loc(lexits({{{key}}}))),num(#10)))")
			.Because("@open names the exit it made even when linking it or opening the way back failed");
		await Assert.That(dig.Steps[^1].Expect).IsEqualTo("1");
		var preview = plan.Preview();
		await Assert.That(preview.Rooms.Select(room => room.Name)).IsEquivalentTo(["Quay", "Boathouse"]);
		await Assert.That(preview.Exits.Select(exit => (exit.Name, exit.Source, exit.Destination)))
			.IsEquivalentTo([("East", "#10", key), ("West", key, "#10")]);
	}

	private static MapDto Compass(params MapRoomDto[] rooms) => Grid(rooms) with { Map = new("#50", "Harbour", MapKinds.Compass, null) };

	[Test]
	public async Task ARoomItsExitPlacesIsDugWithNoPlace()
	{
		var plan = new MapPlan(Compass(Room("#10", "Quay", null)));

		var key = plan.Dig("Boathouse", 1, 0, 0, "#10", "East;e", null, byExits: true);

		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(
			["@dig Boathouse", $"@chzone {{{key}}}=#50", $"@open East;e={{{key}}},,#10"]);

		plan.Place(key, 4, 4);

		await Assert.That(Commands(plan.Changes.Single())).Contains($"&MAP`COORDS`X {{{key}}}=4");

		plan.Unplace(key);

		await Assert.That(plan.Preview().Rooms.Single(room => room.Id == key).Position).IsNull();
	}

	[Test]
	public async Task MovingARoomOfAMapPlacedByItsExitsKeepsItsNeighbourWhereItIs()
	{
		var plan = new MapPlan(Compass(Room("#10", "Quay", null), Room("#11", "Shed", null), Room("#12", "Loft", null)) with
		{
			Exits = [new("#20", "East", ["e"], "#10", "#11", null), new("#21", "East", ["e"], "#11", "#12", null)],
		});
		var drawn = new MapLayout(plan.Preview());
		var (x, y, z) = drawn.Spot(drawn.Rooms["#12"]);

		plan.Move(drawn, "#12", x + 2, y, z);

		var moved = new MapLayout(plan.Preview());
		await Assert.That(plan.Changes.Select(change => change.Room)).IsEquivalentTo(["#11", "#12"]);
		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["&MAP`COORDS`X #11=1", "&MAP`COORDS`Y #11=0"]);
		await Assert.That(moved.Spot(moved.Rooms["#11"])).IsEqualTo(drawn.Spot(drawn.Rooms["#11"]));
		await Assert.That(moved.Spot(moved.Rooms["#12"])).IsEqualTo((x + 2, y, z));

		plan.Move(moved, "#10", -5, y, z);

		await Assert.That(plan.Changes).Count().IsEqualTo(3).Because("the map has places to hold it now");
	}

	[Test]
	public async Task LettingItsExitsPlaceARoomClearsItsStoredPlace()
	{
		var plan = new MapPlan(Compass(Room("#10", "Quay", [3, 1, 0]), Room("#11", "Shed", null)));

		plan.Place("#10", 5, 5);
		plan.Unplace("#10");

		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["&MAP`COORDS`X #10=", "&MAP`COORDS`Y #10=", "&MAP`COORDS`Z #10="]);
		await Assert.That(plan.Preview().Rooms.Single(room => room.Id == "#10").Position).IsNull();

		plan.Drop("place:#10");
		plan.Place("#11", 2, 2);
		plan.Unplace("#11");

		await Assert.That(plan.Changes).IsEmpty().Because("the shed had no place stored to clear");
	}

	[Test]
	public async Task ARoomDugFromADugRoomIsJoinedToItOnceItExists()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var shed = plan.Dig("Shed", 1, 0, 0, "#10", "East;e", null);
		var loft = plan.Dig("Loft", 1, 0, 1, shed, "Up;u", "Down;d");

		var open = plan.Changes[1].Steps[^1].Command;

		await Assert.That(MapPlan.Resolve(open, new Dictionary<string, string> { [shed] = "#90:1", [loft] = "#91:2" }))
			.IsEqualTo("@open Up;u=#91:2,Down;d,#90:1");
		await Assert.That(plan.Changes[1].Steps.Select(step => step.Command)).Contains($"&MAP`COORDS`Z {{{loft}}}=1");

		plan.Drop(plan.Changes[0].Key);

		await Assert.That(plan.Changes.Single().Steps.Select(step => step.Command)).DoesNotContain(command => command.StartsWith("@open", StringComparison.Ordinal)).Because("the loft has no room to be joined to");
		await Assert.That(plan.Preview().Rooms.Single(room => room.Id == loft).Position).IsEquivalentTo([1.0, 0.0, 1.0]);
		await Assert.That(plan.NoWayIn().Select(room => room.Name)).IsEquivalentTo(["Quay", "Loft"]).Because("no exit leads into either");
	}

	[Test]
	public async Task TakingOffARoomTheMapAlreadyHasUnzonesIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0])));

		plan.Place("#11", 4, 4);
		plan.Remove("#11");

		var change = plan.Changes.Single();
		await Assert.That(change.Kind).IsEqualTo(MapChangeKind.Remove);
		await Assert.That(Commands(change)).IsEquivalentTo(["@chzone #11=none"]);
		await Assert.That(plan.Preview().Rooms.Select(room => room.Id)).IsEquivalentTo(["#10"]);
	}

	[Test]
	public async Task TakingOffARoomThePlanAddsOnlyDropsTheAdd()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.Add(Room("#31", "Boathouse", null));
		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["@chzone #31=#50"]);

		plan.Remove("#31");

		await Assert.That(plan.Changes).IsEmpty();
		await Assert.That(plan.Preview().Rooms.Select(room => room.Id)).IsEquivalentTo(["#10"]);
	}

	[Test]
	public async Task AnExitWithNoWayBackIsOneWay()
	{
		var map = Grid(Room("#0", "Room Zero", [0, 0, 0]), Room("#87", "Room One", [1, 0, 0])) with
		{
			Exits = [new("#88", "Next", [], "#0", "#87", null), new("#89", "Back", [], "#87", "#0", null)],
		};

		await Assert.That(MapPlan.OneWay(map)).IsEmpty().Because("Back leads from Room One to Room Zero");
		await Assert.That(MapPlan.OneWay(map with { Exits = map.Exits.Take(1).ToArray() })).IsEquivalentTo([new MissingWayBack(map.Exits[0], null)]);
	}

	[Test]
	public async Task AnEastExitWantsAWestOneBack()
	{
		var east = new MapExitDto("#132", "East", ["e"], "#0", "#87", null);
		var map = Grid(Room("#0", "Room Zero", [0, 0, 0]), Room("#87", "Room One", [1, 0, 0])) with
		{
			Exits = [east, new("#89", "Back", [], "#87", "#0", null)],
		};

		await Assert.That(MapPlan.OneWay(map)).IsEquivalentTo([new MissingWayBack(east, "West")])
			.Because("a player who went east tries west to come back, not Back");
		await Assert.That(MapPlan.OneWay(map with { Exits = [east, new("#133", "w", [], "#87", "#0", null)] })).IsEmpty();
		await Assert.That(MapPlan.OneWay(map with { Exits = [east, new("#133", "Gate", ["up", "w"], "#87", "#0", null)] })
			.Select(missing => missing.Exit.Id)).DoesNotContain("#132")
			.Because("an alias of the way back is West, whatever its first direction name");
		await Assert.That(MapPlan.OneWay(map with { Exits = [east], Truncated = true })).IsEmpty()
			.Because("a truncated map may have left the way back out");
	}

	[Test]
	public async Task APlannedWayBackEndsTheOneWay()
	{
		var map = Grid(Room("#0", "Room Zero", [0, 0, 0]), Room("#87", "Room One", [1, 0, 0])) with
		{
			Exits = [new("#132", "East", ["e"], "#0", "#87", null)],
		};
		var plan = new MapPlan(map);

		plan.Join("#87", "#0", MapPlan.WayBackNames(map.Exits[0]), null);

		await Assert.That(MapPlan.WayBackNames(map.Exits[0])).IsEqualTo("West;w");
		await Assert.That(Commands(plan.Changes.Single())).Contains(command => command.StartsWith("@open West;w=#0,,#87", StringComparison.Ordinal));
		await Assert.That(MapPlan.OneWay(plan.Preview())).IsEmpty();
	}

	[Test]
	public async Task AWayBackHasNoNameWhenTheExitNamesNoDirection()
	{
		await Assert.That(MapPlan.WayBackNames(new("#88", "Next", [], "#0", "#87", null))).IsEmpty();
		await Assert.That(MapPlan.WayBackNames(new("#90", "Ladder", ["u"], "#0", "#87", null))).IsEqualTo("Down;d");
	}

	[Test]
	public async Task NoWayInNamesOnlyRoomsTheBuilderMayChange()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0]), new MapRoomDto("#12", "Theirs", [2, 0, 0], null))
			with
		{ Here = "#10" };

		var stranded = new MapPlan(map).NoWayIn();

		await Assert.That(stranded.Select(room => room.Name)).IsEquivalentTo(["Shed"])
			.Because("the quay is where the builder stands, and the builder does not control Theirs");
	}

	[Test]
	public async Task ExitNamesThatCannotWorkAreRefused()
	{
		await Assert.That(MapPlan.ExitNameProblem("North;n")).IsNull();
		await Assert.That(MapPlan.ExitNameProblem("")).IsEqualTo("empty");
		await Assert.That(MapPlan.ExitNameProblem("North;;n")).IsEqualTo("empty");
		await Assert.That(MapPlan.ExitNameProblem("Inside;in")).IsEqualTo("in");
		await Assert.That(MapPlan.ExitNameProblem("I")).IsEqualTo("in");
		await Assert.That(MapPlan.ExitNameProblem("Gate=open")).IsEqualTo("character");
		await Assert.That(MapPlan.ExitNameProblem("Gate,back")).IsEqualTo("character");
		await Assert.That(MapPlan.RoomNameProblem("Boat, house")).IsNull();
		await Assert.That(MapPlan.RoomNameProblem("[pemit(me,x)]")).IsEqualTo("character");
		await Assert.That(MapPlan.RoomNameProblem(" ")).IsEqualTo("empty");
	}

	[Test]
	public async Task AStepWorkedWhenItsCheckReadsWhatItShould()
	{
		await Assert.That(MapPlan.Worked(new("@dig Shed", "%>", null), "#90:1793148715366")).IsTrue();
		await Assert.That(MapPlan.Worked(new("@dig Shed", "%>", null), "")).IsFalse();
		await Assert.That(MapPlan.Worked(new("@chzone #90=#50", "zone(#90)", "#50"), "#50:1793148715000")).IsTrue();
		await Assert.That(MapPlan.Worked(new("@chzone #90=#50", "zone(#90)", "#50"), "#500:1")).IsFalse();
		await Assert.That(MapPlan.Worked(new("@chzone #90=none", "zone(#90)", "#-1"), "#-1 NO ZONE SET")).IsTrue();
		await Assert.That(MapPlan.Worked(new("&MAP`POS`X #90=4", "get(#90/MAP`POS`X)", "4"), "4")).IsTrue();
	}

	[Test]
	public async Task ADirectionNamesTheExitAndTheWayBack()
	{
		await Assert.That(MapPlan.DirectionNames(1, 0, 0)).IsEqualTo(("East;e", "West;w"));
		await Assert.That(MapPlan.DirectionNames(-1, 1, 0)).IsEqualTo(("Northwest;nw", "Southeast;se"));
		await Assert.That(MapPlan.DirectionNames(0, 0, -1)).IsEqualTo(("Down;d", "Up;u"));
		await Assert.That(MapPlan.DirectionNames(0, 0, 0)).IsNull();
	}

	[Test]
	public async Task ADescriptionIsOneLineWithEachBreakAsPercentR()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.Describe("#10", "Tarred planks.  \r\nGulls overhead.\n");

		var step = plan.Changes.Single().Steps.Single();
		await Assert.That(step.Command).IsEqualTo("&DESCRIBE #10=Tarred planks.%rGulls overhead.");
		await Assert.That(step.Check).IsEqualTo("get(#10/DESCRIBE)").Because("& stores the value as typed, so get() reads back the %r");
		await Assert.That(plan.PlannedDescription("#10")).IsEqualTo("Tarred planks.%rGulls overhead.");
	}

	[Test]
	public async Task ARoomThePlanDigsIsDescribedAndRenamedInItsDig()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var key = plan.Dig("Shed", 1, 0, 0, "#10", "East;e", null);

		plan.Describe(key, "Nets.");
		plan.Rename(key, "Net shed");

		var dig = plan.Changes.Single();
		await Assert.That(Commands(dig).First()).IsEqualTo("@dig Net shed");
		await Assert.That(Commands(dig).Last()).IsEqualTo($"&DESCRIBE {{{key}}}=Nets.");
	}

	[Test]
	public async Task RenamingARoomChecksItsNameAndShowsIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.Rename("#10", " Old quay ");

		var change = plan.Changes.Single();
		await Assert.That(change.Steps.Single()).IsEqualTo(new MapStep("@name #10=Old quay", "name(#10)", "Old quay"));
		await Assert.That((change.Name, change.Other)).IsEqualTo(("Quay", "Old quay"));
		await Assert.That(plan.Preview().Rooms.Single().Name).IsEqualTo("Old quay");
	}

	[Test]
	public async Task AWayBetweenTwoRoomsOnTheMapIsOneOpenCheckedBothWays()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0])));

		plan.Join("#10", "#11", "East;e", "West;w");

		var step = plan.Changes.Single().Steps.Single();
		await Assert.That(step.Command).IsEqualTo("@open East;e=#11,West;w,#10");
		await Assert.That(step.Check)
			.IsEqualTo("and(strmatch(num(loc(%>)),num(#11)),strmatch(num(loc(first(lexits(#11)))),num(#10)))")
			.Because("the shed has exits of its own already: the way back is the newest of them");
		await Assert.That(plan.Builds).IsEqualTo(2);
		await Assert.That(plan.Preview().Exits.Select(exit => (exit.Name, exit.Source, exit.Destination)))
			.IsEquivalentTo([("East", "#10", "#11"), ("West", "#11", "#10")]);
		await Assert.That(plan.NoWayIn()).IsEmpty();
	}

	[Test]
	public async Task AnExitIsRenamedOrDestroyedButNotBoth()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0])) with
		{
			Exits = [new MapExitDto("#30", "East", ["e"], "#10", "#11", null) { Editable = true }],
		};
		var plan = new MapPlan(map);

		plan.RenameExit("#30", "Shed door;door");

		await Assert.That(plan.Changes.Single().Steps.Single()).IsEqualTo(new MapStep("@name #30=Shed door;door", "name(#30)", "Shed door"));
		await Assert.That(plan.Preview().Exits.Single().Aliases).IsEquivalentTo(["door"]);

		plan.RemoveExit("#30");

		var change = plan.Changes.Single();
		await Assert.That(change.Kind).IsEqualTo(MapChangeKind.RemoveExit);
		await Assert.That(change.Steps.Single()).IsEqualTo(new MapStep("@destroy #30", "or(not(valid(#30)),hasflag(#30,GOING))", "1"));
		await Assert.That(plan.Preview().Exits).IsEmpty();
	}

	[Test]
	public async Task ALevelIsNamedOnTheMapObject()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { LevelNames = new Dictionary<int, string> { [1] = "Loft" } });

		plan.NameLevel(-1, "Sewers");
		plan.NameLevel(1, "");

		await Assert.That(plan.Changes.Select(change => change.Steps.Single().Command))
			.IsEquivalentTo(["&MAP`LEVEL`-1 #50=Sewers", "&MAP`LEVEL`1 #50="]);
		await Assert.That(plan.Preview().LevelNames).IsEquivalentTo(new Dictionary<int, string> { [-1] = "Sewers" });
	}

	[Test]
	public async Task BuildsCountsEachRoomAndExitThePlanMakes()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0])));

		var loft = plan.Dig("Loft", 0, 0, 1, "#10", "Up;u", "Down;d");
		plan.Dig("Cellar", 0, 0, -1, "#10", "Down;d", null);
		plan.Join("#11", loft, "Ladder", null);

		await Assert.That(plan.Builds).IsEqualTo(3 + 2 + 1);

		plan.Drop(plan.Changes[0].Key);

		await Assert.That(plan.Builds).IsEqualTo(2).Because("a way to a room no longer dug goes with it");
	}

	[Test]
	public async Task TheFirstRoomOfAnEmptyMapIsDugWithNoExit()
	{
		var plan = new MapPlan(Grid());

		var key = plan.Dig("Quay", 0, 0, 0, null, "", null);

		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(
		[
			"@dig Quay",
			$"@chzone {{{key}}}=#50",
			$"&MAP`COORDS`X {{{key}}}=0",
			$"&MAP`COORDS`Y {{{key}}}=0",
		]);
		await Assert.That(plan.Builds).IsEqualTo(1);
		await Assert.That(plan.Preview().Exits).IsEmpty();
	}

	[Test]
	public async Task AWayToARoomOffTheMapShowsItsName()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.Join("#10", "#77", "Gate;g", "Harbour;h", "Town square");

		await Assert.That(plan.Changes.Single().Steps.Single().Command).IsEqualTo("@open Gate;g=#77,Harbour;h,#10");
		await Assert.That(plan.Changes.Single().Other).IsEqualTo("Town square");
		await Assert.That(plan.Preview().Exits.First().DestinationName).IsEqualTo("Town square");
		await Assert.That(plan.Builds).IsEqualTo(2);
	}

	[Test]
	public async Task ClearingATypeShowsWhatTheMapsAboveGiveIt()
	{
		var town = new MapLegendDto("water", "Sea", "info", null) { Inherited = true };
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with
		{
			Legend =
			[
				new("water", "Water", "blue", "~") { Parent = town },
				new("street", "Street", "muted", null) { Inherited = true },
				new("dock", "Dock", null, null),
			],
		});

		plan.SetLegend("water", "", "", "");
		plan.SetLegend("street", "", "", "");
		plan.SetLegend("dock", "", "", "");

		await Assert.That(plan.Preview().Legend).IsEquivalentTo([town, new MapLegendDto("street", "Street", "muted", null) { Inherited = true }])
			.Because("the town's water shows once the map's own is cleared, the street was the town's all along, and no map above names docks");
	}

	[Test]
	public async Task ATileSetIsAnAttributeOfTheMapAndClearingItShowsTheOneAround()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Tiles = new("land/snow") { OwnSet = "land/snow", InheritedSet = "land/overworld" } });

		plan.SetTiles("");
		await Assert.That(plan.Preview().Tiles!.Set).IsEqualTo("land/overworld");
		plan.SetTiles(MapPlan.NoTiles);
		await Assert.That(plan.Preview().Tiles!.Set).IsNull();
		plan.SetTiles("land/sand");
		plan.SetPalette("night");
		plan.SetSeed(41);

		await Assert.That(plan.Preview().Tiles).IsEqualTo(new MapTilesDto("land/sand") { OwnSet = "land/sand", InheritedSet = "land/overworld", OwnPalette = "night", Seed = 41 });
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`TILES #50=land/sand", "&MAP`PALETTE #50=night", "&MAP`SEED #50=41"]);
	}

	[Test]
	public async Task ALevelsTileSetIsKeptUnderTheLevelAndClearingItShowsTheMaps()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with
		{
			Tiles = new("land/snow") { OwnSet = "land/snow", OwnLevelSets = [new(-1, "land/cave"), new(1, "land/roofs")], LevelSets = [new(-1, "land/cave"), new(1, "land/roofs")] },
		});

		plan.SetLevelTiles(-1, "");
		plan.SetLevelTiles(1, MapPlan.NoTiles);
		plan.SetLevelTiles(2, "land/sky");

		var tiles = plan.Preview().Tiles!;
		await Assert.That(new[] { -1, 0, 1, 2 }.Select(level => tiles.At(level).Set)).IsEquivalentTo(["land/snow", "land/snow", null, "land/sky"]);
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`LEVEL`-1`TILES #50=", "&MAP`LEVEL`1`TILES #50=none", "&MAP`LEVEL`2`TILES #50=land/sky"]);
	}

	[Test]
	public async Task ASetForAWholeRealityComesBeforeWhatALevelHasInEveryReality()
	{
		var plan = new MapPlan(Umbra(new("land/overworld") { InheritedSet = "land/overworld", InheritedLevelSets = [new(-1, "land/cave")], LevelSets = [new(-1, "land/cave")] }));

		plan.SetLevelTiles(1, "land/roofs");
		await Assert.That((plan.Preview().Tiles!.At(-1).Set, plan.Preview().Tiles!.At(1).Set)).IsEqualTo(("land/cave", "land/roofs"));
		plan.SetTiles("land/spirit");
		await Assert.That((plan.Preview().Tiles!.At(-1).Set, plan.Preview().Tiles!.At(1).Set)).IsEqualTo(("land/spirit", "land/roofs"));
		await Assert.That(plan.Changes.SelectMany(Commands)).Contains("&MAP`REALITY`UMBRA`LEVEL`1`TILES #50=land/roofs");
	}

	[Test]
	public async Task AnEffectIsALeafOfTheMapAndClearingItTakesItAway()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Tiles = new("land/snow") { OwnEffects = [new("mist", "{\"kind\":\"fog\"}"), new("night", "u(me/night)")] } });

		plan.SetEffect("bats", "{\"kind\":\"sky\",\"sprite\":\"bat\"}");
		plan.SetEffect("mist", "");
		plan.SetEffect("night", "if(1,\n  u(me/night),\r\n  none)\n");

		await Assert.That(plan.Preview().Tiles!.OwnEffects.Select(effect => effect.Id).ToArray()).IsEquivalentTo(["bats", "night"]);
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`EFFECT`BATS #50={\"kind\":\"sky\",\"sprite\":\"bat\"}", "&MAP`EFFECT`MIST #50=", "&MAP`EFFECT`NIGHT #50=if(1, u(me/night), none)"]);
	}

	[Test]
	public async Task ALegendTypeIsDrawnAsAGroundOfTheTileSetAndKeepsItWhenNoneIsOffered()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Legend = [new("jungle", "Jungle", null, null) { Tile = "forest" }] });

		plan.SetLegend("jungle", "Deep jungle", "", "");
		await Assert.That(plan.Preview().Legend.Single().Tile).IsEqualTo("forest");
		plan.SetLegend("jungle", "", "", "", "Swamp");

		await Assert.That(plan.Preview().Legend.Single().Tile).IsEqualTo("swamp");
		await Assert.That(Commands(plan.Changes.Single())).Contains("&MAP`LEGEND`JUNGLE`TILE #50=Swamp");
	}

	[Test]
	public async Task TheMapsOwnSettingsAreItsAttributesAndShowInThePreview()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Legend = [new("water", "Water", "blue", "~")] });

		plan.RenameMap("Old harbour");
		plan.MoveMap("#40", "Coast");
		plan.SetMapSize(12, 8);
		plan.SetDefaultLevel(-1);
		plan.SetLegend("forest", "Old forest", "green", "forest");
		plan.SetLegend("water", "", "", "");

		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(
		[
			"@name #50=Old harbour",
			"@chzone #50=#40",
			"&MAP`SIZE`W #50=12",
			"&MAP`SIZE`H #50=8",
			"&MAP`LEVEL #50=-1",
			"&MAP`LEGEND`FOREST`LABEL #50=Old forest",
			"&MAP`LEGEND`FOREST`TONE #50=green",
			"&MAP`LEGEND`FOREST`ICON #50=forest",
			"&MAP`LEGEND`WATER`LABEL #50=",
			"&MAP`LEGEND`WATER`TONE #50=",
			"&MAP`LEGEND`WATER`ICON #50=",
		]);
		var preview = plan.Preview();
		await Assert.That((preview.Map.Name, preview.Map.Parent, preview.Level)).IsEqualTo(("Old harbour", (string?)"#40", (int?)-1));
		await Assert.That(preview.Size).IsEquivalentTo([12.0, 8.0]);
		await Assert.That(preview.Legend).IsEquivalentTo([new MapLegendDto("forest", "Old forest", "green", "forest")])
			.Because("a type with nothing set is gone from the legend");

		plan.MoveMap(null, null);
		plan.SetBackdrop("https://example.com/isle.png");

		await Assert.That(plan.Changes.Single(change => change.Kind == MapChangeKind.MoveMap).Steps.Single())
			.IsEqualTo(new MapStep("@chzone #50=none", "num(zone(#50))", "#-1"));
		await Assert.That(plan.Preview().Map.Parent).IsNull();
		await Assert.That(plan.Preview().Backdrop).IsEqualTo("https://example.com/isle.png");
	}
	private static MapPlan Places(params MapCellDto[] cells)
	{
		var plan = new MapPlan(Grid() with { Space = new(MapSpaces.Square, 0, 0, 9, 9, [0]) })
		{
			Stored = new(0, 0, 0, 9, 9, cells, [], false),
		};
		return plan;
	}

	/// <summary>The details <paramref name="plan"/> paints on level 0, one word for each place.</summary>
	private static string Painting(MapPlan plan) => string.Join(' ', plan.Painting(new(0, 0, 0, 9, 9, [], [], false)).Kinds
		.SelectMany(kind => kind.Value.Select(place => $"{kind.Key} {place.Key.X},{place.Key.Y}={place.Value}")).Order(StringComparer.Ordinal));

	[Test]
	public async Task ADetailIsPaintedOnABoxInOneCommandAndOnOtherShapesInRows()
	{
		var plan = Places([.. from x in Enumerable.Range(0, 4) from y in Enumerable.Range(0, 3) select new MapCellDto(x, y, "grass")]);
		IReadOnlyDictionary<(int X, int Y), string?> Box(string? value) => new Dictionary<(int X, int Y), string?> { [(1, 0)] = value, [(2, 0)] = value, [(1, 1)] = value, [(2, 1)] = value };

		await Assert.That(plan.PaintDetail(MapDetail.Decor, Box(null), 0)).IsFalse().Because("the places have their decoration already");
		await Assert.That(plan.PaintDetail(MapDetail.Height, Box("3"), 0)).IsTrue();
		await Assert.That(plan.PaintDetail(MapDetail.Height, Box("3"), 0)).IsFalse().Because("the places are that high in the plan");
		plan.PaintDetail(MapDetail.Height, new Dictionary<(int X, int Y), string?> { [(1, 1)] = "4", [(2, 1)] = "5", [(3, 0)] = null, [(0, 0)] = "4" }, 0);

		await Assert.That(plan.Changes.Select(change => (change.Kind, change.Places, change.Other))).IsEquivalentTo([(MapChangeKind.PlaceHeight, 4, "3"), (MapChangeKind.PlaceHeight, 4, (string?)null)]);
		await Assert.That(plan.Changes[0].Steps.Single()).IsEqualTo(new MapStep("@world/paint/height #50/1,0,0:2,1=3", "worldrows(#50,1,0,0,1,1,height)", "a:3|a"));
		await Assert.That(plan.Changes[1].Steps.Single().Command).StartsWith("@world/paint/height/rows #50/0,1,0=");
		await Assert.That(Painting(plan)).IsEqualTo("height 0,0=4 height 1,0=3 height 1,1=4 height 2,0=3 height 2,1=5 height 3,0=").Because("the later change counts where two meet");
		plan.Drop(plan.Changes[1].Key);
		await Assert.That(Painting(plan)).IsEqualTo("height 1,0=3 height 1,1=3 height 2,0=3 height 2,1=3");
	}

	[Test]
	public async Task PaintedDetailsArePutBackByUndo()
	{
		var plan = Places();
		plan.PaintDetail(MapDetail.Tile, new Dictionary<(int X, int Y), string?> { [(1, 1)] = "own/tree", [(2, 3)] = "own/tree" }, 0);
		var change = plan.Changes.Single();

		await Assert.That(plan.ReadBefore(change)).IsEqualTo("worldrows(#50,1,3,0,2,3,tile)");
		await Assert.That(plan.Undo(change, "t:own/rock|-t/2-/2-").Single().Command).IsEqualTo("@world/paint/tile/rows #50/1,3,0=o:own/rock|.o//-")
			.Because("the four other places of the box are left as they are");
		await Assert.That(plan.Undo(change, "#-1 NO SUCH MAP")).IsEmpty();
	}

	[Test]
	public async Task ADetailOfOnePlaceIsPutBackByUndo()
	{
		var plan = Places();
		plan.PlaceHeight(1, 1, 0, 3);
		var change = plan.Changes.Single();

		await Assert.That(plan.ReadBefore(change)).IsEqualTo("worldrows(#50,1,1,0,1,1,height)");
		await Assert.That(plan.Undo(change, "a:7|a").Single()).IsEqualTo(new MapStep("@world/paint/height/rows #50/1,1,0=a:7|a", "worldrows(#50,1,1,0,1,1,height)", "a:7|a"));
	}

	[Test]
	public async Task PaintedTerrainIsPutBackOnlyWhereItWasPainted()
	{
		var plan = Places();
		plan.PaintPlaces([(1, 1), (2, 3)], 0, "sand");
		await Assert.That(plan.Undo(plan.Changes.Single(), "g:grass|2g/2g/2g").Single().Command).IsEqualTo("@world/paint/rows #50/1,3,0=g:grass|.g//g");
	}

	[Test]
	public async Task ABrushRaisesPlacesFromTheHeightTheyShow()
	{
		var cells = new MapCellsDto(0, 0, 0, 3, 0, [new(0, 0, "grass"), new(1, 0, "hill"), new(2, 0, "hill") { Height = 999 }], [], false);
		var brush = new MapDetailBrush { Kind = MapDetail.Height, Change = MapHeightChange.Raise, Height = 2 };
		MapLegendDto[] legend = [new("hill", "Hill", null, null) { Height = 4 }];

		var raised = brush.Values([(0, 0), (1, 0), (2, 0), (3, 0), (9, 9)], cells, legend);
		await Assert.That(raised).IsEquivalentTo(new Dictionary<(int X, int Y), string?> { [(0, 0)] = "2", [(1, 0)] = "6", [(2, 0)] = "1000" }).Because("places without land and out of view are left out");
		brush.Change = MapHeightChange.Type;
		await Assert.That(brush.Values([(2, 0)], cells, legend)[(2, 0)]).IsNull();
	}

	[Test]
	public async Task APictureGoesToAboutTheShareOfPlacesAskedForAndToTheSameOnesAgain()
	{
		var places = (from x in Enumerable.Range(0, 100) from y in Enumerable.Range(0, 100) select (x, y)).ToList();
		foreach (var share in MapDetailBrush.Shares)
		{
			var brush = new MapDetailBrush { Kind = MapDetail.Tile, Tile = "own/tree", Size = 1.5, Share = share };
			var taken = brush.Values(places, null, []);
			await Assert.That(taken.Count).IsBetween(share * 95, share * 105);
			await Assert.That(taken.Values.Distinct()).IsEquivalentTo(["own/tree*1.5"]);
			await Assert.That(brush.Values(places, null, []).Keys).IsEquivalentTo(taken.Keys);
		}
	}

	[Test]
	public async Task AnItemIsPaintedOnAPlace()
	{
		var plan = Places(new(3, 2, "grass"), new(4, 4, "grass") { Tile = "land/overworld/keep", TileSize = 2 });

		plan.SetItem(3, 2, 0, "tiles-scifi/frontier/wreck", 1.5);
		plan.SetItem(4, 4, 0, null);

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/paint/tile #50/3,2,0=tiles-scifi/frontier/wreck*1.5", "worldrows(#50,3,2,0,1,1,tile)", "t:tiles-scifi/frontier/wreck*1.5|t"),
			new MapStep("@world/paint/tile #50/4,4,0=", "worldrows(#50,4,4,0,1,1,tile)", "|-"),
		]);
		await Assert.That(Painting(plan)).IsEqualTo("tile 3,2=tiles-scifi/frontier/wreck*1.5 tile 4,4=");

		plan.SetItem(4, 4, 0, "land/overworld/keep", 2);
		await Assert.That(plan.Changes.Count).IsEqualTo(1).Because("that is what the map has already");
	}

	[Test]
	public async Task TheGroundUnderABridgeIsPaintedOnItsPlace()
	{
		var (bridge, ford) = (new MapCellDto(3, 2, "bridge"), new MapCellDto(4, 4, "road") { Ground = "water", Tile = "land/overworld/cart" });
		var plan = Places(bridge, ford);

		plan.PlaceGround(bridge.X, bridge.Y, 0, "water");
		plan.PlaceGround(ford.X, ford.Y, 0, "");

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/paint/ground #50/3,2,0=water", "worldrows(#50,3,2,0,1,1,ground)", "w:water|w"),
			new MapStep("@world/paint/ground #50/4,4,0=", "worldrows(#50,4,4,0,1,1,ground)", "|-"),
		]);
		await Assert.That(Painting(plan)).IsEqualTo("ground 3,2=water ground 4,4=");
		var shown = plan.Preview(new(0, 0, 0, 9, 9, [bridge, ford], [], false)).Cells;
		await Assert.That((shown[0].Ground, shown[1].Ground, shown[1].Tile)).IsEqualTo(("water", null, "land/overworld/cart"));

		plan.SetItem(3, 2, 0, "land/overworld/keep");
		await Assert.That(Painting(plan)).Contains("ground 3,2=water").And.Contains("tile 3,2=land/overworld/keep");

		plan.PlaceGround(ford.X, ford.Y, 0, "water");
		await Assert.That(plan.Changes.Count).IsEqualTo(2).Because("that is what the place has already");
		plan.Keep();
		plan.PlaceGround(bridge.X, bridge.Y, 0, "grass");
		plan.Undo();
		await Assert.That(Painting(plan)).Contains("ground 3,2=water").And.Contains("tile 3,2=land/overworld/keep");
	}

	[Test]
	public async Task APlaceMayHaveAHeightOfItsOwn()
	{
		var (path, hill) = (new MapCellDto(3, 2, "grass"), new MapCellDto(4, 4, "grass") { Height = 2, Tile = "land/overworld/keep" });
		var plan = Places(path, hill);

		plan.PlaceHeight(path.X, path.Y, 0, -1);
		plan.PlaceHeight(hill.X, hill.Y, 0, null);

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/paint/height #50/3,2,0=-1", "worldrows(#50,3,2,0,1,1,height)", "a:-1|a"),
			new MapStep("@world/paint/height #50/4,4,0=", "worldrows(#50,4,4,0,1,1,height)", "|-"),
		]);
		await Assert.That(Painting(plan)).IsEqualTo("height 3,2=-1 height 4,4=");
		var shown = plan.Preview(new(0, 0, 0, 9, 9, [path, hill], [], false)).Cells;
		await Assert.That((shown[0].Height, shown[1].Height, shown[1].Tile)).IsEqualTo((-1, null, "land/overworld/keep"));

		plan.PlaceHeight(hill.X, hill.Y, 0, 2);
		await Assert.That(plan.Changes.Count).IsEqualTo(1).Because("that is what the place has already");
		plan.Keep();
		plan.PlaceHeight(path.X, path.Y, 0, 6);
		plan.Undo();
		await Assert.That(Painting(plan)).Contains("height 3,2=-1");
	}

	[Test]
	public async Task AnItemTakesThePlacesNameWithIt()
	{
		var keep = new MapCellDto(4, 4, "grass") { Tile = "land/overworld/keep", TileSize = 2, Name = "High Keep" };
		var plan = Places(keep, new(6, 4, "grass"), new(7, 4, "grass") { Name = "Ford" });

		plan.MoveItem(keep, new(6, 4, "grass"), 0);

		var shown = plan.Preview(new(0, 0, 0, 9, 9, [keep, new(6, 4, "grass")], [], false)).Cells;
		await Assert.That((shown[0].Tile, shown[0].Name)).IsEqualTo((null, null));
		await Assert.That((shown[1].Tile, shown[1].TileSize, shown[1].Name)).IsEqualTo(("land/overworld/keep", 2, "High Keep"));

		plan.MoveItem(shown[1], new(7, 4, "grass") { Name = "Ford" }, 0);
		await Assert.That(plan.Preview(new(0, 0, 0, 9, 9, [new(7, 4, "grass") { Name = "Ford" }], [], false)).Cells[0].Name).IsEqualTo("Ford").Because("a place with a name keeps it");
	}

	[Test]
	public async Task AWorldMapsPlacesAreChangedWithTheWorldCommands()
	{
		var plan = new MapPlan(Grid() with { Space = new(MapSpaces.Square, 0, 0, 9, 9, [0]) });

		plan.CreateWorld();
		plan.Paint(3, 2, 0, 0, 0, " Forest ");
		plan.Paint(5, 5, 5, 5, 1, "");
		plan.Side(1, 1, 0, "n", "wall", " A fallen oak blocks the path. ");
		plan.Side(1, 1, 0, "n", "open", "");
		plan.NamePlace(4, 4, 0, "Old Oak");
		plan.HidePlace(4, 4, 0, true);
		plan.PlaceRoom(4, 5, 0, "#12");
		plan.OpenWays();

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/create #50", "worldmap(#50)", "square"),
			new MapStep("@world/paint #50/0,0,0:3,2=Forest", "worldcell(#50,0,0,0)", "forest"),
			new MapStep("@world/paint #50/5,5,1=", "worldcell(#50,5,5,1)", ""),
			new MapStep("@world/wall #50/1,1,0/n=open", "t(match(open none closed,worldway(#50,1,1,0,n)))", "1"),
			new MapStep("@world/place #50/4,4,0=Old Oak", "worldcell(#50,4,4,0,name)", "Old Oak"),
			new MapStep("""@world/data/merge #50/4,4,0={"render":{"hidden":true}}""", """t(strmatch(worldcell(#50,4,4,0,data),*"hidden":true*))""", "1"),
			new MapStep("@world/room #50/4,5,0=#12", "num(worldcell(#50,4,5,0,room))", "#12"),
			new MapStep("+map/exits #50", "gte(words(lexits(#50)),words(worldmap(#50,ways)))", "1"),
		]).Because("a side set twice is one change, the last");
		await Assert.That(plan.Changes.Where(change => change.Kind == MapChangeKind.Paint).Select(change => change.Other))
			.IsEquivalentTo(["0,0,0:3,2", "5,5,1"]);
	}

	[Test]
	public async Task AHexWorldMapIsCreatedAsOne()
	{
		var plan = new MapPlan(Grid());

		plan.CreateWorld(MapSpaces.Hex);

		await Assert.That(plan.Changes.Single().Steps).IsEquivalentTo([new MapStep("@world/create #50=hex", "worldmap(#50)", "hex")]);
	}

	[Test]
	public async Task APointyHexWorldMapIsCreatedAsOne()
	{
		var plan = new MapPlan(Grid());

		plan.CreateWorld(MapSpaces.PointyHex);

		await Assert.That(plan.Changes.Single().Steps)
			.IsEquivalentTo([new MapStep("@world/create #50=pointy-hex", "worldmap(#50)", "pointy-hex")]);
	}

	[Test]
	public async Task AGraphWorldMapIsCreatedAndItsWaysLinkedAndRemoved()
	{
		var plan = new MapPlan(Grid() with { Space = new(MapSpaces.Graph, 0, 0, 9, 9, [0]) });

		plan.CreateWorld(MapSpaces.Graph);
		plan.Link(0, 0, 0, 4, 2, 1, " Old  Road ; road ", "");
		plan.Link(4, 2, 1, 0, 0, 0, "Back", "");
		plan.Unlink(4, 2, 1, "back");

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo([
			new MapStep("@world/create #50=graph", "worldmap(#50)", "graph"),
			new MapStep("@world/link #50/0,0,0=4,2,1,Old  Road;road", "worldway(#50,0,0,0,old_road,to)", "4,2,1"),
			new MapStep("@world/link #50/4,2,1/back", "worldway(#50,4,2,1,back,to)", ""),
		]).Because("removing a way that was only planned drops the plan to add it");
	}

	[Test]
	public async Task ARoomPlacedByItsObjidIsCheckedByItsDbref()
	{
		var plan = new MapPlan(Grid() with { Space = new(MapSpaces.Square, 0, 0, 9, 9, [0]) });

		plan.PlaceRoom(4, 5, 0, "#12:1793148715366");

		var step = plan.Changes.Single().Steps.Single();
		await Assert.That(step).IsEqualTo(new MapStep("@world/room #50/4,5,0=#12:1793148715366", "num(worldcell(#50,4,5,0,room))", "#12"));
		await Assert.That(MapPlan.Worked(step, "#12")).IsTrue();
	}

	[Test]
	public async Task ARoomEnteredFromAnotherMapHasAWayIn()
	{
		var map = Grid(Room("#10", "Road", [0, 0, 0]) with { EnteredFromOutside = true }, Room("#11", "Moor", [1, 0, 0]));

		await Assert.That(new MapPlan(map).NoWayIn().Select(room => room.Name)).IsEquivalentTo(["Moor"]);
	}

	[Test]
	public async Task ARoomStandingOnAPlaceNeedsNoWayIn()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Old forest (1,0,0)", [1, 0, 0]) with { OnPlace = true })
			with
		{ Here = "#10", Space = new(MapSpaces.Square, 0, 0, 9, 9, [0]) };

		await Assert.That(new MapPlan(map).NoWayIn()).IsEmpty().Because("the map's own direction exits lead to a room on a place");
	}

	[Test]
	public async Task LandIsOneChangeThatCanBeReplacedAndUndone()
	{
		var plan = new MapPlan(Grid() with { Space = new(MapSpaces.Square, 0, 0, 9, 9, [0]) });
		plan.Paint(0, 0, 1, 0, 0, "sand");
		var key = plan.MakeLand(new Dictionary<(int X, int Y), string> { [(0, 0)] = "water" }, 0, new(1));
		plan.Paint(5, 5, 5, 5, 0, "road");

		var again = plan.MakeLand(new Dictionary<(int X, int Y), string> { [(1, 0)] = "grass", [(12, 2)] = "grass" }, 0, new(7), key);

		await Assert.That(again).IsEqualTo(key);
		await Assert.That(plan.Changes.Count).IsEqualTo(3);
		var land = plan.Changes[1];
		await Assert.That(land.Steps[0].Command).StartsWith("@world/paint/rows #50/1,2,0=");
		await Assert.That(land.Steps[1].Command).StartsWith("&MAP`SEED`LAND #50={").And.Contains("7");
		await Assert.That(plan.Ground(0, 0, 0, 20, 20).Places).IsEquivalentTo(new Dictionary<(int X, int Y), string?>
		{
			[(0, 0)] = "sand", [(1, 0)] = "grass", [(12, 2)] = "grass", [(5, 5)] = "road",
		});
		await Assert.That(plan.Ground(0, 0, 0, 20, 20, before: key).Places.Keys).IsEquivalentTo([(0, 0), (1, 0)]).Because("land is made with the terrain painted by earlier changes");
		await Assert.That(plan.Preview().Space!.Right).IsEqualTo(12);

		await Assert.That(plan.ReadBefore(land)).IsEqualTo("worldrows(#50,1,2,0,12,3)");
		await Assert.That(plan.Undo(land, "s:sand|12s/12s/s11-").Select(step => step.Command)).IsEquivalentTo(["@world/paint/rows #50/1,2,0=s:sand|11.s//s", "&MAP`SEED`LAND #50="]);
		await Assert.That(plan.Undo(land, "#-1 NO SUCH MAP")).IsEmpty();
	}

	/// <summary>A world map read in the umbra, which already calls its forest something else.</summary>
	private static MapDto Umbra(MapTilesDto? tiles = null) => Grid() with
	{
		Realities = [new("normal", "normal"), new("umbra", "The Umbra")],
		Reality = "umbra",
		Space = new(MapSpaces.Square, 0, 0, 4, 4, [0]),
		Legend = [new("forest", "Spirit wood", "purple", "forest") { Char = "S" }],
		Tiles = tiles,
		OwnSettings = ["MAP`LEGEND`FOREST`LABEL", "MAP`TILES"],
	};

	[Test]
	public async Task AnItemPutForARealityStandsInThatOneAlone()
	{
		var every = Umbra() with { Reality = null };
		var plan = new MapPlan(Umbra());

		plan.SetItem(3, 2, 0, "tiles-horror/gothic/ruin");
		plan.SetItem(4, 4, 0, "tiles-horror/gothic/ruin");
		plan.SetItem(4, 4, 0, null);

		await Assert.That(plan.Changes.Select(change => change.Reality).Distinct()).IsEquivalentTo(["umbra"]);
		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/paint/tile #50/umbra/3,2,0=tiles-horror/gothic/ruin", "worldrows(#50/umbra,3,2,0,1,1,tile)", "t:tiles-horror/gothic/ruin|t"),
			new MapStep("@world/paint/tile #50/umbra/4,4,0=none", "worldrows(#50/umbra,4,4,0,1,1,tile)", "n:none|n"),
		]).Because("with nothing set, the ordinary picture would show");
		await Assert.That(Painting(plan)).IsEqualTo("tile 3,2=tiles-horror/gothic/ruin tile 4,4=none");

		plan.Turn(every);
		await Assert.That(Painting(plan)).IsEmpty();
		await Assert.That(plan.Preview(new(0, 3, 2, 3, 2, [new(3, 2, "forest")], [], false)).Cells[0].Tile).IsNull();
	}

	[Test]
	public async Task ErasingForARealityTakesBackWhatThePlanPaintedForIt()
	{
		var plan = new MapPlan(Umbra());
		plan.Paint(0, 0, 2, 0, 0, "forest");
		plan.Paint(1, 0, 1, 0, 0, "");

		await Assert.That(plan.Ground(0, 0, 0, 4, 4).Places).IsEquivalentTo(new Dictionary<(int X, int Y), string?> { [(0, 0)] = "forest", [(2, 0)] = "forest" });
	}

	[Test]
	public async Task WhatIsPaintedForARealityNamesIt()
	{
		var plan = new MapPlan(Umbra());

		plan.Paint(1, 1, 1, 1, 0, "mire");
		plan.Paint(2, 2, 2, 2, 0, "");
		plan.Side(1, 1, 0, "n", "wall", "Thorns.");
		plan.Side(1, 1, 0, "e", MapPlan.OrdinarySide, "");
		plan.NamePlace(1, 1, 0, "Bog");
		plan.HidePlace(1, 1, 0, false);

		await Assert.That(plan.Changes.Select(change => change.Reality).Distinct()).IsEquivalentTo(["umbra"]);
		await Assert.That(plan.Changes.Select(change => change.Steps.Single())).IsEquivalentTo(
		[
			new MapStep("@world/paint #50/umbra/1,1,0=mire", "worldcell(#50/umbra,1,1,0)", "mire"),
			new("@world/paint #50/umbra/2,2,0=", "comp(worldcell(#50/umbra,2,2,0),worldcell(#50,2,2,0))", "0"),
			new("@world/wall #50/umbra/1,1,0/n=wall,Thorns.", "t(match(wall none closed,worldway(#50/umbra,1,1,0,n)))", "1"),
			new("@world/wall #50/umbra/1,1,0/e=", "cor(strmatch(worldway(#50,1,1,0,e),none),not(comp(worldway(#50/umbra,1,1,0,e),worldway(#50,1,1,0,e))))", "1"),
			new("@world/place #50/umbra/1,1,0=Bog", "worldcell(#50/umbra,1,1,0,name)", "Bog"),
			new("@world/data/merge #50/umbra/1,1,0={\"render\":{\"hidden\":false}}", "t(strmatch(worldcell(#50/umbra,1,1,0,data),*\"hidden\":true*))", "0"),
		]);
	}

	[Test]
	public async Task ASettingForARealityIsWrittenInItsBranchAndClearingItKeepsTheOrdinaryOneOut()
	{
		var plan = new MapPlan(Umbra(new("land/overworld") { InheritedSet = "land/overworld", OwnPalette = "night" }));

		plan.SetTiles("land/spirit");
		plan.SetPalette("");
		plan.NameLevel(0, "Shadow");
		plan.PlaceRoom(1, 1, 0, "#10");

		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(
		[
			"&MAP`REALITY`UMBRA`TILES #50=land/spirit", "&MAP`REALITY`UMBRA`PALETTE #50=none", "&MAP`REALITY`UMBRA`LEVEL`0 #50=Shadow", "@world/room #50/1,1,0=#10",
		]);
		var preview = plan.Preview();
		await Assert.That((preview.Tiles!.Set, preview.Tiles.OwnPalette, preview.LevelNames[0])).IsEqualTo(("land/spirit", null, "Shadow"));
	}

	[Test]
	public async Task ALegendEntryForARealityWritesOnlyWhatChanges()
	{
		var plan = new MapPlan(Umbra());

		plan.SetLegend("forest", "Spirit wood", "", "swamp");

		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["&MAP`REALITY`UMBRA`LEGEND`FOREST`TONE #50=none", "&MAP`REALITY`UMBRA`LEGEND`FOREST`ICON #50=swamp"]);
		await Assert.That(plan.Preview().Legend.Single()).IsEqualTo(new MapLegendDto("forest", "Spirit wood", null, "swamp") { Char = "S" });
		plan.SetLegend("forest", "Spirit wood", "purple", "forest");
		await Assert.That(plan.Changes).IsEmpty().Because("nothing differs from what the reality has");
	}

	[Test]
	public async Task ALegendEntryForARealityCountsWhatIsPlannedForEveryOne()
	{
		var plan = new MapPlan(Umbra() with { Reality = null, OwnSettings = [], Legend = [new("forest", "Forest", "green", "forest")] });
		plan.SetLegend("forest", "Wood", "red", "forest");
		plan.Turn(Umbra() with { Legend = [new("forest", "Spirit wood", "green", "forest")] });

		plan.SetLegend("forest", "Spirit wood", "green", "swamp");

		await Assert.That(Commands(plan.Changes[^1])).IsEquivalentTo(["&MAP`REALITY`UMBRA`LEGEND`FOREST`TONE #50=green", "&MAP`REALITY`UMBRA`LEGEND`FOREST`ICON #50=swamp"])
			.Because("the tone would turn red with every other reality's, and the label is the umbra's own");
	}

	[Test]
	public async Task AnItemMovedInOneRealityTakesTheOrdinaryNameWithIt()
	{
		var plan = new MapPlan(Umbra());
		var cells = new MapCellsDto(0, 0, 0, 4, 4, [new(1, 1, "forest") { Name = "Old Oak", Tile = "a/b/oak" }, new(2, 2, "forest")], [], false);
		plan.Stored = cells;

		plan.MoveItem(cells.Cells[0], cells.Cells[1], 0);

		await Assert.That(plan.Changes.SelectMany(Commands)).Contains("@world/place #50/umbra/1,1,0=none").And.Contains("@world/place #50/umbra/2,2,0=Old Oak");
		await Assert.That(plan.Preview(cells).Cells.Select(cell => cell.Name)).IsEquivalentTo([null, "Old Oak"]);
		plan.ResetPlaceName(1, 1, 0);
		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).Contains(
			new MapStep("@world/place #50/umbra/1,1,0=", "comp(worldcell(#50/umbra,1,1,0,name),worldcell(#50,1,1,0,name))", "0"));
	}

	[Test]
	public async Task PlacesReadInOneRealityAreNotCheckedAgainstInAnother()
	{
		var plan = new MapPlan(Umbra() with { Reality = null }) { Stored = new(0, 0, 0, 4, 4, [new(1, 1, "forest") { Name = "Old Oak" }], [], false) };
		plan.Turn(Umbra());

		plan.NamePlace(1, 1, 0, "Old Oak");

		await Assert.That(plan.Changes.Count).IsEqualTo(1);
	}

	[Test]
	public async Task ASettingOfARealityIsGivenUpForTheOrdinaryOne()
	{
		var plan = new MapPlan(Umbra(new("land/spirit") { OwnSet = "land/spirit" }));
		plan.SetTiles("land/overworld");

		plan.ResetSetting("MAP`TILES");

		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["&MAP`REALITY`UMBRA`TILES #50="]);
		await Assert.That(plan.OwnSettings).IsEquivalentTo(["MAP`LEGEND`FOREST`LABEL"]);
	}

	[Test]
	public async Task ASettingChangedAgainAfterItWasResetStaysChanged()
	{
		var plan = new MapPlan(Umbra(new("land/spirit") { OwnSet = "land/spirit" }));

		plan.ResetSetting("MAP`TILES");
		plan.SetTiles("land/overworld");
		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["&MAP`REALITY`UMBRA`TILES #50=land/overworld"]);
		plan.Drop(plan.Changes.Single().Key);

		plan.SetLegend("forest", "Ghost wood", "red", "forest");
		plan.ResetSetting("MAP`LEGEND`FOREST`LABEL");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`REALITY`UMBRA`LEGEND`FOREST`TONE #50=red", "&MAP`REALITY`UMBRA`LEGEND`FOREST`LABEL #50="])
			.Because("only the field that was reset is given up");
		await Assert.That((plan.Preview().Legend.Single().Label, plan.Preview().Legend.Single().Tone)).IsEqualTo(("Spirit wood", "red"));
		plan.SetLegend("forest", "Pale wood", "red", "forest");
		await Assert.That(Commands(plan.Changes.Single())).IsEquivalentTo(["&MAP`REALITY`UMBRA`LEGEND`FOREST`LABEL #50=Pale wood", "&MAP`REALITY`UMBRA`LEGEND`FOREST`TONE #50=red"]);
	}

	[Test]
	public async Task AWayRemovedForARealityMayLeaveTheOrdinaryOne()
	{
		var plan = new MapPlan(Umbra());

		plan.Unlink(4, 2, 1, "back");

		await Assert.That(plan.Changes.Single().Steps.Single()).IsEqualTo(
			new MapStep("@world/link #50/umbra/4,2,1/back", "comp(worldway(#50/umbra,4,2,1,back,to),worldway(#50,4,2,1,back,to))", "0"));
	}

	[Test]
	public async Task OnePlanHoldsChangesForSeveralRealities()
	{
		var every = Umbra() with { Reality = null, OwnSettings = [], Legend = [new("forest", "Forest", "green", "forest")] };
		var plan = new MapPlan(every);
		plan.NameLevel(0, "Ground");
		plan.SetLegend("forest", "Wood", "green", "forest");

		plan.Turn(Umbra());
		plan.NameLevel(0, "Shadow");

		await Assert.That(plan.Changes.Count).IsEqualTo(3);
		await Assert.That((plan.Preview().LevelNames[0], plan.Preview().Legend.Single().Label)).IsEqualTo(("Shadow", "Spirit wood"));
		plan.Turn(every);
		await Assert.That((plan.Preview().LevelNames[0], plan.Preview().Legend.Single().Label)).IsEqualTo(("Ground", "Wood"));
	}

	private static MapDto Vale() => Grid() with
	{
		Space = new(MapSpaces.Square, 0, 0, 4, 4, [0]),
		Sight = new(null, null),
		Legend = [new("grass", "grass", null, null), new("wood", "wood", null, null) { Sight = "near" }],
	};

	[Test]
	public async Task SightIsSetForASideForTheMapAndForATerrainType()
	{
		var plan = new MapPlan(Vale());

		plan.SideSight(1, 1, 0, "s", MapSight.Clear);
		plan.SetWallSight(MapSight.Clear);
		plan.SetLegend("wood", "Old wood", "", "", null, "blocked", "2");

		await Assert.That(plan.Changes.SelectMany(change => change.Steps)).IsEquivalentTo(
		[
			new MapStep("@world/sight #50/1,1,0/s=clear", "grab(worldcell(#50,1,1,0,panes),s:*)", "s:clear"),
			new MapStep("&MAP`SIGHT`WALL #50=clear", "get(#50/MAP`SIGHT`WALL)", "clear"),
			new MapStep("&MAP`LEGEND`WOOD`LABEL #50=Old wood", "get(#50/MAP`LEGEND`WOOD`LABEL)", "Old wood"),
			new MapStep("&MAP`LEGEND`WOOD`TONE #50=", "get(#50/MAP`LEGEND`WOOD`TONE)", ""),
			new MapStep("&MAP`LEGEND`WOOD`ICON #50=", "get(#50/MAP`LEGEND`WOOD`ICON)", ""),
			new MapStep("&MAP`LEGEND`WOOD`SIGHT #50=blocked", "get(#50/MAP`LEGEND`WOOD`SIGHT)", "blocked"),
			new MapStep("&MAP`LEGEND`WOOD`HEIGHT #50=2", "get(#50/MAP`LEGEND`WOOD`HEIGHT)", "2"),
		]);
		var preview = plan.Preview();
		await Assert.That(preview.Sight).IsEqualTo(new MapSightRulesDto("clear", null));
		await Assert.That(preview.Legend.Single(entry => entry.Type == "wood")).IsEqualTo(new MapLegendDto("wood", "Old wood", null, null) { Sight = "blocked", Height = 2 });
	}

	[Test]
	public async Task ATypeKeepsItsSightWhenItsFieldsAreNotOffered()
	{
		var plan = new MapPlan(Vale());

		plan.SetLegend("wood", "Old wood", "", "");

		await Assert.That(plan.Preview().Legend.Single(entry => entry.Type == "wood").Sight).IsEqualTo("near");
	}

	[Test]
	public async Task PlacesAreMarkedAsSeenAndTheMarksOfOneCharacterCopied()
	{
		var plan = new MapPlan(Vale());

		plan.SetExplore(4);
		plan.Mark("Ash", new(0, 1, 1, 2, 3), seen: true);
		plan.Mark("Ash", new(0, 1, 1, 1, 1), seen: false);
		plan.Mark("", null, seen: true);
		plan.Mark("", null, seen: false);
		plan.ShareSeen("Ash", "Nyx");

		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(
		[
			"&MAP`EXPLORE #50=4",
			"@world/reveal #50/1,1,0:2,3=Ash",
			"@world/forget #50/1,1,0=Ash",
			"@world/reveal #50",
			"@world/forget #50",
			"@world/share #50=Ash,Nyx",
		]);
		await Assert.That(plan.Preview().Sight!.Explore).IsEqualTo(4);
	}

	[Test]
	public async Task WhatACharacterHasNotSeenFollowsThePlan()
	{
		var plan = new MapPlan(Vale());
		var cells = new MapCellsDto(0, 0, 0, 4, 1, [], [], false);
		var (own, common) = (new MapMarksDto([new(0, 0, 1)]), new MapMarksDto([new(1, 4, 4)]));
		await Assert.That(plan.Unseen(cells, "Ash", own, common).Unexplored).IsEquivalentTo([new MapRunDto(1, 0, 3), new MapRunDto(0, 2, 4)]);

		plan.Mark("ash", new(0, 2, 0, 2, 1), seen: true);
		plan.Mark("Ash", new(0, 0, 0, 0, 0), seen: false);
		plan.Mark("Nyx", null, seen: true);
		plan.Mark("Ash", new(1, 0, 0, 4, 1), seen: true);
		plan.Mark("", new(0, 4, 0, 4, 0), seen: true);
		await Assert.That(plan.Unseen(cells, "Ash", own, common).Unexplored)
			.IsEquivalentTo([new MapRunDto(1, 0, 1), new MapRunDto(1, 3, 3), new MapRunDto(0, 0, 0), new MapRunDto(0, 3, 3)])
			.Because("marks of others and on other levels change nothing here");
	}

	[Test]
	public async Task WhatIsNoLongerShownToEveryoneIsUnseenInThePlan()
	{
		var plan = new MapPlan(Vale());
		var cells = new MapCellsDto(0, 0, 0, 4, 0, [], [], false);
		var common = new MapMarksDto([new(0, 0, 4)]);

		plan.Mark("", new(0, 1, 0, 2, 0), seen: false);
		await Assert.That(plan.Unseen(cells, "", common, common).Unexplored).IsEquivalentTo([new MapRunDto(0, 1, 2)]);
		await Assert.That(plan.Unseen(cells, "Ash", new([new(0, 1, 1)]), common).Unexplored).IsEquivalentTo([new MapRunDto(0, 2, 2)]);
	}

	[Test]
	public async Task ASideGoesBackToTheMapsRulesOrToWhatEveryRealityHas()
	{
		var plan = new MapPlan(Vale());
		plan.SideSight(1, 1, 0, "n", "");
		await Assert.That(plan.Changes.Single().Steps.Single()).IsEqualTo(new MapStep("@world/sight #50/1,1,0/n=", "grab(worldcell(#50,1,1,0,panes),n:*)", ""));

		var umbra = new MapPlan(Umbra() with { Sight = new("clear", null) });
		umbra.SideSight(1, 1, 0, "n", "");
		umbra.SetWallSight(MapSight.Blocked);
		await Assert.That(umbra.Changes[0].Steps.Single()).IsEqualTo(
			new MapStep("@world/sight #50/umbra/1,1,0/n=", "comp(grab(worldcell(#50/umbra,1,1,0,panes),n:*),grab(worldcell(#50,1,1,0,panes),n:*))", "0"));
		await Assert.That(Commands(umbra.Changes[1])).IsEquivalentTo(["&MAP`REALITY`UMBRA`SIGHT`WALL #50=blocked"]);
	}

	[Test]
	public async Task WhatIsSeenFollowsThePlan()
	{
		var plan = new MapPlan(Vale());
		// A row of grass with a wood in the middle, and a wall between the first two places.
		var cells = new MapCellsDto(0, 0, 0, 4, 0, [new(0, 0, "grass"), new(1, 0, "grass"), new(2, 0, "wood"), new(3, 0, "grass"), new(4, 0, "grass")],
			[new(0, 0, "e", MapWallKinds.Wall, null)], false);
		string Seen(int from) => string.Join(' ', MapSightPreview.From(plan.Preview(), MapSpaces.Square, plan.Preview(cells), from, 0, 4)
			.Where(place => place.Y == 0 && place.X is >= 0 and <= 4).Select(place => place.X).Order());

		await Assert.That((Seen(0), Seen(1), Seen(4))).IsEqualTo(("0", "1 2", "2 3 4"));
		// The side is the same one, named from the place on its other side.
		plan.SideSight(1, 0, 0, "w", MapSight.Clear);
		await Assert.That((Seen(0), Seen(1))).IsEqualTo(("0 1 2", "0 1 2"));
		plan.SetLegend("wood", "", "", "", null, "", "");
		await Assert.That(Seen(0)).IsEqualTo("0 1 2 3 4");
		plan.Drop(plan.Changes[0].Key);
		await Assert.That(Seen(0)).IsEqualTo("0");
		// A planned wall stops sight too, drawn from either of its places.
		await Assert.That(Seen(3)).IsEqualTo("1 2 3 4");
		plan.Side(4, 0, 0, "w", MapWallKinds.Wall, "");
		await Assert.That((Seen(3), Seen(4))).IsEqualTo(("1 2 3", "4"));
	}

	[Test]
	public async Task WhatIsSeenFollowsTheHeightAPlanGivesAPlace()
	{
		var plan = new MapPlan(Vale());
		var cells = new MapCellsDto(0, 0, 0, 3, 0, [new(0, 0, "grass"), new(1, 0, "grass"), new(2, 0, "grass") { Height = 0 }, new(3, 0, "grass")], [], false);
		bool Seen() => MapSightPreview.From(plan.Preview(), MapSpaces.Square, plan.Preview(cells), 0, 0, 4).Contains((3, 0));

		await Assert.That(Seen()).IsTrue();
		plan.PlaceHeight(cells.Cells[1].X, cells.Cells[1].Y, 0, 4);
		await Assert.That(Seen()).IsFalse().Because("a hill stands between them");
	}

	private static MapWallBrush Brush(string key) => MapWallBrush.For("umbra").Single(brush => brush.Key == key);

	/// <summary>The vale read whole: a wall with a reason east of 0,0, a lock north of 2,2, and a window east of 3,3.</summary>
	private static MapCellsDto ValeCells() => new(0, 0, 0, 4, 4, [],
		[new(0, 0, "e", MapWallKinds.Wall, "A hedge."), new(2, 2, "n", MapWallKinds.Lock, null), new(3, 3, "e", MapWallKinds.Wall, null)], false)
	{ Panes = [new(3, 3, "e", MapSight.Clear)] };

	private static string Walls(MapCellsDto cells) => string.Join(' ', cells.Walls.Select(wall => $"{wall.X},{wall.Y}/{wall.Side}:{wall.Kind}").Order());

	[Test]
	public async Task AWallAlongARowIsOneCommandAndShowsBeforeItIsApplied()
	{
		var plan = new MapPlan(Vale()) { Stored = ValeCells() };

		// Along the tops of 0,4 to 2,4 and down the east side of 2,4 and 2,3, as a drag gives them: from the outside.
		await Assert.That(plan.DrawSides([new(0, 5, "s"), new(1, 5, "s"), new(2, 5, "s"), new(3, 4, "w"), new(3, 3, "w")], 0, Brush("wall"), " A cliff. ")).IsTrue();

		var change = plan.Changes.Single();
		await Assert.That((change.Kind, change.Other, change.Name)).IsEqualTo((MapChangeKind.Walls, "wall", "5"));
		await Assert.That(change.Steps).IsEquivalentTo(
		[
			new MapStep("@world/wall #50/0,4,0:2,4/n=wall,A cliff.", "t(match(wall none closed,worldway(#50,0,4,0,n)))", "1"),
			new MapStep("@world/wall #50/2,3,0:2,4/e=wall,A cliff.", "t(match(wall none closed,worldway(#50,2,3,0,e)))", "1"),
		]);
		var shown = plan.Preview(ValeCells());
		await Assert.That(shown.Walls).Count().IsEqualTo(8);
		await Assert.That(shown.Walls.Count(wall => wall.Reason == "A cliff.")).IsEqualTo(5);

		plan.Drop(change.Key);
		await Assert.That(Walls(plan.Preview(ValeCells()))).IsEqualTo(Walls(ValeCells()));
	}

	[Test]
	public async Task WhatStandsAlreadyIsNotDrawnAgain()
	{
		var plan = new MapPlan(Vale()) { Stored = ValeCells() };

		await Assert.That(plan.DrawSides([new(0, 0, "e"), new(1, 0, "w")], 0, Brush("wall"), "")).IsFalse().Because("it is a wall, and keeps its reason");
		await Assert.That(plan.DrawSides([new(1, 1, "n")], 0, Brush("open"), "")).IsFalse();
		await Assert.That(plan.DrawSides([new(3, 3, "e")], 0, Brush("window"), "")).IsFalse();
		await Assert.That(plan.Changes).IsEmpty();

		await Assert.That(plan.DrawSides([new(0, 0, "e")], 0, Brush("wall"), "A fence.")).IsTrue();
		// A window made a plain wall is a wall already: only sight changes.
		await Assert.That(plan.DrawSides([new(3, 3, "e")], 0, Brush("wall"), "")).IsTrue();
		await Assert.That(Commands(plan.Changes[1])).IsEquivalentTo(["@world/sight #50/3,3,0/e="]);
		// Past the window read, what stands is not known.
		await Assert.That(plan.DrawSides([new(20, 20, "n")], 0, Brush("open"), "")).IsTrue();
	}

	[Test]
	public async Task AWindowAndACurtainSetBothWalkingAndSight()
	{
		var plan = new MapPlan(Vale()) { Stored = ValeCells() };

		plan.DrawSides([new(1, 1, "e"), new(1, 2, "e")], 0, Brush("window"), "");
		plan.DrawSides([new(2, 2, "n")], 0, Brush("curtain"), "not told");

		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(
		[
			"@world/wall #50/1,1,0:1,2/e=wall", "@world/sight #50/1,1,0:1,2/e=clear",
			"@world/wall #50/2,2,0/n=open", "@world/sight #50/2,2,0/n=blocked",
		]);
		var shown = plan.Preview(ValeCells());
		await Assert.That(shown.Panes).IsEquivalentTo([new MapPaneDto(3, 3, "e", "clear"), new(1, 1, "e", "clear"), new(1, 2, "e", "clear"), new(2, 2, "n", "blocked")]);
		await Assert.That(Walls(shown)).IsEqualTo("0,0/e:wall 1,1/e:wall 1,2/e:wall 3,3/e:wall");

		// The eraser takes all of it away.
		plan.DrawSides([new(1, 1, "e"), new(2, 2, "n"), new(0, 0, "e")], 0, Brush("open"), "");
		await Assert.That(Commands(plan.Changes[^1])).IsEquivalentTo(["@world/wall #50/1,1,0/e=open", "@world/wall #50/0,0,0/e=open", "@world/sight #50/1,1,0/e=", "@world/sight #50/2,2,0/n="]);
		await Assert.That(Walls(plan.Preview(ValeCells()))).IsEqualTo("1,2/e:wall 3,3/e:wall");
	}

	[Test]
	public async Task AOneWaySideLeadsOutOfThePlaceItIsDrawnOn()
	{
		var plan = new MapPlan(Vale()) { Stored = ValeCells() };

		plan.DrawSides([new(1, 2, "s"), new(2, 2, "s")], 0, Brush("oneway"), "");
		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["@world/wall #50/1,2,0:2,2/s=oneway"]);
		await Assert.That(plan.DrawSides([new(1, 2, "s")], 0, Brush("oneway"), "")).IsFalse();
		await Assert.That(plan.DrawSides([new(1, 1, "n")], 0, Brush("oneway"), "")).IsTrue();
		await Assert.That(plan.Preview(ValeCells()).Walls.Where(wall => wall.Kind == MapWallKinds.OneWay))
			.IsEquivalentTo([new MapWallDto(1, 1, "n", "oneway", null), new(2, 2, "s", "oneway", null)]);
	}

	[Test]
	public async Task TheLastThingDoneToASideCounts()
	{
		var plan = new MapPlan(Vale()) { Stored = ValeCells() };

		plan.Side(1, 1, 0, "n", "lock", "");
		plan.DrawSides([new(1, 1, "n"), new(2, 1, "n")], 0, Brush("wall"), "");
		await Assert.That(Walls(plan.Preview(ValeCells()))).Contains("1,1/n:wall");
		plan.Side(1, 1, 0, "n", "open", "");

		await Assert.That(plan.Changes.Select(change => change.Kind)).IsEquivalentTo([MapChangeKind.Walls, MapChangeKind.Side]);
		await Assert.That(Walls(plan.Preview(ValeCells()))).DoesNotContain("1,1/n");
		// Another level has its own.
		await Assert.That(plan.Preview(ValeCells() with { Level = 1 }).Walls).Count().IsEqualTo(3);
	}

	[Test]
	public async Task WallsOfOneRealityAreItsOwn()
	{
		var plan = new MapPlan(Umbra()) { Stored = ValeCells() };

		plan.DrawSides([new(1, 1, "n")], 0, Brush("wall"), "");
		plan.DrawSides([new(0, 0, "e")], 0, Brush(MapPlan.OrdinarySide), "");

		await Assert.That(plan.Changes[0].Reality).IsEqualTo("umbra");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(
			["@world/wall #50/umbra/1,1,0/n=wall", "@world/wall #50/umbra/0,0,0/e=", "@world/sight #50/umbra/0,0,0/e="]);
		await Assert.That(plan.Changes[1].Steps[0].Check).IsEqualTo(
			"cor(strmatch(worldway(#50,0,0,0,e),none),not(comp(worldway(#50/umbra,0,0,0,e),worldway(#50,0,0,0,e))))");

		plan.Turn(Vale());
		await Assert.That(Walls(plan.Preview(ValeCells()))).IsEqualTo(Walls(ValeCells())).Because("the ordinary map is as it was");
	}

	private static MapLayout Drawn(MapPlan plan) => new(plan.Preview());

	private static string[] Exits(MapPlan plan)
	{
		var map = plan.Preview();
		string Name(string? id) => map.Rooms.Single(room => room.Id == id).Name;
		return [.. map.Exits.Select(exit => $"{Name(exit.Source)} {exit.Name} {Name(exit.Destination)}")];
	}

	private static readonly MadeRooms House = new(
		[
			new(1, 0, 0, MadeRoomPart.Entrance, "corridor"),
			new(1, 1, 0, MadeRoomPart.Room, "kitchen") { Width = 2, Height = 2 },
			new(2, 0, 0, MadeRoomPart.Room, "inside"),
			new(1, 0, 1, MadeRoomPart.Stairs, "corridor"),
		],
		[new(0, 1, 0, 1, 0), new(1, 2, 0, -1, 0), new(2, 0, -1, 0, 0), new(0, 3, 0, 0, 1)],
		[new(0, 0, 0)]);

	[Test]
	public async Task AMadeBuildingIsDugAndJoinedToTheRoomBesideIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		var keys = plan.DigMade(Drawn(plan), House, ["Hall", "Kitchen", "Pantry", "Landing"]);

		await Assert.That(Exits(plan)).IsEquivalentTo(["Quay East Hall", "Hall West Quay", "Hall North Kitchen", "Kitchen South Hall", "Hall East Pantry", "Pantry West Hall",
			"Hall Up Landing", "Landing Down Hall", "Kitchen Pantry Pantry", "Pantry North Kitchen"]).Because("a room has one exit called South, so the second one is called after the room it leads to");
		var rooms = keys.Select(key => plan.Preview().Rooms.Single(room => room.Id == key)).ToList();
		await Assert.That(rooms.Select(room => (room.Environment, room.Landmark))).IsEquivalentTo([("corridor", null), ("inside", "kitchen"), ("inside", null), ("corridor", (string?)null)]);
		await Assert.That(rooms[1].Position).IsEquivalentTo([1d, 1, 0]);
		await Assert.That(rooms[1].Size).IsEquivalentTo([2d, 2]);
		await Assert.That(plan.Builds).IsEqualTo(4 + 10);
	}

	[Test]
	public async Task RoomsMadeOnACompassMapArePlacedByTheirExits()
	{
		var plan = new MapPlan(Compass(Room("#10", "Quay", null)));
		var tool = new MapRoomsTool { Recipe = new(5) { Kind = RoomKinds.Building, Floors = 2 } };
		tool.Show(plan, Drawn(plan), 0);

		var made = tool.Make(plan, 0, room => room.Type);

		await Assert.That(made!.Alone).IsFalse();
		await Assert.That(plan.Preview().Rooms.All(room => room.Position is null && room.Size is null)).IsTrue();
		await Assert.That(Drawn(plan).Rooms.Values.All(room => room is { Placed: true, Outside: false })).IsTrue();
		await Assert.That(Drawn(plan).Rooms.Values.Select(Drawn(plan).Spot).Distinct().Count()).IsEqualTo(made.Rooms + 1);
	}

	[Test]
	[Arguments(0.0)]
	[Arguments(0.3)]
	[Arguments(0.5)]
	public async Task AWallDrawnAtASlantIsOneLineOfCellsFromCornerToCorner(double off)
	{
		var stroke = new MapDrawStroke(Drawn(new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])))), 0, MapDrawShape.Brush, Middle(1 + off), Middle(1), slanting: true);

		stroke.To(Middle(8 + off), Middle(8));
		var cells = stroke.Cells();

		await Assert.That(cells.Zip(cells.Skip(1)).Skip(1).SkipLast(1).All(pair => Math.Abs(pair.First.X - pair.Second.X) == 1 && Math.Abs(pair.First.Y - pair.Second.Y) == 1)).IsTrue();
	}

	[Test]
	public async Task AWallDrawnRoundACornerKeepsTheCorner()
	{
		var stroke = new MapDrawStroke(Drawn(new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])))), 0, MapDrawShape.Brush, Middle(1), Middle(1), slanting: true);

		stroke.To(Middle(3.1), Middle(1.1));
		stroke.To(Middle(3), Middle(3));

		await Assert.That(stroke.Cells().Count).IsEqualTo(5);
	}

	private static double Middle(double cell) => (cell + 0.5) * MapLayout.Cell;

	[Test]
	public async Task AnAreaDraggedOnTheMapMayHaveMoreCellsThanABlockOfRooms()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var drawn = Drawn(plan);
		var stroke = new MapDrawStroke(drawn, 0, MapDrawShape.Frame, Middle(1), -Middle(1));
		var tool = new MapRoomsTool();
		tool.Show(plan, drawn, 0);

		stroke.To(Middle(16), -Middle(16));
		tool.Draw(stroke.Cells());

		await Assert.That(stroke.Extent).IsEqualTo((16, 16));
		await Assert.That((tool.Area.X, tool.Area.Y, tool.Area.Width, tool.Area.Height)).IsEqualTo((1, 1, 16, 16));
	}

	[Test]
	public async Task MakingATownAgainReplacesItAndLeavesOtherRooms()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]) with { Environment = "city" }));
		var tool = new MapRoomsTool { Recipe = new(5) { Shops = 3 }, Streets = "High Street, bad=name, Mill Lane" };
		tool.Show(plan, Drawn(plan), 0);
		await Assert.That((tool.Area.X, tool.Area.Places.Contains((0, 0)))).IsEqualTo((1, false)).Because("the area starts beside the rooms there are");

		tool.Make(plan, 0, room => room.Type);
		var names = plan.Preview().Rooms.Select(room => room.Name).ToList();
		await Assert.That(names).Contains("Quay").And.Contains("High Street").And.Contains("shop 3").And.DoesNotContain("bad=name");
		var other = plan.Dig("Boathouse", -1, 0, 0, "#10", "West;w", "East;e");

		tool.Recipe = tool.Recipe with { Shops = 0, Homes = 0 };
		var made = tool.Make(plan, 0, room => room.Type)!;
		await Assert.That(plan.Preview().Rooms.Count).IsEqualTo(made.Rooms + 2);
		await Assert.That(plan.Preview().Rooms.Select(room => room.Name)).DoesNotContain("shop 1");
		await Assert.That(plan.NoWayIn()).IsEmpty();

		tool.TakeOut(plan);
		await Assert.That(plan.Preview().Rooms.Select(room => room.Id)).IsEquivalentTo(["#10", other]);
	}

	[Test]
	public async Task RoomsMadeInOneRealityAreReplacedInAnother()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var tool = new MapRoomsTool { Recipe = new(5) { Kind = RoomKinds.Building } };
		tool.Show(plan, Drawn(plan), 0);
		var made = tool.Make(plan, 0, room => room.Type)!;

		plan.Turn(Grid(Room("#10", "Quay", [0, 0, 0])) with { Reality = "umbra" });

		await Assert.That(tool.IsIn(plan)).IsTrue();
		tool.Make(plan, 0, room => room.Type);
		await Assert.That(plan.Preview().Rooms.Count).IsEqualTo(made.Rooms + 1);
	}

	[Test]
	public async Task RoomsMadeAwayFromTheOthersAreReportedAsAlone()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var tool = new MapRoomsTool();
		tool.Show(plan, Drawn(plan), 0);
		tool.Move(new(MapSpaces.Square, 5, 5, 6, 6));
		await Assert.That(tool.Make(plan, 0, room => room.Type)!.Alone).IsTrue();
		tool.TakeOut(plan);
		tool.Move(new(MapSpaces.Square, 0, 0, 1, 1));
		tool.Recipe = tool.Recipe with { Kind = RoomKinds.Building };
		await Assert.That(tool.Make(plan, 0, room => room.Type)).IsNull().Because("the only cell has a room");
	}

	[Test]
	public async Task ALineOfCellsDigsARoomOnEachAndJoinsItToTheOneBefore()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		var dug = plan.DigCells(Drawn(plan), 0, [(0, 0), (1, 0), (2, 1)], false, "Pier #");

		await Assert.That(dug.Count).IsEqualTo(2);
		await Assert.That(plan.Preview().Rooms.Select(room => room.Name)).IsEquivalentTo(["Quay", "Pier 1", "Pier 2"]);
		await Assert.That(Exits(plan)).IsEquivalentTo(["Quay East Pier 1", "Pier 1 West Quay", "Pier 1 Northeast Pier 2", "Pier 2 Southwest Pier 1"]);
	}

	[Test]
	public async Task ABlockKeepsTheRoomsInItAndJoinsEachRoomToThoseBesideIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		var dug = plan.DigCells(Drawn(plan), 0, [(0, 0), (1, 0), (0, 1), (1, 1)], true, "Pier #", oneWay: false);

		await Assert.That(dug.Count).IsEqualTo(3);
		await Assert.That(Exits(plan)).IsEquivalentTo([
			"Quay North Pier 1", "Pier 1 South Quay", "Quay East Pier 3", "Pier 3 West Quay",
			"Pier 1 East Pier 2", "Pier 2 West Pier 1", "Pier 3 North Pier 2", "Pier 2 South Pier 3",
		]);
		await Assert.That(plan.NoWayIn()).IsEmpty();
	}

	[Test]
	public async Task ABlockDugOneWayHasOneExitBetweenTwoRooms()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		plan.DigCells(Drawn(plan), 0, [(0, 0), (1, 0), (0, 1), (1, 1)], true, "Pier #", oneWay: true);

		var pairs = plan.Preview().Exits.Select(exit => string.Join(' ', new[] { exit.Source, exit.Destination }.Order())).ToList();
		await Assert.That(pairs.Count).IsEqualTo(4);
		await Assert.That(pairs.Distinct().Count()).IsEqualTo(4);
		await Assert.That(plan.NoWayIn().Select(room => room.Name)).DoesNotContain("Pier 1");
	}

	[Test]
	public async Task AChosenRoomThatMayNotMoveIsInTheWay()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0]) with { Editable = false }));

		await Assert.That(plan.MoveTogether(Drawn(plan), new HashSet<string> { "#10", "#11" }, 1, 0)).IsFalse();
		await Assert.That(plan.MoveTogether(Drawn(plan), new HashSet<string> { "#10", "#11" }, 2, 0)).IsTrue();
	}

	[Test]
	public async Task OneDragDigsNoMoreThanTheMostRooms()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));

		var dug = plan.DigCells(Drawn(plan), 0, [.. Enumerable.Range(1, 400).Select(x => (x, 0))], false, "Pier");

		await Assert.That(dug.Count).IsEqualTo(MapPlan.MostDug);
	}

	[Test]
	public async Task RoomsDugSideBySideWithNoWayToTheMapHaveNoWayIn()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0])) with
		{
			Exits = [new("#30", "East", ["e"], "#10", "#11", null), new("#31", "West", ["w"], "#11", "#10", null)],
		});

		plan.DigCells(Drawn(plan), 0, [(8, 8), (9, 8)], true, "Hut #");

		await Assert.That(plan.NoWayIn().Select(room => room.Name)).IsEquivalentTo(["Hut 1", "Hut 2"]);
	}

	[Test]
	[Arguments("Pier #", 2, new[] { "Pier 2", "Pier 3" })]
	[Arguments("Pier", 1, new[] { "Pier" })]
	[Arguments("Shed", 2, new[] { "Shed 1", "Shed 2" })]
	public async Task NewRoomsAreNumberedPastTheNamesInUse(string pattern, int count, string[] names) =>
		await Assert.That(MapPlan.NewNames(pattern, count, ["Quay", "pier 1"])).IsEquivalentTo(names);

	[Test]
	public async Task JoiningRoomsNamesExitsForTheirDirectionAndSkipsThoseJoined()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0]), Room("#12", "Mill", [3, 5, 0])));

		await Assert.That(plan.Connect(Drawn(plan), ["#10", "#11", "#12"])).IsEqualTo(2);
		await Assert.That(Exits(plan)).IsEquivalentTo(["Quay East Shed", "Shed West Quay", "Shed Mill Mill", "Mill Shed Shed"]).Because("the mill is in no straight line from the shed");
		await Assert.That(plan.Connect(Drawn(plan), ["#10", "#11"])).IsEqualTo(0);
	}

	[Test]
	public async Task RoomsMoveTogetherUnlessAnotherRoomIsInTheWay()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Shed", [1, 0, 0]), Room("#12", "Mill", [3, 0, 0])));

		await Assert.That(plan.MoveTogether(Drawn(plan), new HashSet<string> { "#10", "#11" }, 2, 0)).IsFalse();
		await Assert.That(plan.Changes).IsEmpty();
		await Assert.That(plan.MoveTogether(Drawn(plan), new HashSet<string> { "#10", "#11" }, 1, 0)).IsTrue().Because("they may take each other's places");
		await Assert.That(plan.Preview().Rooms.Select(room => room.Position![0])).IsEquivalentTo([1.0, 2.0, 3.0]);
	}

	[Test]
	public async Task UndoAndRedoTurnTheWholePlan()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		plan.DigCells(Drawn(plan), 0, [(1, 0), (2, 0)], false, "Pier #");
		plan.Keep();
		plan.Rename(plan.Changes[0].Room, "Jetty");
		plan.Keep();

		await Assert.That(plan.Undo()).IsTrue();
		await Assert.That(plan.Preview().Rooms.Select(room => room.Name)).IsEquivalentTo(["Quay", "Pier 1", "Pier 2"]);
		await Assert.That(plan.Undo()).IsTrue();
		await Assert.That(plan.Changes).IsEmpty().Because("a drag is undone as one step");
		await Assert.That(plan.Undo()).IsFalse();
		plan.Redo();
		plan.Redo();
		await Assert.That(plan.Preview().Rooms.Select(room => room.Name)).IsEquivalentTo(["Quay", "Jetty", "Pier 2"]);
		await Assert.That(plan.CanRedo).IsFalse();
	}

	[Test]
	public async Task WhatDidNotRunStaysPlannedFromTheRoomsThatWereMade()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var dug = plan.DigCells(Drawn(plan), 0, [(1, 0), (2, 0)], false, "Pier #");
		plan.NameLevel(0, "Shore");
		var now = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#90", "Pier 1", [1, 0, 0]));

		var left = plan.Left(now, new Dictionary<string, string> { [dug[0]] = "#90:17" }, plan.Changes.Skip(1).Select(change => change.Key).ToHashSet());

		await Assert.That(left.Changes.Select(change => change.Kind)).IsEquivalentTo([MapChangeKind.Dig, MapChangeKind.NameLevel]);
		await Assert.That(left.Changes[0].Steps[^1].Command).Contains(",#90");
		await Assert.That(left.CanUndo).IsFalse();
	}

	[Test]
	public async Task ARoomThatWasDugInPartIsFinishedAndNotDugAgain()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var dug = plan.DigCells(Drawn(plan), 0, [(1, 0), (2, 0)], false, "Pier #");
		plan.SetRoomType(dug[0], "dock");
		plan.Describe(dug[0], "Tarred planks.");
		var all = plan.Changes.Select(change => change.Key).ToHashSet();
		var made = new Dictionary<string, string> { [dug[0]] = "#90:17" };

		var bare = plan.Left(Grid(Room("#10", "Quay", [0, 0, 0])), made, all);
		var placed = plan.Left(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#90", "Pier 1", [1, 0, 0])), made, all);

		await Assert.That(bare.Changes.Select(change => change.Kind)).IsEquivalentTo(
			[MapChangeKind.Add, MapChangeKind.Place, MapChangeKind.RoomType, MapChangeKind.Join, MapChangeKind.Describe, MapChangeKind.Dig]);
		await Assert.That(placed.Changes.Select(change => change.Kind)).IsEquivalentTo(
			[MapChangeKind.RoomType, MapChangeKind.Join, MapChangeKind.Describe, MapChangeKind.Dig]).Because("it is on the map, in its place");
		await Assert.That(placed.Changes[1].Steps[0].Command).IsEqualTo("@open East;e=#90,West;w,#10");
		await Assert.That(bare.Preview().Rooms.Single(room => room.Id == "#90").Position).IsEquivalentTo([1.0, 0, 0]);
	}

	[Test]
	public async Task ATypeIsDrawnTheSameOnARoomThePlanDigs()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var pier = plan.Dig("Pier", 1, 0, 0, "#10", "East;e", null);

		plan.SetRoomType(pier, "Forest");

		await Assert.That(plan.Preview().Rooms.Single(room => room.Id == pier).Environment).IsEqualTo("forest");
	}

	[Test]
	public async Task ARoomWithNoPlaceDoesNotHoldTheOthersBackOnAPicture()
	{
		var plan = new MapPlan(Grid(Room("#10", "Ford", [100, 100]), Room("#11", "Shed", null)) with
		{
			Map = new("#53", "Isle", MapKinds.Graph, null),
			Backdrop = "/isle.png",
			Size = [500, 300],
		});

		await Assert.That(plan.MoveTogether(Drawn(plan), new HashSet<string> { "#10", "#11" }, -40, -20)).IsTrue();
		await Assert.That(plan.Preview().Rooms[0].Position).IsEquivalentTo([60.0, 80]);
	}

	[Test]
	public async Task ARoomTypeIsSetOnTheRoomAndOnARoomThePlanDigs()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var pier = plan.Dig("Pier", 1, 0, 0, "#10", "East;e", null);

		plan.SetRoomType("#10", "street");
		plan.SetRoomType(pier, "dock");
		plan.SetRoomLandmark("#10", "Inn");
		plan.SetRoomLandmark(pier, "tower");

		await Assert.That(Commands(plan.Changes.Single(change => change.Kind == MapChangeKind.RoomType))).IsEquivalentTo(["&ENVIRONMENT #10=street"]);
		await Assert.That(Commands(plan.Changes.Single(change => change.Kind == MapChangeKind.RoomLandmark))).IsEquivalentTo(["&MAP`LANDMARK #10=Inn"]);
		await Assert.That(plan.RoomTiles()).IsEqualTo("{\"#10/terrain\":\"street\",\"#10/landmark\":\"Inn\"}").Because("the map picture shows them before they are applied");
		await Assert.That(plan.Preview().Rooms.Select(room => (room.Environment, room.Landmark))).IsEquivalentTo([("street", "inn"), ("dock", (string?)"tower")]);
		await Assert.That(plan.Changes[0].Steps.Select(step => step.Command)).Contains($"&ENVIRONMENT {{{pier}}}=dock").And.Contains($"&MAP`LANDMARK {{{pier}}}=tower");

		plan.SetRoomLandmark("#10", "");
		await Assert.That(plan.Changes.Any(change => change.Kind == MapChangeKind.RoomLandmark)).IsFalse().Because("the room had none to begin with");
	}

	private static MapExitDto Way(string id, string name, string from, string to) => new(id, name, [], from, to, null) { Editable = true };

	[Test]
	public async Task AnExitIsDrawnAsAnotherKindOfStreetWithItsWayBack()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Yard", [1, 0, 0])) with { Exits = [Way("#20", "East", "#10", "#11"), Way("#21", "West", "#11", "#10") with { Environment = "avenue" }] };
		var plan = new MapPlan(map);
		await Assert.That(plan.StreetOf(map.Exits[0])).IsEqualTo("avenue").Because("the way back is the same street");

		plan.SetExitStreet("#20", "alley");

		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&ENVIRONMENT #20=alley", "&ENVIRONMENT #21=alley"]);
		await Assert.That(plan.RoomTiles()).IsEqualTo("{\"#20/terrain\":\"alley\",\"#21/terrain\":\"alley\"}");
		await Assert.That(plan.Preview().Exits.Select(exit => exit.Environment)).IsEquivalentTo(["alley", "alley"]);

		plan.SetExitStreet("#20", "");
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&ENVIRONMENT #21="]).Because("the first had none of its own");
		await Assert.That(plan.StreetOf(map.Exits[0])).IsEqualTo("");

		plan.RemoveExit("#21");
		await Assert.That(plan.Changes.Select(change => change.Kind)).IsEquivalentTo([MapChangeKind.RemoveExit]);
	}

	/// <summary>An exit the plan opens, with a new room or between two that are there, gets its kind of street when it is opened, from either end.</summary>
	[Test]
	public async Task AnExitThatIsOnlyPlannedIsDrawnAsAnotherKindOfStreet()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Yard", [1, 0, 0])));
		var pier = plan.Dig("Pier", 0, 1, 0, "#10", "North;n", "South;s");
		plan.Join("#10", "#11", "East;e", "West;w");
		MapExitDto Exit(string name) => plan.Preview().Exits.Single(exit => exit.Name == name);

		plan.SetExitStreet(Exit("South").Id, "alley");
		plan.SetExitStreet(Exit("East").Id, "avenue");

		await Assert.That(new[] { "North", "South", "East", "West" }.Select(name => plan.StreetOf(Exit(name)))).IsEquivalentTo(["alley", "alley", "avenue", "avenue"]);
		await Assert.That(plan.Changes.Count).IsEqualTo(2).Because("the kind is set by the change that opens the exit");
		await Assert.That(Commands(plan.Changes[0]).Last()).IsEqualTo("&ENVIRONMENT [first(lexits(#10))]=alley");
		await Assert.That(Commands(plan.Changes[1]).Last()).IsEqualTo("&ENVIRONMENT [first(lexits(#10))]=avenue");

		plan.Keep();
		plan.SetExitStreet(Exit("North").Id, "");
		await Assert.That(plan.StreetOf(Exit("South"))).IsEqualTo("");
		plan.Undo();
		await Assert.That(plan.StreetOf(Exit("South"))).IsEqualTo("alley");
		plan.Remove(pier);
		await Assert.That(plan.Changes.Count).IsEqualTo(1);
	}

	[Test]
	public async Task ARoomThatWasDugWithoutTheKindOfItsStreetStillGetsIt()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])));
		var pier = plan.Dig("Pier", 1, 0, 0, "#10", "East;e", "West;w", street: "alley");
		var made = new Dictionary<string, string> { [pier] = "#90:17" };
		var all = plan.Changes.Select(change => change.Key).ToHashSet();
		MapDto Now(params MapExitDto[] exits) => Grid(Room("#10", "Quay", [0, 0, 0]), Room("#90", "Pier", [1, 0, 0])) with { Exits = exits };

		await Assert.That(plan.Left(Now(), made, all).Changes.SelectMany(Commands)).IsEquivalentTo(["@open East;e=#90,West;w,#10", "&ENVIRONMENT [first(lexits(#10))]=alley"]);
		await Assert.That(plan.Left(Now(Way("#91", "East", "#10", "#90"), Way("#92", "West", "#90", "#10")), made, all).Changes.SelectMany(Commands)).IsEquivalentTo(["&ENVIRONMENT #91=alley"]);
		await Assert.That(plan.Left(Now(Way("#91", "East", "#10", "#90")), made, all).Changes.SelectMany(Commands))
			.IsEquivalentTo(["@open West;w=#10,,#90", "&ENVIRONMENT [first(lexits(#90))]=alley", "&ENVIRONMENT #91=alley"]).Because("only the way back is missing");
	}

	/// <summary>The plan opens the way back of an exit that is there: it is drawn as the same street, and a choice for either counts for both.</summary>
	[Test]
	public async Task AWayBackThatIsOnlyPlannedIsTheSameStreet()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Yard", [1, 0, 0])) with { Exits = [Way("#20", "East", "#10", "#11") with { Environment = "avenue" }] };
		var plan = new MapPlan(map);
		plan.Join("#11", "#10", "West;w", null);
		MapExitDto West() => plan.Preview().Exits.Single(exit => exit.Name == "West");
		await Assert.That(plan.StreetOf(West())).IsEqualTo("avenue");

		plan.SetExitStreet(West().Id, "alley");
		await Assert.That(new[] { map.Exits[0], West() }.Select(plan.StreetOf)).IsEquivalentTo(["alley", "alley"]);

		plan.SetExitStreet("#20", "path");
		await Assert.That(new[] { map.Exits[0], West() }.Select(plan.StreetOf)).IsEquivalentTo(["path", "path"]);

		plan.SetExitStreet(West().Id, "");
		await Assert.That(new[] { map.Exits[0], West() }.Select(plan.StreetOf)).IsEquivalentTo(["", ""]);
	}

	[Test]
	public async Task AMadeTownWithWallsHasGatesAndKindsOfStreets()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [-1, 4, 0])));
		var tool = new MapRoomsTool { Recipe = new(5) { Walls = true, Avenues = true, Alleys = true } };
		tool.Show(plan, Drawn(plan), 0);

		tool.Make(plan, 0, room => room.Part == MadeRoomPart.Gate ? $"Gate {room.Side}" : room.Type);

		var map = plan.Preview();
		var gates = map.Rooms.Where(room => room.Landmark == "gatehouse").ToList();
		await Assert.That(gates.Select(gate => gate.Name)).IsEquivalentTo(["Gate (-1, 0)", "Gate (1, 0)", "Gate (0, 1)", "Gate (0, -1)"]);
		await Assert.That(gates.All(gate => gate.Environment == "city")).IsTrue();
		await Assert.That(map.Exits.Single(exit => exit.Source == "#10").Destination).IsEqualTo(gates.Single(gate => gate.Name == "Gate (-1, 0)").Id);
		await Assert.That(map.Exits.Select(plan.StreetOf).Distinct()).IsEquivalentTo(["", "avenue", "alley"]);
	}

	[Test]
	public async Task TheLastChoiceForAStreetCountsFromEitherEnd()
	{
		var map = Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Yard", [1, 0, 0])) with { Exits = [Way("#20", "East", "#10", "#11"), Way("#21", "West", "#11", "#10")] };
		var plan = new MapPlan(map);
		plan.SetExitStreet("#20", "alley");

		plan.SetExitStreet("#21", "avenue");
		await Assert.That(map.Exits.Select(plan.StreetOf)).IsEquivalentTo(["avenue", "avenue"]);

		plan.SetExitStreet("#21", "");
		await Assert.That(map.Exits.Select(plan.StreetOf)).IsEquivalentTo(["", ""]);
		await Assert.That(plan.Changes).IsEmpty();
	}

	[Test]
	public async Task RoomsAreSetFurtherApart()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0])) with { Spacing = 8 });

		plan.SetSpacing(6);
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`SPACING #50=6"]);
		await Assert.That(plan.Preview().Spacing).IsEqualTo(6);

		plan.SetSpacing(4);
		await Assert.That(plan.Changes.SelectMany(Commands)).IsEquivalentTo(["&MAP`SPACING #50="]);
		await Assert.That(plan.Preview().Spacing).IsEqualTo(4);
	}

	[Test]
	public async Task StreetsBendOnTheWholeMapOrFromOneRoom()
	{
		var plan = new MapPlan(Grid(Room("#10", "Quay", [0, 0, 0]), Room("#11", "Yard", [1, 0, 0]) with { Streets = "straight" }));
		var pier = plan.Dig("Pier", 2, 0, 0, "#11", "East;e", null);

		plan.SetStreets("bending");
		plan.SetRoomStreets("#10", "bending");
		plan.SetRoomStreets("#11", "");
		plan.SetRoomStreets(pier, "bending");

		await Assert.That(plan.Changes.Where(change => change.Kind != MapChangeKind.Dig).SelectMany(Commands)).IsEquivalentTo(["&MAP`STREETS #50=bending", "&MAP`STREETS #10=bending", "&MAP`STREETS #11="]);
		await Assert.That(plan.Changes[0].Steps.Select(step => step.Command)).Contains($"&MAP`STREETS {{{pier}}}=bending");
		await Assert.That(plan.RoomTiles()).IsEqualTo("{\"#10/streets\":\"bending\",\"#11/streets\":\"\",\"/streets\":\"bending\"}");
		await Assert.That(plan.Preview().Streets).IsEqualTo("bending");
		await Assert.That(plan.Preview().Rooms.Select(room => room.Streets)).IsEquivalentTo(["bending", null, (string?)"bending"]);

		plan.SetStreets("straight");
		plan.SetRoomStreets("#10", "");
		plan.SetRoomStreets("#11", "straight");
		await Assert.That(plan.RoomTiles()).IsEqualTo("").Because("the rooms are as they were, and a map is straight when nothing is set");
	}

	[Test]
	public async Task ARoomMayBeAPartOfACellAndStandsInItsMiddle()
	{
		var plan = new MapPlan(Grid(Room("#10", "Cupboard", [2, 1, 0])));

		plan.Size("#10", 0.5, 1);

		await Assert.That(Commands(plan.Changes[0])).IsEquivalentTo(["&MAP`SIZE`W #10=0.5", "&MAP`SIZE`H #10=1"]);
		var layout = new MapLayout(plan.Preview());
		var room = layout.Rooms["#10"];
		await Assert.That((room.X, room.Width, room.Height)).IsEqualTo((2.25 * MapLayout.Cell, 0.5 * MapLayout.Cell, MapLayout.Cell));
		await Assert.That(layout.Spot(room)).IsEqualTo((2d, 1d, 0));

		plan.Size("#10", 0.1, 0.1);
		await Assert.That(plan.Preview().Rooms.Single().Size).IsEquivalentTo([MapPlan.LeastSize, MapPlan.LeastSize]);
	}
}
