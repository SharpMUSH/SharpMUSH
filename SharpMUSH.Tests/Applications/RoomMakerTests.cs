using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>Tests that made towns and buildings are the same for the same seed, hang together, and leave the rooms on the map alone.</summary>
public class RoomMakerTests
{
	private static readonly Dictionary<(int X, int Y, int Level), RoomThere> Nothing = [];

	private static LandArea Area(int width, int height, int x = 0, int y = 0) => new(MapSpaces.Square, x, y, width, height);

	private static MadeRooms Make(RoomRecipe recipe, LandArea area, IReadOnlyDictionary<(int X, int Y, int Level), RoomThere>? there = null) =>
		RoomMaker.Make(recipe, area, 0, there ?? Nothing);

	private static IEnumerable<(int X, int Y, int Level)> Cells(MadeRoom room) =>
		from x in Enumerable.Range(room.X, room.Width) from y in Enumerable.Range(room.Y, room.Height) select (x, y, room.Level);

	/// <summary>Everything that has to be true of whatever is made.</summary>
	private static async Task Check(MadeRooms made, LandArea area, string what)
	{
		var cells = made.Rooms.SelectMany(Cells).ToList();
		await Assert.That(cells.Distinct().Count()).IsEqualTo(cells.Count).Because($"{what}: no two rooms are on one cell");
		await Assert.That(cells.All(cell => cell.X >= area.X && cell.X < area.X + area.Width && cell.Y >= area.Y && cell.Y < area.Y + area.Height)).IsTrue().Because($"{what}: every room is inside the area");
		await Assert.That(Enumerable.Range(1, Math.Max(0, made.Rooms.Count - 1)).All(room => made.Ways.Any(way => way.To == room && way.From < room || way.From == room && way.To < room)))
			.IsTrue().Because($"{what}: every room but the first is joined to an earlier one");
		var badWays = made.Ways.Where(way =>
		{
			var to = Cells(made.Rooms[way.To]).ToHashSet();
			return !Cells(made.Rooms[way.From]).Any(cell => to.Contains((cell.X + way.East, cell.Y + way.North, cell.Level + way.Up)));
		}).ToList();
		await Assert.That(badWays).IsEmpty().Because($"{what}: an exit leads the way it says");
	}

	private static IEnumerable<RoomRecipe> Recipes(int seed) =>
	[
		.. TownShapes.All.Select(shape => new RoomRecipe(seed) { Shape = shape, Buildings = RoomMaker.TownBuildings, Shops = 5, Homes = 60 }),
		.. TownShapes.All.Select(shape => new RoomRecipe(seed) { Shape = shape, Buildings = RoomMaker.TownBuildings, Shops = 5, Homes = 60, Walls = true, Avenues = true, Alleys = true }),
		.. TownKinds.All.Select(kind => kind.Set(new(seed))),
		.. RoomMaker.BuildingTypes.Select(type => new RoomRecipe(seed) { Kind = RoomKinds.Building, Building = type, Floors = 1 + seed % 3, Cellar = seed % 3 < 2 }),
	];

	[Test]
	public async Task EveryTownAndBuildingHangsTogetherAndIsTheSameForTheSameSeed()
	{
		foreach (var seed in Enumerable.Range(1, 12))
			foreach (var recipe in Recipes(seed))
				foreach (var area in new[] { Area(3, 3, -7, 4), Area(5, 4), Area(9, 7, -3, -3), Area(12, 5), Area(8, 8) })
				{
					var what = $"{recipe.Kind} {recipe.Shape} {recipe.Building}, seed {seed}, {area.Width} by {area.Height}";
					var made = Make(recipe, area);
					if (RoomMaker.Problem(recipe, area) is not null) continue;
					await Assert.That(made.Rooms.Count).IsGreaterThan(0).Because(what);
					await Check(made, area, what);
					var again = Make(recipe, area);
					await Assert.That(again.Rooms.SequenceEqual(made.Rooms) && again.Ways.SequenceEqual(made.Ways)).IsTrue().Because(what);
				}
	}

