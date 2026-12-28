using System.Globalization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.Packages;

/// <summary>How a map of rooms is laid out as places for a tile set: a town with streets, or a building with corridors.</summary>
public class RoomPlanTests
{
	private const int Cell = TileRoomsSpec.Spacing;

	private static readonly IReadOnlyDictionary<string, string> NoLegend = new Dictionary<string, string>();

	/// <summary>A room for each entry, at its cell and level, with its terrain type; exits run both ways between those <paramref name="ways"/> pairs up.</summary>
	private static MapDto Map((int X, int Y, int Z, string? Type)[] rooms, params (int From, int To)[] ways)
	{
		return new(
			new("#1:1", "Bellhaven", MapKinds.Coordinates, null), null,
			[.. rooms.Select((room, at) => new MapRoomDto(Id(at), $"Room {at}", [room.X, room.Y, room.Z], null) { Environment = room.Type })],
			[.. ways.SelectMany((way, at) => new[] { Exit(at * 2, way.From, way.To), Exit(at * 2 + 1, way.To, way.From) })], null, false);

		MapExitDto Exit(int at, int from, int to) => new($"#{500 + at}:1", Direction(rooms[from], rooms[to]), [], Id(from), Id(to), null);
	}

	private static string Direction((int X, int Y, int Z, string? Type) from, (int X, int Y, int Z, string? Type) to) =>
		to.Z != from.Z ? to.Z > from.Z ? "up" : "down"
		: (to.Y > from.Y ? "north" : to.Y < from.Y ? "south" : "") + (to.X > from.X ? "east" : to.X < from.X ? "west" : "");

	private static string Id(int at) => $"#{10 + at}:1";

