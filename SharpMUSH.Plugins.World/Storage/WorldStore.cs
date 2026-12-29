using System.Text.Json;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

using SharpMUSH.Plugins.World.Common;

namespace SharpMUSH.Plugins.World.Storage;

/// <summary>A wall or a door to put on a side of a place.</summary>
/// <param name="Key">The lock key of a locked side.</param>
/// <param name="Secret">Whether a wall is a secret door.</param>
public readonly record struct WorldBuiltSide(WorldPosition At, WorldSide Side, WorldEdge Edge, string? Key, bool Secret);

/// <summary>A window of a stored map read at once: its record, its places' cells, and their records.</summary>
/// <param name="Cells">Every place with a terrain or an edge in the window, and the row below and column left of it.</param>
public sealed record WorldWindowRead(WorldMapRecord Map, IReadOnlyDictionary<(int X, int Y), WorldCell> Cells,
	IReadOnlyDictionary<(int X, int Y), WorldPlaceRecord> Places)
{
	/// <summary>The details of the window's places and of those beside it; empty when their records were not read.</summary>
	public IReadOnlyDictionary<(int X, int Y), WorldDetail> Details { get; init; } = new Dictionary<(int X, int Y), WorldDetail>();
}

/// <summary>
/// The World plugin's store, over the host-shared Lightning accessor. Three tables for the places:
/// <list type="table">
///   <item><term><c>world.map</c></term><description>map number → <see cref="WorldMapRecord"/> JSON.</description></item>
///   <item><term><c>world.tile</c></term><description><see cref="WorldGrid.TileKey"/> → 32 by 32 cells (<see cref="WorldGrid"/>).</description></item>
///   <item><term><c>world.place</c></term><description><see cref="WorldGrid.PlaceKey"/> → <see cref="WorldPlaceRecord"/> JSON.</description></item>
/// </list>
/// the same three for the places painted for one reality alone, in <c>WorldStore.Realities.cs</c>, two for the details painted on places, in <c>WorldStore.Details.cs</c>, four for the rooms standing on them, in <c>WorldStore.Rooms.cs</c>, and one for a graph map's ways, in
/// <c>WorldStore.Links.cs</c>.
/// Each change is one write job, which does its own reads through the transaction it is handed; tables are opened
/// once, here, never inside a job.
/// </summary>
public sealed partial class WorldStore : IFreedObjectCleanup, IWorldMaps
{
	private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

	/// <summary>The most places one paint may cover.</summary>
	public const int MaxPaint = 512 * 512;

	/// <summary>The most places whose side one change sets.</summary>
	public const long MaxSides = 4096;

	private readonly ILightningStorageAccessor _store;
	private readonly TableDef _maps;
	private readonly TableDef _tiles;
	private readonly TableDef _places;

	public WorldStore(ILightningStorageAccessor store)
	{
		_store = store;
		_maps = store.OpenTable("world.map", duplicates: false);
		_tiles = store.OpenTable("world.tile", duplicates: false);
		_places = store.OpenTable("world.place", duplicates: false);
		_rooms = store.OpenTable("world.room", duplicates: false);
		_standing = store.OpenTable("world.standing", duplicates: false);
		_releases = store.OpenTable("world.release", duplicates: false);
		_spares = store.OpenTable("world.spare", duplicates: false);
		_links = store.OpenTable("world.link", duplicates: false);
		_details = store.OpenTable("world.detail", duplicates: false);
		_realityDetails = store.OpenTable("world.reality.detail", duplicates: false);
		_realityTiles = store.OpenTable("world.reality.tile", duplicates: false);
		_realityPlaces = store.OpenTable("world.reality.place", duplicates: false);
		_realityLinks = store.OpenTable("world.reality.link", duplicates: false);
	}

	/// <summary>The record of <paramref name="map"/>, when it is a stored map; null otherwise.</summary>
	public WorldMapRecord? Map(DBRef map) => _store.Read(tx => MapIn(tx, map));

	private WorldMapRecord? MapIn(ITx tx, DBRef map) =>
		tx.TryGet(_maps, Keys.Dbref(map.Number), out var bytes)
		&& JsonSerializer.Deserialize<WorldMapRecord>(bytes, Json) is { } record
		&& (map.CreationMilliseconds is not { } created || record.Created == created)
			? record
			: null;

	/// <summary>
	/// Makes <paramref name="map"/> a stored map in <paramref name="space"/>. False when it already is one. A record
	/// left by an earlier object with the same number is dropped first.
	/// </summary>
	public ValueTask<bool> CreateAsync(DBRef map, string space) => _store.WriteAsync(tx =>
	{
		if (MapIn(tx, map) is not null) return false;
		DeleteIn(tx, map.Number);
		Put(tx, map.Number, new WorldMapRecord(space, map.CreationMilliseconds ?? 0, []));
		return true;
	});