	[Test]
	public async Task AnotherSeedMakesAnotherTown()
	{
		var towns = Enumerable.Range(1, 10).Select(seed => string.Join('|', Make(new(seed), Area(12, 10)).Rooms)).Distinct();
		await Assert.That(towns.Count()).IsGreaterThan(8);
	}

	[Test]
	[Arguments(TownShapes.Crossroads)]
	[Arguments(TownShapes.Grid)]
	[Arguments(TownShapes.Winding)]
	[Arguments(TownShapes.Ring)]
	public async Task ATownHasOneOfEachBuildingChosenItsShopsAndHomes(string shape)
	{
		var recipe = new RoomRecipe(7) { Shape = shape, Buildings = ["hall", "inn", "smithy", "tower"], Shops = 3 };
		var few = Make(recipe with { Homes = 10 }, Area(12, 10)).Rooms.CountBy(room => room.Type).ToDictionary();
		var many = Make(recipe with { Homes = 90 }, Area(12, 10)).Rooms.CountBy(room => room.Type).ToDictionary();

		foreach (var building in recipe.Buildings) await Assert.That(few[building]).IsEqualTo(1).Because(building);
		await Assert.That(few["shop"]).IsEqualTo(3);
		await Assert.That(many["home"]).IsGreaterThan(few["home"] * 3);
	}

	[Test]
	public async Task BuildingsOfATownAreJoinedToTheStreetOnly()
	{
		var made = Make(new(3) { Shape = TownShapes.Grid, Homes = 80 }, Area(12, 10));
		var inner = made.Ways.Where(way => made.Rooms[way.From].Part == MadeRoomPart.Room && made.Rooms[way.To].Part == MadeRoomPart.Room);
		await Assert.That(inner).IsEmpty();
	}

	[Test]
	public async Task AHarbourIsPlacedBesideWater()
	{
		var water = Enumerable.Range(-1, 12).ToDictionary(y => (9, y, 0), _ => new RoomThere(true, false, true));
		var harbour = Make(new(5) { Buildings = ["hall", "inn", "harbour"] }, Area(9, 9), water).Rooms.Single(room => room.Type == "harbour");
		await Assert.That(harbour.X).IsEqualTo(8);
	}

	[Test]
	public async Task RoomsThatAreThereStayAndTheTownIsJoinedToThem()
	{
		// A street runs through the west of the area, and a locked room is in its middle.
		var there = Enumerable.Range(-1, 11).ToDictionary(y => (2, y, 0), _ => new RoomThere(true, true, false));
		there[(5, 5, 0)] = new(false, false, false);
		foreach (var recipe in Enumerable.Range(1, 12).SelectMany(Recipes))
		{
			var made = Make(recipe with { Floors = 1 }, Area(9, 9), there);
			await Check(made, Area(9, 9), $"{recipe.Kind} {recipe.Shape}{recipe.Seed}");
			await Assert.That(made.Rooms.SelectMany(Cells).Any(there.ContainsKey)).IsFalse();
			if (made.Rooms.Count == 0) continue;
			await Assert.That(made.Joins.Count).IsGreaterThan(0).Because($"{recipe.Kind} {recipe.Shape} {recipe.Building}, seed {recipe.Seed}");
			await Assert.That(made.Joins[0].Room).IsEqualTo(0);
			await Assert.That(made.Joins.All(join => there[(join.X, join.Y, 0)].Joinable)).IsTrue();
		}
	}

	[Test]
	public async Task AMainStreetGoesOnFromTheStreetOutside()
	{
		var made = Make(new(9), Area(9, 9), new Dictionary<(int, int, int), RoomThere> { [(-1, 3, 0)] = new(true, true, false) });
		await Assert.That(made.Joins).HasSingleItem();
		await Assert.That(made.Rooms.Where(room => room.Part is MadeRoomPart.Street or MadeRoomPart.Square && room.Y == 3).Count()).IsEqualTo(9);
	}

