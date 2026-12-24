using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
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
		var spec = (await LoadedAsync()).PackagedTileMaps.Single() with { Name = package };
		try
		{
			(await Tiles.ReplacePackageSetsAsync(package, [new() { Package = package, Set = spec }])).Expect<Success>();
			var first = (await Tiles.FindAsync($"{package}/land")).Expect<TileSet>();

			await Assert.That((await Tiles.FindAsync($"{package}/land")).Expect<TileSet>()).IsSameReferenceAs(first);

			var fewer = spec with { Palettes = [] };
			(await Tiles.ReplacePackageSetsAsync(package, [new() { Package = package, Set = fewer }])).Expect<Success>();
			await Assert.That((await Tiles.FindAsync($"{package}/land")).Expect<TileSet>().Version).IsNotEqualTo(first.Version);
		}
		finally
		{
			await Tiles.ReplacePackageSetsAsync(package, []);
		}

		await Assert.That(await Tiles.FindAsync($"{package}/land") is NotFound).IsTrue();
	}
}