	private void Put(ITx tx, long map, WorldMapRecord record) =>
		tx.Put(_maps, Keys.Dbref(map), JsonSerializer.SerializeToUtf8Bytes(record, Json));

	/// <summary>
	/// Paints every place from (x1, y1) to (x2, y2) on <paramref name="level"/> as <paramref name="type"/>, or erases
	/// their terrain when it is null, which in a reality lets the ordinary terrain show again. Edges stay. Answers how many places it covered, or null when
	/// <paramref name="map"/> is no stored map or the palette is full.
	/// </summary>
	public ValueTask<long?> PaintAsync(WorldLand map, int level, int x1, int y1, int x2, int y2, string? type) => _store.WriteAsync(tx =>
	{
		if (type is null && !KnownIn(tx, map)) return ((long)Math.Abs((long)x2 - x1) + 1) * ((long)Math.Abs((long)y2 - y1) + 1);
		if (StoreIn(tx, map) is not var (record, plane)) return (long?)null;
		var (left, right) = (Math.Min(x1, x2), Math.Max(x1, x2));
		var (bottom, top) = (Math.Min(y1, y2), Math.Max(y1, y2));
		ushort terrain = 0;
		if (type is not null)
		{
			var index = record.Palette.IndexOf(type);
			if (index < 0)
			{
				if (record.Palette.Count >= ushort.MaxValue) return null;
				record = record with { Palette = [.. record.Palette, type] };
				index = record.Palette.Count - 1;
			}
			terrain = (ushort)(index + 1);
		}

		var (fromTileX, _) = WorldGrid.Split(left);
		var (toTileX, _) = WorldGrid.Split(right);
		var (fromTileY, _) = WorldGrid.Split(bottom);
		var (toTileY, _) = WorldGrid.Split(top);
		for (var tileX = fromTileX; tileX <= toTileX; tileX++)
		{
			for (var tileY = fromTileY; tileY <= toTileY; tileY++)
			{
				var key = WorldGrid.TileKey(plane.Key, level, tileX, tileY);
				var tile = tx.TryGet(plane.Tiles, key, out var stored) ? stored : new byte[WorldGrid.TileBytes];
				for (var column = 0; column < WorldGrid.TileSide; column++)
				{
					var x = tileX * WorldGrid.TileSide + column;
					if (x < left || x > right) continue;
					for (var row = 0; row < WorldGrid.TileSide; row++)
					{
						var y = tileY * WorldGrid.TileSide + row;
						if (y >= bottom && y <= top) WorldGrid.SetTerrain(tile, column, row, terrain);
					}
				}
				PutTile(tx, plane, key, tile);
			}
		}

		var reach = type is null ? ReachIn(tx, plane) : WorldReach.Of(record, map.Reality).With(new WorldReach(left, bottom, right, top, [level]));
		Put(tx, map.Map.Number, WorldReach.Set(record, map.Reality, reach));
		return ((long)right - left + 1) * ((long)top - bottom + 1);
	});

	/// <summary>
	/// Paints <paramref name="places"/> on a level, each with its own terrain type, in one write. A null type erases the place. Returns the number
	/// of places, or null when the map can't hold another terrain type.
	/// </summary>
	public ValueTask<int?> PaintAsync(WorldLand map, int level, IReadOnlyList<(int X, int Y, string? Type)> places) =>
		_store.WriteAsync(tx => PaintIn(tx, map, level, places));