	private static RoomRecipe Walled(int seed, string shape) => new(seed) { Shape = shape, Homes = 40, Walls = true, Avenues = true, Alleys = true };

	/// <summary>Exits lead from the gates to one street each and to nothing but that, so that every other room is inside the wall.</summary>
	[Test]
	public async Task ATownWithWallsHasAGateAtTheEndOfEachMainStreet()
	{
		foreach (var recipe in TownShapes.All.SelectMany(shape => Enumerable.Range(1, 60).Select(seed => Walled(seed, shape))))
			foreach (var area in new[] { Area(5, 5), Area(9, 9), Area(13, 8) })
			{
				var (made, what) = (Make(recipe, area), $"{recipe.Shape}, seed {recipe.Seed}, {area.Width} by {area.Height}");
				var gates = made.Rooms.Index().Where(room => room.Item.Part == MadeRoomPart.Gate).ToList();
				await Assert.That(gates.Count).IsBetween(2, 4).Because(what);
				foreach (var (at, gate) in gates)
				{
					var ways = made.Ways.Where(way => way.From == at || way.To == at).ToList();
					await Assert.That(ways.Count).IsEqualTo(1).Because(what);
					var way = ways[0];
					await Assert.That(made.Rooms[way.From == at ? way.To : way.From].Part).IsEqualTo(MadeRoomPart.Street).Or.IsEqualTo(MadeRoomPart.Square).Because(what);
					await Assert.That(gate.Side).IsEqualTo(way.To == at ? (way.East, way.North) : (-way.East, -way.North)).Because(what);
					await Assert.That(way.Street).IsEqualTo("avenue").Because(what);
				}

				await Assert.That(made.Rooms.Where(room => room.Part != MadeRoomPart.Gate).All(room => room.X > area.X && room.Y > area.Y && room.X < area.X + area.Width - 1 && room.Y < area.Y + area.Height - 1))
					.IsTrue().Because($"{what}: the wall has space inside the area");
			}
	}

	[Test]
	public async Task ATownWithWallsIsJoinedToTheMapAtItsGates()
	{
		foreach (var recipe in TownShapes.All.SelectMany(shape => Enumerable.Range(1, 60).Select(seed => Walled(seed, shape))))
		{
			// A road past the west side, and a house in the way inside the area.
			var there = Enumerable.Range(-3, 15).ToDictionary(y => (-1, y, 0), _ => new RoomThere(true, true, false));
			there[(6, 6, 0)] = new(true, false, false);
			var made = Make(recipe, Area(9, 9), there);
			await Assert.That(made.Joins.Count).IsGreaterThan(0).Because($"{recipe.Shape}, seed {recipe.Seed}");
			await Assert.That(made.Joins.All(join => made.Rooms[join.Room].Part == MadeRoomPart.Gate)).IsTrue().Because($"{recipe.Shape}, seed {recipe.Seed}");
		}
	}

