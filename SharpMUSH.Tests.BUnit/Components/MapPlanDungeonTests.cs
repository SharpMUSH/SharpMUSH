using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>A dungeon in the plan of Edit map: what it shows, what it runs, and what undoing it restores.</summary>
public class MapPlanDungeonTests
{
	private static readonly LandArea Area = new(MapSpaces.Square, 0, 0, 30, 20);

	private static MapCellsDto Stored(params MapWallDto[] walls) => new(0, -5, -5, 35, 25, [new(1, 1, "grass"), new(-3, -3, "grass")], walls, false);

	private static (MapPlan Plan, MadeDungeon Made, string Key) Planned(MapCellsDto stored)
	{
		var plan = new MapPlan(new(new("#50", "Crypt", MapKinds.Coordinates, null), null, [], [], null, false) { Space = new(MapSpaces.Square, -5, -5, 35, 25, [0]) }) { Stored = stored };
		var recipe = new DungeonRecipe(7) { Width = Area.Width, Height = Area.Height };
		var types = new DungeonTypes(recipe, null);
		recipe = types.In(recipe);
		var made = DungeonMaker.Make(recipe, types, Area.X, Area.Y);
		return (plan, made, plan.MakeDungeon(made, Area, 0, recipe, stored with { Walls = [.. stored.Walls.Where(wall => wall.X >= 0)] }));
	}

	[Test]
	public async Task TheMapShowsTheDungeonInPlaceOfWhatWasThere()
	{
		var stored = Stored(new(1, 1, "n", MapWallKinds.Wall, null), new(-3, -3, "n", MapWallKinds.Wall, null));
		var (plan, made, _) = Planned(stored);

		var shown = plan.Preview(stored);

		await Assert.That(shown.Cells.Count(cell => cell.X >= 0)).IsEqualTo(made.Places.Count);
		await Assert.That(shown.Cells.Any(cell => (cell.X, cell.Y) == (-3, -3))).IsTrue();
		await Assert.That(shown.Walls.Count).IsEqualTo(made.Sides.Count + 1).Because("the wall outside the area stays");
		await Assert.That(shown.Walls.Count(wall => wall.Kind == MapWallKinds.Door)).IsEqualTo(made.Count(DungeonSideKind.Door));
		await Assert.That(shown.Walls.Count(wall => wall.Kind == MapWallKinds.Secret)).IsEqualTo(made.Count(DungeonSideKind.Secret));
	}

	[Test]
	public async Task UndoingItRestoresTheLandAndTheWalls()
	{
		var (plan, _, _) = Planned(Stored(new MapWallDto(1, 1, "n", MapWallKinds.Wall, "A hedge."), new MapWallDto(2, 1, "n", MapWallKinds.Door, null)));
		var change = plan.Changes.Single();

		var steps = plan.Undo(change, "g:grass|18-/1-g/1-").Select(step => step.Command).ToList();

		await Assert.That(steps[0]).StartsWith("@world/paint/rows #50/");
		await Assert.That(steps.Any(step => step.EndsWith("=open", StringComparison.Ordinal))).IsTrue();
		await Assert.That(steps).Contains("@world/wall #50/1,1,0/n=wall,A hedge.").And.Contains("@world/wall #50/2,1,0/n=door");
	}

	[Test]
	public async Task ALockThatWasThereCantBeRestored()
	{
		var (plan, _, _) = Planned(Stored(new MapWallDto(1, 1, "n", MapWallKinds.Lock, null)));
		await Assert.That(plan.Undo(plan.Changes.Single(), "g:grass|1-g")).IsEmpty().Because("the browser is never told the key");
	}

	[Test]
	public async Task TheCommandMakesTheSameDungeonAsThePlanShows()
	{
		var (plan, made, _) = Planned(Stored());
		var command = plan.Changes.Single().Steps.Single().Command;
		await Assert.That(command).StartsWith("@world/make/dungeon #50/0,0,0=");

		var recipe = DungeonRecipe.Read(command[(command.IndexOf('=') + 1)..], 1) is DungeonRecipe read ? read : throw new InvalidOperationException(command);
		var again = DungeonMaker.Make(recipe, new DungeonTypes(recipe, null), 0, 0);

		await Assert.That(again.Places.OrderBy(place => place.Key).ToList()).IsEquivalentTo(made.Places.OrderBy(place => place.Key).ToList());
		await Assert.That(again.Sides).IsEquivalentTo(made.Sides);
	}
}