	private int? PaintIn(ITx tx, WorldLand map, int level, IReadOnlyList<(int X, int Y, string? Type)> places)
	{
		if (places.Count == 0 || (places.All(place => place.Type is null) && !KnownIn(tx, map))) return places.Count;
		if (StoreIn(tx, map) is not var (record, plane)) return null;
		var palette = record.Palette.ToList();
		var terrains = new Dictionary<string, ushort>(StringComparer.Ordinal);
		foreach (var type in places.Select(place => place.Type).OfType<string>().Distinct(StringComparer.Ordinal))
		{
			var index = palette.IndexOf(type);
			if (index < 0)
			{
				if (palette.Count >= ushort.MaxValue) return null;
				palette.Add(type);
				index = palette.Count - 1;
			}
			terrains[type] = (ushort)(index + 1);
		}

		WorldReach? painted = null;
		foreach (var tiled in places.GroupBy(place => (X: WorldGrid.Split(place.X).Tile, Y: WorldGrid.Split(place.Y).Tile)))
		{
			var key = WorldGrid.TileKey(plane.Key, level, tiled.Key.X, tiled.Key.Y);
			var tile = tx.TryGet(plane.Tiles, key, out var stored) ? stored : new byte[WorldGrid.TileBytes];
			foreach (var (x, y, type) in tiled)
			{
				WorldGrid.SetTerrain(tile, WorldGrid.Split(x).Offset, WorldGrid.Split(y).Offset, type is null ? (ushort)0 : terrains[type]);
				if (type is not null)
					painted = painted is null ? new(x, y, x, y, [level]) : new(Math.Min(painted.Left, x), Math.Min(painted.Bottom, y), Math.Max(painted.Right, x), Math.Max(painted.Top, y), painted.Levels);
			}
			PutTile(tx, plane, key, tile);
		}

		record = record with { Palette = palette };
		var reach = places.Any(place => place.Type is null) ? ReachIn(tx, plane) : WorldReach.Of(record, map.Reality).With(painted);
		Put(tx, map.Map.Number, WorldReach.Set(record, map.Reality, reach));
		return places.Count;
	}

	/// <summary>
	/// Makes the places of <paramref name="box"/> what is given, in one write: the terrain of each place, nothing where none is given, and no wall or door
	/// but those in <paramref name="sides"/>. False when the map can't hold another terrain type.
	/// </summary>
	public ValueTask<bool> BuildAsync(WorldLand map, WorldBox box, IReadOnlyDictionary<(int X, int Y), string> places, IReadOnlyList<WorldBuiltSide> sides) => _store.WriteAsync(tx =>
	{
		var level = box.From.Z;
		var all = box.Places.Select(place => (place.X, place.Y, places.GetValueOrDefault((place.X, place.Y)))).ToList();
		var (left, bottom, right, top) = (all.Min(place => place.X), all.Min(place => place.Y), all.Max(place => place.X), all.Max(place => place.Y));
		if (PaintIn(tx, map, level, all) is null || WindowIn(tx, map, level, left, bottom, right, top, true) is not { } read) return false;
		foreach (var (x, y) in read.Cells.Where(cell => cell.Value.Edges != 0).Select(cell => cell.Key).Union(read.Places.Where(place => place.Value.Sight is not null).Select(place => place.Key)).ToList())
		{
			foreach (var side in WorldGrid.Owned(read.Map.Space).Where(side => side is not WorldSide.Up))
			{
				var (dx, dy, _) = WorldGrid.Step(side);
				if (Within(x, y) || Within(x + dx, y + dy)) Stand(new(new(x, y, level), side, WorldEdge.Open, null, false));
			}
		}

		foreach (var side in sides) Stand(side);
		return true;

		bool Within(int x, int y) => x >= left && x <= right && y >= bottom && y <= top;

		void Stand(WorldBuiltSide side) => SetEdgeIn(tx, map, side.At.X, side.At.Y, side.At.Z, side.Side, side.Edge, (place, letter) => place with
		{
			Reasons = Without(place.Reasons, letter),
			Keys = side.Key is { } key ? new(place.Keys ?? []) { [letter] = key } : Without(place.Keys, letter),
			Sight = Without(place.Sight, letter),
			Secrets = Marked(place, letter, side.Secret),
		});

		static Dictionary<string, string>? Without(Dictionary<string, string>? texts, string letter) =>
			texts?.Where(text => text.Key != letter).ToDictionary() is { Count: > 0 } left ? left : null;
	});

	/// <summary>
	/// The terrain painted on a level of <paramref name="map"/> in the rectangle from (left, bottom) to (right, top). For a reality, only the
	/// terrain painted for that reality. Empty places are left out.
	/// </summary>
	public IReadOnlyDictionary<(int X, int Y), string> Painted(WorldLand map, int level, int left, int bottom, int right, int top) => _store.Read(tx =>
	{
		var places = new Dictionary<(int X, int Y), string>();
		if (MapIn(tx, map.Map) is not { } record || !KnownIn(tx, map)) return places;
		var plane = PlanesIn(tx, map)[^1];
		for (var tileX = WorldGrid.Split(left).Tile; tileX <= WorldGrid.Split(right).Tile; tileX++)
			for (var tileY = WorldGrid.Split(bottom).Tile; tileY <= WorldGrid.Split(top).Tile; tileY++)
			{
				if (!tx.TryGet(plane.Tiles, WorldGrid.TileKey(plane.Key, level, tileX, tileY), out var tile)) continue;
				for (var column = 0; column < WorldGrid.TileSide; column++)
					for (var row = 0; row < WorldGrid.TileSide; row++)
					{
						var (x, y) = (tileX * WorldGrid.TileSide + column, tileY * WorldGrid.TileSide + row);
						if (x >= left && x <= right && y >= bottom && y <= top && record.Type(WorldGrid.Terrain(tile, column, row)) is { } type) places[(x, y)] = type;
					}
			}
		return places;
	});