	/// <summary>
	/// Whatever is there already, in the area or beside it, only gates and harbours stand in the place of the wall, each gate has one street, and
	/// exits lead out of the town at gates only, none of them to water.
	/// </summary>
	[Test]
	public async Task AWallIsOpenOnlyAtGatesWhateverIsThereAlready()
	{
		var joined = 0;
		foreach (var seed in Enumerable.Range(1, 1500))
		{
			var (random, area) = (new Random(seed), seed % 3 == 0 ? Area(5, 5) : Area(9, 8));
			var there = new Dictionary<(int X, int Y, int Level), RoomThere>();
			for (var count = random.Next(1, 7); count > 0; count--)
				there[(random.Next(-1, area.Width + 1), random.Next(-1, area.Height + 1), 0)] = random.Next(4) switch
				{
					0 => new(true, false, true),
					1 => new(false, false, false),
					2 => new(true, true, false),
					_ => new(true, false, false),
				};
			var recipe = Walled(seed, TownShapes.All[seed % TownShapes.All.Count]);
			var (made, what) = (Make(recipe, area, there), $"{recipe.Shape}, seed {seed}");
			await Check(made, area, what);
			foreach (var (at, room) in made.Rooms.Index())
			{
				var gate = room.Part == MadeRoomPart.Gate;
				if (gate) await Assert.That(made.Ways.Count(way => way.From == at || way.To == at)).IsEqualTo(1).Because(what);
				if (gate || Beside(room).Any(to => there.GetValueOrDefault(to).Water)) continue;
				await Assert.That(room.X > 0 && room.Y > 0 && room.X < area.Width - 1 && room.Y < area.Height - 1).IsTrue().Because($"{what}: {room.X},{room.Y} is not in the wall");
			}

			foreach (var join in made.Joins)
			{
				await Assert.That(made.Rooms[join.Room].Part).IsEqualTo(MadeRoomPart.Gate).Because(what);
				await Assert.That(there[(join.X, join.Y, 0)].Water).IsFalse().Because(what);
			}

			joined += made.Joins.Count > 0 ? 1 : 0;
		}

		await Assert.That(joined).IsGreaterThan(900);

		static IEnumerable<(int, int, int)> Beside(MadeRoom room) => [(room.X - 1, room.Y, 0), (room.X + 1, room.Y, 0), (room.X, room.Y - 1, 0), (room.X, room.Y + 1, 0)];
	}

	/// <summary>A main street that ends at water inside the area has no gate there, also when exits may be made in the water.</summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AMainStreetToWaterHasNoGate(bool joinable)
	{
		foreach (var seed in Enumerable.Range(1, 30))
		{
			var water = (from x in Enumerable.Range(5, 4) from y in Enumerable.Range(0, 9) select (x, y, 0)).ToDictionary(at => at, _ => new RoomThere(joinable, false, true));
			var made = Make(Walled(seed, TownShapes.Crossroads), Area(9, 9), water);
			await Assert.That(made.Rooms.Where(room => room.Part == MadeRoomPart.Gate).Any(room => room.Side == (1, 0))).IsFalse().Because($"seed {seed}");
			await Assert.That(made.Joins).IsEmpty();
		}
	}

	[Test]
	public async Task AHarbourOfATownWithWallsIsInItsWallBesideTheWater()
	{
		var water = Enumerable.Range(0, 9).ToDictionary(y => (9, y, 0), _ => new RoomThere(false, false, true));
		foreach (var seed in Enumerable.Range(1, 30))
			await Assert.That(Make(Walled(seed, TownShapes.Crossroads) with { Buildings = ["harbour"] }, Area(9, 9), water).Rooms.Single(room => room.Type == "harbour").X).IsEqualTo(8);
	}

	/// <summary>An alley ends between the buildings: without the alleys, the streets still hang together and lead to every gate.</summary>
	[Test]
	public async Task OnlySideStreetsThatEndAreAlleys()
	{
		var found = 0;
		foreach (var recipe in TownShapes.All.SelectMany(shape => Enumerable.Range(1, 40).Select(seed => Walled(seed, shape))))
		{
			var made = Make(recipe, Area(12, 10));
			var streets = made.Rooms.Index().Where(room => room.Item.Part != MadeRoomPart.Room).Select(room => room.Index).ToHashSet();
			var ways = made.Ways.Where(way => streets.Contains(way.From) && streets.Contains(way.To)).ToList();
			found += ways.Count(way => way.Street == "alley");
			foreach (var alley in ways.Where(way => way.Street == "alley")) await Assert.That(Reached(ways.Where(way => way != alley), alley.From).Contains(alley.To)).IsFalse();
			await Assert.That(ways.Any(way => way.Street == "avenue")).IsTrue();
			await Assert.That(Make(recipe with { Avenues = false, Alleys = false }, Area(12, 10)).Ways.All(way => way.Street is null)).IsTrue();
		}

		await Assert.That(found).IsGreaterThan(100);

		static HashSet<int> Reached(IEnumerable<MadeWay> ways, int from)
		{
			var beside = ways.SelectMany(way => new[] { (way.From, way.To), (From: way.To, To: way.From) }).ToLookup(way => way.From, way => way.To);
			var reached = new HashSet<int> { from };
			for (var next = new Queue<int>(reached); next.TryDequeue(out var at);)
				foreach (var to in beside[at].Where(reached.Add)) next.Enqueue(to);
			return reached;
		}
	}

