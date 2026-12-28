using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Tests.WorldPlugin;

/// <summary>Heights, pictures, grounds and decoration painted on the places of a map, apart from their terrain.</summary>
public class WorldDetailStoreTests
{
	private const string Wreck = "tiles-scifi/frontier/wreck";
	private string _path = null!;
	private LightningDatabase _db = null!;
	private WorldStore _store = null!;
	private static readonly DBRef Map = new(4600, 1000);
	private static readonly WorldLand Umbra = new(Map, "umbra");

	[Before(Test)]
	public async Task Open()
	{
		_path = Path.Join(Path.GetTempPath(), "sharpmush-world-details-" + Guid.NewGuid().ToString("N"));
		_db = new LightningDatabase(NullLogger<LightningDatabase>.Instance,
			new LightningStoreOptions { Path = _path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);
		await _db.Migrate();
		_store = new WorldStore(_db);
	}

	[After(Test)]
	public async Task Close()
	{
		await _db.DisposeAsync();
		try
		{
			if (Directory.Exists(_path)) Directory.Delete(_path, recursive: true);
		}
		catch (IOException)
		{
			// Best-effort: a lingering mdb.lck can outlive the writer join.
		}
	}

	private WorldDetail Detail(WorldLand land, int x, int y, int z = 0) => _store.Window(land, z, x, y, x, y)!.Details.GetValueOrDefault((x, y));

	private Task Data(WorldLand land, int x, int y, string? data) => _store.ChangePlaceAsync(land, x, y, 0, place => place with { Data = data }).AsTask();

	[Test]
	public async Task EachKindIsPaintedOnItsOwnAndTheTerrainStays()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Map, 0, -40, -40, 40, 40, "grass");
		await Assert.That(await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(-33, -33, "4"), (0, 0, "-2"), (31, 32, "4")])).IsEqualTo(3);
		await _store.PaintDetailAsync(Map, 0, MapDetail.Tile, [(0, 0, $"{Wreck}*2")]);
		await _store.PaintDetailAsync(Map, 0, MapDetail.Decor, [(0, 0, MapDetail.None)]);

		await Assert.That(Detail(Map, -33, -33)).IsEqualTo(new WorldDetail("4", null, null, null));
		await Assert.That(Detail(Map, 0, 0)).IsEqualTo(new WorldDetail("-2", $"{Wreck}*2", null, MapDetail.None));
		await Assert.That(Detail(Map, 31, 32).Level).IsEqualTo(4);
		await Assert.That(_store.Map(Map)!.Type(_store.Cell(Map, 0, 0, 0).Terrain)).IsEqualTo("grass");
		await Assert.That(_store.PaintedDetails(Map, 0, -40, -40, 40, 40).Count).IsEqualTo(3);
		await Assert.That(_store.Map(Map)!.Details![MapDetail.Height]).IsEquivalentTo(["4", "-2"]);

		await _store.PaintAsync(Map, 0, 0, 0, 0, 0, null);
		await Assert.That(Detail(Map, 0, 0).Height).IsEqualTo("-2").Because("the detail is kept for when the place is painted again");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, null)]);
		await Assert.That(Detail(Map, 0, 0)).IsEqualTo(new WorldDetail(null, $"{Wreck}*2", null, MapDetail.None));
	}

	[Test]
	public async Task WhatWasSetLastShowsWhetherPaintedOrInThePlacesData()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "3"), (1, 0, "3")]);
		await Data(Map, 0, 0, $$$"""{"render":{"height":7,"tile":"{{{Wreck}}}","tile_size":1.5,"icon":"x"},"lore":"old"}""");
		await Data(Map, 1, 0, """{"render":{"height":""}}""");
		await Assert.That(Detail(Map, 0, 0)).IsEqualTo(new WorldDetail("7", $"{Wreck}*1.5", null, null));
		await Assert.That(Detail(Map, 1, 0)).IsEqualTo(new WorldDetail(MapDetail.None, null, null, null));

		await _store.PaintDetailAsync(Map, 0, MapDetail.Tile, [(0, 0, null)]);
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "5"), (1, 0, "6")]);
		await Assert.That((Detail(Map, 0, 0), Detail(Map, 1, 0).Level)).IsEqualTo((new WorldDetail("5", null, null, null), 6));
		await Assert.That(_store.Place(Map, 0, 0, 0)!.Data).IsEqualTo("""{"render":{"icon":"x"},"lore":"old"}""");
		await Assert.That(_store.Place(Map, 1, 0, 0)).IsNull();
	}

	[Test]
	public async Task ARealitySetsDetailsOverTheOrdinaryOnes()
	{
		await _store.CreateAsync(Map, "hex");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "3"), (1, 0, "3")]);
		await Data(Map, 1, 0, """{"render":{"height":9}}""");
		await Assert.That(await _store.PaintDetailAsync(Umbra, 0, MapDetail.Height, [(0, 0, null)])).IsEqualTo(1);
		await Assert.That(_store.Map(Map)!.Realities).IsNull().Because("removing nothing gives the reality no land of its own");

		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Height, [(0, 0, MapDetail.None), (1, 0, "1")]);
		await Assert.That((Detail(Umbra, 0, 0).Level, Detail(Umbra, 1, 0).Level)).IsEqualTo((null, 1));
		await Assert.That((Detail(Map, 0, 0).Level, Detail(Map, 1, 0).Level)).IsEqualTo((3, 9));
		await Assert.That(_store.PaintedDetails(Umbra, 0, 0, 0, 5, 5)[(0, 0)].Height).IsEqualTo(MapDetail.None);

		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Height, [(0, 0, null), (1, 0, null)]);
		await Assert.That((Detail(Umbra, 0, 0).Level, Detail(Umbra, 1, 0).Level)).IsEqualTo((3, 9));
	}

	[Test]
	[Arguments("""{"render":{"tile_size":3}}""", "3", $"{Wreck}*3")]
	[Arguments("""{"render":{"tile_size":null}}""", "3", Wreck)]
	[Arguments("""{"render":{"tile":"tiles-scifi/frontier/dome"}}""", "3", "tiles-scifi/frontier/dome*2")]
	[Arguments("""{"render":{"tile":null,"height":null}}""", null, null)]
	[Arguments("""{"render":null}""", null, null)]
	[Arguments("""{"render":{"icon":"x"}}""", "3", $"{Wreck}*2")]
	public async Task TheDataOfARealityIsMergedIntoTheOrdinaryDataBeforeItIsDrawn(string data, string? height, string? tile)
	{
		await _store.CreateAsync(Map, "square");
		await Data(Map, 0, 0, $$$"""{"render":{"height":3,"tile":"{{{Wreck}}}","tile_size":2}}""");
		await Data(Umbra, 0, 0, data);
		await Assert.That((Detail(Umbra, 0, 0).Shown(MapDetail.Height), Detail(Umbra, 0, 0).Shown(MapDetail.Tile))).IsEqualTo((height, tile));
		await Assert.That(Detail(Map, 0, 0)).IsEqualTo(new WorldDetail("3", $"{Wreck}*2", null, null));
	}

	[Test]
	public async Task ARealityChangesWhatIsPaintedInTheOrdinaryWorldFromItsData()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Tile, [(0, 0, Wreck)]);
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "3")]);
		await Data(Umbra, 0, 0, """{"render":{"tile_size":3,"height":null}}""");
		await Assert.That((Detail(Umbra, 0, 0).Tile, Detail(Umbra, 0, 0).Level)).IsEqualTo(($"{Wreck}*3", null));

		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Height, [(0, 0, "5")]);
		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Tile, [(0, 0, null)]);
		await Assert.That((Detail(Umbra, 0, 0).Tile, Detail(Umbra, 0, 0).Level)).IsEqualTo((Wreck, 5));
	}

	[Test]
	public async Task PaintingBackWhatWasReadGivesARealityTheSameLook()
	{
		await _store.CreateAsync(Map, "square");
		await Data(Map, 0, 0, """{"render":{"tile_size":2}}""");
		await Data(Umbra, 0, 0, $$$"""{"render":{"tile":"{{{Wreck}}}"}}""");

		await Assert.That(Detail(Umbra, 0, 0).Tile).IsEqualTo($"{Wreck}*2");
		var before = _store.PaintedDetails(Umbra, 0, 0, 0, 0, 0)[(0, 0)].Tile;

		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Tile, [(0, 0, MapDetail.None)]);
		await Assert.That(Detail(Umbra, 0, 0).Shown(MapDetail.Tile)).IsNull();
		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Tile, [(0, 0, before)]);
		await Assert.That(Detail(Umbra, 0, 0).Tile).IsEqualTo($"{Wreck}*2");
	}

	[Test]
	public async Task NoPictureStaysNoPictureWithASize()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Tile, [(0, 0, Wreck)]);
		await Data(Map, 0, 0, """{"render":{"tile":"None","tile_size":2}}""");
		await Assert.That(_store.PaintedDetails(Map, 0, 0, 0, 0, 0)[(0, 0)].Tile).IsEqualTo(MapDetail.None);
	}

	[Test]
	public async Task DetailsOfAHiddenPlaceAreLeftOutWhenAskedFor()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "3"), (1, 0, "4")]);
		await Data(Map, 0, 0, """{"render":{"hidden":true}}""");
		await Assert.That(_store.PaintedDetails(Map, 0, 0, 0, 1, 0, hidden: false).Keys).IsEquivalentTo([(1, 0)]);
		await Assert.That(_store.PaintedDetails(Map, 0, 0, 0, 1, 0).Count).IsEqualTo(2);
	}

	[Test]
	public async Task DetailsMoveWithThePlacesOfAGraphMapAndGoWithTheMap()
	{
		await _store.CreateAsync(Map, "graph");
		await _store.PaintAsync(Map, 0, 0, 0, 1, 0, "grass");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [(0, 0, "3"), (1, 0, "8")]);
		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Ground, [(1, 0, "sand")]);
		await _store.PaintDetailAsync(Map, 0, MapDetail.Decor, [(5, 5, MapDetail.None)]);

		await Assert.That((await _store.MoveAsync(Map, [new(0, 0, 0)], (5, 5, 0))).Result).IsEqualTo(WorldMoving.Kept);
		await Assert.That((await _store.MoveAsync(Map, [new(0, 0, 0), new(1, 0, 0)], (1, 0, 0))).Result).IsEqualTo(WorldMoving.Moved);
		await Assert.That((Detail(Map, 0, 0).Level, Detail(Map, 1, 0).Level, Detail(Map, 2, 0).Level, Detail(Umbra, 2, 0).Ground)).IsEqualTo((null, 3, 8, "sand"));

		await _store.DeleteAsync(Map.Number);
		await _store.CreateAsync(Map, "graph");
		await _store.PaintDetailAsync(Umbra, 0, MapDetail.Decor, [(9, 9, MapDetail.All)]);
		await Assert.That((_store.PaintedDetails(Map, 0, -9, -9, 9, 9).Count, _store.PaintedDetails(Umbra, 0, -9, -9, 8, 8).Count)).IsEqualTo((0, 0));
	}

	[Test]
	public async Task ALargeAreaIsPaintedAtOnce()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintDetailAsync(Map, 0, MapDetail.Height, [.. Enumerable.Range(0, 512 * 512).Select(at => (at % 512, at / 512, (string?)$"{at % 100}"))]);
		await Assert.That((Detail(Map, 511, 511).Level, Detail(Map, 0, 1).Level)).IsEqualTo((43, 12));
	}
}
