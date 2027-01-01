using System.Text.Json.Nodes;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Maps.Tiles;
using SharpMUSH.Maps;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Packages;
using SharpMUSH.Tests.Server;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Applications;

/// <summary>The World map's pictures: which ones a viewer is offered, that they are drawn once, and that the folder they are kept in stays within its limit.</summary>
public sealed class MapPictureTests : IDisposable
{
	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "map-pictures-" + Guid.NewGuid().ToString("N"));
	private readonly Clock _clock = new();

	public void Dispose()
	{
		if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
	}

	private MapPictureStore Store(long maxBytes = 1024 * 1024) => new(new MapPictureOptions(_folder, maxBytes), _clock, NullLogger<MapPictureStore>.Instance);

	// ── The folder ──────────────────────────────────────────────────────────

	[Test]
	public async Task APictureAskedForManyTimesAtOnceIsDrawnOnce()
	{
		var store = Store();
		var name = store.Name("a place"u8);
		var drawn = 0;
		using var hold = new ManualResetEventSlim();
		var asked = Enumerable.Range(0, 8).Select(_ => store.GetAsync(name, () =>
		{
			Interlocked.Increment(ref drawn);
			hold.Wait();
			return [1, 2, 3];
		}, default)).ToList();
		hold.Set();

		foreach (var bytes in await Task.WhenAll(asked)) await Assert.That(bytes).IsEquivalentTo(new byte[] { 1, 2, 3 });
		await Assert.That(drawn).IsEqualTo(1);
		await Assert.That(await Store().GetAsync(name, () => throw new InvalidOperationException("It is stored."), default)).IsEquivalentTo(new byte[] { 1, 2, 3 });
	}

	[Test]
	public async Task ANameStaysTheSameAfterARestartAndDiffersInAnotherGame()
	{
		var name = Store().Name("a place"u8);
		var elsewhere = new MapPictureStore(new MapPictureOptions(Path.Combine(_folder, "other"), 1), _clock, NullLogger<MapPictureStore>.Instance);

		await Assert.That(MapPictureStore.IsName(name)).IsTrue();
		await Assert.That(Store().Name("a place"u8)).IsEqualTo(name);
		await Assert.That(Store().Name("another place"u8)).IsNotEqualTo(name);
		await Assert.That(elsewhere.Name("a place"u8)).IsNotEqualTo(name);
	}

	[Test]
	public async Task PastItsLimitTheFolderDropsThePicturesLongestUnused()
	{
		var store = Store(maxBytes: 1000);
		var names = Enumerable.Range(0, 12).Select(i => store.Name([(byte)i])).ToList();
		for (var i = 0; i < 10; i++)
		{
			await store.GetAsync(names[i], () => new byte[100], default);
			_clock.Now += TimeSpan.FromHours(1);
		}

		_clock.Now += TimeSpan.FromDays(1);
		await Assert.That(await store.ReadAsync(names[0], default)).IsNotNull().Because("it is used again, so it is not the one longest unused");
		await store.GetAsync(names[10], () => new byte[100], default);
		await store.GetAsync(names[11], () => new byte[100], default);

		await Assert.That(await store.ReadAsync(names[0], default)).IsNotNull();
		await Assert.That(await store.ReadAsync(names[11], default)).IsNotNull();
		await Assert.That(await store.ReadAsync(names[1], default)).IsNull();
		await Assert.That(new DirectoryInfo(_folder).EnumerateFiles("*.webp", SearchOption.AllDirectories).Sum(file => file.Length)).IsEqualTo(900);
	}

	[Test]
	public async Task AFailedDrawingIsTriedAgain()
	{
		var store = Store();
		var name = store.Name("a place"u8);

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await store.GetAsync(name, () => throw new InvalidOperationException(), default));

		await Assert.That(await store.GetAsync(name, () => [7], default)).IsEquivalentTo(new byte[] { 7 });
	}

	[Test]
	[Arguments("../../etc/passwd")]
	[Arguments("")]
	[Arguments("ABCDEF")]
	public async Task OnlyANameItGaveIsOne(string name) => await Assert.That(MapPictureStore.IsName(name)).IsFalse();

	[Test]
	public async Task TheFolderIsBesideTheWorldUnlessNamed()
	{
		var beside = MapPictureOptions.ForWorld("/srv/world/", null, null);
		var named = MapPictureOptions.ForWorld("/srv/world", "/cache/maps", "64");

		await Assert.That(beside).IsEqualTo(new MapPictureOptions(Path.GetFullPath("/srv/world.map-pictures"), 512L * 1024 * 1024));
		await Assert.That(named).IsEqualTo(new MapPictureOptions(Path.GetFullPath("/cache/maps"), 64L * 1024 * 1024));
	}

	// ── What a viewer is offered ────────────────────────────────────────────

	/// <summary>Grass for 70 places each way, with one place only #2 is told is a village.</summary>
	private sealed class Land : IWorldMapSource
	{
		/// <summary>What stands on place (3, 3).</summary>
		public string? Item { get; set; }

		/// <summary>How many places each way an upper floor over the grass has; 0 for no such floor.</summary>
		public int Upper { get; set; }

		public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct) =>
			ValueTask.FromResult<Found<MapSpaceDto>>(new MapSpaceDto(MapSpaces.Square, 0, 0, 69, 69, Upper > 0 ? [-1, 0, 1] : [0]));

		public ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct) => ValueTask.FromResult((x, y) == Hidden);

		/// <summary>A place that is hidden from everyone.</summary>
		public (int X, int Y)? Hidden { get; set; }

		/// <summary>The ground named under the road on place (10, 10); null for no road.</summary>
		public string? UnderRoad { get; set; }

		/// <summary>The last column #3 has seen; null when they are shown everything.</summary>
		public int? SeenTo { get; set; }

		/// <summary>What lies past what #3 has seen.</summary>
		public string Beyond { get; set; } = "grass";

		public ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct)
		{
			var whole = Whole(viewer, window);
			if (window.Level == 1) whole = whole with { Cells = [.. whole.Cells.Where(cell => cell.X < Upper && cell.Y < Upper).Select(cell => cell with { Type = "village" })] };
			if (viewer.Object().DBRef.Number != 3 || SeenTo is not { } last) return ValueTask.FromResult(whole);
			return ValueTask.FromResult(whole with
			{
				Cells = [.. whole.Cells.Where(cell => cell.X <= last)],
				Explored = new([.. from y in Enumerable.Range(window.Bottom, (int)window.Height)
									 where last < window.Right
									 select new MapRunDto(y, Math.Max(last + 1, window.Left), window.Right)], []),
			});
		}

		/// <summary>Whether a road goes from (10, 12) to (14, 12).</summary>
		public bool Road { get; set; }

		/// <summary>The height place (12, 12) has of its own.</summary>
		public int? Raised { get; set; }

		private MapCellsDto Whole(AnySharpObject viewer, MapWindow window) => new(window.Level, window.Left, window.Bottom, window.Right, window.Top,
				[.. from y in Enumerable.Range(window.Bottom, (int)window.Height)
					from x in Enumerable.Range(window.Left, (int)window.Width)
					select new MapCellDto(x, y, (x, y) == (60, 60) && viewer.Object().DBRef.Number == 2 ? "village" : (x, y) == (5, 5) ? "ooc" : (x, y) == (10, 10) && UnderRoad is not null || Road && y == 12 && x is >= 10 and <= 14 ? "road" : x > 20 ? Beyond : "grass") { Tile = (x, y) == (3, 3) ? Item : null, Ground = (x, y) == (10, 10) ? UnderRoad : null, Height = (x, y) == (12, 12) ? Raised : null }], [], false);
	}

	private sealed class Scene
	{
		public required MapPictureService Pictures { get; init; }
		public required TileMapService Tiles { get; init; }
		public required IWikiAssetService Assets { get; init; }
		public required Land Land { get; init; }
		public required WorldMapReader Reader { get; init; }
		public required IAttributeService Attributes { get; init; }
		public required AnySharpObject Builder { get; init; }
		public required AnySharpObject Viewer { get; init; }

		/// <summary>The attributes of Harbour, #60, a map inside this one. It is there once this has any.</summary>
		public required Dictionary<string, string> Harbour { get; init; }
	}

	private Task<Scene> SceneAsync(params (string Id, string Text)[] palettes) => SceneAsync(palettes, null);

	/// <summary>What the game knows of map effects with <paramref name="installed"/>, whose objects are all #60.</summary>
	private static MapEffectCatalog Catalog(IReadOnlyList<InstalledPackageRecord> installed, params IPlugin[] plugins)
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackagesAsync().Returns(Task.FromResult(installed));
		registry.GetPackageRevisionAsync(Arg.Any<string>(), Arg.Any<int>()).Returns(call => Task.FromResult<Found<PackageRevisionRecord>>(new PackageRevisionRecord(
			call.ArgAt<string>(0), 1, PackageRevisionKind.Install, "1.0.0", "abc",
			"""{"Version":"1.0.0","Objects":[{"Ref":"store","Objid":"#60:1","Type":"THING","Relation":"Owned"}],"Attributes":[]}""", "{}", "{}", DateTimeOffset.UnixEpoch)));
		registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
		var objects = new TestObjectFactory();
		AnySharpObject holder = objects.CreateThing(60, "Store", objects.CreateRoom(1, "Elsewhere"));
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<AnyOptionalSharpObject>(holder));
		var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
		return new(registry, mediator, new(PluginCatalog.ForPlugins(plugins), options, NullLogger<PluginMapEffectCatalog>.Instance));
	}

	/// <param name="effects">The map's effects. With any, its tile set has light and birds of its own.</param>
	private async Task<Scene> SceneAsync((string Id, string Text)[] palettes, (string Id, string Text)[]? effects, MapEffectCatalog? brought = null)
	{
		var objects = new TestObjectFactory();
		var start = objects.CreateRoom(1, "Elsewhere");
		AnySharpObject builder = objects.CreatePlayer(2, "Builder", start), viewer = objects.CreatePlayer(3, "Viewer", start);
		AnySharpObject map = objects.CreateThing(50, "World", start, builder);
		var values = new Dictionary<string, string>
		{
			[WorldMapReader.KindAttribute] = MapKinds.Coordinates,
			[WorldMapReader.TilesAttribute] = "small-land/land",
			[WorldMapReader.PaletteAttribute] = "autumn",
		};
		AnySharpObject harbour = objects.CreateThing(60, "Harbour", start, builder);
		var inner = new Dictionary<string, string>();
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(call => ValueTask.FromResult<AnyOptionalSharpObject>(call.Arg<GetObjectNodeQuery>().DBRef.Number == 60 ? harbour : map));
		mediator.CreateStream(Arg.Any<GetObjectsByZoneQuery>(), Arg.Any<CancellationToken>()).Returns(_ => (inner.Count == 0 ? [] : new[] { harbour.Object() }).ToAsyncEnumerable());
		var permissions = Substitute.For<IPermissionService>();
		permissions.Controls(builder, Arg.Any<AnySharpObject>()).Returns(true);
		var reality = Substitute.For<IRealityPolicy>();
		reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>()).Returns(true);
		var attributes = Substitute.For<IAttributeService>();
		attributes.GetAttributeAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<string>(), IAttributeService.AttributeMode.Read, false)
			.Returns(call => ValueTask.FromResult<OptionalSharpAttributeOrError>((call.ArgAt<AnySharpObject>(1).Object().DBRef.Number == 60 ? inner : values).TryGetValue(call.ArgAt<string>(2), out var value)
				? new[] { new SharpAttribute("a", "a", "a", [], null, "a", null!, null!, null!) { Value = MarkupText.Plain(value) } }
				: new None()));
		attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), WorldMapReader.PaletteAttribute,
			Arg.Any<Dictionary<string, CallState>>()).Returns(ValueTask.FromResult(MarkupText.Plain("Autumn")));
		foreach (var (tree, leaves) in new[] { (WorldMapReader.PalettesAttribute, palettes), (WorldMapReader.EffectsAttribute, effects ?? []) })
		{
			attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), $"{tree}`*", false, Arg.Any<IAttributeService.AttributePatternMode>())
				.Returns(ValueTask.FromResult<SharpAttributesOrError>(leaves.Select(leaf =>
					new SharpAttribute("a", "a", leaf.Id.ToUpperInvariant(), [], null, $"{tree}`{leaf.Id.ToUpperInvariant()}", null!, null!, null!) { Value = MarkupText.Plain(leaf.Text) }).ToArray()));
		}

		var assets = Substitute.For<IWikiAssetService>();
		var tiles = TileMapPackageTests.TileMapsInMemory(assets);
		await tiles.ReplacePackageSetsAsync("small-land", [(await (effects is null ? TileMapFixture.LoadedAsync()
			: TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.LitSet), TileMapFixture.LitPictures()))).PackagedTileMaps.Single()]);
		var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
		var land = new Land();
		return new()
		{
			Tiles = tiles,
			Assets = assets,
			Land = land,
			Pictures = new(tiles, Store(), attributes, brought ?? Catalog([]), new(attributes, new(Substitute.For<IMUSHCodeParser>()), options, NullLogger<MapSoftcode>.Instance), NullLogger<MapPictureService>.Instance),
			Harbour = inner,
			Reader = new(mediator, permissions, reality, attributes, Substitute.For<IConnectionService>(), [land]),
			Attributes = attributes,
			Builder = builder,
			Viewer = viewer,
		};
	}

	/// <summary>A map of five rooms with <paramref name="set"/>: a street, an inn of two rooms north of it, and a cellar and a kitchen by themselves. The viewer stands in the kitchen when <paramref name="inKitchen"/>.</summary>
	private async Task<Scene> TownAsync(bool inKitchen = false, string? set = null, string environment = "inside", Dictionary<string, byte[]>? more = null)
	{
		var objects = new TestObjectFactory();
		SharpRoom[] rooms = [.. new[] { "Street", "Taproom", "Snug", "Cellar", "Kitchen" }.Select((name, at) => objects.CreateRoom(10 + at, name))];
		AnySharpObject builder = objects.CreatePlayer(2, "Builder", rooms[0]), viewer = objects.CreatePlayer(3, "Viewer", inKitchen ? rooms[4] : rooms[0]);
		AnySharpObject map = objects.CreateThing(50, "Town", rooms[0], builder);
		var values = new Dictionary<(int, string), string> { [(50, WorldMapReader.KindAttribute)] = MapKinds.Coordinates, [(50, WorldMapReader.TilesAttribute)] = "small-land/land" };
		foreach (var (at, x, y, type) in new[] { (0, 0, 0, ""), (1, 0, 1, environment), (2, 0, 2, environment), (3, 3, 0, "cellar"), (4, 3, 2, "kitchen") })
		{
			(values[(10 + at, "MAP`COORDS`X")], values[(10 + at, "MAP`COORDS`Y")]) = ($"{x}", $"{y}");
			if (type.Length > 0) values[(10 + at, WorldMapReader.EnvironmentAttribute)] = type;
			rooms[at].Object.Zone = new(_ => Task.FromResult<AnyOptionalSharpObject>(map));
		}

		AnySharpObject harbour = objects.CreateThing(60, "Harbour", rooms[0], builder);
		var inner = new Dictionary<string, string>();
		SharpExit[] exits = [Exit(30, "North", 0, 1), Exit(31, "South", 1, 0), Exit(32, "North", 1, 2), Exit(33, "South", 2, 1)];
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(call => ValueTask.FromResult<AnyOptionalSharpObject>(call.Arg<GetObjectNodeQuery>().DBRef.Number is >= 10 and < 15 and var number ? new AnySharpObject(rooms[number - 10]) : call.Arg<GetObjectNodeQuery>().DBRef.Number == 60 ? harbour : map));
		mediator.CreateStream(Arg.Any<GetObjectsByZoneQuery>(), Arg.Any<CancellationToken>()).Returns(_ => rooms.Select(room => room.Object).Concat(inner.Count == 0 ? [] : [harbour.Object()]).ToAsyncEnumerable());
		mediator.CreateStream(Arg.Any<GetExitsQuery>(), Arg.Any<CancellationToken>()).Returns(call => (call.Arg<GetExitsQuery>().DBRef switch
		{
			DBRef { Number: 10 } => exits[..1],
			DBRef { Number: 11 } => exits[1..3],
			DBRef { Number: 12 } => exits[3..],
			_ => [],
		}).ToAsyncEnumerable());
		var attributes = Substitute.For<IAttributeService>();
		attributes.GetAttributeAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<string>(), IAttributeService.AttributeMode.Read, false)
			.Returns(call => ValueTask.FromResult<OptionalSharpAttributeOrError>((call.ArgAt<AnySharpObject>(1).Object().DBRef.Number == 60 ? inner.TryGetValue(call.ArgAt<string>(2), out var value) : values.TryGetValue((call.ArgAt<AnySharpObject>(1).Object().DBRef.Number, call.ArgAt<string>(2)), out value))
				? new[] { new SharpAttribute("a", "a", "a", [], null, "a", null!, null!, null!) { Value = MarkupText.Plain(value) } }
				: new None()));
		attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<string>(), false, Arg.Any<IAttributeService.AttributePatternMode>())
			.Returns(ValueTask.FromResult<SharpAttributesOrError>(Array.Empty<SharpAttribute>()));
		var permissions = Substitute.For<IPermissionService>();
		permissions.Controls(builder, Arg.Any<AnySharpObject>()).Returns(true);
		var reality = Substitute.For<IRealityPolicy>();
		reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>()).Returns(true);
		var assets = Substitute.For<IWikiAssetService>();
		var tiles = TileMapPackageTests.TileMapsInMemory(assets);
		var pictures = TileMapFixture.FloweringPictures();
		foreach (var (file, png) in TileMapFixture.TownPictures) pictures[file] = png;
		foreach (var (file, png) in more ?? []) pictures[file] = png;
		await tiles.ReplacePackageSetsAsync("small-land", (await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: set ?? TileMapFixture.TownSet()), pictures)).PackagedTileMaps);
		var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
		return new()
		{
			Tiles = tiles,
			Assets = assets,
			Land = new(),
			Pictures = new(tiles, Store(), attributes, Catalog([]), new(attributes, new(Substitute.For<IMUSHCodeParser>()), options, NullLogger<MapSoftcode>.Instance), NullLogger<MapPictureService>.Instance),
			Harbour = inner,
			Reader = new(mediator, permissions, reality, attributes, Substitute.For<IConnectionService>()),
			Attributes = attributes,
			Builder = builder,
			Viewer = viewer,
		};

		SharpExit Exit(int number, string name, int from, int to) => objects.CreateExit(number, name, [], rooms[from], rooms[to]).Expect<SharpExit>();
	}

	private static async Task<MapPicturesDto> TownListAsync(Scene scene, string? open = null, bool apart = false) =>
		(await scene.Pictures.ListAsync(scene.Reader, scene.Viewer, 50, new MapWindow(0, -20, -20, 40, 40), 0, default, apart, default, open: MapOpen.Read(open))).Expect<MapPicturesDto>();

	/// <summary>The colours a list's pictures hold, by palette.</summary>
	private static async Task<HashSet<uint>> ColoursAsync(Scene scene, MapPicturesDto list)
	{
		var day = list.Palettes[0];
		var pages = day.Pages.ToDictionary(page => page.Page, page => TileColours.Split(page.Colours));
		pages[0] = TileColours.Split(day.Colours);
		var found = new HashSet<uint>();
		foreach (var picture in list.Pictures)
		{
			var drawn = new TilePictureCodec().Read((await scene.Pictures.PictureAsync(Name(picture), default)).Expect<byte[]>()).Expect<TilePicture>();
			for (var at = 0; at < drawn.Pixels.Length; at += 4)
				if (drawn.Pixels[at + 3] != 0 && drawn.Pixels[at] != 0) found.Add((uint)pages[drawn.Pixels[at + 2]][drawn.Pixels[at]]);
		}

		return found;
	}

	[Test]
	public async Task ABuildingHasItsRoofOnUntilTheViewerChoosesItOrStandsInIt()
	{
		var scene = await TownAsync();
		var closed = await TownListAsync(scene);
		var chosen = await TownListAsync(scene, "#12,#999:1");
		var all = await TownListAsync(scene, MapBuildingDto.All);
		var within = await TownListAsync(await TownAsync(inKitchen: true));

		await Assert.That(closed.Buildings.Select(building => string.Join(' ', building.Rooms)).ToArray()).IsEquivalentTo(["#11 #12", "#13", "#14"]);
		await Assert.That(closed.Buildings.Select(building => building.Open).ToArray()).IsEquivalentTo([false, false, false]);
		await Assert.That(closed.Buildings[0].Entrance).IsEqualTo("#11");
		await Assert.That(chosen.Buildings.Select(building => building.Open).ToArray()).IsEquivalentTo([true, false, false]).Because("one room of it is enough, and a room that is not there opens nothing");
		await Assert.That(all.Buildings.All(building => building.Open)).IsTrue();
		await Assert.That(within.Buildings.Select(building => building.Open).ToArray()).IsEquivalentTo([false, false, true]);
	}

	[Test]
	public async Task AnOpenBuildingShowsTheFloorOfItsInsideSetInThatSetsColours()
	{
		var scene = await TownAsync(environment: "mountain");
		var town = await TownAsync();

		var closed = await ColoursAsync(town, await TownListAsync(town));
		var open = await ColoursAsync(town, await TownListAsync(town, MapBuildingDto.All));

		await Assert.That((closed.Contains(TileMapFixture.Roof), closed.Contains(TileMapFixture.Front), closed.Contains(TileMapFixture.Floor))).IsEqualTo((true, true, false));
		await Assert.That((open.Contains(TileMapFixture.Roof), open.Contains(TileMapFixture.Front), open.Contains(TileMapFixture.Floor))).IsEqualTo((false, false, true));
		await Assert.That((await TownListAsync(scene)).Buildings.Count).IsEqualTo(2).Because("rooms outdoors are no building");
	}

	[Test]
	public async Task AMarkInAnImageStandsOnTheFloorOfTheBuildingTheViewerIsIn()
	{
		var scene = await TownAsync(inKitchen: true);
		async Task<int> HouseAsync(string? mark)
		{
			var picture = new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, new((3 * TileRoomsSpec.Spacing, 2 * TileRoomsSpec.Spacing, 0), 32, 32) { Mark = mark })).Expect<string>())).Expect<TilePicture>();
			return Enumerable.Range(0, picture.Width * picture.Height).Count(at => At(picture, at % picture.Width, at / picture.Width) is var (red, green, blue, _) && Math.Abs(red - 0xA0) < 24 && Math.Abs(green - 0x40) < 24 && Math.Abs(blue - 0x30) < 24);
		}

		await Assert.That(await HouseAsync(null)).IsEqualTo(0);
		await Assert.That(await HouseAsync("small-land/land/house")).IsGreaterThan(50);
	}

	[Test]
	[Arguments("inside: den", "inside: attic")]
	[Arguments("inside: den", "inside: land")]
	public async Task ABuildingKeepsItsRoofWhenNoSetDrawsItsRooms(string good, string bad)
	{
		var scene = await TownAsync(inKitchen: true, set: TileMapFixture.TownSet().Replace(good, bad));

		var list = await TownListAsync(scene, MapBuildingDto.All);

		await Assert.That(list.Buildings.Any(building => building.Open)).IsFalse();
		await Assert.That((await scene.Tiles.ListAsync()).Sets.Single(listed => listed.Key == "small-land/land").Inside).IsNull();
		await Assert.That((await (await TownAsync()).Tiles.ListAsync()).Sets.Single(listed => listed.Key == "small-land/land").Inside).IsEqualTo("small-land/den");
		await Assert.That((await ColoursAsync(scene, list)).Contains(TileMapFixture.Roof)).IsTrue();
	}

	[Test]
	[Arguments(16, 16, true)]
	[Arguments(16, 32, true)]
	[Arguments(16, 24, false)]
	[Arguments(32, 16, false)]
	[Arguments(48, 96, true)]
	[Arguments(64, 80, false)]
	public async Task ASetDrawsTheRoomsOfAnotherWhenItsTilesCanBeAsSmall(int outside, int inside, bool suits)
	{
		var (streets, rooms) = (await TileMapFixture.InsideAsync(outside), await TileMapFixture.InsideAsync(inside));

		await Assert.That(streets.Suits(rooms)).IsEqualTo(suits);
		foreach (var detail in new[] { 128, 32, 16 }.Where(_ => suits)) await Assert.That(rooms.At(streets.At(detail).Side).Side).IsEqualTo(streets.At(detail).Side);
	}

	[Test]
	public async Task FurnitureOfAnOpenBuildingStandsOnTheSameSheetAsTheHouses()
	{
		var scene = await TownAsync();

		var closed = (await TownListAsync(scene, apart: true)).Standing!;
		var open = (await TownListAsync(scene, MapBuildingDto.All, apart: true)).Standing!;

		await Assert.That(closed.Address).IsNotEqualTo(open.Address);
		var stove = open.Cuts.Index().Single(cut => (cut.Item.Width, cut.Item.Height) == (6, 6));
		await Assert.That(open.Cuts.Select(cut => (cut.Left, cut.Top)).Distinct().Count()).IsEqualTo(open.Cuts.Count).Because("the pictures of the inside set have a part of the sheet to themselves");
		await Assert.That(open.Things.Chunk(5).Any(thing => thing[0] == stove.Index)).IsTrue();
		await Assert.That(closed.Cuts.Any(cut => (cut.Width, cut.Height) == (6, 6))).IsFalse();
		await Assert.That(open.Things.Chunk(5).All(thing => thing[0] < open.Cuts.Count)).IsTrue();
	}

	[Test]
	public async Task TheWallsOfAnOpenBuildingStandWhereItsRoofWasWithADoorToTheStreet()
	{
		// The rooms have a wall with a face 8 pixels high, and a door for it.
		var set = TileMapFixture.TownSet();
		var den = set.IndexOf("id: den", StringComparison.Ordinal);
		var scene = await TownAsync(set: set[..den] + set[den..]
			.Replace("    ways:", "      - { id: masonry, types: [masonry], tiles: t/rock.png, straight: true, cliff: t/face.png }\n      - { id: doorway, types: [doorway], on: rock, cover: [ { file: t/gate.png } ] }\n    ways:")
			.Replace("around: [water, grass]", "around: [masonry, grass], wall_width: 6, door: gate"),
			more: new() { ["t/face.png"] = TileMapFixture.Png(16, 8, (_, _) => TileMapFixture.Front), ["t/gate.png"] = TileMapFixture.Png(11, 7, (_, _) => TileMapFixture.Trunk) });

		var closed = await TownListAsync(scene, apart: true);
		var open = await TownListAsync(scene, "#12", apart: true);

		await Assert.That(closed.Standing!.Walls).IsNull();
		await Assert.That((await TownListAsync(scene, "#12")).Standing).IsNull().Because("the flat map shows the walls in its pictures");
		var (building, standing) = (open.Buildings[0], open.Standing!);
		var tops = standing.Walls!.Chunk(5).Where(part => part[4] == 0).ToList();
		await Assert.That((IReadOnlyList<int>)[tops.Min(part => part[0]), tops.Min(part => part[1]), tops.Max(part => part[0] + part[2]), tops.Max(part => part[1] + part[3])]).IsEquivalentTo(building.Box);
		await Assert.That(building.Box).IsEquivalentTo(closed.Buildings[0].Box);
		await Assert.That(standing.Wall!.Height).IsEqualTo(8);
		await Assert.That(standing.Cuts.Any(cut => (cut.Left, cut.Top) == (standing.Wall.Left, standing.Wall.Top))).IsFalse();
		// The other door is between the two rooms.
		var gates = standing.Cuts.Index().Where(cut => (cut.Item.Width, cut.Item.Height) == (11, 7)).Select(cut => cut.Index).ToHashSet();
		await Assert.That(standing.Things.Chunk(5).Where(thing => gates.Contains(thing[0])).OrderByDescending(thing => thing[3]).Take(1).Select(thing => (thing[2], thing[3]))).IsEquivalentTo([((building.Box[0] + building.Box[2]) / 2, building.Box[3] + 1)]);
	}

	[Test]
	[Arguments("#12")]
	[Arguments("#12:5")]
	public async Task ABuildingOpensForARoomNamedWithItsCreationTimeOrWithout(string room)
	{
		var list = await TownListAsync(await TownAsync(), room);

		await Assert.That(list.Buildings.Count(building => building.Open)).IsEqualTo(1);
	}

	[Test]
	public async Task TheFloorOfAnOpenBuildingGivesLightAlsoWhileAnEffectIsTried()
	{
		var scene = await TownAsync(set: TileMapFixture.TownSet().Replace("tiles: t/floor.png,", "tiles: t/floor.png, light: { colour: \"#ffa040\", strength: 80, reach: 2 },"));

		var closed = await TownListAsync(scene);
		var open = await TownListAsync(scene, MapBuildingDto.All);
		var tried = (await scene.Pictures.TryEffectsAsync(scene.Reader, scene.Builder, 50, new(0, -20, -20, 40, 40, 0, null, new Dictionary<string, string>()), default)).Expect<MapEffectsDto>();

		await Assert.That(closed.Effects).IsNull();
		var lights = open.Effects!.Effects.Single().Points!;
		await Assert.That(lights).IsNotEmpty();
		await Assert.That(tried.Effects.Single().Points!).IsEquivalentTo(lights);
	}

	[Test]
	public async Task AStreetLampDoesNotStandInARoomOfAnOpenBuilding()
	{
		var set = TileMapFixture.TownSet();
		var paving = set.IndexOf("tiles: t/rock.png }", StringComparison.Ordinal);
		var scene = await TownAsync(set: set[..paving] + "tiles: t/rock.png, cover: [ { file: t/lamp.png, light: [[0, -4, 24]], flame: { colour: \"#ffa040\", strength: 80, flicker: 50 } } ] }" + set[(paving + "tiles: t/rock.png }".Length)..],
			more: new() { ["t/lamp.png"] = TileMapFixture.Png(5, 9, (_, _) => TileMapFixture.Trunk) });

		var open = await TownListAsync(scene, MapBuildingDto.All, apart: true);

		var lamp = open.Standing!.Cuts.Index().Single(cut => (cut.Item.Width, cut.Item.Height) == (5, 9)).Index;
		var lamps = open.Standing.Things.Chunk(5).Where(thing => thing[0] == lamp).Select(thing => (X: thing[2], Y: thing[3])).ToList();
		await Assert.That(lamps).IsNotEmpty().Because("the street has them");
		await Assert.That(lamps.Where(at => open.Buildings.Any(building => at.X >= building.Box[0] && at.X < building.Box[2] && at.Y >= building.Box[1] && at.Y < building.Box[3]))).IsEmpty();
	}

	/// <summary>The pictures over the whole of <see cref="Land"/> and 40 places past it.</summary>
	private static async Task<MapPicturesDto> ListAsync(Scene scene, AnySharpObject viewer, bool apart = false) =>
		(await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, -40, -40, 110, 110), 0, default, apart, default)).Expect<MapPicturesDto>();

	[Test]
	public async Task AFloorWithEmptyPlacesComesWithTheOneUnderIt()
	{
		var scene = await SceneAsync();
		scene.Land.Upper = 5;
		async Task<MapPicturesDto> Floor(int level, bool apart = false, int size = 69) =>
			(await scene.Pictures.ListAsync(scene.Reader, scene.Viewer, 50, new MapWindow(level, 0, 0, size, size), 0, default, apart, default)).Expect<MapPicturesDto>();

		var (upper, ground) = (await Floor(1), await Floor(0));

		await Assert.That(upper.Under!.Level).IsEqualTo(0);
		await Assert.That(upper.Under.Pictures).IsEquivalentTo(ground.Pictures);
		await Assert.That(ground.Under).IsNull().Because("a cellar does not show through the edge of the world");
		await Assert.That((await Floor(1, size: 4)).Under).IsNull().Because("the floor has a place everywhere in that window");
		await Assert.That((await Floor(1, apart: true)).Under).IsNull().Because("a view that draws every level has it already");
	}

	[Test]
	public async Task APictureOfAFloorShowsTheOneUnderItInItsOwnColours()
	{
		var scene = await SceneAsync();
		scene.Land.Upper = 2;
		async Task<TilePicture> Drawn(int level) =>
			new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, new((0, 0, level), 320, 320) { Palette = "day" })).Expect<string>())).Expect<TilePicture>();

		var (upper, ground) = (await Drawn(1), await Drawn(0));

		// The top right corner is far from the two places of the upper floor.
		var at = (upper.Width - 1) * 4;
		await Assert.That((upper.Width, upper.Height)).IsEqualTo((ground.Width, ground.Height));
		await Assert.That((int)upper.Pixels[at + 3]).IsEqualTo(255);
		for (var channel = 0; channel < 3; channel++)
			await Assert.That((int)upper.Pixels[at + channel]).IsEqualTo(ground.Pixels[at + channel]).Within(6);
	}

	[Test]
	public async Task PicturesCoverTheLandAndNothingPastIt()
	{
		var scene = await SceneAsync();

		var list = await ListAsync(scene, scene.Viewer);

		await Assert.That((list.Set, list.Side, list.Frames)).IsEqualTo(("small-land/land", MapPictureService.Side, 2));
		await Assert.That(list.Types).IsEquivalentTo(["grass"]).Because("the set has nothing to draw that type as");
		await Assert.That(list.Pictures.Select(picture => (picture.X, picture.Y)).ToHashSet().IsSupersetOf([(0, -1), (2, -1), (4, -1), (0, -5), (4, -5)])).IsTrue();
		await Assert.That(list.Pictures.Any(picture => picture.X is < -1 or > 4 || picture.Y is < -5 or > 0)).IsFalse();
	}

	[Test]
	public async Task HowFarThePicturesReachTakesInWhatStandsPastTheLand()
	{
		var list = await ListAsync(await SceneAsync(), (await SceneAsync()).Builder);

		// The land is from the middle of place 0 to that of place 69, and half a place more to each side.
		var side = list.Size;
		var land = new[] { -side / 2, -69 * side - side / 2, 69 * side + side / 2, side / 2 };
		await Assert.That(list.Edge).IsNull();
		await Assert.That(list.Reach!.Take(2).Zip(land).All(pair => pair.First <= pair.Second)).IsTrue();
		await Assert.That(list.Reach!.Skip(2).Zip(land.Skip(2)).All(pair => pair.First >= pair.Second)).IsTrue();
		await Assert.That(list.Pictures.All(picture => (picture.X + 1) * list.Side > list.Reach![0] && picture.X * list.Side < list.Reach[2]
			&& (picture.Y + 1) * list.Side > list.Reach[1] && picture.Y * list.Side < list.Reach[3])).IsTrue();
	}

	[Test]
	public async Task WhatARealityHasOfItsOwnShowsOverWhatIsTriedForEveryOne()
	{
		var look = new MapLook("a/b", 7, Pictures: new Dictionary<string, string> { ["oak"] = "{}", ["elm"] = "{}" },
			Types: new Dictionary<string, string> { ["forest"] = "wood", ["water"] = "sea" });

		var shown = look.Under(["MAP`TILES", "MAP`PICTURES`OAK", "MAP`LEGEND`FOREST`TILE", "MAP`LEGEND`WATER`LABEL"], 0);

		await Assert.That((shown.Set, shown.Seed)).IsEqualTo((null, 7));
		await Assert.That(shown.Pictures!.Keys).IsEquivalentTo(["elm"]);
		await Assert.That(shown.Types!.Keys).IsEquivalentTo(["water"]);
	}

	[Test]
	public async Task APictureIsServedByItsAddress()
	{
		var scene = await SceneAsync();
		var picture = (await ListAsync(scene, scene.Viewer)).Pictures[0];

		var bytes = (await scene.Pictures.PictureAsync(Name(picture), default)).Expect<byte[]>();

		var sheet = new TilePictureCodec().Read(bytes).Expect<TilePicture>();
		await Assert.That((sheet.Width, sheet.Height)).IsEqualTo((2 * MapPictureService.Side, MapPictureService.Side)).Because("two frames stand side by side");
		await Assert.That(await scene.Pictures.PictureAsync(new string('0', 64), default) is NotFound).IsTrue();
		await Assert.That(await scene.Pictures.PictureAsync("../key", default) is NotFound).IsTrue();
	}

	// ── The marker on a character's own room ────────────────────────────────

	[Test]
	public async Task AMarkerFromATileSetHasItsFramesAndSize()
	{
		var scene = await SceneAsync();
		var group = (await scene.Tiles.PicturesAsync("small-land/land")).Expect<TilePicturesDto>();
		var one = group.Pictures[0];

		var marker = await scene.Pictures.MarkerAsync($"small-land/land/{one.Id}", 9);

		await Assert.That(marker.Size).IsEqualTo(3).Because("3 is the largest");
		await Assert.That(marker.Width).IsEqualTo(1).Because("the picture is as wide as a place");
		var still = new TilePictureCodec().Read(await DrawnAsync(scene, marker.Still!)).Expect<TilePicture>();
		await Assert.That((still.Width, still.Height)).IsEqualTo((one.Width, one.Height));
		await Assert.That(still.Pixels.Any(part => part != 0)).IsTrue();
		await Assert.That((await DrawnAsync(scene, marker.Address!)).Length).IsGreaterThan(0);
	}

	[Test]
	[Arguments("")]
	[Arguments("small-land/land/no-such-picture")]
	[Arguments("small-land/land/tree:99")]
	[Arguments("nowhere/land/tree")]
	[Arguments("own/tree")]
	[Arguments("a sentence")]
	public async Task AMarkerNobodyHasAPictureOfHasNoAddress(string picture)
	{
		var marker = await (await SceneAsync()).Pictures.MarkerAsync(picture, double.NaN);

		await Assert.That(marker).IsEqualTo(new MapMarkerDto(picture, 1));
	}

	[Test]
	public async Task AnImagesAddressIsAMarkerAsItIs()
	{
		var scene = await SceneAsync();

		var marker = await scene.Pictures.MarkerAsync(" https://example.com/me.gif ", 1.5);

		await Assert.That((marker.Picture, marker.Address, marker.Still, marker.Size)).IsEqualTo(("https://example.com/me.gif", "https://example.com/me.gif", null, 1.5));
		await Assert.That((await scene.Pictures.MarkerAsync("/" + new string('a', 500), 1)).Address).IsNull();
	}

	// ── One picture, as mapimage() asks for it ──────────────────────────────

	private static async Task<Result<string>> ImageAsync(Scene scene, MapImageSpec spec, AnySharpObject? viewer = null) =>
		await scene.Pictures.ImageAsync(scene.Reader, viewer ?? scene.Viewer, 50, spec, null, default);

	private static async Task<byte[]> DrawnAsync(Scene scene, string address) =>
		(await scene.Pictures.PictureAsync(Path.GetFileNameWithoutExtension(address), default)).Expect<byte[]>();

	/// <summary>The colour of a pixel, as red, green, blue and alpha.</summary>
	private static (byte, byte, byte, byte) At(TilePicture picture, int x, int y) =>
		picture.Pixels.AsSpan((y * picture.Width + x) * 4, 4) is var pixel ? (pixel[0], pixel[1], pixel[2], pixel[3]) : default;

	[Test]
	public async Task AnImageHasTheSizeAskedForAndTheMapsColours()
	{
		var scene = await SceneAsync();

		var address = (await ImageAsync(scene, new((20, 20, 0), 200, 100))).Expect<string>();
		var day = (await ImageAsync(scene, new((20, 20, 0), 200, 100) { Palette = "day" })).Expect<string>();

		await Assert.That(address).StartsWith("/api/map-pictures/").And.EndsWith(".webp");
		await Assert.That((await ImageAsync(scene, new((20, 20, 0), 200, 100))).Expect<string>()).IsEqualTo(address).Because("the same picture has the same address");
		var (autumn, green) = (new TilePictureCodec().Read(await DrawnAsync(scene, address)).Expect<TilePicture>(), new TilePictureCodec().Read(await DrawnAsync(scene, day)).Expect<TilePicture>());
		await Assert.That((autumn.Width, autumn.Height)).IsEqualTo((200, 100));
		await Assert.That(Enumerable.Range(0, 200 * 100).Any(at => autumn.Pixels[at * 4 + 3] != 255)).IsFalse().Because("there is land in the whole picture");
		await Assert.That(autumn.Pixels.SequenceEqual(green.Pixels)).IsFalse().Because("the map's own palette is autumn");
	}

	/// <summary>An image has the night of the map's effects, unless softcode asks for a palette by name.</summary>
	[Test]
	public async Task AnImageIsDrawnInTheNightOfTheMapsEffects()
	{
		(string, string)[] night = [("night", """{"brightness":-60}""")];
		var (byDay, byNight) = (await SceneAsync(night, []), await SceneAsync(night, [("dark", """{"kind":"night"}""")]));
		var spec = new MapImageSpec((20, 20, 0), 200, 100);

		var (light, dark) = (await PixelsAsync(byDay, spec), await PixelsAsync(byNight, spec));
		await Assert.That(dark.Average(value => value)).IsLessThan(light.Average(value => value) - 20);
		var restored = await SceneAsync(night, [("a", """{"kind":"night"}"""), ("b", """{"kind":"night","strength":0}""")]);
		await Assert.That(await PixelsAsync(restored, spec)).IsEquivalentTo(light).Because("the last night of a level counts, one with strength 0 too");
		await Assert.That(await PixelsAsync(byNight, spec with { Palette = "autumn" })).IsEquivalentTo(await PixelsAsync(byDay, spec with { Palette = "autumn" }));

		static async Task<int[]> PixelsAsync(Scene scene, MapImageSpec spec) =>
			[.. new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, spec)).Expect<string>())).Expect<TilePicture>().Pixels.Select(value => (int)value)];
	}

	[Test]
	public async Task AnImageNearTheSideOfTheMapShowsNothingPastTheMap()
	{
		var scene = await SceneAsync();

		var corner = new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, new((0, 0, 0), 160, 160))).Expect<string>())).Expect<TilePicture>();
		var all = new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, new((0, 0, 0), 1024, 1024) { Tile = 16 })).Expect<string>())).Expect<TilePicture>();

		await Assert.That((corner.Width, corner.Height)).IsEqualTo((160, 160));
		await Assert.That((int)At(corner, 80, 80).Item4).IsEqualTo(255);
		await Assert.That((all.Width, all.Height)).IsEqualTo((1024, 1024)).Because("the map is 70 tiles of 16 pixels across, which is more");
	}

	[Test]
	public async Task AnImageShowsOnlyWhatTheViewerMaySee()
	{
		var scene = await SceneAsync();
		var spec = new MapImageSpec((60, 60, 0), 100, 100);

		var (viewer, builder) = ((await ImageAsync(scene, spec)).Expect<string>(), (await ImageAsync(scene, spec, scene.Builder)).Expect<string>());

		await Assert.That(builder).IsNotEqualTo(viewer).Because("only the builder is told that this place is a village");
	}

	[Test]
	public async Task AnImageLeavesUnseenPlacesEmpty()
	{
		var scene = await SceneAsync();
		scene.Land.SeenTo = 20;
		var spec = new MapImageSpec((20, 20, 0), 96, 96);

		var address = (await ImageAsync(scene, spec)).Expect<string>();
		var image = new TilePictureCodec().Read(await DrawnAsync(scene, address)).Expect<TilePicture>();

		await Assert.That((int)At(image, 48, 48).Item4).IsEqualTo(255);
		await Assert.That(Enumerable.Range(0, 96).SelectMany(y => Enumerable.Range(64, 32).Select(x => (int)At(image, x, y).Item4)).Max()).IsEqualTo(0)
			.Because("the ground drawn past the edge of what was seen is not land the viewer knows");
		await Assert.That((await ImageAsync(scene, new((40, 40, 0), 96, 96))).Expect<Error<string>>().Value).IsEqualTo("#-1 NOTHING TO DRAW");
		scene.Land.SeenTo = 21;
		await Assert.That((await ImageAsync(scene, spec)).Expect<string>()).IsNotEqualTo(address);
	}

	[Test]
	public async Task AnImageDrawsEachPlaceAsTheCallerSays()
	{
		var scene = await SceneAsync();
		var asked = new HashSet<(int, int)>();
		var spec = new MapImageSpec((20, 20, 0), 96, 96);
		ValueTask<MapCellDto?> Change(MapCellDto place)
		{
			asked.Add((place.X, place.Y));
			return ValueTask.FromResult((place.X, place.Y) switch
			{
				(20, 20) => null,
				(21, 20) => place with { Type = "water" },
				_ => place,
			});
		}

		var plain = new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, spec)).Expect<string>())).Expect<TilePicture>();
		var changed = new TilePictureCodec().Read(await DrawnAsync(scene, (await ImageAsync(scene, spec with { Change = Change })).Expect<string>())).Expect<TilePicture>();

		await Assert.That((int)At(plain, 48, 48).Item4).IsEqualTo(255);
		await Assert.That((int)At(changed, 48, 48).Item4).IsEqualTo(0).Because("the place in the middle is left out");
		await Assert.That(At(changed, 48 + 16, 48)).IsNotEqualTo(At(plain, 48 + 16, 48)).Because("the place to the east is water");
		await Assert.That(asked.Contains((20, 20)) && asked.Contains((17, 17)) && asked.Count <= 9 * 9).IsTrue().Because("only the places in the picture are asked about");
	}

	[Test]
	public async Task APlaceLeftOutOfAnImageIsEmptyOnAMapWithGroundPastItsEdge()
	{
		var scene = await LayeredAsync(("sea", """{"kind":"edge","ground":"grass","reach":2}"""));
		var spec = new MapImageSpec((20, 20, 0), 96, 96);

		var address = (await ImageAsync(scene, spec with { Change = place => ValueTask.FromResult((place.X, place.Y) == (20, 20) ? null : place) })).Expect<string>();
		var image = new TilePictureCodec().Read(await DrawnAsync(scene, address)).Expect<TilePicture>();

		await Assert.That((int)At(image, 48, 48).Item4).IsEqualTo(0);
		await Assert.That((int)At(image, 48 + 32, 48).Item4).IsEqualTo(255);
		await Assert.That((await ImageAsync(scene, spec with { Change = _ => ValueTask.FromResult<MapCellDto?>(null) })).Expect<Error<string>>().Value).IsEqualTo("#-1 NOTHING TO DRAW");
	}

	[Test]
	public async Task AMovingImageHasEveryFrame()
	{
		var scene = await SceneAsync();
		var spec = new MapImageSpec((20, 20, 0), 96, 96) { Change = place => ValueTask.FromResult<MapCellDto?>(place with { Type = "water" }) };

		var (still, moving) = (await DrawnAsync(scene, (await ImageAsync(scene, spec)).Expect<string>()), await DrawnAsync(scene, (await ImageAsync(scene, spec with { Moving = true })).Expect<string>()));

		await Assert.That(Frames(still)).IsLessThanOrEqualTo(1);
		await Assert.That(Frames(moving)).IsEqualTo(2);

		static int Frames(byte[] file)
		{
			using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(file));
			return codec.FrameCount;
		}
	}

	[Test]
	public async Task AnImageThatCanNotBeDrawnSaysWhy()
	{
		var scene = await SceneAsync();
		var spec = new MapImageSpec((20, 20, 0), 96, 96);

		await Assert.That((await ImageAsync(scene, spec with { Palette = "winter" })).Expect<Error<string>>().Value).IsEqualTo("#-1 NO SUCH PALETTE");
		await Assert.That((await ImageAsync(scene, spec with { Change = _ => ValueTask.FromResult<MapCellDto?>(null) })).Expect<Error<string>>().Value).IsEqualTo("#-1 NOTHING TO DRAW");
		await scene.Tiles.ReplacePackageSetsAsync("small-land", []);
		await Assert.That((await ImageAsync(scene, spec)).Expect<Error<string>>().Value).IsEqualTo("#-1 NO TILE SET");
	}

	[Test]
	public async Task ViewersShareWhatTheyBothSeeAndNothingElse()
	{
		var scene = await SceneAsync();

		var viewer = (await ListAsync(scene, scene.Viewer)).Pictures.ToDictionary(picture => (picture.X, picture.Y), picture => picture.Address);
		var told = await ListAsync(scene, scene.Builder);

		// Place (60, 60) falls in picture (3, -4).
		await Assert.That(told.Types).Contains("village");
		foreach (var picture in told.Pictures)
		{
			if ((picture.X, picture.Y) == (0, -1)) await Assert.That(picture.Address).IsEqualTo(viewer[(0, -1)]);
			if ((picture.X, picture.Y) == (3, -4)) await Assert.That(picture.Address).IsNotEqualTo(viewer[(3, -4)]);
		}
	}

	[Test]
	public async Task ThePaletteIsAskedForWithTheViewerAsEnactorAndFallsBackToTheSetsOwn()
	{
		var scene = await SceneAsync();

		await Assert.That((await ListAsync(scene, scene.Viewer)).Palette).IsEqualTo("autumn");

		scene.Attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), WorldMapReader.PaletteAttribute,
			Arg.Any<Dictionary<string, CallState>>()).Returns(ValueTask.FromResult(MarkupText.Plain("#-1 NO SUCH SEASON")));
		await Assert.That((await ListAsync(scene, scene.Viewer)).Palette).IsEqualTo("day");
	}

	[Test]
	public async Task AMapsOwnPalettesAreListedAfterTheSetsAndTakeTheirPlaceByName()
	{
		var scene = await SceneAsync(("dusk", """{"name":"Dusk","from":"autumn","brightness":-40,"light":{"glow":60}}"""), ("night", """{"hue":90}"""), ("broken", "{"));

		var list = await ListAsync(scene, scene.Viewer);

		await Assert.That(list.Palettes.Select(palette => (palette.Id, palette.Defined)).ToArray())
			.IsEquivalentTo([("day", false), ("autumn", false), ("night", true), ("dusk", true)]);
		var dusk = list.Palettes.Single(palette => palette.Id == "dusk");
		await Assert.That((dusk.Name, dusk.Light)).IsEqualTo(("Dusk", new MapLightDto(Glow: 60)));

		scene.Attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), WorldMapReader.PaletteAttribute,
			Arg.Any<Dictionary<string, CallState>>()).Returns(ValueTask.FromResult(MarkupText.Plain("dusk")));
		await Assert.That((await ListAsync(scene, scene.Viewer)).Palette).IsEqualTo("dusk");
	}

	[Test]
	public async Task WhatStandsOnTheGroundIsListedApartWhenAskedFor()
	{
		var scene = await SceneAsync();

		var together = await ListAsync(scene, scene.Builder);
		var apart = await ListAsync(scene, scene.Builder, apart: true);

		await Assert.That(together.Standing).IsNull();
		await Assert.That(apart.Standing!.Things.Count).IsEqualTo(5).Because("the one village has one house");
		await Assert.That(apart.Standing.Cuts[apart.Standing.Things[0]].Width).IsEqualTo(14);
		await Assert.That((await scene.Pictures.PictureAsync(Path.GetFileNameWithoutExtension(apart.Standing.Address), default)) is byte[]).IsTrue();
		await Assert.That((await ListAsync(scene, scene.Viewer, apart: true)).Standing).IsNull().Because("this viewer is not told of the village");
		await Assert.That(apart.Pictures.Single(picture => (picture.X, picture.Y) == (3, -4)).Address)
			.IsNotEqualTo(together.Pictures.Single(picture => (picture.X, picture.Y) == (3, -4)).Address);
	}

	[Test]
	public async Task TheSidesOfWallsAreListedForTheViewerWhoSeesTheRoomBetweenThem()
	{
		var scene = await SceneAsync();
		await scene.Tiles.ReplacePackageSetsAsync("small-land", [(await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.HouseSet(6)), TileMapFixture.HousePictures())).PackagedTileMaps.Single()]);
		scene.Land.Beyond = "wall";

		var given = (await ListAsync(scene, scene.Builder, apart: true)).Standing!;
		var sides = given.Walls!.Chunk(5).Where(part => part[4] == 3).ToList();
		var others = (await ListAsync(scene, scene.Viewer, apart: true)).Standing?.Walls?.Chunk(5).Where(part => part[4] == 3).ToList() ?? [];

		// The one room is a place at 60, 60 with wall around it, and the wall has another side at the south end of the land.
		var room = sides.Where(side => side[1] < -58 * 16).ToList();
		await Assert.That(given.Wall!.Height).IsEqualTo(8);
		await Assert.That(room.All(side => side[1] == -61 * 16 + 3 + 8)).IsTrue();
		await Assert.That(room.Sum(side => side[2])).IsEqualTo(16 + 2 * 5).Because("the room reaches up to the thin walls beside it");
		await Assert.That(others.Where(side => side[1] < -58 * 16)).IsEmpty().Because("this viewer is not told of the room");
		await Assert.That((await ListAsync(scene, scene.Builder)).Standing).IsNull();
	}

	// ── Items ───────────────────────────────────────────────────────────────

	/// <summary><see cref="SceneAsync(ValueTuple{string, string}[])"/> in a game that has the painted set too.</summary>
	private async Task<Scene> TwoSetsAsync(string house = "")
	{
		var scene = await SceneAsync();
		await scene.Tiles.ReplacePackageSetsAsync("painted-land", [(await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.SmoothSet.Replace("file: s/house.png,", $"file: s/house.png, {house}")), TileMapFixture.SmoothPictures())).PackagedTileMaps.Single()]);
		return scene;
	}

	/// <summary>How many things stand on the land, and how wide the last is.</summary>
	private static async Task<(int Count, int Width)> StandingAsync(Scene scene, AnySharpObject viewer, MapLook look = default)
	{
		var list = (await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, -40, -40, 110, 110), 0, look, true, default)).Expect<MapPicturesDto>();
		return list.Standing is { } standing ? (standing.Things.Count / 5, standing.Cuts[standing.Things[^5]].Width) : (0, 0);
	}

	[Test]
	[Arguments("painted-land/painted/house", 12)]
	[Arguments("small-land/land/house", 14)]
	[Arguments("small-land/land/trees:2", 16)]
	public async Task AnItemOfAnySetStandsOnItsPlaceInTheMapsOwnSize(string tile, int width)
	{
		var scene = await TwoSetsAsync();
		scene.Land.Item = tile;

		await Assert.That(await StandingAsync(scene, scene.Viewer)).IsEqualTo((1, width)).Because("a tile is 32 pixels in the painted set and 16 here");
	}

	[Test]
	[Arguments("painted-land/painted/castle")]
	[Arguments("painted-land/painted/house:9")]
	[Arguments("no-land/none/house")]
	[Arguments("own/balloon")]
	public async Task AnItemWhosePictureTheGameDoesNotHaveIsLeftOut(string tile)
	{
		var scene = await TwoSetsAsync();
		scene.Land.Item = tile;

		await Assert.That((await StandingAsync(scene, scene.Viewer)).Count).IsEqualTo(0);
	}

	// ── Maps inside the map ─────────────────────────────────────────────────

	/// <summary>Puts the map Harbour on a place, with <paramref name="more"/> attributes as <c>NAME=value</c>.</summary>
	private static void PutHarbour(Scene scene, int x, int y, params string[] more)
	{
		foreach (var (name, value) in new[] { $"{WorldMapReader.KindAttribute}={MapKinds.Coordinates}", $"MAP`COORDS`X={x}", $"MAP`COORDS`Y={y}" }.Concat(more).Select(line => (line[..line.IndexOf('=')], line[(line.IndexOf('=') + 1)..])))
			scene.Harbour[name] = value;
	}

	private static async Task<IReadOnlyList<MapRegionPictureDto>> RegionsAsync(Scene scene, AnySharpObject viewer, MapLook look = default) =>
		(await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, -40, -40, 110, 110), 0, look, true, default)).Expect<MapPicturesDto>().Regions;

	[Test]
	[Arguments("", 14)]
	[Arguments("MAP`TILE=painted-land/painted/house", 12)]
	[Arguments("MAP`TILE=none", 0)]
	[Arguments("MAP`SIZE`W=3", 0)]
	[Arguments("MAP`SIZE`W=3;MAP`LANDMARK=village", 14)]
	public async Task AMapInsideThisOneIsATownUnlessItSaysOtherwise(string attributes, int width)
	{
		var scene = await TwoSetsAsync();
		PutHarbour(scene, 8, 6, attributes.Split(';', StringSplitOptions.RemoveEmptyEntries));

		var pictures = await RegionsAsync(scene, scene.Viewer);

		await Assert.That((await StandingAsync(scene, scene.Viewer)).Width).IsEqualTo(width);
		await Assert.That(pictures.Select(picture => (picture.Id, picture.Width))).IsEquivalentTo(width == 0 ? [] : new[] { ("#60", width) }).Because("the link that opens it is as wide as its picture");
	}

	[Test]
	public async Task ATownThatIsOnThePlaceAlreadyIsTheMapsPicture()
	{
		var scene = await SceneAsync();
		var before = await StandingAsync(scene, scene.Builder);
		PutHarbour(scene, 60, 60);

		await Assert.That(before.Count).IsEqualTo(1).Because("the builder sees the village");
		await Assert.That(await StandingAsync(scene, scene.Builder)).IsEqualTo(before);
		var list = await ListAsync(scene, scene.Builder, apart: true);
		var (things, region) = (list.Standing!.Things, list.Regions.Single());
		var house = list.Standing.Cuts[things[0]];
		await Assert.That((region.Id, region.Left + region.Width / 2, region.Top + region.Height, region.Width, region.Height)).IsEqualTo(("#60", things[2], things[3], house.Width, house.Height))
			.Because("the link that opens the map lies over the house");
	}

	[Test]
	public async Task AMapOnAHiddenPlaceHasNoPicture()
	{
		var scene = await SceneAsync();
		PutHarbour(scene, 8, 6);
		scene.Land.Hidden = (8, 6);

		await Assert.That(await RegionsAsync(scene, scene.Viewer)).IsEmpty();
		await Assert.That((await StandingAsync(scene, scene.Viewer)).Count).IsEqualTo(0);
	}

	[Test]
	public async Task ABuilderSeesAMapMoveBeforeItIsApplied()
	{
		var scene = await SceneAsync();
		PutHarbour(scene, 8, 6);
		var stored = (await RegionsAsync(scene, scene.Builder)).Single();
		var trying = new MapLook(null, null, Rooms: new Dictionary<string, string> { ["#60" + MapRoomKeys.At] = "10,6,0" });

		await Assert.That((await RegionsAsync(scene, scene.Builder, trying)).Single().Left - stored.Left).IsEqualTo(32).Because("a place is 16 pixels wide");
		await Assert.That((await RegionsAsync(scene, scene.Builder, new(null, null, Rooms: new Dictionary<string, string> { ["#60" + MapRoomKeys.At] = "" })))).IsEmpty();
	}

	[Test]
	public async Task AMapInsideATownStandsClearOfItsHousesAndNoneStandsInTheRoomsOfABuilding()
	{
		var scene = await TownAsync();
		PutHarbour(scene, 6, 1);
		var town = await TownListAsync(scene, apart: true);
		var indoors = await TownAsync(set: TileMapFixture.RoomsSet(indoors: true));
		PutHarbour(indoors, 6, 1);

		var region = town.Regions.Single();
		await Assert.That(region.Id).IsEqualTo("#60");
		await Assert.That(region.Left + region.Width / 2).IsEqualTo(6 * TileRoomsSpec.Spacing * 16).Because("it stands in the middle of its cell");
		await Assert.That((await TownListAsync(indoors, apart: true)).Regions).IsEmpty();
	}

	[Test]
	public async Task ABorrowedPictureBringsItsColoursToEveryPalette()
	{
		var scene = await TwoSetsAsync();
		await Assert.That((await ListAsync(scene, scene.Viewer)).Palettes.All(palette => palette.Pages.Count == 0)).IsTrue();
		scene.Land.Item = "painted-land/painted/house";

		var palettes = (await ListAsync(scene, scene.Viewer)).Palettes;

		await Assert.That(palettes.All(palette => palette.Pages.Count == 1)).IsTrue();
		await Assert.That(palettes[0].Pages[0].Colours).Contains(TileMapFixture.House.ToString("x6"));
	}

	[Test]
	public async Task ABorrowedPictureKeepsItsDepthAndItsColours()
	{
		var scene = await TwoSetsAsync("solid: true, depth: 0.375,");
		scene.Land.Item = "painted-land/painted/house";

		var list = await ListAsync(scene, scene.Viewer, apart: true);
		var standing = list.Standing!;
		var sheet = new TilePictureCodec().Read((await scene.Pictures.PictureAsync(Path.GetFileNameWithoutExtension(standing.Address), default)).Expect<byte[]>()).Expect<TilePicture>();

		var solid = standing.Cuts[standing.Things[0]].Solid!.Single()!;
		await Assert.That(solid.Ends[2]).IsEqualTo(6).Because("the borrowed set's tiles are twice as large, so 12 of its pixels are 6 here");
		var pages = new[] { solid.Side, solid.Rear }.SelectMany(part => from y in Enumerable.Range(part[1], solid.Tall)
																																		from x in Enumerable.Range(part[0], part[2])
																																		let at = (y * sheet.Width + x) * 4
																																		where (sheet.Pixels[at], sheet.Pixels[at + 2]) != (0, 0)
																																		select (int)sheet.Pixels[at + 2]);
		await Assert.That(pages.Distinct().ToArray()).IsEquivalentTo([list.Palettes[0].Pages.Single().Page]).Because("the side walls use the colours of the borrowed set too");
	}

	private static MapDetails Painted(string kind, params (int X, int Y, string? Value)[] places) =>
		new(0, new Dictionary<string, IReadOnlyDictionary<(int X, int Y), string?>> { [kind] = places.ToDictionary(place => (place.X, place.Y), place => place.Value) });

	[Test]
	public async Task ABuilderSeesItemsBeforeTheyAreOnTheMapAndNobodyElseCan()
	{
		var scene = await TwoSetsAsync();
		scene.Land.Item = "small-land/land/house";
		var look = new MapLook(null, null, Details: Painted(MapDetail.Tile, (3, 3, null), (8, 8, "painted-land/painted/house*2")));

		// The builder is told of the village as well, whose house comes last on the land.
		await Assert.That((await StandingAsync(scene, scene.Builder)).Count).IsEqualTo(2);
		await Assert.That((await StandingAsync(scene, scene.Builder, look)).Count).IsEqualTo(2).Because("one is taken away and one put down");
		var more = look with { Details = Painted(MapDetail.Tile, (3, 3, null), (8, 8, "painted-land/painted/house*2"), (9, 9, "small-land/land/house")) };
		await Assert.That((await StandingAsync(scene, scene.Builder, more)).Count).IsEqualTo(3);
		await Assert.That((await StandingAsync(scene, scene.Viewer, more)).Count).IsEqualTo(1);
	}

	[Test]
	public async Task TheGroundUnderAPlaceChangesOnlyThePicturesNearItAndABuilderSeesItFirst()
	{
		var scene = await SceneAsync();
		var water = new MapLook(null, null, Details: Painted(MapDetail.Ground, (10, 10, "water")));
		async Task<IReadOnlyList<string>> NamesAsync(AnySharpObject viewer, string? under, MapLook look = default)
		{
			scene.Land.UnderRoad = under;
			return [.. (await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, 0, 0, 69, 69), 0, look, false, default)).Expect<MapPicturesDto>().Pictures.Select(Name).Order(StringComparer.Ordinal)];
		}

		var plain = await NamesAsync(scene.Builder, "");
		var named = await NamesAsync(scene.Builder, "water");

		await Assert.That(plain.Except(named).Count()).IsEqualTo(4).Because("four pictures meet near the place");
		await Assert.That(await NamesAsync(scene.Builder, "", water)).IsEquivalentTo(named);
		await Assert.That(await NamesAsync(scene.Builder, "nonsense")).IsEquivalentTo(plain).Because("the set has no such ground");
		await Assert.That(await NamesAsync(scene.Builder, "water", water with { Details = Painted(MapDetail.Ground, (10, 10, null)) })).IsEquivalentTo(plain);
		await Assert.That(await NamesAsync(scene.Viewer, "", water)).IsEquivalentTo(await NamesAsync(scene.Viewer, ""));
	}

	[Test]
	public async Task HighGroundChangesOnlyThePicturesNearItAndABuilderSeesItFirst()
	{
		var scene = await SceneAsync();
		async Task<IReadOnlyList<string>> NamesAsync(AnySharpObject viewer, int? height, MapLook look = default)
		{
			scene.Land.Raised = height;
			return [.. (await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, 0, 0, 69, 69), 0, look, false, default)).Expect<MapPicturesDto>().Pictures.Select(Name).Order(StringComparer.Ordinal)];
		}

		var level = await NamesAsync(scene.Builder, null);
		var raised = await NamesAsync(scene.Builder, 3);
		var tried = new MapLook(null, null, Details: Painted(MapDetail.Height, (12, 12, "3")));

		await Assert.That(level.Except(raised).Count()).IsEqualTo(4).Because("four pictures meet near the place");
		await Assert.That(await NamesAsync(scene.Builder, 0)).IsEquivalentTo(level);
		await Assert.That(await NamesAsync(scene.Builder, null, tried)).IsEquivalentTo(raised);
		await Assert.That(await NamesAsync(scene.Builder, 3, tried with { Details = Painted(MapDetail.Height, (12, 12, null)) })).IsEquivalentTo(level).Because("its type decides again");
		await Assert.That(await NamesAsync(scene.Viewer, null, tried)).IsEquivalentTo(await NamesAsync(scene.Viewer, null));
	}

	[Test]
	public async Task APlaceWithoutDecorationIsDrawnAsItsGroundAloneAndABuilderSeesItFirst()
	{
		var scene = await SceneAsync();
		var places = (from x in Enumerable.Range(0, 70) from y in Enumerable.Range(0, 70) select (x, y, (string?)MapDetail.None)).ToArray();
		var bare = new MapLook(null, null, Details: Painted(MapDetail.Decor, places));

		await Assert.That((await StandingAsync(scene, scene.Builder, bare)).Count).IsLessThan((await StandingAsync(scene, scene.Builder)).Count);
		await Assert.That((await StandingAsync(scene, scene.Viewer, bare)).Count).IsEqualTo((await StandingAsync(scene, scene.Viewer)).Count);
	}

	[Test]
	public async Task LandThatIsAllOfOneHeightHasThePicturesOfLevelLand()
	{
		var scene = await SceneAsync();
		async Task<MapPicturesDto> AtAsync(string height, bool apart = false) => (await scene.Pictures.ListAsync(scene.Reader, scene.Builder, 50, new MapWindow(0, 0, 0, 69, 69), 0,
			new(null, null, Heights: new Dictionary<string, string> { ["Grass"] = height, ["village"] = height, ["ooc"] = height }), apart, default)).Expect<MapPicturesDto>();

		await Assert.That((await AtAsync("4")).Pictures.Select(Name)).IsEquivalentTo((await AtAsync("0")).Pictures.Select(Name));
		var high = await AtAsync("4", apart: true);
		await Assert.That(high.Cliffs!.Types.Keys).Contains("grass").And.Contains("village");
		await Assert.That(high.Standing!.Heights!.Distinct()).IsEquivalentTo([4]);
		var flat = await AtAsync("0", apart: true);
		await Assert.That((flat.Cliffs, flat.Standing!.Heights)).IsEqualTo((null, null));
	}

	[Test]
	public async Task RoadsThatClimbAreListedForAViewThatRaisesTheGround()
	{
		var scene = await SceneAsync();
		scene.Land.Road = true;
		scene.Land.Raised = 3;

		// From the start of the road to the top, and down again: from two places before the edge of the high one, and for two after it.
		await Assert.That((await ListAsync(scene, scene.Builder, apart: true)).Cliffs!.Slopes!.Chunk(8).Select(slope => string.Join(' ', slope.Take(6).Append(slope[7]))))
			.IsEquivalentTo(["11 12 12 12 -3 4 0", "12 12 13 12 1 4 0"]);
		await Assert.That((await ListAsync(scene, scene.Builder)).Cliffs).IsNull().Because("the flat map has them in its pictures");
	}

	[Test]
	public async Task OnlyABuilderSeesPlannedLand()
	{
		var scene = await SceneAsync();
		var ground = new MapGround(0, new Dictionary<(int X, int Y), string?> { [(60, 60)] = "grass", [(-90, 10)] = "grass" });
		var read = MapPictureService.Ground(ground.Write(), 0);
		var look = new MapLook(null, null, Ground: read);

		await Assert.That(read!.Places).IsEquivalentTo(ground.Places);
		await Assert.That((await StandingAsync(scene, scene.Builder, look)).Count).IsLessThan((await StandingAsync(scene, scene.Builder)).Count).Because("the plan replaces the village");
		await Assert.That((await DrawnAsync(scene.Builder)).Any(picture => picture.X < -1)).IsTrue().Because("the plan makes the map larger");
		await Assert.That((await DrawnAsync(scene.Viewer)).Any(picture => picture.X < -1)).IsFalse();

		async Task<IReadOnlyList<MapPictureDto>> DrawnAsync(AnySharpObject viewer) =>
			(await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, -100, -20, 0, 80), 0, look, false, default)).Expect<MapPicturesDto>().Pictures;
	}

	[Test]
	public async Task ABuilderSeesATerrainTypeDrawnAsAnotherBeforeTheLegendSaysSo()
	{
		var scene = await SceneAsync();
		var bare = new MapLook(null, null, Types: new Dictionary<string, string> { ["Village"] = "grass" });
		var before = (await StandingAsync(scene, scene.Builder)).Count;

		await Assert.That((await StandingAsync(scene, scene.Builder, bare)).Count).IsLessThan(before);
		await Assert.That((await StandingAsync(scene, scene.Viewer, bare)).Count).IsEqualTo((await StandingAsync(scene, scene.Viewer)).Count);
		await Assert.That((await StandingAsync(scene, scene.Builder, bare with { Types = new Dictionary<string, string> { ["village"] = "" } })).Count).IsEqualTo(before);
	}

	[Test]
	public async Task APictureOfTheMapsOwnComesFromTheMediaLibrary()
	{
		var scene = await SceneAsync();
		var file = TileMapFixture.Png(20, 40, (_, _) => 0xD04040);
		scene.Assets.OpenAsync("abc", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<Found<OpenedWikiAsset>>(
			new OpenedWikiAsset(new WikiAsset("abc", "balloon.png", "image/png", file.Length, "", "#2", DateTimeOffset.UnixEpoch), new MemoryStream(file))));
		var look = new MapLook(null, null, Details: Painted(MapDetail.Tile, (65, 1, "own/balloon")), Pictures: new Dictionary<string, string>
		{
			["balloon"] = """{"picture":"/api/wiki-assets/abc/balloon.png","tiles":2}""",
			["broken"] = "{",
		});

		var before = (await StandingAsync(scene, scene.Builder)).Count;
		await Assert.That((await StandingAsync(scene, scene.Builder, look)).Count).IsEqualTo(before + 1);
		await Assert.That(await StandingAsync(scene, scene.Builder, look with { Details = Painted(MapDetail.Tile, (60, 60, null), (65, 1, "own/balloon")) })).IsEqualTo((2, 32))
			.Because("it is two places wide, and the village keeps its house");
		await Assert.That((await StandingAsync(scene, scene.Builder, look with { Details = Painted(MapDetail.Tile, (65, 1, "own/broken")) })).Count).IsEqualTo(before);
	}

	[Test]
	public async Task APictureTheBuilderDeletesIsGoneFromTheMapBeforeItIsApplied()
	{
		var scene = await SceneAsync();
		var file = TileMapFixture.Png(20, 40, (_, _) => 0xD04040);
		scene.Assets.OpenAsync("abc", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<Found<OpenedWikiAsset>>(
			new OpenedWikiAsset(new WikiAsset("abc", "balloon.png", "image/png", file.Length, "", "#2", DateTimeOffset.UnixEpoch), new MemoryStream(file))));
		scene.Attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), $"{WorldMapReader.PicturesAttribute}`*", false, Arg.Any<IAttributeService.AttributePatternMode>())
			.Returns(ValueTask.FromResult<SharpAttributesOrError>(new[]
			{
				new SharpAttribute("a", "a", "BALLOON", [], null, $"{WorldMapReader.PicturesAttribute}`BALLOON", null!, null!, null!) { Value = MarkupText.Plain("""{"picture":"/api/wiki-assets/abc/balloon.png"}""") },
			}));
		var without = (await StandingAsync(scene, scene.Builder)).Count;
		scene.Land.Item = "own/balloon";

		await Assert.That((await StandingAsync(scene, scene.Builder)).Count).IsEqualTo(without + 1);
		await Assert.That((await StandingAsync(scene, scene.Builder, new(null, null, Pictures: new Dictionary<string, string> { ["balloon"] = "" }))).Count).IsEqualTo(without);
	}

	[Test]
	public async Task AMapsOwnPictureCanHaveADepthAndStandAboveTheGround()
	{
		var hall = new byte[4 * 6 * 4];
		Array.Fill(hall, (byte)255);
		// The left half of the depth picture is black, and the right half is white.
		var halves = new byte[2 * 1 * 4];
		Array.Fill(halves, (byte)255, 4, 4);

		var flat = TileSet.Of("hall", new(4, 6, hall), new("hall.png"));
		var walls = TileSet.Of("hall", new(4, 6, hall), new("hall.png", Depth: 0.5));
		var drawn = TileSet.Of("hall", new(4, 6, hall), new("hall.png", Depth: 0.5, DepthAsset: "depth.png"), new(2, 1, halves));
		var above = TileSet.Of("hall", new(4, 6, hall), new("hall.png", Float: 1.5));

		var house = TileSet.Of("hall", new(4, 6, hall), new("hall.png") { Roof = 0.5 });

		await Assert.That(Cover(flat).Back).IsNull();
		await Assert.That((Rows(house).Max(), Cover(house).Spec.Roof)).IsEqualTo((5, 0.5)).Because("the four rows above the wall are its roof");
		await Assert.That(Rows(walls)).IsEquivalentTo([3, 2, 1, 1, 1, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("the roof is the top two rows, two pixels deep");
		await Assert.That(Cover(drawn).Back!.Pixels[..4]).IsEquivalentTo([1, 1, 3, 3], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("white is half a tile back");
		await Assert.That((Cover(above).Height, Cover(above).Spec.Float, Cover(above).Spec.Casts)).IsEqualTo((12, 1.5, false)).Because("six empty rows are below it");

		static TileSet.Cover Cover(TileSet set) => set.Grounds.Single().Cover.Single();
		static int[] Rows(TileSet set) => [.. Cover(set).Back!.Pixels.Where((_, at) => at % 4 == 0)];
	}

	[Test]
	public async Task AVeryLargePictureKeepsItsColoursWhenItIsDrawnSmall()
	{
		var painted = TileSet.Of("land", new(32, 32, new byte[32 * 32 * 4]), new("land.png"));
		var bytes = new byte[2048 * 2048 * 4];
		Array.Fill(bytes, (byte)255);
		var huge = TileSet.Of("huge", new(2048, 2048, bytes), new("huge.png"));

		var drawn = huge.Lend(new(TilePictureName.Own, "huge"), painted, 1, 0.25, item: true).Expect<TileLoan>().Covers.Single().Picture;

		await Assert.That((drawn.Width, drawn.Height)).IsEqualTo((8, 8));
		await Assert.That(drawn.Pixels.Distinct()).IsEquivalentTo([-1]).Because("white, and nothing see-through");
	}

	[Test]
	public async Task EveryPictureASetHasForPlacesIsListedOnOneSheet()
	{
		var scene = await TwoSetsAsync();

		var small = (await scene.Tiles.PicturesAsync("small-land/land")).Expect<TilePicturesDto>();
		var painted = (await scene.Tiles.PicturesAsync("painted-land/painted")).Expect<TilePicturesDto>();

		await Assert.That(small.Pictures.Select(picture => (picture.Id, picture.Variants, picture.Across)).ToArray()).IsEquivalentTo([("trees", 2, 1d), ("house", 1, 0.88)]);
		await Assert.That(small.Pictures.Single(picture => picture.Id == "house").Types).IsEquivalentTo(["village"]);
		await Assert.That((small.Smooth, painted.Smooth)).IsEqualTo((false, true));
		var sheet = new TilePictureCodec().Read((await scene.Tiles.PicturesSheetAsync("small-land/land")).Expect<byte[]>()).Expect<TilePicture>();
		await Assert.That((sheet.Width, sheet.Height)).IsEqualTo((small.Width, small.Height));
		await Assert.That(await scene.Tiles.PicturesAsync("small-land/sea") is NotFound).IsTrue();
	}

	// ── Effects ──────────────────────────────────────────────────────────────

	private Task<Scene> LayeredAsync(params (string Id, string Text)[] effects) => SceneAsync([], effects);

	/// <summary>What of a level draws one way, each with where it lies.</summary>
	private static List<(MapLaidEffectDto Effect, MapPartDto Part)> Drawn(MapEffectsDto effects, MapDrawing drawing) =>
		[.. from effect in effects.Effects from part in effect.Parts where part.Draw == drawing.Id select (effect, part)];

	private static double Number(MapPartDto part, string setting) => part.Settings[setting].Number;

	[Test]
	public async Task AnEffectLiesOnThePlacesItNames()
	{
		var scene = await LayeredAsync(
			("fog", """{"kind":"fog","on":"ooc","at":[[7,5],[8,5]],"area":[20,20,29,21],"colour":"#a0b0c0"}"""),
			("lamp", """{"kind":"light","at":[3,4],"colour":"#ffee88","reach":2.5,"flicker":20}"""),
			("birds", """{"kind":"sky","sprite":"bird","count":5}"""), ("gone", """{"kind":"sky","sprite":"whale"}"""),
			("deep", """{"kind":"dark","strength":80,"levels":"-3:-1"}"""), ("dusk", """{"kind":"dark","strength":30}"""));

		var effects = (await ListAsync(scene, scene.Viewer)).Effects!;

		await Assert.That(Drawn(effects, MapDrawing.Haze).Single().Effect.Places!).IsEquivalentTo([5, 5, 1, 7, 5, 2, 20, 20, 10, 20, 21, 10]);
		var (lit, lamp) = Drawn(effects, MapDrawing.Glow).Single();
		await Assert.That((lamp.Settings["colour"].Text, Number(lamp, "reach"), Number(lamp, "flicker"))).IsEqualTo(("#ffee88", 2.5, 20));
		await Assert.That(lit.Places!).IsEquivalentTo([3, 4, 1]);
		var (dusk, birds) = (Drawn(effects, MapDrawing.Tint).Single().Part, Drawn(effects, MapDrawing.Flock).Single().Part);
		await Assert.That((Number(dusk, "strength"), Number(birds, "count"))).IsEqualTo((30, 5)).Because("the deep is on other levels, and the set has no whale");
		await Assert.That((await scene.Pictures.PictureAsync(Path.GetFileNameWithoutExtension(birds.Sprite!.Sheet), default)) is byte[]).IsTrue();
	}

	[Test]
	public async Task WeatherIsSentAsItsNumbersOverThePlacesItNamesAndNoOthers()
	{
		var scene = await LayeredAsync(
			("a", """{"kind":"storm","wind":-50,"strength":40}"""), ("b", """{"kind":"fireflies","at":[3,4],"colour":"#ffee88"}"""),
			("c", """{"kind":"snow","on":"nowhere"}"""), ("d", """{"kind":"ash","strength":0}"""));

		var weathers = (await ListAsync(scene, scene.Viewer)).Effects!.Effects;

		await Assert.That(weathers.Count).IsEqualTo(2);
		var (storm, flies) = (weathers[0].Parts.ToDictionary(part => part.Draw), weathers[1].Parts.Single());
		var streaks = storm["particles"];
		await Assert.That((streaks.Settings["shape"].Text, Number(streaks, "strength"), Number(streaks, "wind"), streaks.Settings["splash"].Value, weathers[0].Places)).IsEqualTo(("streak", 40, -50, (object?)true, (IReadOnlyList<int>?)null));
		await Assert.That((Number(storm["flash"], "strength"), Number(storm["tint"], "strength"))).IsEqualTo((40, 30)).Because("each part is as strong as the effect makes it");
		await Assert.That((flies.Settings["shape"].Text, flies.Settings["colour"].Text)).IsEqualTo(("spark", "#ffee88"));
		await Assert.That(weathers[1].Places!).IsEquivalentTo([3, 4, 1]);
	}

	[Test]
	[Arguments(0)]
	[Arguments(3)]
	public async Task GroundPastTheEdgeFillsAStraightBoxAndNothingOutsideIt(int reach)
	{
		var scene = await LayeredAsync(("sea", $$"""{"kind":"edge","ground":"grass","reach":{{reach}}}"""));

		var bare = await ListAsync(await LayeredAsync(), scene.Viewer);
		var listed = await ListAsync(scene, scene.Viewer);

		var side = listed.Size;
		await Assert.That(bare.Edge).IsNull();
		await Assert.That(listed.Edge!).IsEquivalentTo([-side / 2 - reach * side, -69 * side - side / 2 - reach * side, 69 * side + side / 2 + reach * side, side / 2 + reach * side]);
		await Assert.That(listed.Effects).IsNull().Because("it is in the pictures");
		await Assert.That(listed.Stamp).IsNotEqualTo(bare.Stamp);
		var corner = listed.Pictures.Single(picture => (picture.X, picture.Y) == (-1, 0));
		var drawn = new TilePictureCodec().Read((await scene.Pictures.PictureAsync(Name(corner), default)).Expect<byte[]>()).Expect<TilePicture>();
		for (var (x, y) = (MapPictureService.Side - side, 0); x < MapPictureService.Side; x++)
		{
			var inside = x - MapPictureService.Side >= listed.Edge![0];
			await Assert.That(drawn.Pixels[(y * drawn.Width + x) * 4] != 0).IsEqualTo(inside).Because($"pixel {x}");
		}
	}

	[Test]
	public async Task ALevelDrawsNoMoreOfEachKindThanItsLimit()
	{
		var scene = await LayeredAsync([.. MapEffectKinds.BuiltIn.All.Where(kind => kind.Parts.Any(part => part.Drawing == MapDrawing.Particles)).Select(kind => (kind.Id, $$"""{"kind":"{{kind.Id}}"}"""))]);

		await Assert.That(Drawn((await ListAsync(scene, scene.Viewer)).Effects!, MapDrawing.Particles).Count).IsEqualTo(MapDrawing.Particles.Most);
	}

	[Test]
	public async Task LightAndFogOnAPlaceAViewerDoesNotSeeAreNotSentToThem()
	{
		var scene = await LayeredAsync(("lamps", """{"kind":"light","on":"village"}"""), ("smoke", """{"kind":"fog","on":"village"}"""));

		var told = (await ListAsync(scene, scene.Builder)).Effects!;
		var viewer = (await ListAsync(scene, scene.Viewer)).Effects;

		await Assert.That(Drawn(told, MapDrawing.Glow).Count).IsEqualTo(2).Because("the effect's lamp and the flame of the house");
		await Assert.That(Drawn(told, MapDrawing.Haze).Single().Effect.Places!).IsEquivalentTo([60, 60, 1]);
		await Assert.That(viewer).IsNull();
	}

	[Test]
	public async Task WhereExploringStoppedNoShoreIsDrawnAndNothingIsGivenAway()
	{
		var scene = await SceneAsync();
		scene.Land.SeenTo = 20;
		static string Picture(MapPicturesDto listed) => listed.Pictures.Single(picture => (picture.X, picture.Y) == (0, -1)).Address;
		var whole = await ListAsync(scene, scene.Builder);

		var limited = await ListAsync(scene, scene.Viewer);
		scene.Land.Beyond = "village";
		await Assert.That(Picture(await ListAsync(scene, scene.Viewer))).IsEqualTo(Picture(limited)).Because("the picture says nothing of what is past the land they know");

		async Task<TilePicture> Drawn(MapPicturesDto listed) => new TilePictureCodec()
			.Read((await scene.Pictures.PictureAsync(Name(listed.Pictures.Single(picture => (picture.X, picture.Y) == (0, -1))), default)).Expect<byte[]>()).Expect<TilePicture>();
		var (stopped, all) = (await Drawn(limited), await Drawn(whole));
		var edge = 20 * limited.Size + limited.Size / 2;
		await Assert.That(Enumerable.Range(0, stopped.Height).All(y =>
			stopped.Pixels.AsSpan(y * stopped.Width * 4, edge * 4).SequenceEqual(all.Pixels.AsSpan(y * all.Width * 4, edge * 4)))).IsTrue()
			.Because("the last land they know is drawn as if it went on, not as a shore");
	}

	[Test]
	public async Task WhatStandsPastTheEdgeOfAMapDoesNotStandOnLandAViewerHasNotExplored()
	{
		var scene = await LayeredAsync(("rim", """{"kind":"edge","ground":"village","reach":2}"""));

		var whole = await StandingAsync(scene, scene.Viewer);
		scene.Land.SeenTo = 15;

		await Assert.That(whole.Count).IsGreaterThan(0);
		await Assert.That(await StandingAsync(scene, scene.Viewer)).IsEqualTo(whole);
	}

	[Test]
	public async Task HighGroundPastTheEdgeOfAMapPutsNoCliffWhereExploringStopped()
	{
		async Task<TilePicture> DrawnAsync(string height)
		{
			var scene = await LayeredAsync(("rim", """{"kind":"edge","ground":"mountain","reach":2}"""));
			scene.Land.SeenTo = 15;
			var name = $"{WorldMapReader.LegendAttribute}`MOUNTAIN`HEIGHT";
			scene.Attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), $"{WorldMapReader.LegendAttribute}`*`*", false, Arg.Any<IAttributeService.AttributePatternMode>())
				.Returns(ValueTask.FromResult<SharpAttributesOrError>(new[] { new SharpAttribute("a", "a", "HEIGHT", [], null, name, null!, null!, null!) { Value = MarkupText.Plain(height) } }));
			var listed = await ListAsync(scene, scene.Viewer, apart: true);
			await Assert.That(listed.EdgeHeight).IsEqualTo(int.Parse(height));
			listed = await ListAsync(scene, scene.Viewer);
			return new TilePictureCodec().Read((await scene.Pictures.PictureAsync(Name(listed.Pictures.Single(picture => (picture.X, picture.Y) == (0, -1))), default)).Expect<byte[]>()).Expect<TilePicture>();
		}

		var (level, high) = (await DrawnAsync("0"), await DrawnAsync("5"));

		// The land they know goes to column 15. Three places in from the edge at the west and south, nothing of the high ground there shows.
		const int west = 3 * 16, known = MapPictureService.Side - west;
		await Assert.That(Enumerable.Range(0, MapPictureService.Side - 3 * 16).All(y =>
			high.Pixels.AsSpan((y * high.Width + west) * 4, known * 4).SequenceEqual(level.Pixels.AsSpan((y * level.Width + west) * 4, known * 4)))).IsTrue();
	}

	[Test]
	public async Task HighGroundPastWhatAViewerHasExploredIsNotGivenAway()
	{
		var scene = await SceneAsync();
		scene.Land.SeenTo = 9;
		async Task<IReadOnlyList<string>> NamesAsync(int? height)
		{
			scene.Land.Raised = height;
			return [.. (await ListAsync(scene, scene.Viewer)).Pictures.Select(Name)];
		}

		await Assert.That(await NamesAsync(9)).IsEquivalentTo(await NamesAsync(null));
	}

	[Test]
	public async Task AFlameJustOutsideAPictureStillLightsIt()
	{
		var set = TileSet.Compile((await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.LitSet), TileMapFixture.LitPictures()))
			.PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Empty(-8, -8, 8, 8);
		grid[0, 0] = set.Code("village", null);
		var (_, x, y) = TileDrawing.Flames(set, lattice, grid, 0, -64, -64, 128, 128).Single();

		int Burning(int left) => TileDrawing.Flames(set, lattice, grid, 0, left, y - 32, 64, 64).Count();

		await Assert.That((Burning(x + 23), Burning(x + 24))).IsEqualTo((1, 0)).Because("its light reaches 24 pixels");
		await Assert.That((Burning(x - 87), Burning(x - 88))).IsEqualTo((1, 0));
	}

	[Test]
	public async Task SmokeStartsOverTheFootOfWhatItRisesFromAndIsListedOnce()
	{
		var set = TileSet.Compile((await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.SmokingSet), TileMapFixture.Pictures()))
			.PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Empty(-8, -8, 8, 8);
		grid[0, 0] = set.Code("village", null);
		var thing = TileDrawing.Things(set, lattice, grid, 0, -64, -64, 128, 128).Single();

		var smoke = TileDrawing.Smokes(set, lattice, grid, 0, -64, -64, 128, 128).Single();
		var plume = MapEffects.Of([], set, lattice, [], [], [smoke], () => "", _ => null).Effects.Single();

		await Assert.That((smoke.X, smoke.Y, smoke.From)).IsEqualTo((thing.X + 3, thing.Y, 16.0 / set.Side));
		await Assert.That(TileDrawing.Smokes(set, lattice, grid, 0, thing.X + 1, -64, 64, 128)).IsEmpty().Because("it goes with the picture its house stands in");
		await Assert.That(plume.Points!).IsEquivalentTo([smoke.X, smoke.Y]);
		var settings = plume.Parts.Single().Settings;
		await Assert.That((settings["colour"].Text, settings["rise"].Number, settings["from"].Number)).IsEqualTo(("#404040", 2, 16.0 / set.Side));
	}

	[Test]
	public async Task SoftcodeGivesAnEffectForEachViewerWithTheLevelAsItsArgument()
	{
		var scene = await LayeredAsync(("night", "u(me/night,%0)"));
		string? level = null;
		Answers(scene, call =>
		{
			level = call.ArgAt<Dictionary<string, CallState>>(4)["0"].Message!.ToPlainText();
			return """{"kind":"dark","strength":55}""";
		});

		var dark = await ListAsync(scene, scene.Viewer);
		Answers(scene, _ => "none");
		var none = await ListAsync(scene, scene.Viewer);
		Answers(scene, _ => "#-1 NO SUCH NIGHT");
		var wrong = await ListAsync(scene, scene.Viewer);

		await Assert.That((level, Number(Drawn(dark.Effects!, MapDrawing.Tint).Single().Part, "strength"))).IsEqualTo(("0", 55));
		await Assert.That(none.Effects).IsNull();
		await Assert.That(wrong.Effects).IsNull();
		await Assert.That(none.Stamp).IsNotEqualTo(dark.Stamp).Because("a page left open reads the pictures again when an effect changes");
	}

	[Test]
	public async Task ABuilderTriesEffectsBeforeTheMapHasThem()
	{
		var scene = await LayeredAsync(("old", """{"kind":"dark"}"""), ("code", "u(me/night)"));
		Answers(scene, call => call.ArgAt<string>(3).EndsWith("`CODE", StringComparison.Ordinal) ? """{"kind":"fog"}""" : """{"kind":"dark","strength":99}""");
		var asked = new MapEffectsRequest(0, 0, 0, 69, 69, 16, null, new Dictionary<string, string>
		{
			["new"] = """{"kind":"light","at":[1,1]}""", ["code"] = "u(me/night)", ["other"] = "u(me/anything)",
		});

		var tried = (await scene.Pictures.TryEffectsAsync(scene.Reader, scene.Builder, 50, asked, default)).Expect<MapEffectsDto>();

		await Assert.That(Drawn(tried, MapDrawing.Tint)).IsEmpty().Because("the old one is gone from the plan, and softcode the map does not hold is not run");
		await Assert.That((Drawn(tried, MapDrawing.Haze).Count, Drawn(tried, MapDrawing.Glow).Single(light => Number(light.Part, "reach") == 3).Effect.Places!.Count)).IsEqualTo((1, 3));
		await Assert.That(await scene.Pictures.TryEffectsAsync(scene.Reader, scene.Viewer, 50, asked, default) is NotFound).IsTrue();
	}

	/// <summary>What the map's effects written as softcode answer.</summary>
	private static InstalledPackageRecord Package(string id) =>
		new(id, "1.0.0", "https://example.org/repo", null, "abc", null, DateTimeOffset.UnixEpoch, 1);

	private static InstalledPackageRecord Filler(string id) => Package(id) with
	{
		Contributions = [new(MapEffectCatalog.EffectSlot, PackageSlotForm.Attribute, "store", $"EFFECT`{id}")],
	};

	/// <summary>What each package's own attribute gives.</summary>
	private static void Gives(Scene scene, Func<string, Dictionary<string, CallState>, string> answer) =>
		scene.Attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Is<AnySharpObject>(holder => holder.Object().DBRef.Number == 60),
			Arg.Is<string>(name => name.StartsWith("EFFECT`")), Arg.Any<Dictionary<string, CallState>>())
			.Returns(call => ValueTask.FromResult(MarkupText.Plain(answer(call.ArgAt<string>(3)["EFFECT`".Length..], call.ArgAt<Dictionary<string, CallState>>(4)))));

	[Test]
	public async Task AKindFromAPackageIsDrawnWithItsOwnPicture()
	{
		var petals = MapEffectKindJson.Read((JsonObject)JsonNode.Parse($$$"""
			{"id":"petals","lies":"anywhere","fields":["strength"],"parts":[{"draw":"particles","set":{"size":4},
				"picture":{"file":"art/petal.png","frames":2,"speed":3,"content":"{{{Convert.ToBase64String(TileMapFixture.Png(8, 12, (_, _) => 0xF0A0B0))}}}"}}]}
			""")!).Expect<MapEffectKind>();
		var catalog = Catalog([Package("spring") with { MapEffects = PackageMapEffectsJson.ToJson([petals]) }]);
		var scene = await SceneAsync([], [("fall", """{"kind":"spring/petals","strength":80}"""), ("other", """{"kind":"spring/leaves"}""")], catalog);

		var part = Drawn((await ListAsync(scene, scene.Viewer)).Effects!, MapDrawing.Particles).Single().Part;

		await Assert.That((part.Picture!.Width, part.Picture.Height, part.Picture.Frames, part.Picture.Speed, Number(part, "strength"))).IsEqualTo((8, 6, 2, 3, 80));
		await Assert.That((await scene.Pictures.PictureAsync(Path.GetFileNameWithoutExtension(part.Picture.Address), default)) is byte[]).IsTrue();
		await Assert.That((await catalog.ExtraAsync()).Single().Parts.Single().Picture?.Content).IsNull().Because("a browser is told of the kind, not given its bytes twice");
	}

	[Test]
	public async Task SoftcodeOfAPackagePutsEffectsOnEveryMapUnlessTheMapLeavesItOut()
	{
		var scene = await SceneAsync([], [("quiet", "none"), ("own", """{"kind":"dark","strength":20}""")], Catalog([Filler("quiet"), Filler("tides"), Filler("broken")]));
		(string? Level, string? Map) told = default;
		Gives(scene, (package, args) =>
		{
			if (package == "TIDES") told = (args["0"].Message!.ToPlainText(), args["1"].Message!.ToPlainText());
			return package switch
			{
				"TIDES" => """[{"kind":"fog","strength":33},{"kind":"rain","levels":-1}]""",
				"QUIET" => """{"kind":"fog","strength":99}""",
				_ => "#-1 NO TIDE",
			};
		});

		var effects = (await ListAsync(scene, scene.Viewer)).Effects!;

		await Assert.That(told).IsEqualTo(("0", "#50:0"));
		await Assert.That(Number(Drawn(effects, MapDrawing.Haze).Single().Part, "strength")).IsEqualTo(33).Because("the map leaves out the package it names");
		await Assert.That(Drawn(effects, MapDrawing.Particles)).IsEmpty().Because("the rain is on another level");
		await Assert.That(Drawn(effects, MapDrawing.Tint).Count).IsEqualTo(1);
	}

	private sealed class Aurora : PluginBase, IMapEffectKindSource
	{
		public override string Id => "aurora";
		public override string Version => "1.2.0";

		public IEnumerable<MapEffect> GetMapEffects() =>
		[
			new(new("veil", MapEffectGround.Anywhere, [MapField.Number("strength", 0, 100, 60)], [new(MapDrawing.Script)]) { Name = "Aurora" }, "aurora.js"),
			new(new("away", MapEffectGround.Anywhere, [], [new(MapDrawing.Script)]), "../aurora.js"),
			new(new("plain", MapEffectGround.Anywhere, [], [new(MapDrawing.Tint)]), "aurora.js"),
		];
	}

	[Test]
	public async Task AnEffectOfAPluginIsSentAsTheAddressOfItsScriptAndItsSettings()
	{
		var plugins = PluginCatalog.ForPlugins([new Aurora()]);
		PluginMapEffectCatalog Effects(bool browserCode) => new(plugins, new TestSharpMushOptions.FixedWrapper(TestSharpMushOptions.Create(allowBrowserCode: browserCode)), NullLogger<PluginMapEffectCatalog>.Instance);
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackagesAsync().Returns(Task.FromResult<IReadOnlyList<InstalledPackageRecord>>([]));
		var scene = await SceneAsync([], [("lights", """{"kind":"aurora/veil","strength":25,"at":[3,4]}""")], new(registry, Substitute.For<IMediator>(), Effects(true)));

		await Assert.That(Effects(true).Offered.Select(kind => (kind.Id, kind.Name))).IsEquivalentTo(new (string, string?)[] { ("aurora/veil", "Aurora") }).Because("the others name no script of the plugin's, or draw nothing with it");
		var (laid, part) = Drawn((await ListAsync(scene, scene.Viewer)).Effects!, MapDrawing.Script).Single();

		await Assert.That((part.Script, Number(part, "strength"))).IsEqualTo(("/api/plugins/aurora/map/aurora.js?v=1.2.0", 25));
		await Assert.That(laid.Places!).IsEquivalentTo([3, 4, 1]);
		await Assert.That(Effects(false).Offered).IsEmpty();
		await Assert.That(Effects(true).ShippedScript("aurora", "aurora.js")).IsNull();
	}

	private static void Answers(Scene scene, Func<NSubstitute.Core.CallInfo, string> answer) =>
		scene.Attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(),
			Arg.Is<string>(name => name.StartsWith(WorldMapReader.EffectsAttribute)), Arg.Any<Dictionary<string, CallState>>()).Returns(call => ValueTask.FromResult(MarkupText.Plain(answer(call))));

	[Test]
	[Arguments(null, 0, false)]
	[Arguments("#4:1, #5:1,,", 2, false)]
	[Arguments(" All ", 0, true)]
	public async Task WhichBuildingsAreOpenIsReadFromText(string? text, int rooms, bool all)
	{
		var open = MapOpen.Read(text);

		await Assert.That((open.Rooms?.Count ?? 0, open.All)).IsEqualTo((rooms, all));
	}

	private static string Name(MapPictureDto picture) => Path.GetFileNameWithoutExtension(picture.Address);
}