	[Test]
	public async Task EveryFloorIsReachedByStairsInOnePlace()
	{
		var made = Make(new(4) { Kind = RoomKinds.Building, Building = "inn", Floors = 3, Cellar = true }, Area(6, 5));
		await Assert.That(made.Rooms.Select(room => room.Level).Distinct().Order()).IsEquivalentTo([-1, 0, 1, 2]);
		var up = made.Ways.Where(way => way.Up != 0).ToList();
		await Assert.That(up.Count).IsEqualTo(3);
		await Assert.That(up.SelectMany(way => new[] { made.Rooms[way.From], made.Rooms[way.To] }).Select(room => (room.X, room.Y, room.Part)).Distinct().Count()).IsEqualTo(1);
		await Assert.That(made.Rooms.Where(room => room.Type == "cellar").All(room => room.Level == -1)).IsTrue();
	}

	[Test]
	public async Task TheMainRoomIsLargerOnlyWhenLargeRoomsAreAllowed()
	{
		var recipe = new RoomRecipe(2) { Kind = RoomKinds.Building, Building = "castle" };
		await Assert.That(Make(recipe, Area(9, 8)).Rooms.Any(room => room.Width * room.Height > 1)).IsTrue();
		await Assert.That(Make(recipe with { LargeRooms = false }, Area(9, 8)).Rooms.All(room => room.Width * room.Height == 1)).IsTrue();
	}

	[Test]
	public async Task AreasThatCannotBeUsedSayWhy()
	{
		var building = new RoomRecipe(1) { Kind = RoomKinds.Building };
		await Assert.That(RoomMaker.Problem(new(1), Area(17, 16))).IsEqualTo(RoomAreaProblem.TooLarge);
		await Assert.That(RoomMaker.Problem(new(1), Area(33, 3))).IsEqualTo(RoomAreaProblem.TooLarge);
		await Assert.That(RoomMaker.Problem(new(1), Area(2, 9))).IsEqualTo(RoomAreaProblem.TooSmall);
		await Assert.That(RoomMaker.Problem(building with { Floors = 3 }, Area(9, 8))).IsEqualTo(RoomAreaProblem.TooManyRooms);
		await Assert.That(RoomMaker.Problem(building with { Floors = 2 }, Area(10, 10))).IsNull();
		await Assert.That(RoomMaker.Problem(building with { Floors = 2, Cellar = true }, Area(10, 10))).IsEqualTo(RoomAreaProblem.TooManyRooms).Because("the cellar is a floor as well");
		await Assert.That(RoomMaker.Problem(building with { Floors = 0 }, Area(16, 16))).IsEqualTo(RoomAreaProblem.TooManyRooms).Because("the ground floor is always made");
		await Assert.That(RoomMaker.Problem(building, Area(1, 1))).IsNull();
		await Assert.That(Make(new(1), Area(17, 16)).Rooms).IsEmpty();
	}

	[Test]
	public async Task NoTownHasMoreRoomsThanMayBeMadeAtOnce()
	{
		foreach (var shape in TownShapes.All)
			await Assert.That(Make(new(6) { Shape = shape, Homes = 100, Shops = 12 }, Area(16, 16)).Rooms.Count).IsLessThanOrEqualTo(RoomMaker.MostRooms);
	}

