using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>The installed tile sets and their pictures (<see cref="Library.ITileSetStore"/>).</summary>
public class TileSetStoreTests
{
	private readonly string _path = Path.Join(Path.GetTempPath(), "tile-sets-" + Guid.NewGuid().ToString("N"));
	private LightningDatabase _db = null!;

	[Before(Test)]
	public async Task SetUp()
	{
		_db = new(NullLogger<LightningDatabase>.Instance, new LightningStoreOptions { Path = _path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);
		await _db.Migrate();
	}

	[After(Test)]
	public async Task TearDown()
	{
		await _db.DisposeAsync();
		await FixtureDirectoryCleanup.DeleteAsync(_path);
	}

	private static StoredTileSet Set(string package, string id, params string[] pictures) => new(package, id, $"{package} {id}", "1.34", $$"""{"id":"{{id}}"}""",
		[.. pictures.Select(picture => new StoredTilePicture($"t/{picture}.png", picture))]);

	private static Dictionary<string, byte[]> Bytes(params string[] pictures) => pictures.ToDictionary(picture => picture, picture => new[] { (byte)picture[0] });

	private async Task<string> KeysAsync() => string.Join(' ', (await _db.GetTileSetsAsync()).Select(set => set.Key));

	private string Kept() => string.Join(' ', _db.Store.Read(tx => tx.Range(Tables.TilePicture, []).Select(row => Keys.ReadStr(row.Key)).ToArray()));

	[Test]
	public async Task ASetComesBackAsItWasStored()
	{
		var set = Set("land", "north", "a", "b") with { Credits = new(["Ada", "Grace"], "CC0-1.0", "https://example.com") };

		await _db.ReplaceTileSetsAsync("land", [set, Set("land", "south")], Bytes("a", "b"));
		var stored = await _db.GetTileSetsAsync();

		await Assert.That((stored[0].Package, stored[0].Id, stored[0].Name, stored[0].Format, stored[0].Source)).IsEqualTo((set.Package, set.Id, set.Name, set.Format, set.Source));
		await Assert.That(stored[0].Pictures).IsEquivalentTo(set.Pictures);
		await Assert.That((string.Join(',', stored[0].Credits!.Authors), stored[0].Credits!.License, stored[0].Credits!.Homepage)).IsEqualTo(("Ada,Grace", "CC0-1.0", "https://example.com"));
		await Assert.That(stored[1].Credits).IsNull();
		var pictures = await _db.GetTilePicturesAsync(["b", "missing"]);
		await Assert.That(pictures.Keys).IsEquivalentTo(["b"]);
		await Assert.That(pictures["b"]).IsEquivalentTo(new[] { (byte)'b' });
	}

	[Test]
	public async Task AnUpgradedSetKeepsItsPlaceAndANewOneGoesLast()
	{
		await _db.ReplaceTileSetsAsync("land", [Set("land", "z"), Set("land", "a")], Bytes());
		await _db.ReplaceTileSetsAsync("land-two", [Set("land-two", "m")], Bytes());

		await _db.ReplaceTileSetsAsync("land", [Set("land", "b"), Set("land", "a")], Bytes());

		await Assert.That(await KeysAsync()).IsEqualTo("land/a land-two/m land/b");
	}

	[Test]
	public async Task APictureGoesWithTheLastSetThatNamesIt()
	{
		await _db.ReplaceTileSetsAsync("land", [Set("land", "one", "a", "b"), Set("land", "two", "b", "c")], Bytes("a", "b", "c"));
		await _db.ReplaceTileSetsAsync("sea", [Set("sea", "one", "c")], Bytes("c"));

		await _db.ReplaceTileSetsAsync("land", [Set("land", "two", "b", "d")], Bytes("b", "d"));
		await Assert.That(Kept()).IsEqualTo("b c d");

		await _db.ReplaceTileSetsAsync("land", [], Bytes());
		await Assert.That((await KeysAsync(), Kept())).IsEqualTo(("sea/one", "c"));
	}

	[Test]
	public async Task NothingIsWrittenWhenAPictureIsMissing()
	{
		await _db.ReplaceTileSetsAsync("land", [Set("land", "one", "a")], Bytes("a"));

		await Assert.ThrowsAsync<ArgumentException>(async () => await _db.ReplaceTileSetsAsync("land", [Set("land", "two", "b")], Bytes()));

		await Assert.That((await KeysAsync(), Kept())).IsEqualTo(("land/one", "a"));
	}

	[Test]
	public async Task TheDocumentOfADevelopmentBuildIsRemoved()
	{
		var document = Keys.Str("TileMapsData");
		await _db.SetExpandedServerData("TileMapsData", new { Sets = Array.Empty<string>() });
		await _db.Store.WriteAsync(tx => tx.Delete(Tables.Meta, Keys.Str($"mig:{LightningDatabase.TileSetMigrationId}")));

		await _db.Migrate();

		await Assert.That(_db.Store.Read(tx => tx.TryGet(Tables.ExpandedSrv, document, out _))).IsFalse();
	}
}
