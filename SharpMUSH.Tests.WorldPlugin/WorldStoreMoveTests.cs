using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Tests.WorldPlugin;

/// <summary>Moving the places of a graph map with all that is kept about them, which either all move or stay.</summary>
public class WorldStoreMoveTests
{
	private string _path = null!;
	private LightningDatabase _db = null!;
	private WorldStore _store = null!;
	private static readonly DBRef Map = new(4500, 1000);
	private static readonly DBRef Inn = new(4501, 2000);
	private static readonly WorldLand Umbra = new(Map, "umbra");

	/// <summary>Three places: a camp at 0,0 joined both ways to a ford at 2,0, which has a way up to a tower at 2,0,1.</summary>
	[Before(Test)]
	public async Task Open()
	{
		_path = Path.Join(Path.GetTempPath(), "sharpmush-world-moves-" + Guid.NewGuid().ToString("N"));
		_db = new LightningDatabase(NullLogger<LightningDatabase>.Instance,
			new LightningStoreOptions { Path = _path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);
		await _db.Migrate();
		_store = new WorldStore(_db);
		await _store.CreateAsync(Map, "graph");
		await _store.PaintAsync(Map, 0, 0, 0, 0, 0, "grass");
		await _store.PaintAsync(Map, 0, 2, 0, 2, 0, "water");
		await _store.PaintAsync(Map, 1, 2, 0, 2, 0, "stone");
		await _store.LinkAsync(Map, (0, 0, 0), (2, 0, 0), "East;e", "West;w");
		await _store.LinkAsync(Map, (2, 0, 0), (2, 0, 1), "Up;u", null);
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

	private string Ways(WorldLand land, int x, int y, int z = 0) =>
		string.Join(' ', _store.Links(land, x, y, z).Select(link => $"{link.Way}:{link.X},{link.Y},{link.Z}"));

	[Test]
	public async Task APlaceMovesWithItsNameItsWaysAndTheRoomOnIt()
	{
		await _store.ChangePlaceAsync(Map, 2, 0, 0, place => place with { Name = "Ford" });
		await _store.ChangeLinkAsync(Map, 0, 0, 0, "east", link => link with { Edge = WorldEdge.Lock, Key = "#1", Reason = "High water." });
		await _store.PlaceRoomAsync(Map, 2, 0, 0, Inn);

		var moved = await _store.MoveAsync(Map, [new(2, 0, 0)], (38, -5, 0));

		await Assert.That(moved.Result).IsEqualTo(WorldMoving.Moved);
		await Assert.That(moved.Rooms).IsEquivalentTo([(Inn, new WorldPosition(2, 0, 0), new WorldPosition(40, -5, 0))]);
		await Assert.That(Type(Map, 2, 0)).IsNull();
		await Assert.That(Type(Map, 40, -5)).IsEqualTo("water");
		await Assert.That(_store.Place(Map, 2, 0, 0)).IsNull();
		await Assert.That(_store.Place(Map, 40, -5, 0)!.Name).IsEqualTo("Ford");
		await Assert.That(Ways(Map, 0, 0)).IsEqualTo("east:40,-5,0");
		await Assert.That(Ways(Map, 40, -5)).IsEqualTo("up:2,0,1 west:0,0,0");
		await Assert.That(Ways(Map, 2, 0)).IsEmpty();
		var east = _store.Link(Map, 0, 0, 0, "e")!;
		await Assert.That((east.Edge, east.Key, east.Reason)).IsEqualTo((WorldEdge.Lock, "#1", "High water."));
		await Assert.That(_store.StandingAt(Map, 40, -5, 0)).IsEqualTo(Inn);
		await Assert.That(_store.StandingAt(Map, 2, 0, 0)).IsNull();
		await Assert.That(_store.Room(Inn)!.Permanent).IsTrue();
		var record = _store.Map(Map)!;
		await Assert.That((record.Left, record.Bottom, record.Right, record.Top)).IsEqualTo((0, -5, 40, 0));
	}

	[Test]
	public async Task PlacesThatMoveTogetherMayTakeEachOthersSpots()
	{
		var moved = await _store.MoveAsync(Map, [new(0, 0, 0), new(2, 0, 0)], (2, 0, 0));

		await Assert.That(moved.Result).IsEqualTo(WorldMoving.Moved);
		await Assert.That((Type(Map, 0, 0), Type(Map, 2, 0), Type(Map, 4, 0))).IsEqualTo(((string?)null, "grass", "water"));
		await Assert.That(Ways(Map, 2, 0)).IsEqualTo("east:4,0,0");
		await Assert.That(Ways(Map, 4, 0)).IsEqualTo("up:2,0,1 west:2,0,0");
	}

	[Test]
	public async Task WhatARealityHasOfItsOwnMovesToo()
	{
		await _store.PaintAsync(Umbra, 0, 0, 0, 0, 0, "ash");
		await _store.ChangePlaceAsync(Umbra, 0, 0, 0, place => place with { Name = "Pyre" });
		await _store.LinkAsync(Umbra, (2, 0, 0), (0, 0, 0), "Smoke", null);

		await _store.MoveAsync(Map, [new(0, 0, 0)], (0, 7, 1));

		await Assert.That(Type(Umbra, 0, 0)).IsNull();
		await Assert.That((Type(Map, 0, 7, 1), Type(Umbra, 0, 7, 1))).IsEqualTo(("grass", "ash"));
		await Assert.That(_store.Place(Umbra, 0, 7, 1)!.Name).IsEqualTo("Pyre");
		await Assert.That(Ways(Umbra, 2, 0)).IsEqualTo("smoke:0,7,1 up:2,0,1 west:0,7,1");
	}

	[Test]
	public async Task NothingMovesWhenOnePlaceCannot()
	{
		// The camp could go to 2,1, and the ford would go to where the map has something for one reality alone.
		await _store.PaintAsync(Umbra, 0, 4, 1, 4, 1, "ash");
		var taken = await _store.MoveAsync(Map, [new(0, 0, 0), new(2, 0, 0)], (2, 1, 0));
		await Assert.That((taken.Result, taken.At)).IsEqualTo((WorldMoving.Taken, new WorldPosition(4, 1, 0)));
		await _store.LinkAsync(Map, (0, 9, 0), (0, 0, 0), "Trail", null);
		var kept = await _store.MoveAsync(Map, [new(2, 0, 0)], (-2, 9, 0));
		await Assert.That((kept.Result, kept.At)).IsEqualTo((WorldMoving.Kept, new WorldPosition(0, 9, 0))).Because("nothing is painted there, but a way leads out of it");
		var nothing = await _store.MoveAsync(Map, [new(0, 0, 0), new(9, 9, 0)], (0, 3, 0));
		await Assert.That((nothing.Result, nothing.At)).IsEqualTo((WorldMoving.Nothing, new WorldPosition(9, 9, 0)));
		var far = await _store.MoveAsync(Map, [new(0, 0, 0)], (WorldGrid.Reach + 1, 0, 0));
		await Assert.That(far.Result).IsEqualTo(WorldMoving.TooFar);
		await Assert.That((await _store.MoveAsync(new DBRef(4599, 1), [new(0, 0, 0)], (1, 0, 0))).Result).IsEqualTo(WorldMoving.NotAMap);
		await Assert.That((Type(Map, 0, 0), Type(Map, 2, 0))).IsEqualTo(("grass", "water"));
		await Assert.That(Ways(Map, 0, 0)).IsEqualTo("east:2,0,0");

		var grid = new DBRef(4502, 1000);
		await _store.CreateAsync(grid, "square");
		await _store.PaintAsync(grid, 0, 0, 0, 0, 0, "grass");
		await Assert.That((await _store.MoveAsync(grid, [new(0, 0, 0)], (1, 0, 0))).Result).IsEqualTo(WorldMoving.NotAGraph);
	}
}
