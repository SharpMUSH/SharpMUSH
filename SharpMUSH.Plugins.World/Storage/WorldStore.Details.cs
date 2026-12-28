using System.Buffers.Binary;
using System.Globalization;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Plugins.World.Common;

namespace SharpMUSH.Plugins.World.Storage;

/// <summary>
/// What a place has of each kind of <see cref="MapDetail"/>, as it is painted. Null where nothing is set, and <see cref="MapDetail.None"/>
/// where the place is set to have nothing.
/// </summary>
public readonly record struct WorldDetail(string? Height, string? Tile, string? Ground, string? Decor)
{
	public string? this[string kind] => kind switch
	{
		MapDetail.Height => Height,
		MapDetail.Tile => Tile,
		MapDetail.Ground => Ground,
		MapDetail.Decor => Decor,
		_ => null,
	};

	public WorldDetail With(string kind, string? value) => kind switch
	{
		MapDetail.Height => this with { Height = value },
		MapDetail.Tile => this with { Tile = value },
		MapDetail.Ground => this with { Ground = value },
		MapDetail.Decor => this with { Decor = value },
		_ => this,
	};

	/// <summary>What the place has of a kind; null when that is nothing.</summary>
	public string? Shown(string kind) => this[kind] is { } value && value != MapDetail.None ? value : null;

	/// <summary>How high its ground is; null when its terrain type decides.</summary>
	public int? Level => Shown(MapDetail.Height) is { } text ? int.Parse(text, CultureInfo.InvariantCulture) : null;
}

/// <summary>
/// The details painted on the places of a map (<see cref="MapDetail"/>), apart from their terrain:
/// <list type="table">
///   <item><term><c>world.detail</c></term><description><see cref="WorldGrid.TileKey"/> and one byte for the kind → for each of 32 by 32 places two bytes: 0 for nothing set, or the place of its value in <see cref="WorldMapRecord.Details"/>, from 1.</description></item>
///   <item><term><c>world.reality.detail</c></term><description>The same for one reality.</description></item>
/// </list>
/// A place's own data (<c>@world/data</c>) can set the same things under <c>render</c>, and is read before what is painted. Painting takes
/// that setting out of the data, so what was set last is what shows.
/// </summary>
public sealed partial class WorldStore
{
	private const int DetailBytes = WorldGrid.TileSide * WorldGrid.TileSide * sizeof(ushort);

	private readonly TableDef _details;
	private readonly TableDef _realityDetails;

	/// <summary>The byte each kind is stored under. A kind keeps its byte for good.</summary>
	private static readonly IReadOnlyDictionary<string, byte> DetailKinds = new Dictionary<string, byte>
	{
		[MapDetail.Height] = 1,
		[MapDetail.Tile] = 2,
		[MapDetail.Ground] = 3,
		[MapDetail.Decor] = 4,
	};

	private static int DetailIndex(int x, int y) => (WorldGrid.Split(y).Offset * WorldGrid.TileSide + WorldGrid.Split(x).Offset) * sizeof(ushort);

	private static byte[] DetailKey(WorldPlane plane, int level, int x, int y, byte kind) =>
		[.. WorldGrid.TileKey(plane.Key, level, WorldGrid.Split(x).Tile, WorldGrid.Split(y).Tile), kind];

