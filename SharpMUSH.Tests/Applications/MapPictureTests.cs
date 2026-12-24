using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Packages;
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
		public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct) =>
			ValueTask.FromResult<Found<MapSpaceDto>>(new MapSpaceDto(MapSpaces.Square, 0, 0, 69, 69, [0]));

		public ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct) => ValueTask.FromResult(false);

		public ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct) =>
			ValueTask.FromResult(new MapCellsDto(window.Level, window.Left, window.Bottom, window.Right, window.Top,
				[.. from y in Enumerable.Range(window.Bottom, (int)window.Height)
					from x in Enumerable.Range(window.Left, (int)window.Width)
					select new MapCellDto(x, y, (x, y) == (60, 60) && viewer.Object().DBRef.Number == 2 ? "village" : (x, y) == (5, 5) ? "swamp" : "grass")], [], false));
	}

	private sealed class Scene
	{
		public required MapPictureService Pictures { get; init; }
		public required WorldMapReader Reader { get; init; }
		public required IAttributeService Attributes { get; init; }
		public required AnySharpObject Builder { get; init; }
		public required AnySharpObject Viewer { get; init; }
	}

	private async Task<Scene> SceneAsync(params (string Id, string Text)[] palettes)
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
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<AnyOptionalSharpObject>(map));
		mediator.CreateStream(Arg.Any<GetObjectsByZoneQuery>(), Arg.Any<CancellationToken>()).Returns(AsyncEnumerable.Empty<SharpObject>());
		var reality = Substitute.For<IRealityPolicy>();
		reality.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>()).Returns(true);
		var attributes = Substitute.For<IAttributeService>();
		attributes.GetAttributeAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<string>(), IAttributeService.AttributeMode.Read, false)
			.Returns(call => ValueTask.FromResult<OptionalSharpAttributeOrError>(values.TryGetValue(call.ArgAt<string>(2), out var value)
				? new[] { new SharpAttribute("a", "a", "a", [], null, "a", null!, null!, null!) { Value = MarkupText.Plain(value) } }
				: new None()));
		attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), WorldMapReader.PaletteAttribute,
			Arg.Any<Dictionary<string, CallState>>()).Returns(ValueTask.FromResult(MarkupText.Plain("Autumn")));
		attributes.GetAttributePatternAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), $"{WorldMapReader.PalettesAttribute}`*", false, Arg.Any<IAttributeService.AttributePatternMode>())
			.Returns(ValueTask.FromResult<SharpAttributesOrError>(palettes.Select(palette =>
				new SharpAttribute("a", "a", palette.Id.ToUpperInvariant(), [], null, $"{WorldMapReader.PalettesAttribute}`{palette.Id.ToUpperInvariant()}", null!, null!, null!) { Value = MarkupText.Plain(palette.Text) }).ToArray()));
		var tiles = TileMapPackageTests.TileMapsInMemory();
		await tiles.ReplacePackageSetsAsync("small-land", [new StoredTileMap { Package = "small-land", Set = (await TileMapFixture.LoadedAsync()).PackagedTileMaps.Single() }]);
		var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
		return new()
		{
			Pictures = new(tiles, Store(), attributes, new(Substitute.For<IMUSHCodeParser>()), options, NullLogger<MapPictureService>.Instance),
			Reader = new(mediator, Substitute.For<IPermissionService>(), reality, attributes, Substitute.For<IConnectionService>(), [new Land()]),
			Attributes = attributes,
			Builder = builder,
			Viewer = viewer,
		};
	}

	/// <summary>The pictures over the whole of <see cref="Land"/> and 40 places past it.</summary>
	private static async Task<MapPicturesDto> ListAsync(Scene scene, AnySharpObject viewer, bool apart = false) =>
		(await scene.Pictures.ListAsync(scene.Reader, viewer, 50, new MapWindow(0, -40, -40, 110, 110), 0, default, apart, default)).Expect<MapPicturesDto>();

	[Test]
	public async Task PicturesCoverTheLandAndNothingPastIt()
	{
		var scene = await SceneAsync();

		var list = await ListAsync(scene, scene.Viewer);

		await Assert.That((list.Set, list.Side, list.Frames)).IsEqualTo(("small-land/land", 512, 2));
		await Assert.That(list.Types).IsEquivalentTo(["grass"]).Because("the set has nothing to draw a swamp as");
		await Assert.That(list.Pictures.Select(picture => (picture.X, picture.Y)).ToHashSet().IsSupersetOf([(0, -1), (1, -1), (2, -1), (0, -3), (2, -3)])).IsTrue();
		await Assert.That(list.Pictures.Any(picture => picture.X is -2 or 3 || picture.Y is -4 or 1)).IsFalse();
	}

	[Test]
	public async Task APictureIsServedByItsAddress()
	{
		var scene = await SceneAsync();
		var picture = (await ListAsync(scene, scene.Viewer)).Pictures[0];

		var bytes = (await scene.Pictures.PictureAsync(Name(picture), default)).Expect<byte[]>();

		var sheet = new TilePictureCodec().Read(bytes).Expect<TilePicture>();
		await Assert.That((sheet.Width, sheet.Height)).IsEqualTo((1024, 512)).Because("two frames stand side by side");
		await Assert.That(await scene.Pictures.PictureAsync(new string('0', 64), default) is NotFound).IsTrue();
		await Assert.That(await scene.Pictures.PictureAsync("../key", default) is NotFound).IsTrue();
	}

	[Test]
	public async Task ViewersShareWhatTheyBothSeeAndNothingElse()
	{
		var scene = await SceneAsync();

		var viewer = (await ListAsync(scene, scene.Viewer)).Pictures.ToDictionary(picture => (picture.X, picture.Y), picture => picture.Address);
		var told = await ListAsync(scene, scene.Builder);

		// Place (60, 60) falls in picture (1, -2).
		await Assert.That(told.Types).Contains("village");
		foreach (var picture in told.Pictures)
		{
			if ((picture.X, picture.Y) == (0, -1)) await Assert.That(picture.Address).IsEqualTo(viewer[(0, -1)]);
			if ((picture.X, picture.Y) == (1, -2)) await Assert.That(picture.Address).IsNotEqualTo(viewer[(1, -2)]);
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
		await Assert.That(apart.Pictures.Single(picture => (picture.X, picture.Y) == (1, -2)).Address)
			.IsNotEqualTo(together.Pictures.Single(picture => (picture.X, picture.Y) == (1, -2)).Address);
	}

	private static string Name(MapPictureDto picture) => Path.GetFileNameWithoutExtension(picture.Address);
}
