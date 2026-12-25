using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>Tests that land is the same for the same seed, is complete, and matches the painted land around it.</summary>
public class LandMakerTests
{
	private static readonly Dictionary<(int X, int Y), string> Nothing = [];

	private static LandTypes Types(LandRecipe recipe, IEnumerable<string>? used = null) => new(recipe, (used ?? []).ToHashSet(), null);

	private static MadeLand Make(LandRecipe recipe, string space, int width, int height, IReadOnlyDictionary<(int X, int Y), string>? stored = null) =>
		LandMaker.Make(recipe, Types(recipe), space, [.. LandMaker.Box(space, 0, 0, width, height)], stored ?? Nothing);

	private static IEnumerable<(int X, int Y)> Beside(string space, (int X, int Y) at) =>
		(MapSpaces.IsHex(space) ? ((int X, int Y)[])[(1, 0), (0, 1), (-1, 1), (-1, 0), (0, -1), (1, -1)] : [(1, 0), (0, 1), (-1, 0), (0, -1)])
		.Select(step => (at.X + step.X, at.Y + step.Y));

	/// <summary>The places that can be reached on foot from the first one, over places for which <paramref name="open"/> is true.</summary>
	private static HashSet<(int X, int Y)> Reached(string space, IReadOnlyDictionary<(int X, int Y), string> land, (int X, int Y) start, Func<string, bool> open)
	{
		var reached = new HashSet<(int X, int Y)> { start };
		var next = new Queue<(int X, int Y)>([start]);
		while (next.TryDequeue(out var at))
			foreach (var to in Beside(space, at))
				if (land.TryGetValue(to, out var type) && open(type) && reached.Add(to)) next.Enqueue(to);
		return reached;
	}

	[Test]
	[Arguments(MapSpaces.Square, LandKinds.Land)]
	[Arguments(MapSpaces.Hex, LandKinds.Land)]
	[Arguments(MapSpaces.PointyHex, LandKinds.Land)]
	[Arguments(MapSpaces.Square, LandKinds.Cave)]
	[Arguments(MapSpaces.Hex, LandKinds.Cave)]
	public async Task TheSameSeedMakesTheSameLandAndAnotherSeedMakesDifferentLand(string space, string kind)
	{
		var recipe = new LandRecipe(41) { Kind = kind };
		var made = Make(recipe, space, 40, 30);
		await Assert.That(made.Places.Count).IsEqualTo(1200);
		await Assert.That(Make(recipe, space, 40, 30).Places.All(place => made.Places[place.Key] == place.Value)).IsTrue();
		var other = Make(recipe with { Seed = 42 }, space, 40, 30);
		await Assert.That(other.Places.Count(place => made.Places[place.Key] != place.Value)).IsGreaterThan(300);
	}

	[Test]
	[Arguments(10)]
	[Arguments(35)]
	[Arguments(60)]
	public async Task WaterAndMountainsCoverTheShareInTheSettings(int water)
	{
		for (var seed = 1; seed <= 6; seed++)
		{
			var types = Make(new LandRecipe(seed) { Water = water, High = 15 }, MapSpaces.Square, 50, 40).Places.Values.CountBy(type => type).ToDictionary();
			await Assert.That(types.GetValueOrDefault("water") / 20d).IsBetween(water - 6, water + 6);
			await Assert.That(types.GetValueOrDefault("mountain") / 20d).IsBetween(8, 16);
		}
	}