	/// <summary>
	/// Paints one kind of detail on <paramref name="places"/> of a level, each with a value that <see cref="MapDetail.Read"/> gave, in one write. A
	/// null value removes what is there, which in a reality lets the ordinary detail show again. Returns the number of places, or null when the
	/// map can't hold another value.
	/// </summary>
	public ValueTask<int?> PaintDetailAsync(WorldLand map, int level, string kind, IReadOnlyList<(int X, int Y, string? Value)> places) => _store.WriteAsync(tx =>
	{
		if (places.Count == 0 || (places.All(place => place.Value is null) && !KnownIn(tx, map))) return places.Count;
		if (StoreIn(tx, map) is not var (record, plane)) return (int?)null;
		var values = record.Details?.GetValueOrDefault(kind)?.ToList() ?? [];
		var known = values.Index().ToDictionary(value => value.Item, value => (ushort)(value.Index + 1), StringComparer.Ordinal);
		foreach (var value in places.Select(place => place.Value).OfType<string>().Distinct(StringComparer.Ordinal).Where(value => !known.ContainsKey(value)))
		{
			if (values.Count >= ushort.MaxValue) return null;
			values.Add(value);
			known[value] = (ushort)values.Count;
		}

		var number = DetailKinds[kind];
		foreach (var tiled in places.GroupBy(place => (X: WorldGrid.Split(place.X).Tile, Y: WorldGrid.Split(place.Y).Tile)))
		{
			var (firstX, firstY, _) = tiled.First();
			var key = DetailKey(plane, level, firstX, firstY, number);
			var tile = tx.TryGet(plane.Details, key, out var stored) ? stored : new byte[DetailBytes];
			foreach (var (x, y, value) in tiled)
			{
				BinaryPrimitives.WriteUInt16LittleEndian(tile.AsSpan(DetailIndex(x, y)), value is null ? (ushort)0 : known[value]);
				if (PlaceIn(tx, plane, x, y, level) is { Data: { } data } own && WorldPlaceData.Without(data, kind) is var left && left != data)
					PutPlace(tx, plane, x, y, level, own with { Data = left });
			}
			PutDetails(tx, plane, key, tile);
		}

		if (values.Count > (record.Details?.GetValueOrDefault(kind)?.Count ?? 0))
			Put(tx, map.Map.Number, record with { Details = new(record.Details ?? []) { [kind] = values } });
		return places.Count;
	});

	/// <summary>
	/// The details of the places from (left, bottom) to (right, top) of a level that are set for <paramref name="map"/> itself: for a reality, only
	/// those set for that reality. Places with none are left out, and so are those whose data hides them, unless <paramref name="hidden"/> is true.
	/// </summary>
	public IReadOnlyDictionary<(int X, int Y), WorldDetail> PaintedDetails(WorldLand map, int level, int left, int bottom, int right, int top, bool hidden = true) => _store.Read(tx =>
	{
		if (MapIn(tx, map.Map) is not { } record || !KnownIn(tx, map)) return [];
		var planes = PlanesIn(tx, map);
		var plane = planes[^1];
		// A picture that a reality sets in its data can take its size from the ordinary data. With that size, painting what was read gives the same look.
		var under = planes.Count > 1 ? PlanePlaces(tx, planes[0], level, left, bottom, right, top) : null;
		var details = new Dictionary<(int X, int Y), WorldDetail>();
		LayDetails(tx, record, plane, level, left, bottom, right, top, PlanePlaces(tx, plane, level, left, bottom, right, top), details, under);
		if (hidden || details.Count == 0) return details;
		foreach (var (at, _) in WindowIn(tx, map, level, left, bottom, right, top, true)?.Places.Where(place => WorldPlaceData.Hidden(WorldPlaceData.Parse(place.Value.Data))) ?? []) details.Remove(at);
		return details;
	});

