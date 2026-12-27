using Mediator;
using NSubstitute;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Applications;

public class WorldMapReaderTests
{
	private readonly TestObjectFactory _objects = new();
	private readonly IMediator _mediator = Substitute.For<IMediator>();
	private readonly IPermissionService _permissions = Substitute.For<IPermissionService>();
	private readonly IAttributeService _attributes = Substitute.For<IAttributeService>();
	private readonly IRealityPolicy _reality = Substitute.For<IRealityPolicy>();
	private readonly Dictionary<(int Number, string Name), string> _values = new();
	private readonly Dictionary<int, List<SharpObject>> _zones = new();
	private readonly AnySharpObject _builder;
	private readonly AnySharpObject _viewer;
	private readonly SharpRoom _start;

	public WorldMapReaderTests()
	{
		_start = _objects.CreateRoom(1, "Elsewhere");
		_builder = _objects.CreatePlayer(2, "Builder", _start);
		_viewer = _objects.CreatePlayer(3, "Viewer", _start);
		_mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
			ValueTask.FromResult<AnyOptionalSharpObject>(Find(call.Arg<GetObjectNodeQuery>().DBRef.Number) is { } found ? found : new None()));
		_mediator.CreateStream(Arg.Any<GetObjectsByZoneQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
			(_zones.GetValueOrDefault(call.Arg<GetObjectsByZoneQuery>().Zone is DBRef zone ? zone.Number : -1) ?? []).ToAsyncEnumerable());
		_mediator.CreateStream(Arg.Any<GetExitsQuery>(), Arg.Any<CancellationToken>()).Returns(AsyncEnumerable.Empty<SharpExit>());
		_mediator.CreateStream(Arg.Any<GetEntrancesQuery>(), Arg.Any<CancellationToken>()).Returns(AsyncEnumerable.Empty<SharpExit>());
		_reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>()).Returns(true);
		_connections.GetAll().Returns(_ => _connected.ToAsyncEnumerable());
		_permissions.CanExamine(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>()).Returns(false);
		_attributes.GetAttributeAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<string>(),
			IAttributeService.AttributeMode.Read, false).Returns(call =>
		{
			var key = (call.ArgAt<AnySharpObject>(1).Object().DBRef.Number, call.ArgAt<string>(2));
			return ValueTask.FromResult<OptionalSharpAttributeOrError>(_values.TryGetValue(key, out var value)
				? new[] { Attribute(key.Item2, value) }
				: new None());
		});
	}

	private readonly IConnectionService _connections = Substitute.For<IConnectionService>();
	private readonly List<IConnectionService.ConnectionData> _connected = [];

	private WorldMapReader Reader => new(_mediator, _permissions, _reality, _attributes, _connections);

	private AnySharpObject? Find(int number) =>
		_objects.GetAllRooms().Select(room => new AnySharpObject(room)).Concat(_objects.GetAllObjects())
			.FirstOrDefault(o => o.Object().DBRef.Number == number);

	private static SharpAttribute Attribute(string name, string value) =>
		new("a", "a", name, [], null, name, null!, null!, null!) { Value = MarkupText.Plain(value) };

	private AnySharpObject Map(int number, string name, string kind)
	{
		var map = _objects.CreateThing(number, name, _start, _builder);
		_values[(number, WorldMapReader.KindAttribute)] = kind;
		return map;
	}

	private void Zone(AnySharpObject target, AnySharpObject zone)
	{
		target.Object().Zone = new(async _ =>
		{
			await ValueTask.CompletedTask;
			return zone;
		});
		_zones.TryAdd(zone.Object().DBRef.Number, []);
		_zones[zone.Object().DBRef.Number].Add(target.Object());
	}

	private SharpRoom Room(int number, string name, AnySharpObject map)
	{
		var room = _objects.CreateRoom(number, name);
		Zone(new AnySharpObject(room), map);
		return room;
	}

	private void Indexed(params int[] numbers) =>
		_mediator.Send(Arg.Any<GetIndexedAttributeQuery>(), Arg.Any<CancellationToken>()).Returns(
			ValueTask.FromResult<IndexedAttributeResult>(new IndexedAttributePage(
				[.. numbers.Select(number => new IndexedAttributeHit(number, 0, -1, IndexedAttributeFacts.None))], null)));

	private static void Dark(SharpRoom room) =>
		room.Object.Flags = new(() => new[]
		{
			new SharpObjectFlag
			{
				Name = "DARK", Symbol = "D", SetPermissions = [], UnsetPermissions = [], System = true, TypeRestrictions = []
			}
		}.ToAsyncEnumerable());

	[Test]
	public async Task ListsOnlyObjectsWhoseKindIsAKind()
	{
		Room(10, "Quay", Map(50, "Harbour", MapKinds.Coordinates));
		Room(11, "Shed", Map(51, "Not a map", "spiral"));
		Room(12, "Grotto", Map(52, "Caves", "Compass"));
		Indexed(50, 51, 52);

		var maps = await Reader.ListAsync(_viewer, default);

		await Assert.That(maps.Select(map => (map.Id, map.Kind))).IsEquivalentTo([("#52", MapKinds.Compass), ("#50", MapKinds.Coordinates)]);
		await Assert.That(maps[0].Name).IsEqualTo("Caves");
	}

	[Test]
	public async Task ParentIsTheMapsZoneWhenThatIsAMap()
	{
		var city = Map(50, "City", MapKinds.Graph);
		var harbour = Map(51, "Harbour", MapKinds.Coordinates);
		var caves = Map(52, "Caves", MapKinds.Compass);
		Zone(harbour, city);
		Zone(caves, _viewer);
		Zone(city, city);
		Room(10, "Quay", harbour);
		Room(12, "Grotto", caves);
		Indexed(50, 51, 52);

		var maps = (await Reader.ListAsync(_viewer, default)).ToDictionary(map => map.Id);

		await Assert.That(maps["#51"].Parent).IsEqualTo("#50");
		await Assert.That(maps["#52"].Parent).IsNull().Because("#3 is a player, not a map");
		await Assert.That(maps["#50"].Parent).IsNull().Because("a map zoned to itself is inside nothing");
	}

	[Test]
	public async Task AMapWithNothingTheViewerMaySeeIsListedOnlyForWhoControlsIt()
	{
		var empty = Map(50, "Docks", MapKinds.Compass);
		Dark(Room(11, "Vault", Map(51, "Vaults", MapKinds.Compass)));
		Indexed(50, 51);

		await Assert.That(await Reader.ListAsync(_viewer, default)).IsEmpty();

		_permissions.Controls(_builder, empty).Returns(true);

		await Assert.That((await Reader.ListAsync(_builder, default)).Select(map => map.Id)).IsEquivalentTo(["#50"]);
	}

	[Test]
	public async Task PositionsAreReadAsTheMapsKindSays()
	{
		var grid = Map(50, "Harbour", MapKinds.Coordinates);
		Room(10, "Quay", grid);
		_values[(10, "MAP`COORDS`X")] = "3";
		_values[(10, "MAP`COORDS`Y")] = "-1";
		_values[(10, "MAP`POS`X")] = "900";
		_values[(10, "MAP`SIZE`W")] = "2";

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.Rooms.Single().Position).IsEquivalentTo([3d, -1d, 0d]);
		await Assert.That(map.Rooms.Single().Size).IsEquivalentTo([2d, 1d]);

		var picture = Map(51, "City", MapKinds.Graph);
		Room(11, "Square", picture);
		_values[(11, "MAP`POS`X")] = "120.5";
		_values[(11, "MAP`POS`Y")] = "80";
		_values[(11, "MAP`COORDS`X")] = "3";

		var city = (await Reader.ReadAsync(_viewer, 51, default)).Expect<MapDto>();

		await Assert.That(city.Rooms.Single().Position).IsEquivalentTo([120.5, 80d]);
		await Assert.That(city.Rooms.Single().Size).IsNull();
	}

	[Test]
	public async Task ADarkRoomIsLeftOutForAViewerWhoMayNotExamineIt()
	{
		var grid = Map(50, "Harbour", MapKinds.Coordinates);
		Room(10, "Quay", grid);
		Dark(Room(11, "Smugglers' cellar", grid));

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();
		await Assert.That(map.Rooms.Select(room => room.Id)).IsEquivalentTo(["#10"]);

		_permissions.CanExamine(_builder, Arg.Any<AnySharpObject>()).Returns(true);
		var built = (await Reader.ReadAsync(_builder, 50, default)).Expect<MapDto>();
		await Assert.That(built.Rooms.Select(room => room.Id)).IsEquivalentTo(["#10", "#11"]);
	}

	[Test]
	public async Task AnExitToAnotherMapNamesThatMap()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var city = Map(51, "City", MapKinds.Graph);
		var quay = Room(10, "Quay", harbour);
		var gate = Room(11, "Gate", harbour);
		var square = Room(20, "Square", city);
		var north = _objects.CreateExit(30, "North", ["n"], quay, gate).Expect<SharpExit>();
		var road = _objects.CreateExit(31, "Road", [], quay, square).Expect<SharpExit>();
		_mediator.CreateStream(Arg.Any<GetExitsQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
			call.Arg<GetExitsQuery>().DBRef is DBRef { Number: 10 } ? new[] { north, road }.ToAsyncEnumerable() : AsyncEnumerable.Empty<SharpExit>());
		_values[(30, "ENVIRONMENT")] = "Alley";

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();
		var exits = map.Exits.ToDictionary(exit => exit.Id);

		await Assert.That(exits["#30"].Destination).IsEqualTo("#11");
		await Assert.That(exits["#30"].Aliases).IsEquivalentTo(["n"]);
		await Assert.That(exits["#30"].DestinationMap).IsNull();
		await Assert.That((exits["#30"].Environment, exits["#31"].Environment)).IsEqualTo(("alley", null)).Because("a tile set draws the exit as that kind of street");
		await Assert.That(exits["#31"].Destination).IsEqualTo("#20");
		await Assert.That(exits["#31"].DestinationMap?.Name).IsEqualTo("City");
	}

	[Test]
	public async Task AnObjectWithoutAKindIsNoMap()
	{
		_objects.CreateThing(50, "Plain thing", _start, _builder);

		await Assert.That(await Reader.ReadAsync(_viewer, 50, default) is NotFound).IsTrue();
	}

	private sealed class StoredPlaces(int mapNumber, string space, params (int X, int Y, int Level)[] hidden) : IWorldMapSource
	{
		public List<MapWindow> Asked { get; } = [];

		public ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct) =>
			ValueTask.FromResult(hidden.Contains((x, y, level)));

		public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct) =>
			ValueTask.FromResult<Found<MapSpaceDto>>(map.Object().DBRef.Number == mapNumber
				? new MapSpaceDto(space, -10, -10, 10, 10, [0, 1])
				: new NotFound());

		public ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct)
		{
			Asked.Add(window);
			return ValueTask.FromResult(new MapCellsDto(window.Level, window.Left, window.Bottom, window.Right, window.Top,
				[new MapCellDto(window.Left, window.Bottom, "forest")], [], false));
		}
	}

	private WorldMapReader Stored(int mapNumber) => new(_mediator, _permissions, _reality, _attributes, _connections,
		[new StoredPlaces(mapNumber, MapSpaces.Square)]);

	[Test]
	public async Task AMapTakesItsTileSetFromTheNearestMapAroundIt()
	{
		var world = Map(50, "World", MapKinds.Coordinates);
		var wilds = Map(51, "Wilds", MapKinds.Coordinates);
		Zone(wilds, world);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";
		_values[(50, WorldMapReader.PaletteAttribute)] = "night";
		_values[(50, WorldMapReader.SeedAttribute)] = "12";
		_values[(51, "MAP`LEGEND`SWAMP`TILE")] = "Forest";
		_values[(51, "MAP`LEGEND`SWAMP`TONE")] = "ok";

		var tiled = (await Stored(51).TiledAsync(_viewer, 51, default, default)).Expect<TiledMap>();

		await Assert.That(tiled.Set).IsEqualTo("small-land/land");
		await Assert.That(tiled.PaletteFrom!.Object().DBRef.Number).IsEqualTo(50);
		await Assert.That(tiled.Seed).IsEqualTo(0).Because("a seed is each map's own");

		_values[(51, WorldMapReader.TilesAttribute)] = WorldMapReader.NoTiles;
		await Assert.That(await Stored(51).TiledAsync(_viewer, 51, default, default) is NotFound).IsTrue().Because("'none' draws this map plain whatever is around it");
	}

	[Test]
	public async Task AMapHasTheEffectsOfTheMapsAroundItUnderNamesItDoesNotUse()
	{
		var world = Map(50, "World", MapKinds.Coordinates);
		var wilds = Map(51, "Wilds", MapKinds.Coordinates);
		Zone(wilds, world);
		_permissions.Controls(_viewer, wilds).Returns(true);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";
		(int Map, string Id, string Text)[] effects =
		[
			(50, "GULLS", """{"kind":"sky","sprite":"gull"}"""), (50, "NIGHT", "u(me/secret)"), (50, "RAIN", """{"kind":"dark"}"""), (50, "TOWNS", """{"kind":"fog"}"""),
			(51, "RAIN", "none"), (51, "TOWNS", """{"kind":"light","on":"town"}"""),
		];
		_attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), $"{WorldMapReader.EffectsAttribute}`*", false, Arg.Any<IAttributeService.AttributePatternMode>())
			.Returns(call => ValueTask.FromResult<SharpAttributesOrError>(effects.Where(effect => effect.Map == call.ArgAt<AnySharpObject>(1).Object().DBRef.Number)
				.Select(effect => Attribute($"{WorldMapReader.EffectsAttribute}`{effect.Id}", effect.Text)).ToArray()));

		var tiled = (await Stored(51).TiledAsync(_viewer, 51, default, default)).Expect<TiledMap>();
		var edited = (await Stored(51).ReadAsync(_viewer, 51, default)).Expect<MapDto>().Tiles!;
		var trying = (await Stored(51).TiledAsync(_viewer, 51, new(null, null, new Dictionary<string, string> { ["Night"] = "none" }), default)).Expect<TiledMap>();

		await Assert.That(trying.Effects.Where(effect => effect.Id.Equals("night", StringComparison.OrdinalIgnoreCase)).Select(effect => (effect.Id, effect.Text)).ToArray()).IsEquivalentTo([("night", "none")]);
		await Assert.That(tiled.Effects.Select(effect => (effect.Id, effect.Text, effect.Holder.Object().DBRef.Number)).ToArray()).IsEquivalentTo([
			("gulls", """{"kind":"sky","sprite":"gull"}""", 50), ("night", "u(me/secret)", 50), ("rain", "none", 51), ("towns", """{"kind":"light","on":"town"}""", 51)]);
		await Assert.That(edited.OwnEffects.Select(effect => effect.Id).ToArray()).IsEquivalentTo(["rain", "towns"]);
		await Assert.That(edited.InheritedEffects).IsEquivalentTo([new MapOwnEffectDto("gulls", """{"kind":"sky","sprite":"gull"}"""), new MapOwnEffectDto("night", ""),
			new MapOwnEffectDto("rain", """{"kind":"dark"}"""), new MapOwnEffectDto("towns", """{"kind":"fog"}""")])
			.Because("whoever edits this map may not read the softcode of the one around it");
	}

	[Test]
	public async Task AMapOfRoomsIsDrawnWithATileSetOfItsOwn()
	{
		var world = Map(50, "World", MapKinds.Coordinates);
		Zone(Map(51, "House", MapKinds.Compass), world);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";

		await Assert.That((await Reader.TiledAsync(_viewer, 50, default, default)).Expect<TiledMap>().Set).IsEqualTo("small-land/land");
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Tiles!.Set).IsEqualTo("small-land/land");
		await Assert.That(await Reader.TiledAsync(_viewer, 51, default, default) is NotFound).IsTrue().Because("the set of the map around it is not for its rooms");
	}

	[Test]
	public async Task ALevelIsDrawnWithATileSetOfItsOwn()
	{
		var world = Map(50, "World", MapKinds.Coordinates);
		var wilds = Map(51, "Wilds", MapKinds.Coordinates);
		Zone(wilds, world);
		_permissions.Controls(_viewer, wilds).Returns(true);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";
		_values[(50, WorldMapReader.LevelTiles(2))] = "small-land/isles";
		(int Level, string Set)[] levels = [(-1, "small-land/cave"), (1, "None")];
		foreach (var (level, set) in levels) _values[(51, WorldMapReader.LevelTiles(level))] = set;
		_attributes.GetAttributePatternAsync(wilds, wilds, "MAP`LEVEL`*`TILES", false, Arg.Any<IAttributeService.AttributePatternMode>())
			.Returns(ValueTask.FromResult<SharpAttributesOrError>(levels.Select(level => Attribute(WorldMapReader.LevelTiles(level.Level), level.Set)).ToArray()));

		var settings = (await Stored(51).ReadAsync(_viewer, 51, default)).Expect<MapDto>().Tiles!;

		await Assert.That(new[] { -1, 0, 1, 2 }.Select(level => settings.At(level).Set)).IsEquivalentTo(["small-land/cave", "small-land/land", null, "small-land/land"])
			.Because("the levels of the map around this one are not its levels");
		await Assert.That(settings.OwnLevelSets).IsEquivalentTo([new MapLevelSetDto(-1, "small-land/cave"), new MapLevelSetDto(1, "None")]);
		await Assert.That((await DrawnAsync(-1), await DrawnAsync(0), await DrawnAsync(1), await DrawnAsync(2))).IsEqualTo(("small-land/cave", "small-land/land", null, "small-land/land"));

		async Task<string?> DrawnAsync(int level) => await Stored(51).TiledAsync(_viewer, 51, default, default, level: level) is TiledMap map ? map.Set : null;
	}

	[Test]
	public async Task AMapWithoutAGridHasNoTiles()
	{
		Map(50, "Isle", MapKinds.Graph);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";

		await Assert.That(await Reader.TiledAsync(_viewer, 50, default, default) is NotFound).IsTrue();
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Tiles).IsNull();
	}

	[Test]
	public async Task OnlyWhoEditsAMapIsToldItsTileSettings()
	{
		var map = Map(50, "World", MapKinds.Coordinates);
		_values[(50, WorldMapReader.TilesAttribute)] = "small-land/land";
		_values[(50, WorldMapReader.PaletteAttribute)] = "[u(here/season)]";
		_values[(50, WorldMapReader.SeedAttribute)] = "7";

		var seen = (await Stored(50).ReadAsync(_viewer, 50, default)).Expect<MapDto>().Tiles!;
		_permissions.Controls(_viewer, map).Returns(true);
		var edited = (await Stored(50).ReadAsync(_viewer, 50, default)).Expect<MapDto>().Tiles!;

		var tried = (await Stored(50).TiledAsync(_viewer, 50, new("small-land/isles", 9), default)).Expect<TiledMap>();
		await Assert.That((tried.Set, tried.Seed)).IsEqualTo(("small-land/isles", 9)).Because("a builder may try a look before setting it");
		_permissions.Controls(_viewer, map).Returns(false);
		await Assert.That((await Stored(50).TiledAsync(_viewer, 50, new("small-land/isles", 9), default)).Expect<TiledMap>().Set).IsEqualTo("small-land/land");
		await Assert.That((seen.Set, seen.OwnPalette)).IsEqualTo(("small-land/land", null));
		await Assert.That((edited.OwnSet, edited.OwnPalette, edited.Seed)).IsEqualTo(("small-land/land", "[u(here/season)]", 7));
	}

	[Test]
	public async Task APictureOfAMapAroundItIsListedWithItsCategoryAndTagsAndDrawnWithoutThem()
	{
		var map = Map(50, "Harbour", MapKinds.Coordinates);
		var world = Map(51, "World", MapKinds.Coordinates);
		Zone(map, world);
		_values[(51, WorldMapReader.TilesAttribute)] = "small-land/land";
		var balloon = Attribute("MAP`PICTURES`BALLOON", """{"picture":"/api/wiki-assets/ab/balloon.png","category":"vehicles","tags":["sky"]}""");
		_attributes.GetAttributePatternAsync(world, world, "MAP`PICTURES`*", false, IAttributeService.AttributePatternMode.Wildcard).Returns(new SharpAttributesOrError(new[] { balloon }));
		_permissions.Controls(_viewer, map).Returns(true);

		var above = (await Stored(50).ReadAsync(_viewer, 50, default)).Expect<MapDto>().Tiles!.InheritedPictures.Single();
		var drawn = (await Stored(50).TiledAsync(_viewer, 50, default, default)).Expect<TiledMap>().Pictures.Single();

		var listed = MapPictureSpec.Read(above.Text).Expect<MapPictureSpec>();
		await Assert.That($"{listed.Category} {string.Join(',', listed.Tags)}").IsEqualTo("vehicles sky");
		await Assert.That((drawn.Spec.Category, drawn.Spec.Tags.Count)).IsEqualTo((null, 0)).Because("they change nothing on the map, so its pictures stay in the cache");
	}

	[Test]
	public async Task AMapASourceStoresSaysItsSpace()
	{
		Map(50, "Wilds", MapKinds.Coordinates);
		Map(51, "Harbour", MapKinds.Coordinates);
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections,
			[new StoredPlaces(50, MapSpaces.Hex)]);

		await Assert.That((await reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Space?.Kind).IsEqualTo(MapSpaces.Hex);
		await Assert.That((await reader.ReadAsync(_viewer, 51, default)).Expect<MapDto>().Space).IsNull();
	}

	[Test]
	public async Task ARoomStandingOnAPlaceIsDrawnThere()
	{
		var wilds = Map(50, "Wilds", MapKinds.Coordinates);
		Room(10, "Glade", wilds);
		_values[(10, WorldMapReader.PlaceAttribute)] = "#50:0/3,-2,1";
		Room(11, "Kept hut", wilds);
		_values[(11, WorldMapReader.PlaceAttribute)] = "#50:0/4,4,0";
		_values[(11, "MAP`COORDS`X")] = "9";
		Room(12, "Stray", wilds);
		_values[(12, WorldMapReader.PlaceAttribute)] = "#51:0/1,1,0";
		Room(13, "Recycled", wilds);
		_values[(13, WorldMapReader.PlaceAttribute)] = "#50:77/1,1,0";
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections,
			[new StoredPlaces(50, MapSpaces.Square)]);

		var rooms = (await reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.ToDictionary(room => room.Name);

		await Assert.That(rooms["Glade"].Position).IsEquivalentTo([3.0, -2.0, 1.0]);
		await Assert.That(rooms["Kept hut"].Position).IsEquivalentTo([9.0, 0.0, 0.0]).Because("coordinates of its own win");
		await Assert.That(rooms["Kept hut"].Place).IsEquivalentTo([4.0, 4.0, 0.0]).Because("a drawing of the places has it there");
		await Assert.That(rooms["Stray"].Position).IsNull().Because("its place is on another map");
		await Assert.That(rooms["Recycled"].Position).IsNull().Because("its place is on an earlier object with this number");
		await Assert.That(rooms.Values.Where(room => room.OnPlace).Select(room => room.Name)).IsEquivalentTo(["Glade", "Kept hut"])
			.Because("the map's own ways lead to a room on one of its places");
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.Single(room => room.Name == "Glade").Position)
			.IsNull().Because("a map no source stores has no places to stand on");
	}

	[Test]
	public async Task ARoomWithCoordinatesOfItsOwnKeepsItsHiddenPlaceToItself()
	{
		var wilds = Map(50, "Wilds", MapKinds.Coordinates);
		Room(10, "Glade", wilds);
		_values[(10, WorldMapReader.PlaceAttribute)] = "#50:0/3,-2,1";
		_values[(10, "MAP`COORDS`X")] = "9";
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections,
			[new StoredPlaces(50, MapSpaces.Square, (3, -2, 1))]);

		var glade = (await reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.Single();

		await Assert.That((glade.Position![0], glade.Place)).IsEqualTo((9.0, (double[]?)null));
	}

	[Test]
	public async Task AZoneThatIsNoMapIsReadByAKindOnlyForWhoSeesAndExaminesIt()
	{
		Room(10, "Quay", _objects.CreateThing(50, "Harbour", _start, _builder));
		await Assert.That(await Reader.ReadAsync(_viewer, 50, default, kind: MapKinds.Compass, unpublished: true) is NotFound).IsTrue();

		_permissions.CanExamine(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>()).Returns(true);
		await Assert.That(await Reader.ReadAsync(_viewer, 50, default) is NotFound).IsTrue();
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default, kind: MapKinds.Compass, unpublished: true)).Expect<MapDto>().Map.Kind).IsEqualTo(MapKinds.Compass);

		_reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Is<DBRef>(target => target.Number == 50), Arg.Any<CancellationToken>()).Returns(false);
		await Assert.That(await Reader.ReadAsync(_viewer, 50, default, kind: MapKinds.Compass, unpublished: true) is NotFound).IsTrue();
	}

	[Test]
	public async Task ARoomStandingOnAHiddenPlaceIsLeftOff()
	{
		var wilds = Map(50, "Wilds", MapKinds.Coordinates);
		Room(10, "Glade", wilds);
		_values[(10, WorldMapReader.PlaceAttribute)] = "#50:0/3,-2,1";
		Room(11, "Kept hut", wilds);
		_values[(11, WorldMapReader.PlaceAttribute)] = "#50:0/4,4,0";
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections,
			[new StoredPlaces(50, MapSpaces.Square, (3, -2, 1))]);

		var rooms = (await reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.Select(room => room.Name);

		await Assert.That(rooms).IsEquivalentTo(["Kept hut"]).Because("a hidden place keeps its room off the map with it");
	}

	[Test]
	public async Task CellsComeFromTheSourceThatStoresTheMap()
	{
		Map(50, "Wilds", MapKinds.Coordinates);
		Map(51, "Harbour", MapKinds.Coordinates);
		var other = new StoredPlaces(51, MapSpaces.Square);
		var wilds = new StoredPlaces(50, MapSpaces.Square);
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections, [other, wilds]);
		var window = new MapWindow(0, -4, -2, 4, 2);

		var cells = (await reader.CellsAsync(_viewer, 50, window, default)).Expect<MapCellsDto>();

		await Assert.That(cells.Cells.Single()).IsEqualTo(new MapCellDto(-4, -2, "forest"));
		await Assert.That(wilds.Asked).IsEquivalentTo([window]);
		await Assert.That(other.Asked).IsEmpty();
	}

	[Test]
	public async Task CellsOfAMapNoSourceStoresAreNotFound()
	{
		Map(50, "Harbour", MapKinds.Coordinates);
		_objects.CreateThing(52, "Plain thing", _start, _builder);
		var reader = new WorldMapReader(_mediator, _permissions, _reality, _attributes, _connections,
			[new StoredPlaces(52, MapSpaces.Square)]);
		var window = new MapWindow(0, 0, 0, 1, 1);

		await Assert.That(await reader.CellsAsync(_viewer, 50, window, default) is NotFound).IsTrue();
		await Assert.That(await reader.CellsAsync(_viewer, 52, window, default) is NotFound).IsTrue()
			.Because("a source cannot make an object without a kind a map");
	}

	[Test]
	public async Task AWindowCountsItsCells()
	{
		await Assert.That(new MapWindow(0, -63, -63, 64, 64).Cells).IsEqualTo(MapWindow.MaxCells);
		await Assert.That(new MapWindow(0, int.MinValue, 0, int.MaxValue, 0).Cells).IsGreaterThan(MapWindow.MaxCells);
		// Both sides 2^32 long: their product would overflow to 0, and pass for a window of no cells.
		await Assert.That(new MapWindow(0, int.MinValue, int.MinValue, int.MaxValue, int.MaxValue).Cells).IsGreaterThan(MapWindow.MaxCells);
	}

	[Test]
	public async Task TheViewersRoomIsHereOnlyOnItsOwnMap()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var quay = Room(10, "Quay", harbour);
		var viewer = _objects.CreatePlayer(4, "Sailor", quay);

		await Assert.That((await Reader.ReadAsync(viewer, 50, default)).Expect<MapDto>().Here).IsEqualTo("#10");
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Here).IsNull();
	}

	[Test]
	public async Task ARegionIsAMapZonedToThisOneAndHereFollowsTheZonesUp()
	{
		var earth = Map(50, "Earth", MapKinds.Graph);
		var states = Map(51, "United States", MapKinds.Coordinates);
		var city = Map(52, "New York", MapKinds.Coordinates);
		var hidden = Map(53, "Secret base", MapKinds.Graph);
		var rock = _objects.CreateThing(54, "Rock", _start, _builder);
		Zone(states, earth);
		Zone(hidden, earth);
		Zone(rock, earth);
		Zone(city, states);
		var street = Room(10, "Flatbush Avenue", city);
		_values[(51, "MAP`POS`X")] = "300";
		_values[(51, "MAP`POS`Y")] = "120";
		_values[(51, "MAP`SIZE`W")] = "200";
		_reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Is<DBRef>(target => target.Number == 53), Arg.Any<CancellationToken>()).Returns(false);
		var walker = _objects.CreatePlayer(4, "Walker", street);

		var map = (await Reader.ReadAsync(walker, 50, default)).Expect<MapDto>();

		await Assert.That(map.Regions.Select(region => (region.Id, region.Name))).IsEquivalentTo([("#51", "United States")])
			.Because("the rock is no map, and the viewer cannot perceive the secret base");
		await Assert.That(map.Regions.Single().Position).IsEquivalentTo([300d, 120d]);
		await Assert.That(map.Regions.Single().Size).IsEquivalentTo([200d, 1d]);
		await Assert.That(map.HereRegion).IsEqualTo("#51").Because("New York, the street's zone, is zoned to the United States");
		await Assert.That(map.Here).IsNull();
		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().HereRegion).IsNull();
	}

	[Test]
	public async Task AMapNamesItsLevelsAndTheOneItOpensOn()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		_values[(50, WorldMapReader.LevelAttribute)] = "-1";
		_attributes.GetAttributePatternAsync(harbour, harbour, "MAP`LEVEL`*", false, IAttributeService.AttributePatternMode.Wildcard)
			.Returns(new SharpAttributesOrError(new[]
			{
				Attribute("MAP`LEVEL`-1", "Sewers"), Attribute("MAP`LEVEL`0", "Streets"), Attribute("MAP`LEVEL`1", " "),
				Attribute("MAP`LEVEL`ROOF", "Rooftops"),
			}));

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.Level).IsEqualTo(-1);
		await Assert.That(map.LevelNames).IsEquivalentTo(new Dictionary<int, string> { [-1] = "Sewers", [0] = "Streets" });
	}

	[Test]
	public async Task ARoomsEnvironmentIsDrawnByTheNearestMapThatNamesIt()
	{
		var town = Map(50, "Town", MapKinds.Compass);
		var harbour = Map(51, "Harbour", MapKinds.Coordinates);
		Zone(harbour, town);
		Room(10, "Quay", harbour);
		_values[(10, WorldMapReader.EnvironmentAttribute)] = "Water";
		Room(11, "Lane", harbour);
		_attributes.GetAttributePatternAsync(harbour, harbour, "MAP`LEGEND`*`*", false, IAttributeService.AttributePatternMode.Wildcard)
			.Returns(new SharpAttributesOrError(new[]
			{
				Attribute("MAP`LEGEND`WATER`TONE", "Blue"), Attribute("MAP`LEGEND`WATER`ICON", "≈"),
				Attribute("MAP`LEGEND`DOCK`LABEL", " "),
			}));
		_attributes.GetAttributePatternAsync(town, town, "MAP`LEGEND`*`*", false, IAttributeService.AttributePatternMode.Wildcard)
			.Returns(new SharpAttributesOrError(new[]
			{
				Attribute("MAP`LEGEND`WATER`LABEL", "Sea"), Attribute("MAP`LEGEND`STREET`LABEL", "Street"),
				Attribute("MAP`LEGEND`STREET`TONE", "muted"),
			}));

		var map = (await Reader.ReadAsync(_viewer, 51, default)).Expect<MapDto>();

		await Assert.That(map.Rooms.Select(room => (room.Id, room.Environment))).IsEquivalentTo([("#10", (string?)"water"), ("#11", null)]);
		await Assert.That(map.Legend).IsEquivalentTo([
			new MapLegendDto("street", "Street", "muted", null) { Inherited = true },
			new MapLegendDto("water", "water", "blue", "≈") { Parent = new("water", "Sea", null, null) { Inherited = true } },
		]).Because("Harbour names water itself, so Town's label for it is only what shows once Harbour's is cleared; a blank value names nothing");
	}

	[Test]
	public async Task ARoomGivesItsBannerElseItsPictureWhenTheViewerMayReadIt()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		foreach (var (number, name) in new[] { (10, "Quay"), (11, "Lane"), (12, "Cellar"), (13, "Yard") }) Room(number, name, harbour);
		_values[(10, "IMAGE")] = "/assets/quay.jpg";
		_values[(10, "IMAGE`BANNER")] = "/assets/quay-wide.jpg";
		_values[(11, "IMAGE")] = "/assets/lane.jpg";
		_values[(12, "IMAGE")] = "/assets/cellar.jpg";
		// The cellar's owner keeps its picture to themselves.
		_attributes.GetAttributeAsync(_viewer, Arg.Is<AnySharpObject>(target => target.Object().DBRef.Number == 12), "IMAGE",
			IAttributeService.AttributeMode.Read, false).Returns(ValueTask.FromResult<OptionalSharpAttributeOrError>(new None()));

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.Rooms.Select(room => (room.Id, room.Picture))).IsEquivalentTo(
			[("#10", (string?)"/assets/quay-wide.jpg"), ("#11", "/assets/lane.jpg"), ("#12", null), ("#13", null)]);
	}

	[Test]
	public async Task ARoomListsTheConnectedPlayersTheViewerMayLocateThere()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var quay = Room(10, "Quay", harbour);
		var sailor = _objects.CreatePlayer(4, "Sailor", quay);
		var spy = _objects.CreatePlayer(5, "Spy", quay);
		_objects.CreatePlayer(6, "Ashore", _start);
		_objects.CreatePlayer(7, "Asleep", quay);
		foreach (var (number, handle) in new[] { (4, 1L), (4, 2L), (5, 3L), (6, 4L) })
			_connected.Add(new(handle, new DBRef(number), IConnectionService.ConnectionState.LoggedIn, _ => ValueTask.CompletedTask,
				_ => ValueTask.CompletedTask, () => System.Text.Encoding.UTF8, new()));
		_permissions.CanLocate(_viewer, Arg.Any<AnySharpObject>()).Returns(call => call.ArgAt<AnySharpObject>(1).Object().Name != "Spy");
		_permissions.CanSee(_viewer, Arg.Any<AnySharpObject>()).Returns(true);

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.Rooms.Single().People).IsEquivalentTo(["Sailor"])
			.Because("the spy is unfindable to the viewer, Asleep is not connected, and Ashore is on no room of this map");
		await Assert.That(map.Rooms.Single().Figures).IsEquivalentTo([new MapPersonDto(sailor.Object().DBRef.ToString(), "Sailor")]);

		var here = _objects.CreatePlayer(8, "Reader", quay);
		_connected.Add(new(5, new DBRef(8), IConnectionService.ConnectionState.LoggedIn, _ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => System.Text.Encoding.UTF8, new()));
		_permissions.CanLocate(here, Arg.Any<AnySharpObject>()).Returns(true);
		_permissions.CanSee(here, Arg.Any<AnySharpObject>()).Returns(true);
		await Assert.That((await Reader.ReadAsync(here, 50, default)).Expect<MapDto>().Rooms.Single().Figures.Where(person => person.You).Select(person => person.Name))
			.IsEquivalentTo(["Reader"]);
	}

	[Test]
	public async Task ARoomsSignIsReadWithItsIconAndColour()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		foreach (var (number, name) in new[] { (10, "Quay"), (11, "Lane"), (12, "Cellar"), (13, "Yard") }) Room(number, name, harbour);
		(_values[(10, "MAP`MARK")], _values[(10, "MAP`MARK`ICON")], _values[(10, "MAP`MARK`TONE")]) = ("Chandlery", "shop", "green");
		_values[(11, "MAP`MARK`ICON")] = "bed";
		_values[(12, "MAP`MARK`TONE")] = "green";
		_values[(13, "MAP`MARK")] = new string('x', 200);

		var signs = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.ToDictionary(room => room.Id, room => room.Marks.SingleOrDefault());

		await Assert.That(signs["#10"]).IsEqualTo(new MapMarkDto("Chandlery") { Icon = "shop", Tone = "green" });
		await Assert.That(signs["#11"]).IsEqualTo(new MapMarkDto("bed") { Icon = "bed" }).Because("a sign with no words is called by its icon");
		await Assert.That(signs["#12"]).IsNull().Because("a colour alone is no sign");
		await Assert.That(signs["#13"]!.Label.Length).IsEqualTo(MapMarkDto.MaxLabel);
	}

	[Test]
	public async Task WhoIsWhereIsReadWithoutTheRestOfTheMap()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var quay = Room(10, "Quay", harbour);
		var vault = Room(11, "Vault", harbour);
		Dark(vault);
		var elsewhere = Room(20, "Square", Map(51, "City", MapKinds.Coordinates));
		var players = new[] { _objects.CreatePlayer(4, "Sailor", quay), _objects.CreatePlayer(5, "Guard", vault), _objects.CreatePlayer(6, "Mayor", elsewhere) };
		foreach (var player in players)
			_connected.Add(new(player.Object().DBRef.Number, player.Object().DBRef, IConnectionService.ConnectionState.LoggedIn, _ => ValueTask.CompletedTask,
				_ => ValueTask.CompletedTask, () => System.Text.Encoding.UTF8, new()));
		foreach (var reader in new[] { _viewer, players[0] })
		{
			_permissions.CanLocate(reader, Arg.Any<AnySharpObject>()).Returns(true);
			_permissions.CanSee(reader, Arg.Any<AnySharpObject>()).Returns(true);
		}
		var regatta = new MapMarkDto("Regatta") { Package = "scene-map" };
		var marks = new[] { 10, 11, 20, 99 }.ToDictionary(room => room, _ => (IReadOnlyList<MapMarkDto>)[regatta]);

		var now = (await Reader.NowAsync(_viewer, 50, marks, default)).Expect<MapNowDto>();

		await Assert.That(now.Here).IsNull();
		await Assert.That(now.Rooms.Select(room => room.Id)).IsEquivalentTo(["#10"]).Because("the vault is dark to the viewer, and the other rooms are not on this map");
		await Assert.That(now.Rooms[0].People.Select(person => person.Name)).IsEquivalentTo(["Sailor"]);
		await Assert.That(now.Rooms[0].Marks).IsEquivalentTo([regatta]);
		await Assert.That((await Reader.NowAsync(players[0], 50, marks, default)).Expect<MapNowDto>().Here).IsEqualTo("#10");
		await Assert.That(await Reader.NowAsync(_viewer, 10, marks, default) is Library.DiscriminatedUnions.NotFound).IsTrue();
	}

	[Test]
	public async Task AMapSendsItsBackdropAsStored()
	{
		Map(50, "Isle", MapKinds.Graph);
		_values[(50, WorldMapReader.BackdropAttribute)] = "/api/wiki-assets/7/isle.webp";
		Map(51, "Plain", MapKinds.Graph);

		var isle = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();
		var plain = (await Reader.ReadAsync(_viewer, 51, default)).Expect<MapDto>();

		await Assert.That(isle.Backdrop).IsEqualTo("/api/wiki-assets/7/isle.webp");
		await Assert.That(plain.Backdrop).IsNull();
	}

	private readonly Dictionary<int, List<SharpExit>> _exits = new();

	/// <summary>An exit from <paramref name="from"/> to <paramref name="to"/>, owned by the builder, listed in its room.</summary>
	private void Exit(int number, string name, string[] aliases, SharpRoom from, SharpRoom to)
	{
		if (_objects.CreateExit(number, name, aliases, from, to) is not SharpExit exit || _builder is not SharpPlayer builder)
			throw new InvalidOperationException("The factory made no exit.");
		exit.Object.Owner = new(async _ =>
		{
			await ValueTask.CompletedTask;
			return builder;
		});
		_exits.TryAdd(from.Object.DBRef.Number, []);
		_exits[from.Object.DBRef.Number].Add(exit);
		_mediator.CreateStream(Arg.Any<GetExitsQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
			(call.Arg<GetExitsQuery>().DBRef is DBRef room ? _exits.GetValueOrDefault(room.Number) ?? [] : []).ToAsyncEnumerable());
	}

	[Test]
	public async Task ARouteCrossesMapsAndWalksAsOneLine()
	{
		var town = Map(50, "Town", MapKinds.Compass);
		var coast = Map(60, "Coast", MapKinds.Graph);
		var gate = Room(10, "Gate", town);
		var square = Room(11, "Square", town);
		var beach = Room(20, "Beach", coast);
		Exit(100, "Gate", ["g"], _start, gate);
		Exit(101, "North", ["n"], gate, square);
		Exit(102, "Coast road", ["road"], square, beach);
		// A longer way round is not taken.
		Exit(103, "Lane", [], gate, _objects.CreateRoom(12, "Lane"));
		Exit(104, "On", [], _objects.CreateRoom(12, "Lane"), square);

		var route = (await Reader.RouteAsync(_viewer, 20, default)).Expect<MapRouteDto>();

		await Assert.That(route.Steps.Select(step => (step.Exit, step.Destination, step.Map?.Id ?? "none")))
			.IsEquivalentTo([("#100", "#10", "#50"), ("#101", "#11", "#50"), ("#102", "#20", "#60")]);
		await Assert.That(route.Command).IsEqualTo("walk Gate North road");
	}

	[Test]
	public async Task AnExitWithNoNameWithoutASpaceIsWalkedByItsNameInQuotes()
	{
		var town = Map(50, "Town", MapKinds.Compass);
		var gate = Room(10, "Gate", town);
		Exit(100, "Old gate", ["The arch"], _start, gate);

		var route = (await Reader.RouteAsync(_viewer, 10, default)).Expect<MapRouteDto>();

		await Assert.That(route.Steps).Count().IsEqualTo(1);
		await Assert.That(route.Command).IsEqualTo("walk \"Old gate\"");
	}

	[Test]
	[Arguments("Port\"side", new[] { "port" }, "port")]
	[Arguments("Port\"side", new string[0], null)]
	[Arguments("Old \"gate\"", new string[0], null)]
	public async Task AWordNeverCarriesAQuoteWalkWouldSplitOn(string name, string[] aliases, string? word)
		=> await Assert.That(WorldMapReader.Word(name, aliases)).IsEqualTo(word);

	[Test]
	public async Task NoRouteToARoomNoExitReaches()
	{
		var town = Map(50, "Town", MapKinds.Compass);
		Room(10, "Gate", town);
		Room(11, "Island", town);
		Exit(100, "Gate", [], _start, _objects.CreateRoom(10, "Gate"));

		await Assert.That(await Reader.RouteAsync(_viewer, 11, default) is NotFound).IsTrue();
		await Assert.That((await Reader.RouteAsync(_viewer, 1, default)).Expect<MapRouteDto>().Steps).IsEmpty();
	}

	[Test]
	public async Task ABuilderWhoControlsTheMapMayEditItAndAddTheRoomsItsExitsReach()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var caves = Map(51, "Caves", MapKinds.Compass);
		var quay = Room(10, "Quay", harbour);
		Room(11, "Theirs", harbour);
		Exit(100, "Shed", [], quay, _objects.CreateRoom(20, "Shed"));
		Exit(101, "Cellar", [], quay, _objects.CreateRoom(21, "Cellar"));
		Exit(102, "Grotto", [], quay, Room(22, "Grotto", caves));
		Exit(103, "Shed door", [], quay, _objects.CreateRoom(20, "Shed"));
		_permissions.Controls(_builder, Arg.Any<AnySharpObject>()).Returns(call =>
			call.ArgAt<AnySharpObject>(1).Object().DBRef.Number is 50 or 10 or 20 or 22);

		var map = (await Reader.ReadAsync(_builder, 50, default)).Expect<MapDto>();

		await Assert.That(map.CanEdit).IsTrue();
		await Assert.That(map.Rooms.Select(room => (room.Name, room.Editable))).IsEquivalentTo([("Quay", true), ("Theirs", false)]);
		await Assert.That(map.Nearby.Select(room => room.Id)).IsEquivalentTo(["#20"])
			.Because("the cellar is not the builder's, and the grotto is on the caves map already");
	}

	[Test]
	public async Task ARoomEnteredFromAnotherMapIsMarkedForWhoEditsIt()
	{
		var isle = Map(50, "Isle", MapKinds.Coordinates);
		var town = Map(51, "Town", MapKinds.Compass);
		var road = Room(10, "Road", isle);
		var field = Room(11, "Field", isle);
		Room(12, "Moor", isle);
		var gate = Room(20, "Gate", town);
		SharpExit[] ways = [_objects.CreateExit(100, "Out", [], gate, road).Expect<SharpExit>(), _objects.CreateExit(101, "Over", [], road, field).Expect<SharpExit>()];
		_mediator.CreateStream(Arg.Any<GetEntrancesQuery>(), Arg.Any<CancellationToken>()).Returns(call =>
			call.Arg<GetEntrancesQuery>().Destination.Number switch
			{
				10 => new[] { ways[0] }.ToAsyncEnumerable(),
				11 => new[] { ways[1] }.ToAsyncEnumerable(),
				_ => AsyncEnumerable.Empty<SharpExit>(),
			});
		_permissions.Controls(_builder, Arg.Any<AnySharpObject>()).Returns(true);

		var built = (await Reader.ReadAsync(_builder, 50, default)).Expect<MapDto>();
		await Assert.That(built.Rooms.Where(room => room.EnteredFromOutside).Select(room => room.Name)).IsEquivalentTo(["Road"])
			.Because("the way to the field starts on this map, and none leads to the moor");

		var seen = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();
		await Assert.That(seen.Rooms.Any(room => room.EnteredFromOutside)).IsFalse();
	}

	[Test]
	public async Task ABuilderMayChangeTheExitsTheyControlAndADestroyedExitIsNotDrawn()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var quay = Room(10, "Quay", harbour);
		var shed = Room(11, "Shed", harbour);
		Exit(100, "East", ["e"], quay, shed);
		Exit(101, "Their door", [], quay, shed);
		Exit(102, "Old door", [], quay, shed);
		_exits[10][2].Object.Flags = new(() => new[]
		{
			new SharpObjectFlag
			{
				Name = "GOING", Symbol = "G", SetPermissions = [], UnsetPermissions = [], System = true, TypeRestrictions = []
			}
		}.ToAsyncEnumerable());
		_permissions.Controls(_builder, Arg.Any<AnySharpObject>()).Returns(call =>
			call.ArgAt<AnySharpObject>(1).Object().DBRef.Number is 50 or 10 or 11 or 100 or 102);

		var map = (await Reader.ReadAsync(_builder, 50, default)).Expect<MapDto>();

		await Assert.That(map.Exits.Select(exit => (exit.Name, exit.Editable))).IsEquivalentTo([("East", true), ("Their door", false)])
			.Because("@destroy leaves an exit GOING until it is purged");
	}

	[Test]
	public async Task AViewerWhoDoesNotControlTheMapIsOfferedNothing()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		var quay = Room(10, "Quay", harbour);
		Exit(100, "Shed", [], quay, _objects.CreateRoom(20, "Shed"));
		_permissions.Controls(_viewer, Arg.Any<AnySharpObject>()).Returns(call => call.ArgAt<AnySharpObject>(1).Object().DBRef.Number is 10 or 20);

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.CanEdit).IsFalse();
		await Assert.That(map.Rooms.Single().Editable).IsFalse().Because("a room is changed through its map");
		await Assert.That(map.Nearby).IsEmpty();
	}

	[Test]
	public async Task ARoomsPlaceIsReadAsTheRoomNotTheMapsOwner()
	{
		var harbour = Map(50, "Harbour", MapKinds.Coordinates);
		Room(10, "Quay", harbour);
		_values[(10, "MAP`COORDS`X")] = "2";
		// The map's owner may not read the attributes of a room a wizard dug into the map.
		_attributes.GetAttributeAsync(Arg.Is<AnySharpObject>(reader => reader.Object().DBRef.Number != 10),
				Arg.Is<AnySharpObject>(target => target.Object().DBRef.Number == 10), Arg.Any<string>(), IAttributeService.AttributeMode.Read, false)
			.Returns(ValueTask.FromResult<OptionalSharpAttributeOrError>(new None()));

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That(map.Rooms.Single().Position).IsEquivalentTo([2.0, 0.0, 0.0]);
	}

	[Test]
	[Arguments("Bending", "bending")]
	[Arguments("straight", "straight")]
	[Arguments("wavy", null)]
	[Arguments(null, null)]
	public async Task AMapAndARoomSayWhetherStreetsBend(string? value, string? shape)
	{
		Room(10, "Quay", Map(50, "Harbour", MapKinds.Coordinates));
		if (value is not null) _values[(50, "MAP`STREETS")] = _values[(10, "MAP`STREETS")] = value;

		var map = (await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>();

		await Assert.That((map.Streets, map.Rooms.Single().Streets)).IsEqualTo((shape, shape));
	}

	[Test]
	[Arguments("6", 6)]
	[Arguments("8", 8)]
	[Arguments("5", 4)]
	[Arguments("wide", 4)]
	[Arguments(null, 4)]
	public async Task AMapSaysHowFarApartItsRoomsAre(string? value, int spacing)
	{
		Room(10, "Quay", Map(50, "Harbour", MapKinds.Coordinates));
		if (value is not null) _values[(50, "MAP`SPACING")] = value;

		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Spacing).IsEqualTo(spacing);
	}

	[Test]
	[Arguments("0.5", 0.5)]
	[Arguments("0.1", 0.25)]
	public async Task ARoomMayBeSmallerThanACell(string value, double width)
	{
		Room(10, "Cupboard", Map(50, "Harbour", MapKinds.Coordinates));
		(_values[(10, "MAP`SIZE`W")], _values[(10, "MAP`SIZE`H")]) = (value, "1");

		await Assert.That((await Reader.ReadAsync(_viewer, 50, default)).Expect<MapDto>().Rooms.Single().Size).IsEquivalentTo([width, 1d]);
	}
}