	[Test]
	[Arguments(LandShapes.Island)]
	[Arguments(LandShapes.Islands)]
	public async Task AnIslandHasSeaAtEveryEdge(string shape)
	{
		for (var seed = 1; seed <= 6; seed++)
		{
			var land = Make(new LandRecipe(seed) { Shape = shape }, MapSpaces.Square, 40, 30).Places;
			await Assert.That(land.Where(place => place.Key.X is 0 or 39 || place.Key.Y is 0 or 29).Count(place => place.Value is not ("water" or "river"))).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	public async Task EveryPartOfACaveCanBeReachedOnFoot(string space)
	{
		for (var seed = 1; seed <= 12; seed++)
		{
			var land = Make(new LandRecipe(seed) { Kind = LandKinds.Cave, High = 40 + seed * 2, Water = 12, Woods = 30 }, space, 40, 30).Places;
			var floor = land.Where(place => place.Value is not ("rock" or "water")).Select(place => place.Key).ToList();
			await Assert.That(Reached(space, land, floor[0], type => type is not ("rock" or "water")).Count).IsEqualTo(floor.Count);
		}
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task RiversEndInOtherWaterOrAtTheEdge(string space)
	{
		for (var seed = 1; seed <= 8; seed++)
		{
			var land = Make(new LandRecipe(seed) { Shape = LandShapes.Inland, Water = 8, Rivers = 60 }, space, 40, 30).Places;
			var rivers = land.Where(place => place.Value == "river").Select(place => place.Key).ToList();
			await Assert.That(rivers.Count).IsGreaterThan(10);
			foreach (var at in rivers)
				await Assert.That(Reached(space, land, at, type => type is "river" or "road").Any(river => Beside(space, river).Any(to => !land.TryGetValue(to, out var type) || type == "water"))).IsTrue();
		}
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	public async Task RoadsConnectTheVillages(string space)
	{
		for (var seed = 1; seed <= 8; seed++)
		{
			var recipe = new LandRecipe(seed) { Shape = LandShapes.Inland, Water = 0, Rivers = 40, Towns = 5 };
			var made = Make(recipe, space, 45, 35);
			await Assert.That(made.Towns.Count).IsEqualTo(5);
			var reached = Reached(space, made.Places, made.Towns[0], type => type is "road" or "village");
			await Assert.That(made.Towns.All(reached.Contains)).IsTrue();
		}
	}

	[Test]
	public async Task ARoadAndARiverThroughAnAreaAreConnectedAgain()
	{
		// A road from west to east and a river from north to south, with grass round them.
		var stored = LandMaker.Box(MapSpaces.Square, 0, 0, 40, 40).ToDictionary(place => place, place => place.Y == 14 ? "road" : place.X == 21 ? "river" : "grass");
		var area = LandMaker.Box(MapSpaces.Square, 10, 8, 22, 22).ToList();
		for (var seed = 1; seed <= 12; seed++)
		{
			var recipe = new LandRecipe(seed) { Shape = LandShapes.Inland, Water = 5, Towns = 1 };
			var made = LandMaker.Make(recipe, Types(recipe, stored.Values), MapSpaces.Square, area, stored);
			await Assert.That(made.Places.Keys.ToHashSet().SetEquals(area)).IsTrue();
			var land = stored.ToDictionary();
			foreach (var (at, type) in made.Places) land[at] = type;
			await Assert.That(Reached(MapSpaces.Square, land, (0, 14), type => type is "road" or "village").Contains((39, 14))).IsTrue();
			await Assert.That(Reached(MapSpaces.Square, land, (21, 39), type => type is "river" or "water" or "road").Any(at => at == (21, 0) || made.Places.GetValueOrDefault(at) == "water")).IsTrue();
		}
	}

	[Test]
	public async Task AnAreaMatchesTheLandAroundIt()
	{
		// Sea to the west, woods to the east.
		var stored = LandMaker.Box(MapSpaces.Square, 0, 0, 40, 30).ToDictionary(place => place, place => place.X < 20 ? "water" : "forest");
		var area = LandMaker.Box(MapSpaces.Square, 8, 6, 24, 18).ToList();
		var (sea, woods, edges) = (0, 0, 0);
		for (var seed = 1; seed <= 10; seed++)
		{
			var recipe = new LandRecipe(seed) { Shape = LandShapes.Inland, Towns = 0 };
			var made = LandMaker.Make(recipe, Types(recipe, stored.Values), MapSpaces.Square, area, stored).Places;
			edges += 18;
			sea += Enumerable.Range(6, 18).Count(y => made[(8, y)] == "water");
			woods += Enumerable.Range(6, 18).Count(y => made[(31, y)] == "forest");
		}

		await Assert.That(sea).IsGreaterThan(edges * 9 / 10);
		await Assert.That(woods).IsGreaterThan(edges * 7 / 10);
	}

	[Test]
	public async Task LandCanBeMadeOnVerySmallAndNarrowAreas()
	{
		foreach (var kind in LandKinds.All)
			foreach (var shape in LandShapes.All)
				foreach (var space in (string[])[MapSpaces.Square, MapSpaces.Hex])
				{
					var recipe = new LandRecipe(3) { Kind = kind, Shape = shape };
					List<(int X, int Y)>[] areas = [[(5, 5)], [(0, 0), (9, 9)], [(-3, 0), (-2, 0), (-1, 0)], [.. LandMaker.Box(space, -4, -4, 9, 9).Where(place => (place.X + place.Y) % 5 != 0)]];
					foreach (var area in areas)
						await Assert.That(LandMaker.Make(recipe, Types(recipe), space, area, Nothing).Places.Count).IsEqualTo(area.Count);
				}
	}

	[Test]
	[Arguments(MapSpaces.Hex, LandMaker.MostPlaces, 1)]
	[Arguments(MapSpaces.PointyHex, 1, LandMaker.MostPlaces)]
	public async Task ALongHexAreaNeedsNoMoreMemoryThanItsPlacesDo(string space, int width, int height)
	{
		var recipe = new LandRecipe(3) { Towns = 0 };
		var area = LandMaker.Box(space, 0, 0, width, height).ToArray();
		var before = GC.GetAllocatedBytesForCurrentThread();
		var made = LandMaker.Make(recipe, Types(recipe), space, area, Nothing);
		var used = GC.GetAllocatedBytesForCurrentThread() - before;

		await Assert.That(made.Places.Count).IsEqualTo(LandMaker.MostPlaces);
		await Assert.That(used).IsLessThan(1L << 30).Because("the rectangle of x and y around this area has 134 million places");
	}

	[Test]
	public async Task TerrainTypesOfTheMapAreUsedBeforeThoseOfItsTileSet()
	{
		var recipe = new LandRecipe(1);
		var types = new LandTypes(recipe, new HashSet<string> { "sea", "woods", "lava" }, new HashSet<string> { "sea", "water", "grass", "woods", "forest", "swamp" });
		await Assert.That(types[LandRole.Water]).IsEqualTo("sea");
		await Assert.That(types[LandRole.Woods]).IsEqualTo("woods");
		await Assert.That(types[LandRole.Grass]).IsEqualTo("grass");
		await Assert.That(types[LandRole.Marsh]).IsEqualTo("swamp");
		await Assert.That(types[LandRole.Road]).IsNull();
		await Assert.That(types.RoleOf("lava")).IsNull();
		await Assert.That(types.Missing.Count).IsEqualTo(0);
		await Assert.That(new LandTypes(recipe, new HashSet<string>(), new HashSet<string> { "rock" }).Missing.Count).IsEqualTo(2);

		var own = new LandTypes(recipe with { Types = new Dictionary<LandRole, string> { [LandRole.Woods] = "jungle", [LandRole.Village] = "" } }, new HashSet<string>(), null);
		await Assert.That(own[LandRole.Woods]).IsEqualTo("jungle");
		await Assert.That(own[LandRole.Village]).IsNull();
	}

	[Test]
	public async Task SettingsAreTheSameAfterWritingAndReading()
	{
		var recipe = new LandRecipe(77) { Kind = LandKinds.Cave, Shape = LandShapes.Coast, Water = 5, Towns = 0, Roads = false, Types = new Dictionary<LandRole, string> { [LandRole.Pool] = "lava" } };
		await Assert.That(recipe.Write()).IsEqualTo("""{"seed":77,"kind":"cave","shape":"coast","water":5,"towns":0,"roads":false,"types":{"pool":"lava"}}""");
		await Assert.That(LandRecipe.Read(recipe.Write()).Expect<LandRecipe>().Write()).IsEqualTo(recipe.Write());
	}

	[Test]
	[Arguments("""{"seed":-1}""")]
	[Arguments("""{"seed":1,"water":101}""")]
	[Arguments("""{"seed":1,"shape":"round"}""")]
	[Arguments("""{"seed":1,"sea":4}""")]
	[Arguments("""{"seed":1,"types":{"woods":"two words"}}""")]
	[Arguments("""{"seed":1,"types":{"1":"grass"}}""")]
	[Arguments("""{"seed":1,"roads":"no"}""")]
	[Arguments("41")]
	public async Task WrongSettingsAreRefused(string text) => await Assert.That(LandRecipe.Read(text) is Error<string>).IsTrue();
}