	/// <summary>
	/// Lays what one plane sets of the details of a window over <paramref name="details"/>, painted or in the data of <paramref name="places"/>.
	/// The data is read merged into that of <paramref name="under"/>, the places of the plane below, so a reality can set the size of an
	/// ordinary picture alone, and a <c>null</c> takes away what the plane below has.
	/// </summary>
	private static void LayDetails(ITx tx, WorldMapRecord record, WorldPlane plane, int level, int left, int bottom, int right, int top,
		IReadOnlyDictionary<(int X, int Y), WorldPlaceRecord> places, Dictionary<(int X, int Y), WorldDetail> details,
		IReadOnlyDictionary<(int X, int Y), WorldPlaceRecord>? under = null)
	{
		var set = places
			.Where(entry => entry.Key.X >= left && entry.Key.X <= right && entry.Key.Y >= bottom && entry.Key.Y <= top
				&& entry.Value.Data?.Contains("\"render\"", StringComparison.Ordinal) == true)
			.Select(entry => (At: entry.Key, Data: WorldPlaceData.Parse(entry.Value.Data)))
			.ToList();
		foreach (var (at, data) in set)
		{
			foreach (var kind in MapDetail.Kinds.Where(kind => WorldPlaceData.Removes(data, kind)))
				details[at] = details.GetValueOrDefault(at).With(kind, MapDetail.None);
			if (WorldPlaceData.Removes(data, WorldPlaceData.TileSizeKey)) Resize(at, 1);
		}

		for (var tileX = WorldGrid.Split(left).Tile; tileX <= WorldGrid.Split(right).Tile; tileX++)
			for (var tileY = WorldGrid.Split(bottom).Tile; tileY <= WorldGrid.Split(top).Tile; tileY++)
				foreach (var (key, tile) in tx.Range(plane.Details, WorldGrid.TileKey(plane.Key, level, tileX, tileY)))
				{
					var kind = DetailKinds.FirstOrDefault(each => each.Value == key[^1]).Key;
					if (kind is null || record.Details?.GetValueOrDefault(kind) is not { } values) continue;
					for (var y = Math.Max(bottom, tileY * WorldGrid.TileSide); y <= Math.Min(top, tileY * WorldGrid.TileSide + WorldGrid.TileSide - 1); y++)
						for (var x = Math.Max(left, tileX * WorldGrid.TileSide); x <= Math.Min(right, tileX * WorldGrid.TileSide + WorldGrid.TileSide - 1); x++)
							if (BinaryPrimitives.ReadUInt16LittleEndian(tile.AsSpan(DetailIndex(x, y))) is > 0 and var value && value <= values.Count)
								details[(x, y)] = details.GetValueOrDefault((x, y)).With(kind, values[value - 1]);
				}

		foreach (var (at, data) in set)
		{
			if (data is null) continue;
			var merged = WorldPlaceData.Parse(under?.GetValueOrDefault(at)?.Data) is { } ordinary ? WorldPlaceData.Merge(ordinary, data) : data;
			foreach (var kind in MapDetail.Kinds.Where(kind => WorldPlaceData.Sets(data, kind)))
				if (WorldPlaceData.Detail(merged, kind) is { } value) details[at] = details.GetValueOrDefault(at).With(kind, value);
			// A size without a picture is the size of the picture that is painted there or comes from the plane below.
			if (WorldPlaceData.TileSize(data) is { } size && !WorldPlaceData.Sets(data, MapDetail.Tile)) Resize(at, size);
		}

		void Resize((int X, int Y) at, double size)
		{
			if (MapDetail.TilePicture(details.GetValueOrDefault(at).Shown(MapDetail.Tile)) is var (tile, _))
				details[at] = details[at].With(MapDetail.Tile, MapDetail.TileText(tile, size));
		}
	}

	/// <summary>What is painted on one place of a plane: the byte of each kind, and the number of its value.</summary>
	private static List<(byte Kind, ushort Value)> DetailIn(ITx tx, WorldPlane plane, WorldPosition at) =>
	[
		.. tx.Range(plane.Details, WorldGrid.TileKey(plane.Key, at.Z, WorldGrid.Split(at.X).Tile, WorldGrid.Split(at.Y).Tile))
			.Select(entry => (Kind: entry.Key[^1], Value: BinaryPrimitives.ReadUInt16LittleEndian(entry.Value.AsSpan(DetailIndex(at.X, at.Y)))))
			.Where(detail => detail.Value > 0),
	];

	private static void PutDetail(ITx tx, WorldPlane plane, WorldPosition at, byte kind, ushort value)
	{
		var key = DetailKey(plane, at.Z, at.X, at.Y, kind);
		var tile = tx.TryGet(plane.Details, key, out var stored) ? stored : new byte[DetailBytes];
		BinaryPrimitives.WriteUInt16LittleEndian(tile.AsSpan(DetailIndex(at.X, at.Y)), value);
		PutDetails(tx, plane, key, tile);
	}

	/// <summary>Stores the details of a tile, or drops them when no place has any.</summary>
	private static void PutDetails(ITx tx, WorldPlane plane, byte[] key, byte[] tile)
	{
		if (tile.AsSpan().ContainsAnyExcept((byte)0)) tx.Put(plane.Details, key, tile);
		else tx.Delete(plane.Details, key);
	}
}
