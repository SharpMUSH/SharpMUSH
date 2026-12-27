using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using static SharpMUSH.Tests.Packages.TileMapFixture;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A tile set is decoded and made ready to draw with once, not for every picture, and again when its package changes it.
/// Runs against the game's own store, whose reads each make a new object unless they are cached.
/// </summary>
public class TileMapStoreTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private TileMapService Tiles => WebAppFactoryArg.Services.GetRequiredService<TileMapService>();

	[Test]
	public async Task ASetIsMadeReadyOnceUntilItsPackageChangesIt()
	{
		var package = TestIsolationHelpers.GenerateUniqueName("tiles").ToLowerInvariant();
		var spec = (await LoadedAsync(Manifest(sets: Set("land", package)))).PackagedTileMaps.Single();
		try
		{
			(await Tiles.ReplacePackageSetsAsync(package, [spec])).Expect<Success>();
			var first = (await Tiles.FindAsync($"{package}/land")).Expect<TileSet>();

			await Assert.That((await Tiles.FindAsync($"{package}/land")).Expect<TileSet>()).IsSameReferenceAs(first);

			var fewer = (await LoadedAsync(Manifest(sets: Set("land", package).Replace("name: Autumn", "name: Fall")))).PackagedTileMaps.Single();
			(await Tiles.ReplacePackageSetsAsync(package, [fewer])).Expect<Success>();
			await Assert.That((await Tiles.FindAsync($"{package}/land")).Expect<TileSet>().Version).IsNotEqualTo(first.Version);
		}
		finally
		{
			await Tiles.ReplacePackageSetsAsync(package, []);
		}

		await Assert.That(await Tiles.FindAsync($"{package}/land") is NotFound).IsTrue();
	}

	private const string Tomorrow = """
		  weather: { picture: t/hail.png, odds: [1, 2, "03"], missing: t/not-there.png }
		""";

	[Test]
	public async Task SettingsThisServerDoesNotKnowAreKeptWithTheirPictures()
	{
		var store = new TileMapPackageTests.TileSetsInMemory();
		var tiles = TileMapPackageTests.TileMapsInMemory(store: store);
		var pictures = Pictures();
		pictures["t/hail.png"] = Png(4, 4, (_, _) => Rock);
		var yaml = Manifest(sets: Set("land", "Land") + "\n  " + Tomorrow);

		var parsed = Parse(yaml).Expect<ParsedPackageManifest>();
		var set = (await LoadedAsync(yaml, pictures)).PackagedTileMaps.Single();
		(await tiles.ReplacePackageSetsAsync("small-land", [set])).Expect<Success>();
		var stored = store.Sets.Single();

		await Assert.That(parsed.Warnings.Single().Message).IsEqualTo("Unknown key 'weather' is ignored.");
		await Assert.That(JsonNode.Parse(stored.Source)!["weather"]!.ToJsonString()).IsEqualTo("""{"picture":"t/hail.png","odds":["1","2","03"],"missing":"t/not-there.png"}""");
		await Assert.That(store.Pictures[stored.Pictures.Single(picture => picture.File == "t/hail.png").Hash]).IsEquivalentTo(pictures["t/hail.png"]);
		await Assert.That(stored.Pictures.Any(picture => picture.File == "t/not-there.png")).IsFalse();
		await Assert.That(await tiles.FindAsync("small-land/land") is TileSet).IsTrue();
	}

	[Test]
	public async Task AStoredSetReadsAsItsManifestDid()
	{
		foreach (var sets in new[] { Set("land", "Land"), LitSet, RoomsSet(), RoomsSet(indoors: true), SmoothSet })
		{
			var set = Parse(Manifest(sets: sets)).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single();

			var again = PackageManifestService.ReadTileMap(set.Source).Expect<PackageTileMapSpec>();

			await Assert.That(JsonSerializer.Serialize(again)).IsEqualTo(JsonSerializer.Serialize(set));
		}
	}

	[Test]
	public async Task ASetThisServerCannotReadIsLeftOutAndKeepsItsPlace()
	{
		var store = new TileMapPackageTests.TileSetsInMemory();
		var tiles = TileMapPackageTests.TileMapsInMemory(store: store);
		var set = (await LoadedAsync()).PackagedTileMaps.Single();
		await tiles.ReplacePackageSetsAsync("newer", [set with { Name = "Newer", Source = set.Source.Replace("\"overworld\"", "\"cosmic\"") }]);
		await tiles.ReplacePackageSetsAsync("small-land", [set]);

		await Assert.That((await tiles.ListAsync()).Sets.Select(listed => listed.Key).ToArray()).IsEquivalentTo(["small-land/land"]);
		await Assert.That(await tiles.FindAsync("newer/land") is NotFound).IsTrue();
		await Assert.That((await tiles.LenderAsync("small-land/land"))!.Value.Page).IsEqualTo(2);
		await Assert.That(await tiles.ReplacePackageSetsAsync("other", [set with { Name = "Newer" }]) is Error<string>).IsTrue().Because("its name is still taken");
	}
}