	/// <summary>The average number of streets and plots between two kinds of building, over many towns.</summary>
	private static double Apart(RoomRecipe recipe, string one, string other) => Enumerable.Range(1, 40).Select(seed => Make(recipe with { Seed = seed }, Area(14, 12)).Rooms)
		.Average(rooms => (from a in rooms from b in rooms where a.Type == one && b.Type == other && a != b select Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y)).DefaultIfEmpty().Min());

	[Test]
	public async Task BuildingsStandNearThoseTheyWantAndFarFromThoseTheyAvoid()
	{
		var recipe = new RoomRecipe(1) { Buildings = ["hospital", "factory", "warehouse", "office", "office"], Shops = 0, Homes = 40 };

		await Assert.That(Apart(recipe, "factory", "warehouse")).IsLessThan(4);
		await Assert.That(Apart(recipe, "office", "office")).IsLessThan(4);
		await Assert.That(Apart(recipe, "hospital", "factory")).IsGreaterThan(6);
	}

	[Test]
	public async Task ABuildingListedTwiceIsBuiltTwiceAndAnyTypeCanBeBuilt()
	{
		var made = Make(new(3) { Buildings = ["inn", "inn", "oracle"], Centre = "fountain", Dwelling = "apartments" }, Area(10, 9));
		await Assert.That(made.Rooms.Count(room => room.Type == "inn")).IsEqualTo(2);
		await Assert.That(made.Rooms.Count(room => room.Type == "oracle")).IsEqualTo(1);
		await Assert.That(made.Rooms.Any(room => room.Type == "apartments")).IsTrue();
		await Assert.That(made.Rooms.Where(room => room.Landmark is not null).Select(room => $"{room.Part} {room.Landmark}")).IsEquivalentTo(["Square fountain"]);
	}

	[Test]
	public async Task NoStreetGoesOnPastItsLastBuilding()
	{
		foreach (var recipe in TownShapes.All.SelectMany(shape => Enumerable.Range(1, 10).Select(seed => new RoomRecipe(seed) { Shape = shape, Homes = 10 })))
		{
			var made = Make(recipe, Area(12, 10));
			var beside = made.Ways.SelectMany(way => new[] { (way.From, way.To), (From: way.To, To: way.From) }).ToLookup(way => way.From, way => way.To);
			bool Built(int street) => made.Rooms[street].Part == MadeRoomPart.Square || beside[street].Any(room => made.Rooms[room].Part == MadeRoomPart.Room);
			var ends = made.Rooms.Index().Where(room => room.Item.Part == MadeRoomPart.Street && beside[room.Index].Count() == 1).Select(room => room.Index);
			await Assert.That(ends.All(end => Built(end) || Built(beside[end].Single()))).IsTrue().Because($"a street goes on for one room at most after its last building; {recipe.Shape}, seed {recipe.Seed}");
		}
	}

	[Test]
	[Arguments("Fantasy Medieval", "market")]
	[Arguments("Science Fiction|Cyberpunk", "neon")]
	[Arguments("Science Fiction|Horror|Post-Apocalyptic", "wasteland")]
	[Arguments("Science Fiction|Star Wars|Cyberpunk", "colony")]
	[Arguments("Modern|Crime", "modern")]
	[Arguments("", "market")]
	public async Task TheKindOfTownFitsTheTileSet(string genres, string kind) => await Assert.That(TownKinds.For(genres.Split('|')).Id).IsEqualTo(kind);

	[Test]
	public async Task TypesAreNamesEveryTileSetKnows()
	{
		var types = Enumerable.Range(1, 8).SelectMany(Recipes).SelectMany(recipe => Make(recipe, Area(9, 8)).Rooms).Where(room => room.Part != MadeRoomPart.Gate).Select(room => room.Type).Distinct();
		await Assert.That(types.Where(type => StandardTypes.Of(type) is null)).IsEmpty();
		await Assert.That(TownKinds.All.SelectMany(kind => kind.Buildings.Append(kind.Dwelling)).Where(type => StandardTypes.Of(type) is null)).IsEmpty();
	}
}