	private static async Task<TileSet> SetAsync(bool indoors = false) => await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors));

	private static RoomPlan Plan(TileSet set, MapDto map, int level = 0, int seed = 0) => new(map, level, set, "small-land/land", NoLegend, seed);

	private static List<MapCellDto> Places(RoomPlan plan) =>
		[.. from y in Enumerable.Range(plan.Box.Bottom, plan.Box.Top - plan.Box.Bottom + 1)
			from x in Enumerable.Range(plan.Box.Left, plan.Box.Right - plan.Box.Left + 1)
			let place = plan.At(x, y)
			where place is not null
			select place];

	/// <summary>The terrain types that a plan of a small town uses and <paramref name="set"/> does not draw.</summary>
	internal static List<string> Undrawn(TileSet set)
	{
		var types = set.Spec.Grounds.SelectMany(ground => ground.Types.Take(1)).Append(null).ToList();
		var rooms = types.Select((type, at) => (at % 6, at / 6, 0, type)).ToArray();
		var map = Map(rooms, [.. Enumerable.Range(0, rooms.Length - 1).Where(at => at % 6 < 5).Select(at => (at, at + 1))]);
		return [.. Places(Plan(set, map)).Where(place => set.Code(place.Type) < 0).Select(place => place.Type).Distinct()];
	}

	/// <summary>The standard landmarks that <paramref name="set"/> draws without the forest their room is in, in a set of streets.</summary>
	internal static List<string> Misplaced(TileSet set)
	{
		if (set.Spec.Rooms is null or { Indoors: true }) return [];
		// The room's own place may hold the landmark.
		var plain = Forest(null) - 1;
		return [.. StandardTypes.All.Where(type => type.Landmark).Select(type => type.Name).Where(name => Forest(name) < plain)];

		int Forest(string? landmark)
		{
			var map = Map([(0, 0, 0, "forest")]);
			return Places(Plan(set, map with { Rooms = [map.Rooms[0] with { Landmark = landmark }] })).Count(place => set.Code(place.Type) == set.Code("forest"));
		}
	}

	[Test]
	public async Task AnExitIsAStreetBetweenTheTwoRooms()
	{
		var plan = Plan(await SetAsync(), Map([(0, 0, 0, null), (1, 0, 0, null), (2, 1, 0, null)], (0, 1), (1, 2)));

		foreach (var (x, y) in new[] { (0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 1), (6, 2), (7, 3), (8, 4) })
			await Assert.That(plan.At(x, y)?.Type).IsEqualTo("road").Because($"{x},{y} is on a street");
		await Assert.That(plan.At(1, 1)?.Type).IsEqualTo("mountain").Because("the land beside a street in the town is the town's");
		await Assert.That((plan.At(0, 0)?.Id, plan.At(Cell, 0)?.Id, plan.At(1, 0)?.Id)).IsEqualTo((Id(0), Id(1), null));
		await Assert.That(plan.Box).IsEqualTo((-TileRoomsSpec.Beyond, -TileRoomsSpec.Beyond, 2 * Cell + TileRoomsSpec.Beyond, Cell + TileRoomsSpec.Beyond));
		await Assert.That(plan.At(plan.Box.Left, plan.Box.Bottom)?.Type).IsNotEqualTo("mountain").Because("the town ends before the edge of the picture");
	}

	[Test]
	public async Task TheExitBackIsTheSameStreet()
	{
		var plan = Plan(await SetAsync(), Map([(0, 0, 0, null), (1, 2, 0, null)], (0, 1)));

		await Assert.That(Places(plan).Count(place => place.Type == "road")).IsEqualTo(2 * Cell + 1).Because("the two rooms are eight places apart");
	}

	[Test]
	public async Task AnExitThatDoesNotLeadTheWayItIsNamedIsNoStreet()
	{
		var map = Map([(0, 0, 0, "grass"), (2, 0, 0, "grass")], (0, 1));
		var plan = Plan(await SetAsync(), map with { Exits = [.. map.Exits.Select(exit => exit with { Name = "Out" })] });

		await Assert.That(Places(plan).Any(place => place.Type == "road")).IsFalse();
	}

	[Test]
	[Arguments("North", 2, 0)]
	[Arguments("East", 1, 1)]
	[Arguments("West", 2, 0)]
	public async Task AnExitToARoomPlacedInAnotherDirectionIsNoStreet(string name, int x, int y)
	{
		var map = Map([(0, 0, 0, "grass"), (x, y, 0, "grass")], (0, 1));
		var plan = Plan(await SetAsync(), map with { Exits = [map.Exits[0] with { Name = name }] });

		await Assert.That(Places(plan).Any(place => place.Type == "road")).IsFalse();
	}

	[Test]
	public async Task AnExitEastFromAnyRowOfATallRoomIsAStreet()
	{
		var map = Map([(0, 0, 0, null), (2, 2, 0, null)], (0, 1));
		var plan = Plan(await SetAsync(), map with { Rooms = [map.Rooms[0] with { Size = [1, 3] }, map.Rooms[1]], Exits = [map.Exits[0] with { Name = "East" }] });

		await Assert.That(plan.At(Cell, 2 * Cell)?.Type).IsEqualTo("road");
	}

	[Test]
	public async Task ABuildingStandsBesideItsRoomAndHousesFillTheStreet()
	{
		var plan = Plan(await SetAsync(), Map([(0, 0, 0, null), (1, 0, 0, "village"), (2, 0, 0, null)], (0, 1), (1, 2)));

		var standing = Places(plan).Where(place => place.Tile is not null).ToList();
		await Assert.That(standing.All(place => place.Type != "road")).IsTrue().Because("nothing is built on a street");
		await Assert.That(standing.Any(place => Math.Abs(place.X - Cell) <= 2 && Math.Abs(place.Y) <= 2)).IsTrue().Because("the building is beside its room");
		await Assert.That(standing.Count).IsGreaterThan(3).Because("houses stand along the street");
		await Assert.That(plan.At(Cell, 0)?.Type).IsEqualTo("road");
	}

	[Test]
	public async Task EveryHouseOfATownStandsOnItsPaving()
	{
		var rooms = (from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 4) select (x, y, 0, x == 3 && y == 3 ? "grass" : (string?)null)).ToArray();
		var map = Map(rooms, [.. Enumerable.Range(0, 15).Where(at => at % 4 < 3).Select(at => (at, at + 1)), .. Enumerable.Range(0, 12).Select(at => (at, at + 4))]);
		var set = await SetAsync();
		for (var seed = 1; seed <= 6; seed++)
		{
			var plan = Plan(set, map, seed: seed);
			var houses = Places(plan).Where(place => place.Tile?.Contains("house") is true).ToList();
			var astray = houses.Where(house => Enumerable.Range(0, 9).Any(at => !Paved(plan, house.X + at % 3 - 1, house.Y + at / 3 - 1))).Select(house => (house.X, house.Y)).ToList();
			await Assert.That(houses.Any(house => house.X < 0 || house.Y < 0 || house.X > 3 * Cell || house.Y > 3 * Cell)).IsTrue().Because("some houses stand outside the outer streets");
			await Assert.That(astray).IsEmpty();
			var west = Places(plan).Where(place => Paved(plan, place.X, place.Y)).GroupBy(place => place.Y).Select(row => row.Min(place => place.X)).Distinct().Count();
			await Assert.That(west).IsGreaterThan(2).Because("the town is not one rectangle");
		}

		static bool Paved(RoomPlan plan, int x, int y) => plan.At(x, y)?.Type is "mountain" or "road";
	}

	[Test]
	public async Task ThePlainHousesStandOutOfLineAndARoomsBuildingInItsPlace()
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, "village"), (2, 0, 0, null)], (0, 1), (1, 2));
		var set = await SetAsync();
		var plan = Plan(set, map);

		var standing = Places(plan).Where(place => place.Tile is not null).ToList();
		var off = standing.Select(place => plan.Off(place.X, place.Y)).ToList();
		await Assert.That(off.Count(by => by == default)).IsEqualTo(1).Because("only the room's own building is in the middle of its place");
		await Assert.That(off.Distinct().Count()).IsGreaterThan(3).Because("each house goes its own way");
		await Assert.That(off.All(by => Math.Abs(by.Across) < 0.25 && Math.Abs(by.Down) < 0.16)).IsTrue().Because("none reaches the street");
	}

	/// <summary>One two places south of a building covers most of it. One of about three tiles covers it from across the street too, where the view slants.</summary>
	[Test]
	[Arguments(44, 2)]
	[Arguments(47, 4)]
	public async Task NoTallHouseStandsInFrontOfARoomsBuilding(int height, int clear)
	{
		var tall = ("t/house.png", TileMapFixture.Png(16, height, (_, _) => TileMapFixture.House));
		var map = Map([.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 4) select (x, y, 0, (x + y) % 2 == 0 ? "village" : (string?)null)],
			[.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 3) select (y * 4 + x, y * 4 + x + 1), .. Enumerable.Range(0, 12).Select(at => (at, at + 4))]);
		var buildings = Houses(await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet().Replace("houses: [house]", "houses: []"), tall));
		var town = Houses(await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(), tall));

		await Assert.That(town.Count).IsGreaterThan(buildings.Count);
		await Assert.That(buildings.All(town.Contains)).IsTrue();
		await Assert.That(buildings.Where(at => Enumerable.Range(1, clear).Any(down => !buildings.Contains((at.X, at.Y - down)) && town.Contains((at.X, at.Y - down))))).IsEmpty();

		HashSet<(int X, int Y)> Houses(TileSet set) => [.. Places(Plan(set, map)).Where(place => place.Tile?.Contains("house") is true).Select(place => (place.X, place.Y))];
	}

	[Test]
	public async Task NoWideHouseStandsInFrontOfARoomsBuilding()
	{
		// The plain house is three places wide and nearly three tiles high. The building of a room is narrow, at a corner of its room, so the house covers it with one side.
		var yaml = TileMapFixture.RoomsSet().Replace("    ways:", "      - { id: block, types: [block], on: grass, cover: [ { file: t/block.png } ] }\n    ways:").Replace("houses: [house]", "houses: [block]");
		var map = Map([.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 4) select (x, y, 0, (x + y) % 2 == 0 ? "village" : (string?)null)],
			[.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 3) select (y * 4 + x, y * 4 + x + 1), .. Enumerable.Range(0, 12).Select(at => (at, at + 4))]);
		var places = Places(Plan(await TileMapFixture.CompiledAsync(yaml, ("t/block.png", TileMapFixture.Png(40, 44, (_, _) => TileMapFixture.House))), map));
		HashSet<(int X, int Y)> buildings = [.. places.Where(place => place.Tile?.Contains("house") is true).Select(place => (place.X, place.Y))];
		var blocks = places.Where(place => place.Tile?.Contains("block") is true).ToList();

		await Assert.That(buildings).IsNotEmpty();
		await Assert.That(blocks).IsNotEmpty();
		await Assert.That(blocks.Where(at => Enumerable.Range(-1, 3).Any(dx => buildings.Contains((at.X + dx, at.Y + 1)) || buildings.Contains((at.X + dx, at.Y + 2))))).IsEmpty();
	}

	[Test]
	public async Task ATallTowerStandsBetweenTheStreets()
	{
		// Nearly five tiles high, which is more than the three places between two streets.
		var yaml = TileMapFixture.RoomsSet().Replace("    ways:", "      - { id: tower, types: [tower], on: grass, cover: [ { file: t/tower.png } ] }\n    ways:").Replace("buildings: [", "buildings: [tower, ");
		var map = Map([.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 4) select (x, y, 0, (x, y) == (1, 1) ? "tower" : (string?)null)],
			[.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 3) select (y * 4 + x, y * 4 + x + 1), .. Enumerable.Range(0, 12).Select(at => (at, at + 4))]);
		var places = Places(Plan(await TileMapFixture.CompiledAsync(yaml, ("t/tower.png", TileMapFixture.Png(16, 79, (_, _) => TileMapFixture.House))), map));

		await Assert.That(places.Count(place => place.Tile?.Contains("tower") is true)).IsEqualTo(1);
	}

	[Test]
	public async Task HomesJoinedToATownBelongToIt()
	{
		var set = await SetAsync();
		// Homes one after another from a street into the grass, and a room of grass with a house on it at the other end.
		var map = Map([(0, 0, 0, null), (1, 0, 0, "village"), (2, 0, 0, "village"), (-1, 0, 0, "grass"), (5, 0, 0, "village")], (0, 1), (1, 2), (3, 0));
		map = map with { Rooms = [.. map.Rooms.Select(room => room.Environment == "grass" ? room with { Landmark = "village" } : room)] };
		for (var seed = 1; seed <= 6; seed++)
		{
			var plan = Plan(set, map, seed: seed);
			var houses = Places(plan).Where(place => place.Tile?.Contains("house") is true).ToList();
			await Assert.That(plan.At(2 * Cell + 1, 0)?.Type).IsEqualTo("mountain").Because("the paving goes on to the last home");
			await Assert.That(plan.At(5 * Cell + 1, 0)?.Type).IsEqualTo("grass").Because("a home away from the town stands on the open land");
			await Assert.That(houses.Count(house => house.X < 4 * Cell && plan.At(house.X, house.Y)?.Type == "grass")).IsEqualTo(1)
				.Because("only the house of the room that names its terrain stands on grass");
		}
	}

	[Test]
	public async Task ThreeHomesSideBySideAreATown()
	{
		var set = await SetAsync();
		await Assert.That(Plan(set, Map([(0, 0, 0, "village"), (1, 0, 0, "village")], (0, 1))).At(1, 1)?.Type).IsEqualTo("grass");
		await Assert.That(Plan(set, Map([(0, 0, 0, "village"), (1, 0, 0, "village"), (1, 1, 0, "village")], (0, 1), (1, 2))).At(1, 1)?.Type).IsEqualTo("mountain");
	}

	/// <summary>The land around the rooms goes by one of its ground's types, which need not be the first the set lists.</summary>
	[Test]
	public async Task TheOrderOfAGroundsTypesChangesNothing()
	{
		var map = Map([(0, 0, 0, "village"), (1, 0, 0, "village"), (2, 0, 0, "grass")], (0, 1), (1, 2));
		var (first, second) = (Places(Plan(await SetAsync(), map)),
			Places(Plan(await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet().Replace("types: [grass]", "types: [field, grass]")), map)));

		await Assert.That(first.Count(place => place.Tile is not null)).IsGreaterThan(3).Because("houses stand around the two");
		await Assert.That(second).IsEquivalentTo(first);
	}

	[Test]
	public async Task NothingIsBuiltOnWater()
	{
		var plan = Plan(await SetAsync(), Map([(0, 0, 0, "water"), (1, 0, 0, "village"), (0, 1, 0, "water"), (1, 1, 0, null)], (0, 1), (1, 3), (0, 2), (2, 3)));

		await Assert.That(Places(plan).Where(place => place.Type == "water").Any(place => place.Tile is not null)).IsFalse();
		await Assert.That(plan.At(-1, 1)?.Type).IsEqualTo("water");
	}

	[Test]
	public async Task TheSameSeedGivesTheSameTownAndAnotherSeedAnother()
	{
		var (set, map) = (await SetAsync(), Map([.. from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 5) select (x, y, 0, x == 4 ? "grass" : (string?)null)], [.. Enumerable.Range(0, 24).Where(at => at % 5 < 4).Select(at => (at, at + 1))]));

		await Assert.That(Places(Plan(set, map, seed: 3))).IsEquivalentTo(Places(Plan(set, map, seed: 3)));
		await Assert.That(Places(Plan(set, map, seed: 3)).SequenceEqual(Places(Plan(set, map, seed: 4)))).IsFalse();
		// In whatever order the rooms are listed.
		await Assert.That(Places(Plan(set, map with { Rooms = [.. map.Rooms.Reverse()], Exits = [.. map.Exits.Reverse()] }, seed: 3))).IsEquivalentTo(Places(Plan(set, map, seed: 3)));
	}

	[Test]
	public async Task ALandmarkStandsOnTheRoomsTerrain()
	{
		MapDto Town(string? terrain, string? landmark) => Map([(0, 0, 0, null), (1, 0, 0, terrain), (2, 0, 0, null)], (0, 1), (1, 2)) is var map
			? map with { Rooms = [map.Rooms[0], map.Rooms[1] with { Landmark = landmark }, map.Rooms[2]] } : null!;
		var set = await SetAsync();
		List<MapCellDto> Drawn(string? terrain, string? landmark) => Places(Plan(set, Town(terrain, landmark)));

		await Assert.That(Drawn(null, "village")).IsEquivalentTo(Drawn("village", null)).Because("without a terrain a landmark stands on the ground of its own picture");
		var (building, plain) = (Drawn("forest", "village"), Drawn("forest", null));
		await Assert.That(building.Count(place => place.Type == "forest")).IsEqualTo(plain.Count(place => place.Type == "forest")).Because("the trees stay");
		await Assert.That(building.SequenceEqual(plain)).IsFalse().Because("the building is there too");
		await Assert.That(Drawn("water", "village").Any(place => place.Tile is not null && place.Type != "water")).IsTrue().Because("a building in the water keeps some land");
		await Assert.That(Drawn("forest", "moonbase")).IsEquivalentTo(plain).Because("a landmark the set has nothing for leaves the terrain as it is");
		await Assert.That(Drawn("ooc", "village")).IsEquivalentTo(Drawn(null, "village"));
	}

	[Test]
	public async Task ABuilderTriesOutATerrainAndALandmark()
	{
		var map = Map([(0, 0, 0, "grass"), (1, 0, 0, "village")], (0, 1));
		MapDto Tried(Dictionary<string, string> rooms) => new RoomMapSource(map).Drawn(rooms).Rooms;

		var rooms = Tried(new() { [Id(0) + "/terrain"] = "Forest", [Id(0) + "/landmark"] = "Village", [Id(1) + "/terrain"] = "", [Id(1)] = "rock" }).Rooms;

		await Assert.That((rooms[0].Environment, rooms[0].Landmark, rooms[0].Tile)).IsEqualTo(("forest", "village", null));
		await Assert.That((rooms[1].Environment, rooms[1].Landmark, rooms[1].Tile)).IsEqualTo((null, null, "rock"));
	}

	[Test]
	public async Task ALandmarkIndoorsIsDrawnByItsFloor()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, kitchen]"));
		MapDto Room(string? landmark) => Map([(0, 0, 0, "grass")]) is var map ? map with { Rooms = [map.Rooms[0] with { Landmark = landmark }] } : null!;

		await Assert.That(Plan(set, Room(null)).At(0, 0)?.Type).IsEqualTo("grass");
		await Assert.That(Plan(set, Room("kitchen")).At(0, 0)?.Type).IsEqualTo("mountain").Because("the set has a floor for a kitchen");
		await Assert.That(Plan(set, Room("moonbase")).At(0, 0)?.Type).IsEqualTo("grass").Because("the set has nothing for a moonbase");
	}

	[Test]
	public async Task ARoomsOwnPictureComesBeforeItsType()
	{
		var map = Map([(0, 0, 0, "water"), (3, 0, 0, null)]);
		MapDto Drawn(string tile) => map with { Rooms = [map.Rooms[0] with { Tile = tile }, map.Rooms[1]] };
		var set = await SetAsync();

		await Assert.That(Plan(set, Drawn("grass")).At(0, 1)?.Type).IsEqualTo("grass");
		await Assert.That(Places(Plan(set, Drawn("other-set/ruins/arch"))).Count(place => place.Tile == "other-set/ruins/arch")).IsEqualTo(1);
		await Assert.That(new RoomPlan(map, 0, set, "small-land/land", new Dictionary<string, string> { ["water"] = "rock" }, 0).At(0, 1)?.Type).IsEqualTo("mountain");
		await Assert.That(Plan(set, Map([(0, 0, 0, "ooc")])).At(0, 1)?.Type).IsEqualTo("mountain").Because("a type the set does not draw is drawn as an ordinary room");
		await Assert.That(Plan(set, Map([(0, 0, 0, "swamp")])).At(0, 1)?.Type).IsEqualTo("water").Because("water is the nearest the set has to a swamp");
		await Assert.That(Plan(await SetAsync(indoors: true), Map([(0, 0, 0, "swamp")])).At(0, 0)?.Type).IsEqualTo("mountain")
			.Because("water is what this set has for walls, and a room is not drawn as wall");
	}

	[Test]
	public async Task ALevelHasItsOwnRoomsAlone()
	{
		var (set, map) = (await SetAsync(), Map([(0, 0, 0, null), (2, 0, 0, null), (0, 0, -1, null)], (0, 1), (0, 2)));

		await Assert.That(Places(Plan(set, map)).Where(place => place.Id is not null).Select(place => place.Id!).ToArray()).IsEquivalentTo([Id(0), Id(1)]);
		await Assert.That(Places(Plan(set, map, -1)).Single(place => place.Id is not null).Id).IsEqualTo(Id(2));
		await Assert.That(Plan(set, map, 7).Box).IsEqualTo((0, 0, 0, 0));
	}

	[Test]
	public async Task IndoorsARoomIsAFloorWithWallsAndACorridorIsNotCutAtACorner()
	{
		var plan = Plan(await SetAsync(indoors: true), Map([(0, 0, 0, null), (1, 1, 0, null)], (0, 1)));

		for (var y = -1; y <= 1; y++)
			for (var x = -1; x <= 1; x++) await Assert.That(plan.At(x, y)?.Type).IsEqualTo("mountain");
		await Assert.That((plan.At(-2, 0)?.Type, plan.At(0, -2)?.Type, plan.At(-3, 0)?.Type)).IsEqualTo(("water", "water", "grass"));
		var floor = Places(plan).Where(place => place.Type == "mountain").Select(place => (place.X, place.Y)).ToHashSet();
		var reached = new HashSet<(int X, int Y)> { (0, 0) };
		for (var next = new Queue<(int X, int Y)>(reached); next.TryDequeue(out var at);)
			foreach (var to in new[] { (at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1) })
				if (floor.Contains(to) && reached.Add(to)) next.Enqueue(to);
		await Assert.That(reached.Count).IsEqualTo(floor.Count).Because("every floor is reached without a step across a corner");
		await Assert.That((plan.Cleared(0, 0), plan.Cleared(1, 1), plan.Cleared(-1, 1), plan.Cleared(-3, 0))).IsEqualTo((true, true, false, false))
			.Because("the middle of a room and the way out of it are left free");
	}

	[Test]
	[Arguments(12, true)]
	[Arguments(8, false)]
	public async Task ACorridorBelowATallWallIsTwoPlacesHigh(int face, bool tall)
	{
		var set = await TileMapFixture.WalledAsync(face);
		// Two rooms side by side, one to the north of the first, and one in the garden to the east.
		var plan = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, null), (2, 0, 0, "grass")], (0, 1), (0, 2), (1, 3)));

		await Assert.That((plan.At(2, 0)?.Type, plan.At(2, 1)?.Type, plan.At(2, 2)?.Type, plan.At(2, -1)?.Type)).IsEqualTo(("mountain", tall ? "mountain" : "wall", "wall", "wall"));
		await Assert.That(plan.At(Cell + 2, 1)?.Type).IsEqualTo(tall ? "mountain" : "wall").Because("the way out to the garden is as high");
		await Assert.That((plan.At(Cell + 3, 0)?.Type, plan.At(Cell + 3, 1)?.Type)).IsEqualTo(("road", "grass")).Because("the path outside is one place high");
		await Assert.That((plan.At(1, 2)?.Type, plan.At(-1, 2)?.Type)).IsEqualTo(("wall", "wall")).Because("a corridor that runs north is one place wide");
	}

	[Test]
	public async Task RoomsOutsideTheBuildingHaveNoWallsAndAPathBetweenThem()
	{
		var plan = Plan(await SetAsync(indoors: true), Map([(0, 0, 0, null), (2, 0, 0, "grass"), (3, 0, 0, "grass")], (0, 1), (1, 2)));

		await Assert.That((plan.At(2 * Cell, 2)?.Type, plan.At(2 * Cell + 2, 1)?.Type)).IsEqualTo(("grass", "grass"));
		await Assert.That(Enumerable.Range(2 * Cell, Cell + 1).Select(x => plan.At(x, 0)?.Type).Distinct().Single()).IsEqualTo("road");
	}

	/// <summary>A place's sides on which the wall of a plan goes on. A street that crosses the wall has a gate, so it is a part of it.</summary>
	private static int Joined(RoomPlan plan, int x, int y) => new[] { (0, 1), (1, 0), (0, -1), (-1, 0) }.Count(step => plan.At(x + step.Item1, y + step.Item2)?.Type is "wall" or "gate"
		|| plan.At(x + step.Item1, y + step.Item2)?.Type == "road" && plan.At(x + 2 * step.Item1, y + 2 * step.Item2)?.Type == "wall");

	[Test]
	[Arguments(4, StreetShapes.Straight)]
	[Arguments(6, StreetShapes.Bending)]
	[Arguments(8, StreetShapes.Bending)]
	public async Task ATownWithAGateHasAWallAroundIt(int cell, string streets)
	{
		var set = await TileMapFixture.WalledTownAsync();
		var plan = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (1, 1, 0, null), (2, 0, 0, "gate"), (3, 0, 0, "grass")], (0, 1), (1, 2), (1, 3), (3, 4)) with { Spacing = cell, Streets = streets });
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(plan.At(2 * cell, 0)?.Type).IsEqualTo("gate");
		await Assert.That(wall).Contains((-cell, 0)).And.Contains((0, -cell)).And.Contains((cell, 2 * cell)).And.Contains((2 * cell, 1));
		await Assert.That(wall.All(at => Joined(plan, at.X, at.Y) == 2)).IsTrue().Because("the wall goes all the way round, in a single line");
		await Assert.That(plan.At(3 * cell, 0)?.Type).IsNotEqualTo("wall").Because("the road past the gate is outside");
	}

	[Test]
	[Arguments(4)]
	[Arguments(6)]
	public async Task RowsOfHousesStandAlongTheStreetsOfATown(int cell)
	{
		var set = await TileMapFixture.WalledTownAsync(use: "rows");
		var plan = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (1, 1, 0, null), (0, 1, 0, null)], (0, 1), (1, 2), (2, 3), (3, 0)) with { Spacing = cell });
		var rows = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		var sides = from x in Enumerable.Range(1, cell - 1) from y in Enumerable.Range(1, cell - 1) where x == 1 || y == 1 || x == cell - 1 || y == cell - 1 select (x, y);
		await Assert.That(sides.Except(rows)).IsEmpty().Because("houses close the block all the way round");
		await Assert.That(rows.Any(at => at.X > 1 && at.X < cell - 1 && at.Y > 1 && at.Y < cell - 1)).IsFalse().Because("the yard in the middle is open");
		await Assert.That(rows.All(at => Next(at).Any(rows.Contains))).IsTrue().Because("no house of a row stands alone");
		await Assert.That(rows.All(at => Next(at).Any(place => plan.At(place.X, place.Y)?.Type == "road" || (place.X % cell, place.Y % cell) == (0, 0)))).IsTrue().Because("each is beside a street");

		static (int X, int Y)[] Next((int X, int Y) at) => [(at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1)];
	}

	[Test]
	public async Task ATownWithoutAGateHasNoWall()
		=> await Assert.That(Places(Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (1, 0, 0, null)], (0, 1)))).Select(place => place.Type)).DoesNotContain("wall");

	[Test]
	public async Task EachTownWithAGateHasAWallOfItsOwn()
	{
		// Two towns with open land between their gates, the second one larger.
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (0, 1, 0, null), (1, 0, 0, "gate"), (2, 0, 0, "grass"), (3, 0, 0, "gate"), (4, 0, 0, null), (4, 1, 0, null), (5, 0, 0, null)],
			(0, 1), (0, 2), (2, 3), (3, 4), (4, 5), (5, 6), (5, 7)));
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(wall).Contains((-Cell, 0)).And.Contains((Cell, 1)).And.Contains((3 * Cell, 1)).And.Contains((6 * Cell, 0));
		await Assert.That((plan.At(Cell, 0)?.Type, plan.At(2 * Cell, 0)?.Type, plan.At(3 * Cell, 0)?.Type)).IsEqualTo(("gate", "road", "gate"));
		await Assert.That(wall.All(at => Joined(plan, at.X, at.Y) == 2)).IsTrue().Because("both walls go all the way round");
	}

	[Test]
	public async Task AGateAtTheCornerOfTheSecondTownHasAStreetOutOfThatTown()
	{
		// The second town is a block of four with a gate at its south-east corner, which no exit leaves, and one in its west side.
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (0, 1, 0, null), (1, 0, 0, "gate"), (2, 0, 0, "grass"), (3, 0, 0, "gate"), (4, 0, 0, null), (4, 1, 0, null), (5, 1, 0, null), (5, 0, 0, "gate")],
			(0, 1), (0, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 7), (7, 8), (8, 5)));

		await Assert.That(plan.At(5 * Cell, 0)?.Type).IsEqualTo("road");
		await Assert.That(new[] { plan.At(6 * Cell, 0)?.Type, plan.At(5 * Cell, -Cell)?.Type }).Contains("road").And.Contains("wall");
	}

	[Test]
	public async Task ATownInTheSeaHasGroundOutToItsWall()
	{
		var sea = await TileMapFixture.WalledTownAsync(set: TileMapFixture.WalledTown().Replace("around: [grass", "around: [water"));
		var plan = Plan(sea, Map([(0, 0, 0, null), (0, 1, 0, null), (1, 0, 0, "gate"), (0, -1, 0, "water")], (0, 1), (0, 2), (0, 3)));
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(wall).Contains((-Cell, 0)).And.Contains((0, 2 * Cell)).And.Contains((Cell, 1));
		await Assert.That((plan.At(1 - Cell, 1)?.Type, plan.At(-Cell - 1, 0)?.Type)).IsEqualTo(("mountain", "water")).Because("the streets of the set are mountains");
		await Assert.That(plan.At(1, -Cell)?.Type).IsEqualTo("water").Because("a room of water at the edge stays one");
	}

	[Test]
	public async Task ATownOnAnUpperFloorHasGroundOutToItsWall()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (0, 0, 1, null), (1, 0, 1, "gate")], (0, 1), (1, 2)), level: 1);

		await Assert.That((plan.At(-Cell, 0)?.Type, plan.At(1 - Cell, 1)?.Type, plan.At(-Cell - 1, 0)?.Type)).IsEqualTo(("wall", "mountain", null)).Because("the streets of the set are mountains");
	}

	[Test]
	public async Task AnUpperFloorHasGroundInTheCornerThatTheWallCutsAcross()
	{
		// The town has no room in its south-west corner, so the wall runs from (-Cell, 0) to (0, -Cell).
		var plan = Plan(await TileMapFixture.WalledTownAsync(TileMapFixture.Slanting), Map([(0, 0, 0, null), (1, 0, 1, null), (0, 1, 1, null), (1, 1, 1, null), (2, 1, 1, null), (1, 2, 1, null), (3, 1, 1, "gate")],
			(1, 3), (2, 3), (3, 4), (3, 5), (4, 6)), level: 1);

		await Assert.That((plan.At(-Cell / 2, -Cell / 2)?.Type, plan.At(-1, -1)?.Type, plan.At(-Cell, -Cell)?.Type)).IsEqualTo(("wall", "mountain", null));
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheWallGoesAroundAStreetToAGateThatIsNotStraight(bool gateFirst)
	{
		// Which way the street goes depends on which of its rooms was dug first.
		var map = gateFirst ? Map([(3, 1, 0, "gate"), (0, 0, 0, null), (0, 1, 0, null)], (1, 2), (1, 0)) : Map([(0, 0, 0, null), (0, 1, 0, null), (3, 1, 0, "gate")], (0, 1), (0, 2));
		var plan = Plan(await TileMapFixture.WalledTownAsync(), map);
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(wall.All(at => Joined(plan, at.X, at.Y) == 2)).IsTrue().Because("the wall goes all the way round");
	}

	[Test]
	public async Task AVillageOutsideTheGateHasNoWall()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (0, 1, 0, null), (1, 0, 0, "gate"), (2, 0, 0, null)], (0, 1), (0, 2), (2, 3)));

		await Assert.That(Places(plan).Where(place => place.Type == "wall").Max(place => place.X)).IsEqualTo(Cell);
	}

	[Test]
	public async Task TheWallGoesOutToAGateSeveralCellsAway()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (0, 1, 0, null), (3, 0, 0, "gate")], (0, 1), (0, 2)));
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(wall).Contains((3 * Cell, 1)).And.Contains((3 * Cell, -1));
		await Assert.That(wall.All(at => Joined(plan, at.X, at.Y) == 2)).IsTrue();
	}

	[Test]
	public async Task AGateInTheMiddleOfATownIsAStreet()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (1, 0, 0, "gate"), (2, 0, 0, null), (0, 1, 0, null), (1, 1, 0, null), (2, 1, 0, null)],
			(0, 1), (1, 2), (0, 3), (3, 4), (4, 5), (5, 2)));
		var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();

		await Assert.That(plan.At(Cell, 0)?.Type).IsEqualTo("road");
		await Assert.That(wall).Contains((-Cell, 0)).And.Contains((3 * Cell, 0)).And.DoesNotContain((Cell, 2));
		await Assert.That(plan.At(Cell, -Cell)?.Type).IsEqualTo("road").Because("the street leads out through the wall, on the side with no rooms");
		await Assert.That(wall).Contains((Cell - 1, -Cell)).And.Contains((Cell + 1, -Cell));
	}

	[Test]
	[Arguments(4)]
	[Arguments(6)]
	public async Task AGateAtTheCornerOfATownIsInsideTheWall(int cell)
	{
		// The gate is the south-east room of four.
		var set = await TileMapFixture.WalledTownAsync();
		var closed = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, "gate"), (0, 1, 0, null), (1, 1, 0, null)], (0, 1), (0, 2), (2, 3), (3, 1)) with { Spacing = cell });
		var joined = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, "gate"), (0, 1, 0, null), (1, 1, 0, null), (1, -1, 0, "grass")], (0, 1), (0, 2), (2, 3), (3, 1), (1, 4)) with { Spacing = cell });

		foreach (var plan in new[] { closed, joined })
		{
			var wall = Places(plan).Where(place => place.Type == "wall").Select(place => (place.X, place.Y)).ToHashSet();
			await Assert.That(wall.All(at => Joined(plan, at.X, at.Y) == 2)).IsTrue().Because("the wall goes all the way round, in a single line");
			await Assert.That(wall).Contains((2 * cell, -cell)).And.Contains((-cell, 2 * cell)).And.DoesNotContain((cell, 1));
			await Assert.That(plan.At(cell, 0)?.Type).IsEqualTo("road");
		}

		await Assert.That(joined.At(cell, -cell)?.Type).IsEqualTo("road").Because("the gate is where the exit leads out");
		await Assert.That(Enumerable.Range(1, cell).Count(step => closed.At(cell + step, 0)?.Type == "road" || closed.At(cell, -step)?.Type == "road")).IsEqualTo(cell).Because("one street leads out");
	}

	[Test]
	public async Task TheWallCutsAcrossTheStepsInTheEdgeOfATown()
	{
		// The town is a cross with its gate in the east.
		var town = Map([(1, 0, 0, null), (0, 1, 0, null), (1, 1, 0, null), (2, 1, 0, null), (1, 2, 0, null), (3, 1, 0, "gate")], (0, 2), (1, 2), (2, 3), (2, 4), (3, 5));
		var slanting = Plan(await TileMapFixture.WalledTownAsync(TileMapFixture.Slanting), town);
		var stepped = Plan(await TileMapFixture.WalledTownAsync(), town);

		await Assert.That(Enumerable.Range(0, Cell + 1).Select(step => slanting.At(-step, step - Cell)!.Type).Distinct()).IsEquivalentTo(["wall"]).Because("the wall runs from corner to corner");
		await Assert.That(slanting.At(0, 0)?.Type).IsNotEqualTo("wall").Because("the corner is inside");
		await Assert.That(stepped.At(0, 0)?.Type).IsEqualTo("wall");
	}

	[Test]
	public async Task RowsOfHousesStayOffTheLandBesideATown()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(use: "rows"), Map([(0, 0, 0, null), (1, 0, 0, null), (2, 0, 0, "grass")], (0, 1), (1, 2)));
		var rows = Places(plan).Where(place => place.Type == "wall").Select(place => place.X).ToList();

		await Assert.That(rows).IsNotEmpty();
		await Assert.That(rows.Max()).IsLessThan(Cell + (Cell + 1) / 2);
	}

	[Test]
	public async Task ARiverGoesOutThroughTheWallOfATown()
	{
		var plan = Plan(await TileMapFixture.WalledTownAsync(), Map([(0, 0, 0, null), (1, 0, 0, "water"), (2, 0, 0, null), (1, 1, 0, "water"), (1, -1, 0, "water"), (3, 0, 0, "gate")], (0, 1), (1, 2), (1, 3), (1, 4), (2, 5)));

		await Assert.That((plan.At(Cell + 1, Cell)?.Type, plan.At(Cell + 1, -Cell)?.Type)).IsEqualTo(("water", "water"));
		await Assert.That((plan.At(0, Cell)?.Type, plan.At(2 * Cell, Cell)?.Type, plan.At(Cell, 2 * Cell)?.Type)).IsEqualTo(("wall", "wall", "grass")).Because("the wall is beside the river, not around the end of it");
	}

	[Test]
	public async Task TheWallFillsAHollowBetweenTheRoomsAndHasAGapAtWater()
	{
		var set = await TileMapFixture.WalledTownAsync();
		var hollow = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (2, 0, 0, null), (0, 1, 0, null), (2, 1, 0, null), (3, 0, 0, "gate")], (0, 1), (1, 2), (0, 3), (2, 4), (2, 5)));
		var shore = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, "gate"), (0, -1, 0, "water")], (0, 1)));

		await Assert.That(hollow.At(Cell, 2 * Cell)?.Type).IsEqualTo("wall");
		await Assert.That(hollow.At(Cell, Cell)?.Type).IsNotEqualTo("wall");
		await Assert.That((shore.At(0, -Cell)?.Type, shore.At(0, Cell)?.Type)).IsEqualTo(("water", "wall"));
	}

	[Test]
	public async Task ADoorInAThinWallIsOnItsFace()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, null), (1, 0, 0, null)], (0, 1), (0, 2));
		var thin = Plan(await TileMapFixture.HouseAsync(6), map);
		var wide = Plan(await TileMapFixture.HouseAsync(0), map);

		await Assert.That((Hung(thin)[(0, 1)], thin.At(0, 2)?.Type)).IsEqualTo(("door", "wall"));
		await Assert.That((Hung(wide)[(0, 1)], wide.At(0, 2)?.Type)).IsEqualTo(("door", "mountain"));
		await Assert.That(thin.At(2, 0)?.Type).IsEqualTo("mountain").Because("a way east goes through an opening");
	}

	private static async Task<TileSet> HouseAsync(string? stands = null, string? bed = null) => await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
		.Replace("    ways:", "      - { id: bed, types: [bedroom], on: rock, cover: [ { file: t/house.png" + (bed is null ? "" : ", stands: " + bed) + " } ] }\n      - { id: den, types: [den], tiles: t/rock.png, cover: [ { file: t/trees.png, variants: 2, frames: 2 } ] }\n    ways:")
		.Replace("t/trees.png, variants: 2, frames: 2 }", stands is null ? "t/trees.png, variants: 2, frames: 2 }" : "t/trees.png, variants: 2, frames: 2, stands: " + stands + " }")
		.Replace("around: [water, grass]", "around: [water, grass], door: house, side_door: trees, front_door: trees, windows: [house]"));

	/// <summary>The pictures on the places of a plan that have one, by place.</summary>
	private static Dictionary<(int X, int Y), string> Hung(RoomPlan plan) =>
		Places(plan).Where(place => place.Tile is not null).ToDictionary(place => (place.X, place.Y), place => TilePictureName.Read(place.Tile)!.Picture);

	[Test]
	[Arguments("mountain", "den")]
	[Arguments("grass", "grass")]
	public async Task WhatARoomIsForGivesTheWholeRoomItsFloorUnlessTheTerrainNamesOne(string terrain, string floor)
	{
		// A study stands on the floor of a den. The rooms of the set are of rock, which is the type mountain.
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
			.Replace("    ways:", "      - { id: den, types: [den], tiles: t/rock.png }\n      - { id: study, types: [library], on: den, cover: [ { file: t/house.png } ] }\n    ways:")
			.Replace("around: [water, grass]", "around: [water, forest], door: house"));
		var map = Map([(0, 0, 0, terrain)]);

		var plan = Plan(set, map with { Rooms = [map.Rooms[0] with { Landmark = "library" }] });

		await Assert.That(Hung(plan).Values).Contains("house");
		var ground = from x in Enumerable.Range(-1, 3) from y in Enumerable.Range(-1, 3) let type = plan.At(x, y)!.Type select type == "library" ? "den" : type;
		await Assert.That(ground.Distinct()).IsEquivalentTo([floor]);
	}

	[Test]
	public async Task AHouseHasADoorInEachWallACorridorCrossesAndWindowsToTheGarden()
	{
		// A room with one to its east, one to its north and the garden to its south.
		var plan = Plan(await HouseAsync(), Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, null), (0, -1, 0, "grass")], (0, 1), (0, 2), (0, 3)));
		var hung = Hung(plan);

		await Assert.That((hung[(0, 1)], hung[(2, 0)], hung[(0, -3)])).IsEqualTo(("house", "trees", "trees")).Because("doors stand north, east and south of the room");
		(int X, int Y)[] windows = [(-1, Cell + 1), (1, Cell + 1), (Cell - 1, 1), (Cell + 1, 1), (-1, -3), (1, -3), (Cell - 1, -3), (Cell + 1, -3)];
		await Assert.That(hung.Keys.Except([(0, 1), (2, 0), (0, -3)]).Order()).IsEquivalentTo(windows.Order());
		await Assert.That(windows.All(at => hung[at] == "house")).IsTrue();
		await Assert.That((plan.Cleared(0, 2), plan.Cleared(2, 0))).IsEqualTo((true, true)).Because("nothing stands in a doorway");
	}

	[Test]
	public async Task ACorridorThatTurnsInTheWallHasNoDoor()
	{
		var plan = Plan(await HouseAsync(), Map([(0, 0, 0, null), (1, 1, 0, null)], (0, 1)));

		await Assert.That(Hung(plan).Values).DoesNotContain("trees");
	}

	[Test]
	public async Task InAHouseWithDoorsTheBedStandsInACornerAndNotInFrontOfADoor()
	{
		var map = Map([(0, 0, 0, "bedroom"), (0, 1, 0, null)], (0, 1));
		var plan = Plan(await HouseAsync(), map);
		var bed = Places(plan).Single(place => place.Type == "bedroom");

		await Assert.That((Math.Abs(bed.X), bed.Y)).IsEqualTo((1, -1));
		await Assert.That((plan.Cleared(bed.X, bed.Y), plan.At(0, 0)?.Type)).IsEqualTo((false, "mountain"));
	}

	[Test]
	public async Task ABedStandsAgainstTheNorthWallWhenNoDoorIsThere()
	{
		var plan = Plan(await HouseAsync(), Map([(0, 0, 0, "bedroom"), (1, 0, 0, null)], (0, 1)));
		var bed = Places(plan).Single(place => place.Type == "bedroom");

		await Assert.That((bed.X, bed.Y)).IsEqualTo((0, 1));
	}

	[Test]
	public async Task ACaveHasMoreThanOneOfWhatItIsForAndItsWaysStayClear()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
			.Replace("    ways:", "      - { id: gems, types: [gems], on: rock, cover: [ { file: t/trees.png, variants: 2, frames: 2 } ] }\n    ways:"));
		for (var seed = 0; seed < 10; seed++)
		{
			var plan = Plan(set, Map([(0, 0, 0, "gems"), (1, 0, 0, null)], (0, 1)), seed: seed);
			var gems = Places(plan).Where(place => place.Tile?.Contains("trees") is true).ToList();

			await Assert.That(gems.Count).IsBetween(2, 4);
			await Assert.That(gems.Any(gem => (gem.X, gem.Y) is (0, 0))).IsTrue().Because("the room is known by what is in its middle");
			await Assert.That(gems.Any(gem => (gem.X, gem.Y) is (0, -1) or (1, 0) or (1, -1))).IsFalse();
			await Assert.That(gems.Where(gem => gem.Y < 1).All(gem => plan.Off(gem.X, gem.Y) != default)).IsTrue().Because("they lie about, not in rows");
		}
	}

	[Test]
	public async Task ARoomOnAPlainFloorHasEachPictureOfWhatItIsForOnce()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
			.Replace("    ways:", "      - { id: crypt, types: [crypt], on: rock, cover: [ { file: t/trees.png, variants: 2, frames: 2 } ] }\n    ways:")
			.Replace("around: [water, grass]", "around: [water, grass], door: house"));
		for (var seed = 0; seed < 10; seed++)
		{
			var tombs = Places(Plan(set, Map([(0, 0, 0, "crypt"), (1, 0, 0, null)], (0, 1)), seed: seed)).Where(place => place.Tile?.Contains("trees") is true)
				.Select(place => (place.X, place.Y, TilePictureName.Read(place.Tile)!.Variant)).ToList();

			await Assert.That(tombs.Select(tomb => tomb.Variant).Order()).IsEquivalentTo([1, 2]);
			await Assert.That(tombs.Any(tomb => (tomb.X, tomb.Y) is (0, 0) or (0, -1) or (1, 0) or (1, -1))).IsFalse().Because("the middle and the way out stay clear");
		}
	}

	private static async Task<TileSet> MergingAsync() => await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
		.Replace("    ways:", "      - { id: throne, types: [throne, court], on: rock, cover: [ { file: t/house.png } ] }\n    ways:")
		.Replace("around: [water, grass]", "around: [water, grass], door: house, side_door: trees, merge: [throne, forest]"));

	[Test]
	public async Task RoomsOfOneTypeThatAnExitJoinsAreOneRoom()
	{
		var set = await MergingAsync();
		var plan = Plan(set, Map([(0, 0, 0, "throne"), (1, 0, 0, "throne"), (0, 1, 0, "throne"), (1, 1, 0, "throne")], (0, 1), (0, 2), (1, 3), (2, 3)));

		var floor = Enumerable.Range(-1, Cell + 3).SelectMany(y => Enumerable.Range(-1, Cell + 3).Select(x => plan.At(x, y))).OfType<MapCellDto>().ToList();
		await Assert.That(floor.Any(place => place.Type is "water" or "grass")).IsFalse().Because("no wall is left, also not where the four meet");
		await Assert.That(floor.Count(place => place.Type == "throne")).IsEqualTo(1).Because("they have one throne between them");
		await Assert.That(Hung(plan).ContainsKey((2, 0))).IsFalse().Because("no door hangs where there is no wall");
		await Assert.That((plan.At(-2, 0)?.Type, plan.At(Cell + 2, 0)?.Type)).IsEqualTo(("water", "water"));
	}

	[Test]
	[Arguments("throne", "throne", false)]
	[Arguments("throne", "court", true)]
	[Arguments("mountain", "mountain", true)]
	[Arguments(null, null, true)]
	public async Task OtherRoomsKeepTheWallBetweenThem(string? one, string? other, bool exit)
	{
		var plan = Plan(await MergingAsync(), Map([(0, 0, 0, one), (1, 0, 0, other)], exit ? [(0, 1)] : []));

		await Assert.That((plan.At(2, 1)?.Type, plan.At(2, -1)?.Type)).IsEqualTo(("water", "water"));
	}

	[Test]
	public async Task MergedRoomsOfATownHaveOneBuilding()
	{
		var town = TileMapFixture.RoomsSet().Replace("houses: [house]", "houses: []");
		var map = Map([(0, 0, 0, "village"), (1, 0, 0, "village")], (0, 1));

		await Assert.That(Buildings(await TileMapFixture.CompiledAsync(town.Replace("houses: []", "houses: [], merge: [village]")))).IsEqualTo(1);
		await Assert.That(Buildings(await TileMapFixture.CompiledAsync(town))).IsEqualTo(2);

		int Buildings(TileSet set) => Places(Plan(set, map)).Count(place => place.Tile?.Contains("house") is true);
	}

	[Test]
	public async Task TheOrderOfRoomsAndExitsDoesNotMoveWhatMergedRoomsShare()
	{
		var town = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet().Replace("houses: [house]", "houses: [], merge: [village]"),
			("t/house.png", TileMapFixture.Png(32, 32, (_, _) => TileMapFixture.House)));
		foreach (var (set, type) in new[] { (town, "village"), (await MergingAsync(), "throne") })
		{
			var row = Map([(0, 0, 0, type), (1, 0, 0, type), (2, 0, 0, type)], (0, 1), (1, 2));
			var square = Map([(0, 0, 0, type), (1, 0, 0, type), (0, 1, 0, type), (1, 1, 0, type)], (0, 1), (0, 2), (1, 3), (2, 3));
			foreach (var map in new[] { row, square })
				await Assert.That(Places(Plan(set, map with { Rooms = [.. map.Rooms.Reverse()], Exits = [.. map.Exits.Reverse()] }))).IsEquivalentTo(Places(Plan(set, map)));
		}
	}

	[Test]
	public async Task ARoomHasEachPieceOfFurnitureOnceAndNoneInTheWay()
	{
		var set = await HouseAsync();
		// A den with a room to its east; dens that differ in seed have their furniture elsewhere.
		for (var seed = 0; seed < 20; seed++)
		{
			var plan = Plan(set, Map([(0, 0, 0, "den"), (1, 0, 0, null)], (0, 1)), seed: seed);
			var pieces = Places(plan).Where(place => place.Tile is not null && Math.Abs(place.X) <= 1 && Math.Abs(place.Y) <= 1)
				.Select(place => (place.X, place.Y, Name: TilePictureName.Read(place.Tile)!)).Where(piece => piece.Name.Picture == "trees").ToList();

			await Assert.That(pieces.Select(piece => piece.Name.Variant).Order()).IsEquivalentTo([1, 2]);
			await Assert.That(pieces.Any(piece => (piece.X, piece.Y) is (0, 0) or (0, -1) or (1, 0) or (1, -1))).IsFalse()
				.Because("nothing covers the middle of the room or the way out to the east");
			await Assert.That(pieces.Any(piece => pieces.Any(other => other.X == piece.X && other.Y == piece.Y + 1))).IsFalse();
			await Assert.That(plan.Cleared(-1, -1)).IsTrue().Because("the ground adds no furniture of its own");
		}
	}

	[Test]
	[Arguments("wall")]
	[Arguments("apart")]
	public async Task ARoomKeepsSpaceForPeopleWithTwoPiecesOfFurniture(string stands)
	{
		var set = await HouseAsync(stands);
		for (var seed = 0; seed < 20; seed++)
		{
			var pieces = Places(Plan(set, Map([(0, 0, 0, "den"), (0, 1, 0, null)], (0, 1)), seed: seed))
				.Where(place => place.Tile is not null && Math.Abs(place.X) <= 1 && Math.Abs(place.Y) <= 1 && TilePictureName.Read(place.Tile)!.Picture == "trees").ToList();

			await Assert.That(pieces.Count).IsEqualTo(2);
			await Assert.That(pieces.Any(piece => (piece.X, piece.Y) is (0, _))).IsFalse().Because("the middle and the way to the door stay clear");
			if (stands == "wall") await Assert.That(pieces.All(piece => piece.Y == 1)).IsTrue();
		}
	}

	[Test]
	[Arguments(null, -1)]
	[Arguments("wall", 1)]
	public async Task ABedForTheWallStandsThereBesideADoorInIt(string? stands, int row)
	{
		var set = await HouseAsync(bed: stands);
		for (var seed = 0; seed < 20; seed++)
		{
			var plan = Plan(set, Map([(0, 0, 0, "bedroom"), (0, 1, 0, null)], (0, 1)), seed: seed);

			await Assert.That(Places(plan).Any(place => place.Tile is not null && place.Y == -1 && Math.Abs(place.X) <= 1)).IsEqualTo(row == -1);
			await Assert.That(Places(plan).Any(place => place.Tile is not null && place.Y == row && Math.Abs(place.X) == 1)).IsTrue();
		}
	}

	[Test]
	public async Task ARoomWithFurnitureHasOneWindowInsideHoweverWideItIs()
	{
		var (set, map) = (await HouseAsync(), Map([(0, 0, 0, "den")]));
		map = map with { Rooms = [map.Rooms[0] with { Size = [3, 1] }] };

		for (var seed = 0; seed < 20; seed++)
			await Assert.That(Hung(Plan(set, map, seed: seed)).Count(hung => hung.Key.Y == 1 && hung.Value == "house")).IsEqualTo(1);
	}

	[Test]
	public async Task WhatStandsInTheGardenStaysWhenThePathToTheHouseReachesIt()
	{
		var plan = Plan(await HouseAsync(), Map([(0, 0, 0, null), (0, -1, 0, "village")], (0, 1)));

		await Assert.That((plan.At(0, -Cell)?.Type, plan.Cleared(0, -Cell))).IsEqualTo(("village", false));
	}

	[Test]
	public async Task TheMiddleOfAPictureIsARoomOrACell()
	{
		var map = Map([(2, -1, 3, null)]);

		await Assert.That(RoomPlan.Centre(map, MapCentre.OfRoom(Id(0)))).IsEqualTo((2 * Cell, -Cell, 3));
		await Assert.That(RoomPlan.Centre(map, MapCentre.OfPosition(1, 1, 0))).IsEqualTo((Cell, Cell, 0));
		await Assert.That(RoomPlan.Centre(map, MapCentre.OfRoom("#99:1"))).IsNull();
	}

	private static Task<TileSet> TownAsync(string more = "") => TileMapFixture.CompiledAsync(TileMapFixture.TownSet(more), TileMapFixture.TownPictures);

	/// <summary>A street south of an inn of two rooms, with its door from the first, and a shed to the east that only the street leads to.</summary>
	private static MapDto Inn(string? kind = null)
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, "inside"), (0, 2, 0, "inside"), (2, 0, 0, null), (2, 1, 0, "cellar")], (0, 1), (0, 2), (2, 3), (1, 4), (4, 5));
		return map with { Rooms = [.. map.Rooms.Select((room, at) => at == 3 ? room with { Landmark = kind } : room)] };
	}

	/// <summary>The name of the picture of a building on each of its places.</summary>
	private static Dictionary<(int X, int Y), string> Raised(RoomPlan plan, PlanBuilding building) =>
		building.Places.Select(place => plan.At(place.X, place.Y)).OfType<MapCellDto>().Where(place => place.Tile is not null).ToDictionary(place => (place.X, place.Y), place => TilePictureName.Read(place.Tile!)!.Picture);

	[Test]
	public async Task RoomsIndoorsThatExitsJoinAreOneBuildingWithItsDoorOnTheStreet()
	{
		var plan = Plan(await TownAsync(), Inn());

		await Assert.That(plan.Buildings.Count).IsEqualTo(2);
		var (inn, shed) = (plan.Buildings[0], plan.Buildings[1]);
		await Assert.That((inn.Entrance, string.Join(' ', inn.Rooms), inn.Open)).IsEqualTo((Id(2), $"{Id(2)} {Id(3)}", false));
		await Assert.That(shed.Rooms.Single()).IsEqualTo(Id(5));
		await Assert.That((inn.Places.Min(place => place.X), inn.Places.Min(place => place.Y), inn.Places.Max(place => place.X), inn.Places.Max(place => place.Y))).IsEqualTo((-2, Cell - 2, 2, 2 * Cell + 2));
		await Assert.That(inn.Doors.Single()).IsEqualTo((0, Cell - 2)).Because("the street comes from the south");
		await Assert.That(plan.At(0, Cell - 3)?.Type).IsEqualTo("road");
		await Assert.That(inn.Places.Any(place => plan.At(place.X, place.Y)?.Type == "road")).IsFalse().Because("the street ends at the wall");
	}

	[Test]
	public async Task ABuildingHasAFrontWallARidgeAcrossItsRoofAndABackEdge()
	{
		var plan = Plan(await TownAsync(), Inn());
		var inn = plan.Buildings[0];
		var raised = Raised(plan, inn);

		string Row(int y) => string.Join(' ', Enumerable.Range(-2, 5).Select(x => raised[(x, y)]).Distinct().Order());
		await Assert.That(raised.Count).IsEqualTo(inn.Places.Count).Because("every place of it has a picture");
		await Assert.That(raised[(0, Cell - 2)]).IsEqualTo("door");
		await Assert.That((raised[(-2, Cell - 2)], raised[(2, Cell - 2)])).IsEqualTo(("front", "front"));
		await Assert.That((Row(Cell - 1), Row(2 * Cell + 1), Row(2 * Cell + 2))).IsEqualTo(("roof", "behind", "back"));
		await Assert.That(Enumerable.Range(Cell - 2, Cell + 5).Count(y => raised[(-2, y)] == "ridge")).IsEqualTo(1);
		await Assert.That(raised.Count(piece => piece.Value == "chimney")).IsEqualTo(1);
		await Assert.That((TilePictureName.Read(plan.At(-2, Cell)?.Tile!)!.Variant, TilePictureName.Read(plan.At(2, Cell)?.Tile!)!.Variant)).IsEqualTo((1, 2)).Because("the first two pictures are its ends");
	}

	[Test]
	public async Task AnOpenBuildingHasNoRoofAndTheOthersKeepTheirs()
	{
		var set = await TownAsync();
		var plan = new RoomPlan(Inn(), 0, set, "small-land/land", NoLegend, 0, open: new HashSet<string> { Id(3) });

		await Assert.That(plan.Buildings.Select(building => building.Open).ToArray()).IsEquivalentTo([true, false]);
		await Assert.That(Raised(plan, plan.Buildings[0])).IsEmpty();
		await Assert.That(plan.Buildings[0].Roofs).IsEmpty();
		var closed = Plan(await TownAsync(), Inn());
		await Assert.That(Places(plan).Select(place => (place.X, place.Y, place.Type))).IsEquivalentTo(Places(closed).Select(place => (place.X, place.Y, place.Type))).Because("the ground around a building stays as it is");
		await Assert.That(Raised(plan, plan.Buildings[1])).IsNotEmpty();
	}

	[Test]
	[Arguments("inn", "thatch")]
	[Arguments("tavern", "thatch")]
	[Arguments("temple", "roof")]
	public async Task ABuildingTakesTheRoofOfWhatOneOfItsRoomsIsFor(string kind, string roof)
	{
		var plan = Plan(await TownAsync(", { types: [inn], front: front, roof: thatch, ridge: thatch, behind: thatch, back: thatch }"), Inn(kind));

		await Assert.That(Raised(plan, plan.Buildings[0])[(0, Cell - 1)]).IsEqualTo(roof);
		await Assert.That(Raised(plan, plan.Buildings[1])[(2 * Cell, Cell - 1)]).IsEqualTo("roof");
	}

	[Test]
	public async Task TheInsideOfABuildingIsItsRoomsAndTheirWallsAlone()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, inside]"));
		var plan = new RoomPlan(Inn(), 0, set, "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(2), Id(3) });

		await Assert.That(plan.Box).IsEqualTo(Plan(await TownAsync(), Inn()).Box).Because("both lie on the same places");
		await Assert.That((plan.At(0, Cell)?.Type, plan.At(0, 2 * Cell)?.Type)).IsEqualTo(("mountain", "mountain"));
		await Assert.That(plan.At(-2, Cell)?.Type).IsEqualTo("water").Because("that is the wall in this set");
		await Assert.That((plan.At(0, 0), plan.At(2 * Cell, Cell))).IsEqualTo((null, null)).Because("the street and the shed are not in it");
	}

	[Test]
	public async Task ARoomWithAPictureOfItsOwnOrInASetWithoutRoofsIsNotEnclosed()
	{
		var map = Inn();
		var pictured = Plan(await TownAsync(), map with { Rooms = [.. map.Rooms.Select(room => room.Id == Id(5) ? room with { Tile = "small-land/land/house" } : room)] });

		await Assert.That(pictured.Buildings.Count).IsEqualTo(1);
		await Assert.That(Plan(await SetAsync(), map).Buildings).IsEmpty();
	}

	[Test]
	public async Task ABuildingForNothingInParticularTakesOneOfTheRoofsThatNameNoTypes()
	{
		var set = await TownAsync(", { types: [inn], front: front, roof: ridge, ridge: ridge, behind: ridge, back: ridge }, { front: front, roof: thatch, ridge: thatch, behind: thatch, back: thatch }");

		var roofs = Enumerable.Range(0, 20).Select(seed => new RoomPlan(Inn(), 0, set, "small-land/land", NoLegend, seed)).Select(plan => Raised(plan, plan.Buildings[0])[(0, Cell - 1)]).Distinct().Order();

		await Assert.That(string.Join(' ', roofs)).IsEqualTo("roof thatch");
	}

	[Test]
	[Arguments(16, true)]
	[Arguments(40, false)]
	public async Task OnlyLowThingsStandInFrontOfABuildingThatRoomsAreIn(int height, bool stands)
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet(), [.. TileMapFixture.TownPictures, ("t/house.png", TileMapFixture.Png(16, height, (_, _) => TileMapFixture.House))]);

		var inFront = Enumerable.Range(0, 20).Select(seed => new RoomPlan(Inn(), 0, set, "small-land/land", NoLegend, seed))
			.Any(plan => plan.Buildings[0].Places.Where(place => place.Y == Cell - 2).Any(place => plan.At(place.X, place.Y - 1)?.Tile is not null));

		await Assert.That(inFront).IsEqualTo(stands);
	}

	[Test]
	public async Task ThePicturesOfABuildingSayHowItIsMadeSolid()
	{
		// The left end of the front has two empty columns, and the chimney's picture is 4 rows above its tile of roof: a wide top and a narrower shaft.
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet().Replace("t/roof.png,", "t/roof.png, float: 1,").Replace("t/chimney.png", "t/chimney.png, float: 1"), [.. TileMapFixture.TownPictures,
			("t/front.png", TileMapFixture.Png(64, 32, (_, _) => TileMapFixture.Front, (x, y) => (byte)(x < 2 && y >= 16 ? 0 : 255))),
			("t/chimney.png", TileMapFixture.Png(16, 20, (_, _) => TileMapFixture.Roof, (x, y) => (byte)(y >= 4 || x is >= 5 and < 11 && (y < 1 || x is >= 6 and < 10) ? 255 : 0)))]);

		var cuts = set.Sheet.Cuts.Where(cut => cut.Roof is not null).ToList();
		await Assert.That(cuts.Count).IsEqualTo(8);
		var front = cuts[0];
		await Assert.That(cuts.All(cut => cut.Roof is { Eaves: 16, Deep: 16, Whole: false, Inset: 2 } && cut.Slices is null)).IsTrue();
		await Assert.That(cuts.All(cut => cut.Roof!.Side.SequenceEqual([front.Left + 2 * 16, front.Top + 16, 16]))).IsTrue().Because("the other walls are like the plain part of the front");
		await Assert.That(cuts.Single(cut => cut.Roof!.Chimney is not null).Roof!.Chimney!.Single()).IsEquivalentTo([5, 0, 6, 1, 6, 1, 4, 11]);
		await Assert.That(set.At(8).Sheet.Cuts.Count(cut => cut.Roof?.Eaves == set.At(8).Side)).IsEqualTo(8);
		await Assert.That((await TownAsync()).Sheet.Cuts.Any(cut => cut.Roof is not null)).IsFalse().Because("its roof lies on the ground");

		var level = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet().Replace("t/roof.png,", "t/roof.png, float: 1,").Replace("roof: roof, ridge: ridge,", "flat: true, roof: roof,"), TileMapFixture.TownPictures);
		await Assert.That((cuts.Any(cut => cut.Roof!.Flat), level.Sheet.Cuts.Any(cut => cut.Roof is not null), level.Sheet.Cuts.All(cut => cut.Roof is null or { Flat: true }))).IsEqualTo((false, true, true));
	}

	[Test]
	public async Task APictureOfABuildingSaysHowHighItsWallsAre()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet().Replace("t/house.png,", "t/house.png, roof: 1,"), [.. TileMapFixture.TownPictures,
			("t/house.png", TileMapFixture.Png(16, 40, (_, y) => y >= 24 ? TileMapFixture.House : TileMapFixture.Roof, (x, y) => (byte)((y >= 24 ? x is 0 or 15 : y < 4 && x is < 6 or >= 10) ? 0 : 255)))]);

		var house = set.Sheet.Cuts.Single(cut => cut.Roof is { Whole: true });
		await Assert.That((house.Roof!.Eaves, house.Roof.Deep, house.Roof.Inset, house.Slices)).IsEqualTo((16, 20, 1, null));
		await Assert.That(house.Roof.Side).IsEquivalentTo([house.Left + 1, house.Top + 24, 15]);
		await Assert.That(house.Roof.Chimney!.Single()).IsEquivalentTo([6, 0, 4, 14]);
	}

	[Test]
	[Arguments(0.01, 0, 16)]
	[Arguments(1, 16, 48)]
	public async Task APictureOfABuildingWhoseWallsHaveNoSizeIsDrawnFlat(double roof, int inset, int width)
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet().Replace("t/house.png,", $"t/house.png, roof: {roof.ToString(CultureInfo.InvariantCulture)},"), [.. TileMapFixture.TownPictures,
			("t/house.png", TileMapFixture.Png(width, 40, (_, _) => TileMapFixture.House, (x, y) => (byte)(y >= 24 && x < inset ? 0 : 255)))]);

		await Assert.That(set.Sheet.Cuts.Any(cut => cut.Roof is not null)).IsFalse();
	}

	[Test]
	public async Task ABuildingBorrowedAtHalfItsSizeHasWallsHalfAsHigh()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.TownSet().Replace("t/house.png,", "t/house.png, roof: 1,"), [.. TileMapFixture.TownPictures,
			("t/house.png", TileMapFixture.Png(16, 40, (_, _) => TileMapFixture.House))]);

		var half = set.With([set.Lend(new("small-land/land", "house"), set, 1, 0.5, item: true).Expect<TileLoan>()]);

		await Assert.That(half.Sheet.Cuts.Where(cut => cut.Roof is not null).Select(cut => cut.Roof!.Eaves).ToArray()).IsEquivalentTo([16, 8]);
	}

	[Test]
	public async Task APieceOfABuildingIsOneTileWide()
	{
		var problem = (await TileMapFixture.ResultAsync(TileMapFixture.TownSet(), [.. TileMapFixture.TownPictures, ("t/front.png", TileMapFixture.Png(128, 20, (_, _) => TileMapFixture.Front))])).Expect<Error<string>>();

		await Assert.That(problem.Value).Contains("t/front.png: each picture of a piece of a building is 16 pixels wide, as a tile is.");
	}

	[Test]
	public async Task ARoomWithAPictureChosenForItsLandmarkIsNoBuilding()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside")], (0, 1));
		var inn = map with { Rooms = [.. map.Rooms.Select(room => room.Environment is null ? room : room with { Landmark = "inn" })] };
		var set = await TownAsync();

		await Assert.That(Plan(set, inn).Buildings.Count).IsEqualTo(1);
		await Assert.That(new RoomPlan(inn, 0, set, "small-land/land", new Dictionary<string, string> { ["inn"] = "small-land/land/house" }, 0).Buildings).IsEmpty();
	}

	[Test]
	public async Task ABuildingHasARoofOverEachRectangleItIsMadeUpOf()
	{
		// The third room is east of the first, so the northern part of the building is narrower than the southern.
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (1, 1, 0, "inside"), (0, 2, 0, "inside")], (0, 1), (1, 2), (1, 3));
		var building = Plan(await TownAsync(), map).Buildings.Single();

		await Assert.That(building.Roofs).IsEquivalentTo([new PlanRoof(-2, Cell - 2, Cell + 2, Cell + 2), new PlanRoof(-2, Cell + 3, 2, 2 * Cell + 2)]);
		await Assert.That(building.Roofs.Select(roof => roof.Ridge).ToArray()).IsEquivalentTo([Cell, Cell + 5]);
		await Assert.That(building.Places.All(place => building.Roofs.Count(roof => place.X >= roof.Left && place.X <= roof.Right && place.Y >= roof.Bottom && place.Y <= roof.Top) == 1)).IsTrue();
	}

	[Test]
	[Arguments(4)]
	[Arguments(6)]
	[Arguments(8)]
	public async Task ABuildingIsAsLargeAsItsRoomsWhateverTheDistanceBetweenThem(int spacing)
	{
		var map = Inn() with { Spacing = spacing };
		var plan = Plan(await TownAsync(), map);
		var inn = plan.Buildings[0];

		var half = spacing / 2;
		await Assert.That(inn.Roofs.Single()).IsEqualTo(new PlanRoof(-half, spacing - half, half, 2 * spacing + half));
		await Assert.That(inn.Doors.Single()).IsEqualTo((0, spacing - half));
		await Assert.That(plan.At(0, spacing - half - 1)?.Type).IsEqualTo("road").Because("the street comes up to the door");

		var indoors = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, inside]"));
		var inside = new RoomPlan(map, 0, indoors, "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(2), Id(3) });
		await Assert.That((inside.At(half - 1, spacing)?.Type, inside.At(half, spacing)?.Type)).IsEqualTo(("mountain", "water")).Because("the wall inside is under the edge of the roof");
	}

	private static Task<TileSet> DenAsync() => TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, inside]"));

	[Test]
	public async Task AStreetAcrossACornerComesToTheDoorOfABuilding()
	{
		var map = Map([(0, 0, 0, null), (1, 1, 0, "inside")], (0, 1));

		var streets = Plan(await TownAsync(), map);
		var inside = new RoomPlan(map, 0, await DenAsync(), "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(1) });

		await Assert.That(streets.Buildings.Single().Doors.Single()).IsEqualTo((Cell, Cell - 2));
		await Assert.That(Enumerable.Range(1, Cell).Select(x => streets.At(x, Cell - 3)?.Type).Distinct().Single()).IsEqualTo("road");
		await Assert.That((inside.At(Cell, Cell - 2)?.Type, inside.At(Cell - 2, Cell - 2)?.Type)).IsEqualTo(("mountain", "water")).Because("the way in is where the door is, and not at the corner");
	}

	[Test]
	public async Task ACorridorBetweenRoomsFarApartIsPartOfTheBuilding()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 3, 0, "inside")], (0, 1), (1, 2));

		var building = Plan(await TownAsync(), map).Buildings.Single();
		var inside = new RoomPlan(map, 0, await DenAsync(), "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(1), Id(2) });

		await Assert.That(building.Roofs).IsEquivalentTo([new PlanRoof(-2, Cell - 2, 2, Cell + 2), new PlanRoof(-1, Cell + 3, 1, 3 * Cell - 3), new PlanRoof(-2, 3 * Cell - 2, 2, 3 * Cell + 2)]);
		await Assert.That((inside.At(0, 2 * Cell)?.Type, inside.At(1, 2 * Cell)?.Type, inside.At(2, 2 * Cell))).IsEqualTo(("mountain", "water", null));
	}

	[Test]
	public async Task ACorridorPastAnotherRoomIsNoPartOfTheBuilding()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 3, 0, "inside"), (0, 2, 0, null)], (0, 1), (1, 2));

		var plan = Plan(await TownAsync(), map);

		await Assert.That(plan.Buildings.Single().Places.Contains((0, 2 * Cell))).IsFalse();
	}

	[Test]
	public async Task BuildingsOnTheSameSpotAreDrawnAsOne()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 1, 0, "cellar")], (0, 1));

		var building = Plan(await TownAsync(), map).Buildings.Single();
		var open = new RoomPlan(map, 0, await TownAsync(), "small-land/land", NoLegend, 0, open: new HashSet<string> { Id(2) }).Buildings.Single();

		await Assert.That((building.Rooms.Count, building.Places.Count, building.Open)).IsEqualTo((2, 25, false));
		await Assert.That(open.Open).IsTrue();
	}

	[Test]
	public async Task AFrontWithTooFewRowsForItsFramesIsAMistakeInTheSet()
	{
		var town = TileMapFixture.TownSet().Replace("file: t/front.png,", "file: t/front.png, frames: 2,").Replace("file: t/roof.png,", "file: t/roof.png, float: 1,");

		await Assert.That(town).IsNotEqualTo(TileMapFixture.TownSet());
		await Assert.That((await TileMapFixture.ResultAsync(town, [.. TileMapFixture.TownPictures.Where(picture => picture.File != "t/front.png"), ("t/front.png", TileMapFixture.Png(64, 1, (_, _) => TileMapFixture.Front))])).Expect<Error<string>>().Value).Contains("front");
	}

	[Test]
	public async Task StairsOfARoomInABuildingAreDrawnWithTheInsideOfIt()
	{
		// An inn with a room over it, and a watchtower's street over the street.
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 1, 1, "inside"), (1, 0, 0, null), (1, 0, 1, null)], (0, 1), (1, 2), (0, 3), (3, 4));
		var indoors = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, inside]")
			.Replace("around: [water, grass]", "around: [water, grass], stairs_up: house, stairs_down: trees"));

		var streets = new RoomPlan(map, 0, await TownAsync(), "small-land/land", NoLegend, 0, open: new HashSet<string> { Id(1) });
		var inside = new RoomPlan(map, 0, indoors, "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(1) });

		await Assert.That(streets.Stairs.Select(stair => stair.Room)).IsEquivalentTo([Id(3)]);
		var stair = inside.Stairs.Single();
		await Assert.That((stair.Room, stair.To, stair.Up)).IsEqualTo((Id(1), Id(2), true));
		await Assert.That(Standing(inside, stair.At!.Value)!.Picture).IsEqualTo("house");
	}

	[Test]
	public async Task TheUpperFloorOfABuildingHasARoofAndNothingAroundIt()
	{
		var map = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 1, 1, "inside")], (0, 1), (1, 2));
		var indoors = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true).Replace("types: [mountain]", "types: [mountain, inside]"));

		var plan = Plan(await TownAsync(), map, 1);
		var inside = new RoomPlan(map, 1, indoors, "small-land/den", NoLegend, 0, within: new HashSet<string> { Id(2) });

		await Assert.That(plan.Under).IsEqualTo(0);
		await Assert.That(Raised(plan, plan.Buildings.Single()).Count).IsEqualTo(plan.Buildings[0].Places.Count);
		await Assert.That(plan.At(0, 0)).IsNull().Because("the street is on the floor under it");
		await Assert.That((inside.At(0, Cell)?.Type, inside.At(2, Cell)?.Type, inside.At(3, Cell))).IsEqualTo(("mountain", "water", null));
	}

	[Test]
	public async Task ACellarUnderATownIsALevelWithOnlyRoomsOfBuildings()
	{
		// A street with an inn and its cellar; the second map also has a tunnel out of doors.
		var cellar = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 1, -1, "inside")], (0, 1), (1, 2));
		var tunnel = Map([(0, 0, 0, null), (0, 1, 0, "inside"), (0, 1, -1, "inside"), (0, 0, -1, null)], (0, 1), (1, 2), (2, 3));
		var set = await TownAsync();

		await Assert.That(Plan(set, cellar, -1).IsCellar).IsTrue();
		await Assert.That(Plan(set, cellar, 0).IsCellar).IsFalse().Because("the ground floor has a street");
		await Assert.That(Plan(set, tunnel, -1).IsCellar).IsFalse().Because("the town's set has to draw the tunnel");
	}

	/// <summary>A set drawn indoors whose stairs up are the house and stairs down the second of the trees.</summary>
	private static async Task<TileSet> FloorsAsync(string more = "") => await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet(indoors: true)
		.Replace("around: [water, grass]", $"around: [water, grass], stairs_up: house, stairs_down: trees:2{more}"));

	private static TilePictureName? Standing(RoomPlan plan, (int X, int Y) at) => plan.At(at.X, at.Y)?.Tile is { } tile ? TilePictureName.Read(tile) : null;

	[Test]
	public async Task StairsStandInTheSamePlaceOnBothFloors()
	{
		var set = await FloorsAsync();
		var map = Map([(0, 0, 0, null), (0, 0, 1, null)], (0, 1));

		var (below, above) = (Plan(set, map).Stairs.Single(), Plan(set, map, 1).Stairs.Single());

		await Assert.That((below.Room, below.To, below.Up)).IsEqualTo((Id(0), Id(1), true));
		await Assert.That((above.Room, above.To, above.Up)).IsEqualTo((Id(1), Id(0), false));
		await Assert.That(below.At).IsNotNull().And.IsEqualTo(above.At);
		await Assert.That(Standing(Plan(set, map), below.At!.Value)!.Picture).IsEqualTo("house");
		await Assert.That(Standing(Plan(set, map, 1), above.At!.Value)).IsEqualTo(TilePictureName.Read("small-land/land/trees:2"));
		await Assert.That(Plan(set, map).Cleared(below.At.Value.X, below.At.Value.Y - 1)).IsTrue().Because("nothing stands in front of the stairs");
	}

	[Test]
	public async Task ARoomInTheMiddleHasStairsUpAndDownInDifferentPlaces()
	{
		var set = await FloorsAsync();
		var map = Map([(0, 0, 0, null), (0, 0, 1, null), (0, 0, 2, null)], (0, 1), (1, 2));

		var stairs = Plan(set, map, 1).Stairs;

		await Assert.That(stairs.Select(stair => stair.Up)).IsEquivalentTo([false, true]);
		await Assert.That(stairs.Select(stair => stair.At).Distinct().Count(at => at is not null)).IsEqualTo(2);
		await Assert.That(stairs.Single(stair => !stair.Up).At).IsEqualTo(Plan(set, map).Stairs.Single().At);
		await Assert.That(stairs.Single(stair => stair.Up).At).IsEqualTo(Plan(set, map, 2).Stairs.Single().At);
	}

	[Test]
	public async Task StairsToARoomThatIsNotAboveStandInTheRoomTheyLeadFrom()
	{
		var plan = Plan(await FloorsAsync(), Map([(0, 0, 0, null), (3, 0, 1, null)], (0, 1)));

		var (x, y) = plan.Stairs.Single().At!.Value;

		await Assert.That((Math.Abs(x), Math.Abs(y))).IsEqualTo((1, 1)).Because("a corner of the room");
	}

	[Test]
	public async Task ASetWithoutStairsNamesTheExitAndNoPlace()
	{
		var stair = Plan(await SetAsync(indoors: true), Map([(0, 0, 0, null), (0, 0, 1, null)], (0, 1))).Stairs.Single();

		await Assert.That(stair).IsEqualTo(new RoomPlan.Stair(Id(0), Id(1), true, null));
	}

	[Test]
	public async Task StairsInATownStandBesideTheRoom()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet().Replace("houses: [house]", "houses: [house], stairs_down: trees"));
		var plan = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (0, 0, -1, null)], (0, 1), (0, 2)));

		var stair = plan.Stairs.Single();

		await Assert.That(stair.At).IsNotNull();
		await Assert.That(Standing(plan, stair.At!.Value)!.Picture).IsEqualTo("trees");
	}

	[Test]
	public async Task AnUpperFloorHasNothingAroundItsRooms()
	{
		// Three rooms in a row, the garden south of the first, and one room above the first.
		var map = Map([(0, 0, 0, null), (1, 0, 0, null), (2, 0, 0, null), (0, -1, 0, "grass"), (0, 0, 1, null)], (0, 1), (1, 2), (0, 3), (0, 4));
		var (ground, plan) = (Plan(await FloorsAsync(), map), Plan(await FloorsAsync(), map, 1));

		await Assert.That((plan.At(0, 0)?.Type, plan.At(2, 0)?.Type)).IsEqualTo(("mountain", "water")).Because("a room and its wall");
		await Assert.That((plan.At(3, 0), plan.At(Cell, 0), plan.At(0, -Cell))).IsEqualTo((null, null, null)).Because("the floor under it shows there");
		await Assert.That((plan.Edge, plan.Under)).IsEqualTo((null, 0));
		await Assert.That(plan.Box).IsEqualTo(ground.Box).Because("the picture holds the whole floor under it");
		await Assert.That(plan.Own.Right).IsLessThan(2 * Cell);
		await Assert.That((ground.Edge, ground.Under)).IsEqualTo(("grass", null));
	}

	[Test]
	public async Task ATownRoomOnAnUpperFloorHasAllOfItsPaving()
	{
		var map = Map([(0, 0, 0, null), (0, 0, 1, null)], (0, 1));
		var set = await TownAsync();
		var square = (from y in Enumerable.Range(-Cell / 2, Cell + 1) from x in Enumerable.Range(-Cell / 2, Cell + 1) select (x, y)).ToList();

		// The seed decides which places lose their paving, so one seed could pass by chance.
		foreach (var seed in Enumerable.Range(0, 20))
			await Assert.That(square.Where(at => Plan(set, map, 1, seed).At(at.x, at.y) is null)).IsEmpty().Because($"nothing would be drawn there, with seed {seed}");
	}

	[Test]
	public async Task OnlyTheFillAroundTheRoomsOfACellarIsRock()
	{
		var set = await FloorsAsync();
		var map = Map([(0, 0, 0, null), (0, 0, -1, null), (1, 0, -1, null)], (0, 1), (1, 2));
		var (cellar, ground) = (Plan(set, map, -1), Plan(set, map));

		await Assert.That(cellar.IsRock(0, 0)).IsFalse().Because("a room");
		await Assert.That(cellar.IsRock(2, 0)).IsFalse().Because("the way between two rooms");
		await Assert.That(cellar.IsRock(-2, 0)).IsFalse().Because("the wall of a room");
		await Assert.That((cellar.IsRock(-3, 0), cellar.At(-3, 0)?.Type)).IsEqualTo((true, "water"));
		await Assert.That(ground.IsRock(-3, 0)).IsFalse().Because("the land around the house");
	}

	[Test]
	public async Task TheOuterWallOfAnUpperFloorHasWindowsOverTheEmptyPlaces()
	{
		var plan = Plan(await FloorsAsync(", windows: [house]"), Map([(0, 0, 0, null), (0, 0, 1, null)], (0, 1)), 1);

		await Assert.That((plan.At(1, -3)?.Type, Standing(plan, (1, -3))?.Picture)).IsEqualTo(("", "house"));
		await Assert.That(plan.At(0, -3)).IsNull();
	}

	[Test]
	public async Task ABalconyKeepsItsOwnLand()
	{
		var plan = Plan(await FloorsAsync(), Map([(0, 0, 0, null), (0, 0, 1, null), (1, 0, 1, "grass")], (0, 1), (1, 2)), 1);

		await Assert.That((plan.At(Cell, 1)?.Type, plan.At(Cell, 3))).IsEqualTo(("grass", null));
	}

	[Test]
	public async Task AnUpperStreetHasItsPavingAndNoLandAroundIt()
	{
		var set = await SetAsync();
		var plan = Plan(set, Map([(0, 0, 0, null), (0, 0, 1, null), (1, 0, 1, null)], (0, 1), (1, 2)), 1);

		await Assert.That(Places(plan).Select(place => place.Type).Distinct()).IsEquivalentTo(["mountain", "road"]);
		await Assert.That(plan.At(plan.Box.Left, plan.Box.Bottom)).IsNull();
		await Assert.That((plan.Edge, plan.Under)).IsEqualTo((null, 0));
	}

	[Test]
	public async Task TheFloorUnderAnotherIsTheNextOneDownToTheGround()
	{
		var map = Map([(0, 0, -1, null), (0, 0, 0, null), (0, 0, 2, null), (0, 0, 5, null)], (0, 1), (1, 2), (2, 3));
		var set = await FloorsAsync();

		await Assert.That(new[] { -1, 0, 2, 5 }.Select(level => Plan(set, map, level).Under)).IsEquivalentTo(new int?[] { null, null, 0, 2 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFloorUnderTheGroundIsInSolidRock()
	{
		var plan = Plan(await FloorsAsync(), Map([(0, 0, 0, null), (0, 0, -1, null)], (0, 1)), -1);

		await Assert.That(Places(plan).Select(place => place.Type).Distinct()).IsEquivalentTo(["mountain", "water"]);
		await Assert.That(plan.Edge).IsEqualTo("water");
	}

	[Test]
	public async Task TheGroundFloorIsTheLowestWithAGarden()
	{
		// A house built downwards from level 0: the garden is on level -1.
		var map = Map([(0, 0, 0, null), (0, 0, -1, null), (0, -1, -1, "grass"), (0, 0, -2, null)], (0, 1), (1, 2), (1, 3));
		var set = await FloorsAsync();

		await Assert.That((Plan(set, map).Edge, Plan(set, map, -1).Edge, Plan(set, map, -2).Edge)).IsEqualTo((null, "grass", "water"));
	}

	[Test]
	public async Task ALevelLooksTheSameWhateverTheOrderOfRoomsAndExits()
	{
		var set = await FloorsAsync();
		var map = Map([(0, 0, 0, null), (1, 0, 0, null), (0, 0, 1, null), (1, 0, 1, null), (0, 0, 2, null)], (0, 1), (0, 2), (1, 3), (2, 3), (2, 4));
		var turned = map with { Rooms = [.. map.Rooms.Reverse()], Exits = [.. map.Exits.Reverse()] };

		await Assert.That(Places(Plan(set, turned, 1)).Select(place => place.ToString())).IsEquivalentTo(Places(Plan(set, map, 1)).Select(place => place.ToString()));
	}

	/// <summary>A set of streets with alleys and avenues, and pictures of its house from behind and from the side.</summary>
	private static Task<TileSet> StreetsAsync(string facing = "") => TileMapFixture.CompiledAsync(TileMapFixture.RoomsSet()
		.Replace("    ways:", """
			      - { id: turned, types: [house-north], on: grass, cover: [ { file: t/house-north.png }, { file: t/house-west.png, chance: 0.5 } ] }
			    ways:
			      - { id: alley, types: [alley], tiles: t/road.png, width: 4 }
			      - { id: avenue, types: [avenue], tiles: t/road.png, width: 14 }
			""")
		.Replace("houses: [house]", $"houses: [house]{facing}"),
		("t/house-north.png", TileMapFixture.Png(12, 14, (_, _) => 0x404040)), ("t/house-west.png", TileMapFixture.Png(12, 14, (_, _) => 0x505050)));

	/// <summary><paramref name="map"/> with a kind of its own for some of its exits, by their number.</summary>
	private static MapDto Streets(MapDto map, params (int Exit, string Type)[] kinds) => map with
	{
		Exits = [.. map.Exits.Select((exit, at) => exit with { Environment = kinds.FirstOrDefault(kind => kind.Exit == at).Type })],
	};

	[Test]
	[Arguments(0)]
	[Arguments(1)]
	public async Task AnExitIsDrawnAsItsOwnKindOfStreetAndSoIsTheWayBack(int exit)
	{
		var plan = Plan(await StreetsAsync(), Streets(Map([(0, 0, 0, null), (1, 0, 0, null), (2, 0, 0, null)], (0, 1), (1, 2)), (exit, "alley")));

		await Assert.That(Enumerable.Range(0, 2 * Cell + 1).Select(x => plan.At(x, 0)?.Type ?? ""))
			.IsEquivalentTo(["alley", "alley", "alley", "alley", "road", "road", "road", "road", "road"], TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("the room between the two is on the wider street");
	}

	[Test]
	public async Task AnExitMayBeACanalAndAnyOtherTerrainLeavesItAStreet()
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, null), (2, 0, 0, null)], (0, 1), (1, 2));

		var plan = Plan(await StreetsAsync(), Streets(map, (0, "sea"), (2, "forest")));

		await Assert.That((plan.At(2, 0)?.Type, plan.At(Cell, 0)?.Type, plan.At(Cell + 2, 0)?.Type)).IsEqualTo(("water", "road", "road"));
	}

	[Test]
	[Arguments(6)]
	[Arguments(8)]
	public async Task RoomsAreAsFarApartAsTheMapSays(int spacing)
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, null)], (0, 1)) with { Spacing = spacing };

		var plan = Plan(await StreetsAsync(), map);

		await Assert.That((plan.At(0, 0)?.Id, plan.At(spacing, 0)?.Id)).IsEqualTo((Id(0), Id(1)));
		await Assert.That(Enumerable.Range(0, spacing + 1).Select(x => plan.At(x, 0)?.Type)).All(type => type == "road");
		await Assert.That(plan.Box.Right).IsEqualTo(spacing + TileRoomsSpec.Past(spacing));
		await Assert.That(RoomPlan.Centre(map, MapCentre.OfRoom(Id(1)))).IsEqualTo((spacing, 0, 0));
	}

	[Test]
	public async Task ALargeBlockHasHousesAroundItAndOpenLandInTheMiddle()
	{
		const int spacing = 8;
		var plan = Plan(await StreetsAsync(), Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, null), (1, 1, 0, null)], (0, 1), (0, 2), (1, 3), (2, 3)) with { Spacing = spacing });

		var block = Places(plan).Where(place => place is { X: > 0 and < spacing, Y: > 0 and < spacing }).ToList();
		await Assert.That(plan.At(spacing / 2, spacing / 2)?.Type).IsEqualTo("grass");
		await Assert.That(block.Where(place => place.X is 1 or 2 or 6 or 7 || place.Y is 1 or 2 or 6 or 7)).All(place => place.Type == "mountain").Because("the paving goes along the streets");
		var houses = block.Where(place => place.Tile is not null).ToList();
		await Assert.That(houses).IsNotEmpty();
		await Assert.That(houses).All(place => place.X is 1 or 7 || place.Y is 1 or 7);
	}

	[Test]
	public async Task ALargeBlockOfAnUpperFloorIsEmptyInTheMiddle()
	{
		const int spacing = 8;
		var plan = Plan(await StreetsAsync(), Map([(0, 0, 1, null), (1, 0, 1, null), (0, 1, 1, null), (1, 1, 1, null), (0, 0, 0, null)], (0, 1), (0, 2), (1, 3), (2, 3)) with { Spacing = spacing }, 1);

		await Assert.That(plan.At(spacing / 2, spacing / 2)).IsNull().Because("the floor under it shows there");
		await Assert.That(plan.At(1, 1)?.Type).IsEqualTo("mountain").Because("the paving goes along the streets");
	}

	[Test]
	[Arguments(4)]
	[Arguments(6)]
	[Arguments(8)]
	public async Task StairsStandInTheSamePlaceOnBothFloorsAtEveryDistance(int spacing)
	{
		var set = await FloorsAsync();
		var map = Map([(1, 0, 0, null), (1, 0, 1, null)], (0, 1), (1, 0)) with { Spacing = spacing };
		var upper = Plan(set, map, 1);
		var (below, above) = (Plan(set, map).Stairs.Single(), upper.Stairs.Single());

		await Assert.That(below.At).IsNotNull();
		await Assert.That(above.At).IsEqualTo(below.At);
		await Assert.That(upper.At(spacing - spacing / 2, 0)?.Type).IsEqualTo("water").Because("the wall of the room");
		await Assert.That(upper.At(spacing - spacing / 2 - 1, 0)).IsNull().Because("the floor under it shows past the wall");
	}

	[Test]
	public async Task AHouseHasItsFrontToTheNearestStreet()
	{
		const int spacing = 8;
		var set = await StreetsAsync(", facing: { house: { north: house-north, west: house-west } }");
		var plan = Plan(set, Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, null), (1, 1, 0, null)], (0, 1), (0, 2), (1, 3), (2, 3)) with { Spacing = spacing });

		var houses = Places(plan).Where(place => place is { X: > 0 and < spacing, Y: > 0 and < spacing, Tile: not null }).ToList();
		string Picture(MapCellDto place) => TilePictureName.Read(place.Tile)!.Picture;

		await Assert.That(houses.Where(place => place.Y == 1)).IsNotEmpty().And.All(place => Picture(place) == "house").Because("the street is south of them");
		await Assert.That(houses.Where(place => place.Y == spacing - 1)).IsNotEmpty().And.All(place => Picture(place) == "house-north");
		await Assert.That(houses.Where(place => place is { X: 1, Y: > 2 and < spacing - 2 })).All(place => Picture(place) == "house-west");
		await Assert.That(houses.Where(place => place is { X: spacing - 1, Y: > 2 and < spacing - 2 })).All(place => Picture(place) == "house").Because("the set has no picture with the front to the east");
	}

	[Test]
	[Arguments(4, 0.5, 1)]
	[Arguments(6, 0.5, 3)]
	[Arguments(6, 1.0, 5)]
	[Arguments(8, 0.25, 1)]
	[Arguments(8, 0.5, 3)]
	[Arguments(8, 0.75, 5)]
	[Arguments(8, 1.0, 7)]
	public async Task ASmallRoomHasASmallFloor(int spacing, double size, int across)
	{
		var map = Map([(0, 0, 0, null)]);

		var plan = Plan(await SetAsync(indoors: true), map with { Spacing = spacing, Rooms = [map.Rooms[0] with { Size = [size, 1] }] });

		var floor = Places(plan).Where(place => place.Type == "mountain").ToList();
		await Assert.That(floor.Where(place => place.Y == 0).Select(place => place.X)).IsEquivalentTo(Enumerable.Range(-(across / 2), across));
		await Assert.That(floor.Count(place => place.X == 0)).IsEqualTo(spacing - 1).Because("its height is that of a whole room");
	}

	[Test]
	public async Task ABuilderTriesOutAKindOfStreetAndADistance()
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, null)], (0, 1));

		var tried = new RoomMapSource(map).Drawn(new Dictionary<string, string> { ["#500:1/terrain"] = "Alley" }, 6).Rooms;

		await Assert.That(tried.Exits.Select(exit => exit.Environment)).IsEquivalentTo([(string?)"alley", null]);
		await Assert.That(tried.Spacing).IsEqualTo(6);
		await Assert.That(new RoomMapSource(map).Drawn(new Dictionary<string, string>(), 5).Rooms.Spacing).IsEqualTo(Cell).Because("5 is not a distance the map can have");
	}

	/// <summary>Four rooms around one block, with streets on its four sides.</summary>
	private static MapDto Block(int spacing) =>
		Map([(0, 0, 0, null), (1, 0, 0, null), (0, 1, 0, null), (1, 1, 0, null)], (0, 1), (0, 2), (1, 3), (2, 3)) with { Spacing = spacing };

	/// <summary>The places of streets that are on none of the straight lines between rooms.</summary>
	private static List<MapCellDto> Aside(RoomPlan plan, int spacing) =>
		[.. Places(plan).Where(place => place.Type == "road" && place.X % spacing != 0 && place.Y % spacing != 0)];

	[Test]
	[Arguments(4, null, false)]
	[Arguments(4, StreetShapes.Bending, false)]
	[Arguments(6, null, false)]
	[Arguments(6, StreetShapes.Straight, false)]
	[Arguments(6, StreetShapes.Bending, true)]
	[Arguments(8, StreetShapes.Bending, true)]
	public async Task StreetsBendWhereTheMapSaysSoAndThereIsSpace(int spacing, string? shape, bool bend)
	{
		var set = await StreetsAsync();

		foreach (var seed in Enumerable.Range(0, 20))
			await Assert.That(Aside(Plan(set, Block(spacing) with { Streets = shape }, seed: seed), spacing).Count > 0).IsEqualTo(bend);
	}

	[Test]
	[Arguments(6)]
	[Arguments(8)]
	public async Task AStreetWithBendsLeadsToTheSameRoomAndMeetsNoOtherOnItsWay(int spacing)
	{
		var set = await StreetsAsync();
		foreach (var seed in Enumerable.Range(0, 50))
		{
			var plan = Plan(set, Block(spacing) with { Streets = StreetShapes.Bending }, seed: seed);
			var road = Places(plan).Where(place => place.Type == "road").Select(place => (place.X, place.Y)).ToHashSet();

			await Assert.That(road.Count).IsEqualTo(4 * spacing).Because("a bend makes no street longer than the number of places between its rooms");
			// Around the block and back: each place has the one before it and the one after it beside it, and no other.
			await Assert.That(road).All(at => Around(at).Count(road.Contains) == 2 || IsRoom(at));
			await Assert.That(new[] { (0, 0), (spacing, 0), (0, spacing), (spacing, spacing) }).All(road.Contains);
		}

		bool IsRoom((int X, int Y) at) => Around(at).Append(at).Any(near => near.X % spacing == 0 && near.Y % spacing == 0);

		static IEnumerable<(int X, int Y)> Around((int X, int Y) at) =>
			from dx in Enumerable.Range(-1, 3) from dy in Enumerable.Range(-1, 3) where (dx, dy) != (0, 0) select (at.X + dx, at.Y + dy);
	}

	[Test]
	public async Task OnlyTheStreetsBetweenTwoRoomsOfABendingPartOfTheMapBend()
	{
		const int spacing = 8;
		var map = Map([(0, 0, 0, "forest"), (1, 0, 0, "forest"), (2, 0, 0, null), (3, 0, 0, null)], (0, 1), (1, 2), (2, 3)) with { Spacing = spacing };
		var set = await StreetsAsync();

		var part = Aside(Plan(set, map with { Rooms = [.. map.Rooms.Select((room, at) => room with { Streets = at < 2 ? StreetShapes.Bending : null })] }), spacing);
		await Assert.That(part).IsNotEmpty().And.All(place => place.X < spacing);

		var rest = Aside(Plan(set, map with { Streets = StreetShapes.Bending, Rooms = [.. map.Rooms.Select((room, at) => room with { Streets = at < 2 ? StreetShapes.Straight : null })] }), spacing);
		await Assert.That(rest).IsNotEmpty().And.All(place => place.X > 2 * spacing).Because("a room's own shape comes before the map's");
	}

	[Test]
	public async Task AStreetOverSeveralCellsBendsInEachAndADiagonalOneIsStraight()
	{
		const int spacing = 6;
		var set = await StreetsAsync();

		var far = Aside(Plan(set, Map([(0, 0, 0, null), (3, 0, 0, null)], (0, 1)) with { Spacing = spacing, Streets = StreetShapes.Bending }), spacing);
		await Assert.That(far.Select(place => place.X / spacing).Distinct()).IsEquivalentTo([0, 1, 2]);

		var across = Aside(Plan(set, Map([(0, 0, 0, null), (1, 1, 0, null)], (0, 1)) with { Spacing = spacing, Streets = StreetShapes.Bending }), spacing);
		await Assert.That(across).All(place => place.X == place.Y);
	}

	[Test]
	[Arguments(6)]
	[Arguments(8)]
	public async Task HousesFollowAStreetThatBends(int spacing)
	{
		var set = await StreetsAsync();
		foreach (var seed in Enumerable.Range(0, 20))
		{
			var straight = Houses(Block(spacing), seed);
			var bending = Houses(Block(spacing) with { Streets = StreetShapes.Bending }, seed);
			await Assert.That(bending.Count).IsGreaterThan(straight.Count / 2);
		}

		List<MapCellDto> Houses(MapDto map, int seed) => [.. Places(Plan(set, map, seed: seed)).Where(place => place.Tile is not null)];
	}

	[Test]
	public async Task ABuilderTriesOutTheShapeOfStreets()
	{
		var map = Map([(0, 0, 0, null), (1, 0, 0, null)], (0, 1));

		var tried = new RoomMapSource(map).Drawn(new Dictionary<string, string> { [MapRoomKeys.Streets] = "Bending", [Id(1) + MapRoomKeys.Streets] = "straight" }).Rooms;

		await Assert.That(tried.Streets).IsEqualTo(StreetShapes.Bending);
		await Assert.That(tried.Rooms.Select(room => room.Streets)).IsEquivalentTo([null, (string?)StreetShapes.Straight]);
	}
}
