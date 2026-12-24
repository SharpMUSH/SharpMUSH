using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Tests.WorldPlugin;

/// <summary>What is painted, walled, named and joined for one reality of a map, over its ordinary land.</summary>
public class WorldRealityStoreTests
{
	private string _path = null!;
	private LightningDatabase _db = null!;
	private WorldStore _store = null!;
	private static readonly DBRef Map = new(4400, 1000);
	private static readonly WorldLand Umbra = new(Map, "umbra");
	private static readonly WorldLand Dream = new(Map, "dream");

	[Before(Test)]
	public async Task Open()
	{
		_path = Path.Join(Path.GetTempPath(), "sharpmush-world-realities-" + Guid.NewGuid().ToString("N"));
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

	private string? Type(WorldLand land, int x, int y, int z = 0) => _store.Map(land)!.Type(_store.Cell(land, x, y, z).Terrain);

	[Test]
	public async Task APlacePaintedForARealityIsOrdinaryLandEverywhereElse()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Map, 0, 0, 0, 3, 3, "forest");
		await _store.PaintAsync(Umbra, 0, 1, 1, 1, 1, "mire");
		await _store.PaintAsync(Umbra, 2, 40, 40, 40, 40, "spire");

		await Assert.That((Type(Umbra, 1, 1), Type(Umbra, 2, 2), Type(Umbra, 40, 40, 2))).IsEqualTo(("mire", "forest", "spire"));
		await Assert.That((Type(Map, 1, 1), Type(Map, 40, 40, 2))).IsEqualTo(("forest", null));
		await Assert.That((Type(Dream, 1, 1), Type(Dream, 40, 40, 2))).IsEqualTo(("forest", null)).Because("nothing was painted for it");

		var ordinary = _store.Map(Map)!;
		var umbra = _store.Map(Umbra)!;
		await Assert.That((ordinary.Right, ordinary.Top, umbra.Left, umbra.Right, umbra.Top)).IsEqualTo((3, 3, 0, 40, 40));
		await Assert.That(ordinary.Levels).IsEquivalentTo([0]);
		await Assert.That(umbra.Levels).IsEquivalentTo([0, 2]);
		await Assert.That(_store.Window(Umbra, 0, 0, 0, 3, 3)!.Cells.Count).IsEqualTo(16);

