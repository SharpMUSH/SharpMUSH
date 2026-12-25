using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>Planning on a world map of joined places: adding, moving, joining and erasing them, and the map as that leaves it.</summary>
public class MapPlanPlacesTests
{
	/// <summary>A camp at 0,0 joined both ways to a ford at 2,0, and a hill at 4,0 with no way.</summary>
	private static readonly MapCellsDto Stored = new(0, -20, -20, 20, 20,
		[new(0, 0, "grass") { Name = "Camp" }, new(2, 0, "water") { Name = "Ford" }, new(4, 0, "rock")], [], false)
	{
		Links = [new(0, 0, "east", "East;e", 2, 0, 0, null, null), new(2, 0, "west", "West;w", 0, 0, 0, null, null)],
	};

	private static MapPlan Plan(string? reality = null) => new(new(new("#50", "Downs", MapKinds.Coordinates, null), null, [], [], null, false)
	{
		Space = new(MapSpaces.Graph, 0, 0, 4, 0, [0]),
		Reality = reality,
	})
	{ Stored = Stored };

	private static MapCellsDto Shown(MapPlan plan) => plan.Preview(Stored);

	private static string Ways(MapPlan plan) => string.Join(' ', Shown(plan).Links.OrderBy(link => link.X).ThenBy(link => link.Y).ThenBy(link => link.Way, StringComparer.Ordinal)
		.Select(link => $"{link.X},{link.Y}/{link.Way}:{link.ToX},{link.ToY}{(link.ToZ == 0 ? "" : $",{link.ToZ}")}{(link.Kind is { } kind ? $"={kind}" : "")}"));

	private static string Places(MapPlan plan) => string.Join(' ', Shown(plan).Cells.OrderBy(cell => cell.X).ThenBy(cell => cell.Y).Select(cell => $"{cell.X},{cell.Y}:{cell.Type}{(cell.Name is { } name ? $"({name})" : "")}"));

	private static string[] Commands(MapPlan plan) => [.. plan.Changes.SelectMany(change => change.Steps).Select(step => step.Command)];

	[Test]
	public async Task PlacesAddedAlongAPathAreJoinedInTurnFromTheChosenOne()
	{
		var plan = Plan();

		var added = plan.AddPlaces(Shown(plan), [(4, 2), (6, 2), (8, 4)], false, 2, "grass", "Heath #", (4, 0), false);

		await Assert.That(added.Places).IsEquivalentTo([(4, 2), (6, 2), (8, 4)]);
		await Assert.That(added.Joined).IsEqualTo(3);
		await Assert.That(Commands(plan)).IsEquivalentTo([
			$"@world/paint/rows #50/4,4,0={LandRows.Write(added.Places.ToDictionary(place => place, _ => (string?)"grass")).Item3}",
			"@world/place #50/4,2,0=Heath 1", "@world/place #50/6,2,0=Heath 2", "@world/place #50/8,4,0=Heath 3",
			"@world/link #50/4,0,0=4,2,0,North;n,South;s", "@world/link #50/4,2,0=6,2,0,East;e,West;w", "@world/link #50/6,2,0=8,4,0,Northeast;ne,Southwest;sw",
		]);
		await Assert.That(Ways(plan)).IsEqualTo("0,0/east:2,0 2,0/west:0,0 4,0/north:4,2 4,2/east:6,2 4,2/south:4,0 6,2/northeast:8,4 6,2/west:4,2 8,4/southwest:6,2");
	}

	[Test]
	public async Task ABlockIsJoinedInRowsAndColumnsAndToTheChosenPlace()
	{
		var plan = Plan();

		var added = plan.AddPlaces(Shown(plan), [(0, 2), (2, 2), (0, 4), (2, 4)], true, 2, "grass", "", (0, 0), true);

		await Assert.That(added.Places).IsEquivalentTo([(0, 4), (2, 4), (0, 2), (2, 2)]);
		await Assert.That(added.Joined).IsEqualTo(5);
		await Assert.That(Ways(plan)).IsEqualTo("0,0/east:2,0 0,0/north:0,2 0,2/east:2,2 0,4/east:2,4 0,4/south:0,2 2,0/west:0,0 2,4/south:2,2");
	}

	[Test]
	public async Task AWayWhoseDirectionIsTakenIsNamedAfterThePlaceOrNumbered()
	{
		var plan = Plan();

		// From the camp, east leads to the ford already. The hill has no name; the ford does.
		await Assert.That(plan.ConnectPlaces(Shown(plan), [(0, 0), (4, 0)], false)).IsEqualTo(1);
		await Assert.That(plan.ConnectPlaces(Shown(plan), [(4, 0), (2, 0)], false)).IsEqualTo(1);
		await Assert.That(plan.ConnectPlaces(Shown(plan), [(0, 0), (2, 0)], false)).IsEqualTo(0);

		await Assert.That(Ways(plan)).IsEqualTo("0,0/east:2,0 0,0/east_2:4,0 2,0/east:4,0 2,0/west:0,0 4,0/ford:2,0 4,0/west:0,0");
	}