	/// <summary>
	/// How far what is still painted reaches, read from every tile of <paramref name="plane"/>, after an erase that may
	/// have taken the outermost places or a whole level; null when nothing is.
	/// </summary>
	private static WorldReach? ReachIn(ITx tx, WorldPlane plane)
	{
		var (left, bottom, right, top) = (int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
		var levels = new SortedSet<int>();
		foreach (var (key, tile) in tx.Range(plane.Tiles, plane.Key))
		{
			var (level, tileX, tileY) = WorldGrid.ReadTileKey(key, plane.Key.Length);
			for (var column = 0; column < WorldGrid.TileSide; column++)
			{
				for (var row = 0; row < WorldGrid.TileSide; row++)
				{
					if (WorldGrid.Terrain(tile, column, row) == 0) continue;
					var (x, y) = (tileX * WorldGrid.TileSide + column, tileY * WorldGrid.TileSide + row);
					(left, bottom, right, top) = (Math.Min(left, x), Math.Min(bottom, y), Math.Max(right, x), Math.Max(top, y));
					levels.Add(level);
				}
			}
		}
		return levels.Count == 0 ? null : new WorldReach(left, bottom, right, top, [.. levels]);
	}

	/// <summary>
	/// The least and greatest <see cref="MapSpaceDto.Lean"/> of the painted places of <paramref name="map"/>, a hex map;
	/// null when nothing is painted. Only a tile that could reach past what is already found is read through.
	/// </summary>
	public (int Least, int Most)? Lean(WorldLand map, string space) => _store.Read(tx =>
	{
		const int last = WorldGrid.TileSide - 1;
		var (least, most) = (int.MaxValue, int.MinValue);
		foreach (var (plane, key, tile) in PlanesIn(tx, map).SelectMany(plane => tx.Range(plane.Tiles, plane.Key).Select(entry => (plane, entry.Key, entry.Value))))
		{
			var (_, tileX, tileY) = WorldGrid.ReadTileKey(key, plane.Key.Length);
			var (x, y) = (tileX * WorldGrid.TileSide, tileY * WorldGrid.TileSide);
			if (MapSpaceDto.Lean(space, x, y) >= least && MapSpaceDto.Lean(space, x + last, y + last) <= most) continue;
			for (var column = 0; column <= last; column++)
			{
				for (var row = 0; row <= last; row++)
				{
					if (WorldGrid.Terrain(tile, column, row) == 0) continue;
					var lean = MapSpaceDto.Lean(space, x + column, y + row);
					(least, most) = (Math.Min(least, lean), Math.Max(most, lean));
				}
			}
		}
		return least > most ? ((int, int)?)null : (least, most);
	});

	/// <summary>Stores a tile, or drops it when no place in it has a terrain or an edge.</summary>
	private static void PutTile(ITx tx, WorldPlane plane, byte[] key, byte[] tile)
	{
		if (tile.AsSpan().ContainsAnyExcept((byte)0)) tx.Put(plane.Tiles, key, tile);
		else tx.Delete(plane.Tiles, key);
	}

	/// <summary>The place at (x, y, z) of <paramref name="map"/>; empty when nothing is there.</summary>
	public WorldCell Cell(WorldLand map, int x, int y, int z) => _store.Read(tx => PlanesIn(tx, map)
		.Aggregate(default(WorldCell), (under, plane) => Over(under, CellIn(tx, plane, x, y, z))));

	WorldCell IWorldMaps.Cell(DBRef map, int x, int y, int z) => Cell(map, x, y, z);

	private static WorldCell CellIn(ITx tx, WorldPlane plane, int x, int y, int z)
	{
		var (tileX, column) = WorldGrid.Split(x);
		var (tileY, row) = WorldGrid.Split(y);
		return tx.TryGet(plane.Tiles, WorldGrid.TileKey(plane.Key, z, tileX, tileY), out var tile)
			? new WorldCell(WorldGrid.Terrain(tile, column, row), WorldGrid.Edges(tile, column, row))
			: default;
	}

	/// <summary>
	/// The edge on <paramref name="side"/> of (x, y, z), as that place sees it, why it refuses a mover, and the key a
	/// locked edge opens for.
	/// </summary>
	public (WorldEdge Edge, string? Reason, string? Key) Edge(WorldLand map, int x, int y, int z, WorldSide side) => _store.Read(tx =>
	{
		var (ox, oy, oz, owned, flipped) = WorldGrid.Owner(x, y, z, side);
		var (cell, place) = StandsIn(tx, map, ox, oy, oz);
		var edge = WorldGrid.Edge(cell.Edges, owned);
		var reason = place?.Reasons?.GetValueOrDefault(WorldGrid.Letter(owned));
		var key = edge == WorldEdge.Lock ? place?.Keys?.GetValueOrDefault(WorldGrid.Letter(owned)) : null;
		return (flipped ? WorldGrid.Flip(edge) : edge, edge == WorldEdge.Open ? null : reason, key);
	});

	/// <summary>
	/// Sets the edge on <paramref name="side"/> of (x, y, z), as that place sees it, and why it refuses a mover (null
	/// for no reason). A locked edge keeps its key; any other loses it. A null edge is open, or in a reality what it
	/// ordinarily is. False when <paramref name="map"/> is no stored map.
	/// </summary>
	public ValueTask<bool> SetEdgeAsync(WorldLand map, int x, int y, int z, WorldSide side, WorldEdge? edge, string? reason) =>
		SetEdgeAsync(map, new WorldPosition(x, y, z), side, edge, reason);

	/// <summary>Sets that edge of every place in <paramref name="box"/>, all in one write.</summary>
	/// <param name="secret">Whether a wall there is a secret door.</param>
	public ValueTask<bool> SetEdgeAsync(WorldLand map, WorldBox box, WorldSide side, WorldEdge? edge, string? reason, bool secret = false) =>
		EachAsync(box, (tx, at) => SetEdgeIn(tx, map, at.X, at.Y, at.Z, side, edge, (place, letter) =>
		{
			var reasons = new Dictionary<string, string>(place.Reasons ?? []);
			if (edge is null or WorldEdge.Open || string.IsNullOrWhiteSpace(reason)) reasons.Remove(letter);
			else reasons[letter] = reason.Trim();
			var keys = new Dictionary<string, string>(place.Keys ?? []);
			// A door that is locked no longer lets everyone through.
			if (edge != WorldEdge.Lock || keys.GetValueOrDefault(letter) == WorldGround.AnyoneKey) keys.Remove(letter);
			return place with { Reasons = reasons.Count > 0 ? reasons : null, Keys = keys.Count > 0 ? keys : null, Secrets = Marked(place, letter, secret && edge == WorldEdge.Wall) };
		}));

	/// <summary>The secret doors of a place once the edge with <paramref name="letter"/> is one or not.</summary>
	private static List<string>? Marked(WorldPlaceRecord place, string letter, bool secret)
	{
		var sides = (place.Secrets ?? []).Where(side => side != letter).ToList();
		if (secret) sides.Add(letter);
		return sides.Count > 0 ? sides : null;
	}

	/// <summary>
	/// Locks the edge on <paramref name="side"/> of (x, y, z) with <paramref name="key"/>, keeping its reason; a null key
	/// opens it, or in a reality leaves it as it ordinarily is. False when <paramref name="map"/> is no stored map.
	/// </summary>
	public ValueTask<bool> SetLockAsync(WorldLand map, int x, int y, int z, WorldSide side, string? key) =>
		SetLockAsync(map, new WorldPosition(x, y, z), side, key);

	/// <summary>Locks or opens that edge of every place in <paramref name="box"/>, all in one write.</summary>
	public ValueTask<bool> SetLockAsync(WorldLand map, WorldBox box, WorldSide side, string? key) =>
		EachAsync(box, (tx, at) => SetEdgeIn(tx, map, at.X, at.Y, at.Z, side, key is null ? null : WorldEdge.Lock, (place, letter) =>
		{
			var reasons = new Dictionary<string, string>(place.Reasons ?? []);
			var keys = new Dictionary<string, string>(place.Keys ?? []);
			if (key is null)
			{
				reasons.Remove(letter);
				keys.Remove(letter);
			}
			else keys[letter] = key;
			return place with { Reasons = reasons.Count > 0 ? reasons : null, Keys = keys.Count > 0 ? keys : null, Secrets = Marked(place, letter, false) };
		}));

	/// <summary>
	/// Stores <paramref name="edge"/> on the place that owns the edge on <paramref name="side"/> of (x, y, z), and that
	/// place's record as <paramref name="change"/> leaves it, handed the record and the owned edge's letter. In a reality
	/// the record begins with the reason and key that side has there now, ordinary ones too.
	/// </summary>
	private bool SetEdgeIn(ITx tx, WorldLand map, int x, int y, int z, WorldSide side, WorldEdge? edge,
		Func<WorldPlaceRecord, string, WorldPlaceRecord> change)
	{
		if (StoreIn(tx, map) is not var (_, plane)) return false;
		var (ox, oy, oz, owned, flipped) = WorldGrid.Owner(x, y, z, side);
		var (tileX, column) = WorldGrid.Split(ox);
		var (tileY, row) = WorldGrid.Split(oy);
		var key = WorldGrid.TileKey(plane.Key, oz, tileX, tileY);
		var tile = tx.TryGet(plane.Tiles, key, out var stored) ? stored : new byte[WorldGrid.TileBytes];
		var letter = WorldGrid.Letter(owned);
		var place = PlaceIn(tx, plane, ox, oy, oz) ?? WorldPlaceRecord.Empty;
		if (map.Reality is not null && StandsIn(tx, map, ox, oy, oz).Place is { } stands)
		{
			place = place with
			{
				Reasons = With(place.Reasons, letter, stands.Reasons?.GetValueOrDefault(letter)),
				Keys = With(place.Keys, letter, stands.Keys?.GetValueOrDefault(letter)),
			};
		}
		var set = edge switch
		{
			null => WorldEdge.Open,
			WorldEdge.Open when map.Reality is not null => WorldEdge.Cleared,
			{ } given => given,
		};
		var stores = flipped ? WorldGrid.Flip(set) : set;
		WorldGrid.SetEdges(tile, column, row, WorldGrid.WithEdge(WorldGrid.Edges(tile, column, row), owned, stores));
		PutTile(tx, plane, key, tile);
		PutPlace(tx, plane, ox, oy, oz, change(place, letter));
		return true;

		static Dictionary<string, string>? With(Dictionary<string, string>? texts, string letter, string? text) =>
			text is null ? texts : new(texts ?? []) { [letter] = text };
	}

	/// <summary>
	/// Sets what sight does at <paramref name="side"/> of each place in <paramref name="box"/>, <c>clear</c> or <c>blocked</c>, whatever stands there; null
	/// leaves it to the map's rules, or in a reality to what is ordinarily set. False when <paramref name="map"/> is no stored map.
	/// </summary>
	public ValueTask<bool> SetSightAsync(WorldLand map, WorldBox box, WorldSide side, string? sight) => EachAsync(box, (tx, at) =>
	{
		var (x, y, z, owned, _) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
		return ChangePlaceIn(tx, map, x, y, z, place =>
		{
			var sides = new Dictionary<string, string>(place.Sight ?? []);
			if (sight is null) sides.Remove(WorldGrid.Letter(owned));
			else sides[WorldGrid.Letter(owned)] = sight;
			return place with { Sight = sides.Count > 0 ? sides : null };
		});
	});

	/// <summary>Makes one change to each place of <paramref name="box"/> in one write; false once one is refused.</summary>
	private ValueTask<bool> EachAsync(WorldBox box, Func<ITx, WorldPosition, bool> change) =>
		_store.WriteAsync(tx => box.Places.All(at => change(tx, at)));

	/// <summary>The record of the place at (x, y, z); null when it has none.</summary>
	public WorldPlaceRecord? Place(WorldLand map, int x, int y, int z) => _store.Read(tx => StandsIn(tx, map, x, y, z).Place);

	WorldPlaceRecord? IWorldMaps.Place(DBRef map, int x, int y, int z) => Place(map, x, y, z);

	/// <summary>A place and its record as <paramref name="map"/> has them, what is set for its reality over the ordinary.</summary>
	private (WorldCell Cell, WorldPlaceRecord? Place) StandsIn(ITx tx, WorldLand map, int x, int y, int z)
	{
		var (cell, place) = (default(WorldCell), (WorldPlaceRecord?)null);
		foreach (var plane in PlanesIn(tx, map))
		{
			var own = CellIn(tx, plane, x, y, z);
			(cell, place) = (Over(cell, own), Over(place, PlaceIn(tx, plane, x, y, z), WorldGrid.Set(own.Edges, plane.Space)));
		}
		return (cell, place);
	}

	private static WorldPlaceRecord? PlaceIn(ITx tx, WorldPlane plane, int x, int y, int z) =>
		tx.TryGet(plane.Places, WorldGrid.PlaceKey(plane.Key, z, x, y), out var bytes)
			? JsonSerializer.Deserialize<WorldPlaceRecord>(bytes, Json)
			: null;

	private static void PutPlace(ITx tx, WorldPlane plane, int x, int y, int z, WorldPlaceRecord place)
	{
		var key = WorldGrid.PlaceKey(plane.Key, z, x, y);
		if (place.IsEmpty) tx.Delete(plane.Places, key);
		else tx.Put(plane.Places, key, JsonSerializer.SerializeToUtf8Bytes(place, Json));
	}

	/// <summary>
	/// Changes the record of the place at (x, y, z) with <paramref name="change"/>, which sees the record as it stands
	/// (empty when there is none), in a reality only what is set for it. A record left empty is removed. False when
	/// <paramref name="map"/> is no stored map.
	/// </summary>
	public ValueTask<bool> ChangePlaceAsync(WorldLand map, int x, int y, int z, Func<WorldPlaceRecord, WorldPlaceRecord> change) =>
		_store.WriteAsync(tx => ChangePlaceIn(tx, map, x, y, z, change));

	private bool ChangePlaceIn(ITx tx, WorldLand map, int x, int y, int z, Func<WorldPlaceRecord, WorldPlaceRecord> change)
	{
		if (StoreIn(tx, map) is not var (_, plane)) return false;
		PutPlace(tx, plane, x, y, z, change(PlaceIn(tx, plane, x, y, z) ?? WorldPlaceRecord.Empty));
		return true;
	}

	/// <summary>
	/// The window from (left, bottom) to (right, top) of <paramref name="level"/>: its cells, with the row below and
	/// the column left of it (whose edges border the window), and its place records with a border of one all round (the
	/// places those edges lead to) and their details, or none when <paramref name="records"/> is false. Null for no stored map.
	/// </summary>
	public WorldWindowRead? Window(WorldLand map, int level, int left, int bottom, int right, int top, bool records = true) =>
		_store.Read(tx => WindowIn(tx, map, level, left, bottom, right, top, records));

	private WorldWindowRead? WindowIn(ITx tx, WorldLand map, int level, int left, int bottom, int right, int top, bool records)
	{
		if (LandIn(tx, map) is not { } record) return null;
		// Nothing is stored past reach, and clamping to it keeps every bound below and the column loop clear of overflow.
		(left, bottom) = (Math.Max(left, -WorldGrid.Reach), Math.Max(bottom, -WorldGrid.Reach));
		(right, top) = (Math.Min(right, WorldGrid.Reach), Math.Min(top, WorldGrid.Reach));
		if (left > right || bottom > top || Math.Abs((long)level) > WorldGrid.Reach)
			return new WorldWindowRead(record, new Dictionary<(int, int), WorldCell>(), new Dictionary<(int, int), WorldPlaceRecord>());
		var planes = PlanesIn(tx, map);
		var read = planes.Select(plane => PlaneWindow(tx, plane, level, left, bottom, right, top, records)).ToList();
		var details = new Dictionary<(int X, int Y), WorldDetail>();
		if (records)
		{
			// Laid before the places of the planes are put together below, as each plane's data is read with what is painted on that plane.
			IReadOnlyDictionary<(int X, int Y), WorldPlaceRecord>? under = null;
			foreach (var (plane, window) in planes.Zip(read))
			{
				LayDetails(tx, record, plane, level, left - 1, bottom - 1, right + 1, top + 1, window.Places, details, under);
				under = window.Places;
			}
		}
		var (cells, places) = read[0];
		foreach (var (ownCells, ownPlaces) in read.Skip(1))
		{
			var changed = ownPlaces.Keys.Union(ownCells.Where(entry => entry.Value.Edges != 0).Select(entry => entry.Key)).ToList();
			foreach (var at in changed)
			{
				if (Over(places.GetValueOrDefault(at), ownPlaces.GetValueOrDefault(at), WorldGrid.Set(ownCells.GetValueOrDefault(at).Edges, record.Space)) is { } place)
					places[at] = place;
			}
			foreach (var (at, own) in ownCells) cells[at] = Over(cells.GetValueOrDefault(at), own);
		}
		return new WorldWindowRead(record, cells, places) { Details = details };
	}

	/// <summary>How many places are painted on <paramref name="map"/>, on every level.</summary>
	public long CountPainted(WorldLand map) => _store.Read(tx =>
	{
		// A place painted both for the reality and for the ordinary world counts once.
		var painted = new Dictionary<(int Level, int X, int Y), bool[]>();
		foreach (var plane in PlanesIn(tx, map))
		{
			foreach (var (key, tile) in tx.Range(plane.Tiles, plane.Key))
			{
				var at = WorldGrid.ReadTileKey(key, plane.Key.Length);
				if (!painted.TryGetValue(at, out var places)) painted[at] = places = new bool[WorldGrid.TileSide * WorldGrid.TileSide];
				for (var place = 0; place < places.Length; place++)
					places[place] |= WorldGrid.Terrain(tile, place % WorldGrid.TileSide, place / WorldGrid.TileSide) != 0;
			}
		}
		return painted.Values.Sum(places => (long)places.Count(place => place));
	});

	/// <summary>What one plane holds of a window: <see cref="Window"/>, before one plane is laid over another.</summary>
	private static (Dictionary<(int X, int Y), WorldCell> Cells, Dictionary<(int X, int Y), WorldPlaceRecord> Places) PlaneWindow(ITx tx,
		WorldPlane plane, int level, int left, int bottom, int right, int top, bool records)
	{
		var cells = new Dictionary<(int X, int Y), WorldCell>();
		var (fromTileX, _) = WorldGrid.Split(left - 1);
		var (toTileX, _) = WorldGrid.Split(right);
		var (fromTileY, _) = WorldGrid.Split(bottom - 1);
		var (toTileY, _) = WorldGrid.Split(top);
		for (var tileX = fromTileX; tileX <= toTileX; tileX++)
		{
			for (var tileY = fromTileY; tileY <= toTileY; tileY++)
			{
				if (!tx.TryGet(plane.Tiles, WorldGrid.TileKey(plane.Key, level, tileX, tileY), out var tile)) continue;
				for (var column = 0; column < WorldGrid.TileSide; column++)
				{
					var x = tileX * WorldGrid.TileSide + column;
					if (x < left - 1 || x > right) continue;
					for (var row = 0; row < WorldGrid.TileSide; row++)
					{
						var y = tileY * WorldGrid.TileSide + row;
						if (y < bottom - 1 || y > top) continue;
						var cell = new WorldCell(WorldGrid.Terrain(tile, column, row), WorldGrid.Edges(tile, column, row));
						if (!cell.IsEmpty) cells[(x, y)] = cell;
					}
				}
			}
		}

		return (cells, records ? PlanePlaces(tx, plane, level, left - 1, bottom - 1, right + 1, top + 1) : []);
	}

	/// <summary>The records one plane holds of the places from (left, bottom) to (right, top).</summary>
	private static Dictionary<(int X, int Y), WorldPlaceRecord> PlanePlaces(ITx tx, WorldPlane plane, int level, int left, int bottom, int right, int top)
	{
		var places = new Dictionary<(int X, int Y), WorldPlaceRecord>();
		for (var x = left; x <= right; x++)
		{
			var column = WorldGrid.PlaceColumn(plane.Key, level, x);
			foreach (var (key, value) in tx.RangeFromKey(plane.Places, WorldGrid.PlaceKey(plane.Key, level, x, bottom)))
			{
				if (!key.AsSpan().StartsWith(column)) break;
				var (_, _, y) = WorldGrid.ReadPlaceKey(key, plane.Key.Length);
				if (y > top) break;
				if (JsonSerializer.Deserialize<WorldPlaceRecord>(value, Json) is { } place) places[(x, y)] = place;
			}
		}
		return places;
	}

	/// <summary>Forgets everything stored for map number <paramref name="map"/>.</summary>
	public ValueTask DeleteAsync(long map) => new(_store.WriteAsync(tx =>
	{
		DeleteIn(tx, map);
		return true;
	}).AsTask());

	private void DeleteIn(ITx tx, long map)
	{
		ReleaseMapRoomsIn(tx, map);
		tx.Delete(_maps, Keys.Dbref(map));
		tx.DeletePrefix(_tiles, Keys.Dbref(map));
		tx.DeletePrefix(_places, Keys.Dbref(map));
		tx.DeletePrefix(_links, Keys.Dbref(map));
		tx.DeletePrefix(_details, Keys.Dbref(map));
		tx.DeletePrefix(_realityDetails, Keys.Dbref(map));
		tx.DeletePrefix(_realityTiles, Keys.Dbref(map));
		tx.DeletePrefix(_realityPlaces, Keys.Dbref(map));
		tx.DeletePrefix(_realityLinks, Keys.Dbref(map));
	}

	/// <summary>
	/// A freed map's places go with it, so a new object with its number starts with none, and its rooms are let go.
	/// A freed room is forgotten wherever it stood or waited.
	/// </summary>
	public async ValueTask ObjectsFreedAsync(IReadOnlyCollection<DBRef> objids, CancellationToken cancellationToken = default)
	{
		foreach (var objid in objids)
		{
			if (Map(objid) is not null) await DeleteAsync(objid.Number);
			await ForgetRoomAsync(objid);
		}
	}
}