		await _store.PaintAsync(Umbra, 0, 1, 1, 1, 1, null);
		await Assert.That(Type(Umbra, 1, 1)).IsEqualTo("forest").Because("the ordinary land shows once the reality's own is erased");
		await _store.PaintAsync(Map, 0, 0, 0, 3, 3, null);
		await Assert.That(Type(Umbra, 40, 40, 2)).IsEqualTo("spire").Because("erasing the ordinary land leaves what a reality has");
	}

	[Test]
	public async Task ASideIsWalledOpenedOrPutBackForOneReality()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Map, 0, 0, 0, 3, 3, "forest");
		await _store.SetEdgeAsync(Map, 1, 1, 0, WorldSide.North, WorldEdge.Wall, "A stone wall.");
		await _store.SetEdgeAsync(Umbra, 1, 1, 0, WorldSide.North, WorldEdge.Open, null);
		await _store.SetEdgeAsync(Umbra, 2, 2, 0, WorldSide.West, WorldEdge.OneWayOut, "A ward.");

		await Assert.That(_store.Edge(Map, 1, 1, 0, WorldSide.North)).IsEqualTo((WorldEdge.Wall, (string?)"A stone wall.", null));
		await Assert.That(_store.Edge(Umbra, 1, 2, 0, WorldSide.South)).IsEqualTo((WorldEdge.Open, null, null)).Because("both places see one side");
		await Assert.That(_store.Edge(Umbra, 1, 2, 0, WorldSide.East)).IsEqualTo((WorldEdge.OneWayIn, (string?)"A ward.", null));
		await Assert.That(_store.Edge(Map, 1, 2, 0, WorldSide.East).Edge).IsEqualTo(WorldEdge.Open);
		await Assert.That(_store.Edge(Dream, 1, 1, 0, WorldSide.North).Edge).IsEqualTo(WorldEdge.Wall);

		await _store.SetEdgeAsync(Umbra, 1, 1, 0, WorldSide.North, null, null);
		await Assert.That(_store.Edge(Umbra, 1, 1, 0, WorldSide.North)).IsEqualTo((WorldEdge.Wall, (string?)"A stone wall.", null));
		await _store.PaintAsync(Umbra, 0, 2, 2, 2, 2, "mire");
		await Assert.That(_store.Edge(Umbra, 2, 2, 0, WorldSide.West).Edge).IsEqualTo(WorldEdge.OneWayOut).Because("painting leaves the sides");
	}

	[Test]
	public async Task ANameAndDataSetForARealityLieOverTheOrdinaryOnes()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Map, 0, 0, 0, 3, 3, "forest");
		await _store.ChangePlaceAsync(Map, 1, 1, 0, place => place with { Name = "Old Oak", Data = """{"render":{"icon":"T"},"info":{"Danger":"Low"}}""" });
		await _store.ChangePlaceAsync(Umbra, 1, 1, 0, place => place with { Data = """{"info":{"Danger":"High","Spirit":"Oak"}}""" });

		var umbra = _store.Place(Umbra, 1, 1, 0)!;
		await Assert.That(umbra.Name).IsEqualTo("Old Oak");
		await Assert.That(umbra.Data).IsEqualTo("""{"render":{"icon":"T"},"info":{"Danger":"High","Spirit":"Oak"}}""");
		await Assert.That(_store.Window(Umbra, 0, 0, 0, 3, 3)!.Places[(1, 1)].Data).IsEqualTo(umbra.Data).Because("a window reads what a place does");
		await Assert.That(_store.Place(Map, 1, 1, 0)!.Data).IsEqualTo("""{"render":{"icon":"T"},"info":{"Danger":"Low"}}""");
		await Assert.That(_store.Place(Dream, 1, 1, 0)!.Name).IsEqualTo("Old Oak");
	}

	[Test]
	public async Task AWayMayBeAddedOrChangedForOneReality()
	{
		await _store.CreateAsync(Map, "graph");
		await _store.PaintAsync(Map, 0, 0, 0, 2, 0, "town");
		await _store.LinkAsync(Map, (0, 0, 0), (1, 0, 0), "road", "back");
		await _store.LinkAsync(Umbra, (0, 0, 0), (2, 0, 0), "moon bridge", null);
		await _store.ChangeLinkAsync(Umbra, 0, 0, 0, "road", way => way with { Edge = WorldEdge.Wall, Reason = "It is not here." });

		await Assert.That(_store.Links(Map, 0, 0, 0).Select(way => (way.Way, way.Edge))).IsEquivalentTo([("road", WorldEdge.Open)]);
		await Assert.That(_store.Links(Umbra, 0, 0, 0).Select(way => (way.Way, way.Edge))).IsEquivalentTo([("road", WorldEdge.Wall), ("moon_bridge", WorldEdge.Open)]);
		await Assert.That(_store.Links(Dream, 0, 0, 0).Count).IsEqualTo(1);

		await Assert.That(await _store.ChangeLinkAsync(Umbra, 0, 0, 0, "road", _ => null)).IsTrue();
		await Assert.That(_store.Link(Umbra, 0, 0, 0, "road")!.Edge).IsEqualTo(WorldEdge.Open).Because("the ordinary way shows again");
		await Assert.That(await _store.ChangeLinkAsync(Umbra, 0, 0, 0, "road", _ => null)).IsFalse().Because("the ordinary way is not the reality's to remove");
	}

	[Test]
	public async Task AFreedMapTakesItsRealitiesWithIt()
	{
		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Umbra, 0, 0, 0, 0, 0, "mire");
		await _store.SetEdgeAsync(Umbra, 0, 0, 0, WorldSide.North, WorldEdge.Wall, "Fog.");
		await _store.DeleteAsync(Map.Number);

		await _store.CreateAsync(Map, "square");
		await _store.PaintAsync(Dream, 0, 5, 5, 5, 5, "cloud");
		await Assert.That((Type(Umbra, 0, 0), Type(Dream, 0, 0))).IsEqualTo((null, null)).Because("a new map's first reality has the old one's number");
		await Assert.That(_store.Edge(Dream, 0, 0, 0, WorldSide.North).Edge).IsEqualTo(WorldEdge.Open);
	}

	[Test]
	public async Task ALegendsBranchComesFirstAndNoneTakesTheOrdinaryAway()
	{
		var values = new Dictionary<string, string>
		{
			["MAP`LEGEND`RIVER`CLOSED"] = "The river is too deep.",
			["MAP`LEGEND`RIVER`LABEL"] = "River",
			["MAP`REALITY`UMBRA`LEGEND`RIVER`CLOSED"] = "None",
			["MAP`REALITY`UMBRA`LEGEND`RIVER`TONE"] = "PURPLE",
		};
		ValueTask<string?> Read(string name) => ValueTask.FromResult(values.GetValueOrDefault(name));

		await Assert.That(await new WorldLegend(Read, "umbra").TerrainAsync("river")).IsEqualTo(new WorldTerrain("river", "River", "purple", null, null));
		await Assert.That(await new WorldLegend(Read).TerrainAsync("river")).IsEqualTo(new WorldTerrain("river", "River", null, null, "The river is too deep."));
	}
}