	[Test]
	public async Task ANumberWhoseWayIsTakenIsPassedOver()
	{
		var plan = Plan();
		var shown = Stored with { Links = [.. Stored.Links, new(0, 0, "east_2", "East_2", 4, 0, 1, null, null)] };

		plan.ConnectPlaces(shown, [(0, 0), (4, 0)], true);

		await Assert.That(Commands(plan).Single()).IsEqualTo("@world/link #50/0,0,0=4,0,0,East 3");
	}

	[Test]
	public async Task ALegendTypeNoPlaceCanHaveIsNotOffered() =>
		await Assert.That(MapTerrainSelect.Known([new("grass", "Grass", null, null), new(new string('x', 33), "Long", null, null)], Stored)).IsEquivalentTo(["grass", "rock", "water"]);

	[Test]
	public async Task PlacesMoveWithTheirWaysAndMovesInARowAreOne()
	{
		var plan = Plan();
		plan.NamePlace(2, 0, 0, "Old ford");

		await Assert.That(plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (2, 0) }, 0, 3)).IsNull();
		await Assert.That(plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (2, 3) }, 1, 0)).IsNull();

		await Assert.That(plan.Changes[^1].Steps).IsEquivalentTo([new MapStep("@world/move #50/2,0,0=3,3,0", "and(t(worldcell(#50,3,3,0)),not(t(worldcell(#50,2,0,0))))", "1")]);
		await Assert.That(plan.Changes.Count).IsEqualTo(2);
		await Assert.That(Places(plan)).IsEqualTo("0,0:grass(Camp) 3,3:water(Old ford) 4,0:rock");
		await Assert.That(Ways(plan)).IsEqualTo("0,0/east:3,3 3,3/west:0,0");
		await Assert.That(plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (3, 3) }, -1, -3)).IsNull();
		await Assert.That(plan.Changes.Count).IsEqualTo(1).Because("the place is back where it was");
	}

	[Test]
	public async Task PlacesInTheWayStopAMoveAndThoseThatMoveAlongDoNot()
	{
		var plan = Plan();

		await Assert.That(plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (0, 0), (2, 0) }, 2, 0)).IsEqualTo((4, 0));
		await Assert.That(plan.Changes).IsEmpty();
		await Assert.That(plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (0, 0), (2, 0), (4, 0) }, 2, 0)).IsNull();

		await Assert.That(plan.Changes.Single().Steps.Single()).IsEqualTo(new MapStep("@world/move #50/0,0,0 2,0,0 4,0,0=2,0,0", "and(t(worldcell(#50,6,0,0)),not(t(worldcell(#50,0,0,0))))", "1"))
			.Because("only the last goes to where none of them was");
		await Assert.That(Ways(plan)).IsEqualTo("2,0/east:4,0 4,0/west:2,0");
		await Assert.That(plan.Preview().Space!.Right).IsEqualTo(6);
	}

	[Test]
	public async Task WhatIsPlannedForASpotAfterAMoveIsForThePlaceThatStandsThereThen()
	{
		var plan = Plan();
		plan.NamePlace(2, 0, 0, "Old ford");
		plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (2, 0) }, 0, 3);
		plan.AddPlaces(Shown(plan), [(2, 0)], false, 2, "grass", "New", null, false);
		plan.NamePlace(2, 0, 0, "Newer");

		await Assert.That(Places(plan)).IsEqualTo("0,0:grass(Camp) 2,0:grass(Newer) 2,3:water(Old ford) 4,0:rock");
		await Assert.That(Commands(plan)).IsEquivalentTo([
			"@world/place #50/2,0,0=Old ford", "@world/move #50/2,0,0=2,3,0", "@world/paint #50/2,0,0=grass", "@world/place #50/2,0,0=Newer",
		]);
		await Assert.That(plan.Changes.Select(change => change.Key).Distinct().Count()).IsEqualTo(4);
	}

	[Test]
	public async Task AnErasedPlaceTakesItsWaysAndNameAlong()
	{
		var plan = Plan();

		plan.ErasePlaces(Shown(plan), new HashSet<(int, int)> { (2, 0) });

		await Assert.That(Commands(plan)).IsEquivalentTo([
			"@world/link #50/0,0,0/east", "@world/link #50/2,0,0/west", "@world/place #50/2,0,0=", "@world/paint #50/2,0,0=",
		]);
		await Assert.That(Places(plan)).IsEqualTo("0,0:grass(Camp) 4,0:rock");
		await Assert.That(Ways(plan)).IsEmpty();
	}

	[Test]
	public async Task AnAddedPlaceThatIsErasedLeavesThePlan()
	{
		var plan = Plan();
		plan.AddPlaces(Shown(plan), [(4, 2)], false, 2, "grass", "Heath", (4, 0), false);

		plan.ErasePlaces(Shown(plan), new HashSet<(int, int)> { (4, 2) });

		await Assert.That(plan.Changes).IsEmpty();
	}

	[Test]
	public async Task DroppingAMoveOrAnAdditionDropsWhatBuildsOnIt()
	{
		var plan = Plan();
		plan.NamePlace(0, 0, 0, "Base");
		plan.AddPlaces(Shown(plan), [(4, 2)], false, 2, "grass", "", (4, 0), false);
		plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (4, 2) }, 2, 0);
		plan.NamePlace(6, 2, 0, "Heath");
		plan.NamePlace(4, 0, 0, "Hill");

		plan.Drop(plan.Changes.First(change => change.Adds.Count > 0).Key);

		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/place #50/0,0,0=Base", "@world/place #50/4,0,0=Hill"]);
	}

	[Test]
	public async Task DroppingAMoveDropsTheTerrainPaintedWhereItWent()
	{
		var plan = Plan();
		plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (4, 0) }, 2, 0);
		plan.PaintPlaces([(6, 0)], 0, "grass");
		plan.PaintPlaces([(0, 0), (6, 0), (2, 0)], 0, "sand");
		plan.PaintPlaces([(0, 0)], 0, "rock");

		plan.Drop(plan.Changes.First(change => change.Moved is not null).Key);

		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/paint #50/0,0,0=rock"])
			.Because("nothing is at 6,0 without the move, and painting it would make a place");
	}

	[Test]
	public async Task AWayOnlyThePlanMakesIsTakenOutAndTheWayBackStays()
	{
		var plan = Plan();
		plan.Link(2, 0, 0, 4, 0, 0, "East;e", "West;w");
		plan.Side(2, 0, 0, "east", "wall", "Flooded.");
		await Assert.That(Ways(plan)).IsEqualTo("0,0/east:2,0 2,0/east:4,0=wall 2,0/west:0,0 4,0/west:2,0");

		plan.Unlink(2, 0, 0, "east");

		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/link #50/4,0,0=2,0,0,West;w"]);
		await Assert.That(plan.UnlinkPlaces(Shown(plan), new HashSet<(int, int)> { (0, 0), (2, 0), (4, 0) })).IsEqualTo(3);
		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/link #50/0,0,0/east", "@world/link #50/2,0,0/west"]);
	}

	[Test]
	public async Task NeighboursAreJoinedAcrossTheGapsBetweenThem()
	{
		var plan = Plan();

		await Assert.That(plan.ConnectPlacesBeside(Shown(plan), [(0, 0), (2, 0), (4, 0)], false)).IsEqualTo(1).Because("the camp and the ford are joined already");

		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/link #50/2,0,0=4,0,0,East;e,West;w"]);
	}

	[Test]
	public async Task AMoveUndoesAndCountsInEveryReality()
	{
		var plan = Plan("UMBRA");
		plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (4, 0) }, 0, 2, 1);

		await Assert.That(plan.Changes.Single().Reality).IsNull();
		await Assert.That(Commands(plan)).IsEquivalentTo(["@world/move #50/4,0,0=4,2,1"]);
		await Assert.That(plan.Preview(Stored with { Level = 1, Cells = [], Links = [] }).Cells.Single()).IsEqualTo(new MapCellDto(4, 2, "rock"));
		plan.Undo();
		await Assert.That(plan.Changes).IsEmpty();
	}

	[Test]
	public async Task ARoomStandingOnAMovedPlaceIsDrawnWhereItGoes()
	{
		var plan = new MapPlan(Plan().Map with { Rooms = [new("#9", "Ford", [2, 0, 0], null) { OnPlace = true }] }) { Stored = Stored };

		plan.MovePlaces(Shown(plan), new HashSet<(int, int)> { (2, 0) }, 1, 1);

		await Assert.That(plan.Preview().Rooms.Single().Position!).IsEquivalentTo([3d, 1d, 0d]);
	}

	[Test]
	public async Task AMoveCountsAsDoneOnlyWhenAPlaceLeftItsSpot()
	{
		var plan = Plan();

		plan.MovePlaces(Shown(plan), new HashSet<(int X, int Y)> { (2, 0), (4, 0) }, 2, 0);

		var step = plan.Changes.Single().Steps.Single();
		await Assert.That(step.Command).IsEqualTo("@world/move #50/2,0,0 4,0,0=4,0,0");
		await Assert.That(step.Check).IsEqualTo("and(t(worldcell(#50,6,0,0)),not(t(worldcell(#50,2,0,0))))")
			.Because("another builder may have put a place where one was to go");
	}
}
