using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Plugins.World.Common;

namespace SharpMUSH.Plugins.World.Storage;

/// <summary>
/// A map as one reality has it: what is painted or set for that reality, and everywhere else the ordinary land.
/// </summary>
/// <param name="Reality">The reality's layer, in lower case; null for the ordinary land alone.</param>
public readonly record struct WorldLand(DBRef Map, string? Reality = null)
{
	public static implicit operator WorldLand(DBRef map) => new(map);
}

/// <summary>How far painted places reach, and the levels they are on.</summary>
public sealed record WorldReach(int Left, int Bottom, int Right, int Top, IReadOnlyList<int> Levels)
{
	/// <summary>How far what is painted for <paramref name="reality"/> reaches, or the ordinary land for null; null when nothing is painted.</summary>
	public static WorldReach? Of(WorldMapRecord record, string? reality) => reality is null
		? record.Painted ? new(record.Left, record.Bottom, record.Right, record.Top, record.Levels) : null
		: record.Realities?.Find(own => own.Layer == reality) is { Painted: true } painted
			? new(painted.Left, painted.Bottom, painted.Right, painted.Top, painted.Levels)
			: null;

	/// <summary><paramref name="record"/> with the reach of <paramref name="reality"/>, or of the ordinary land for null, set to <paramref name="reach"/>.</summary>
	public static WorldMapRecord Set(WorldMapRecord record, string? reality, WorldReach? reach)
	{
		var (painted, left, bottom, right, top, levels) = reach is null
			? (false, 0, 0, 0, 0, (IReadOnlyList<int>)[])
			: (true, reach.Left, reach.Bottom, reach.Right, reach.Top, reach.Levels);
		if (reality is null)
			return record with { Painted = painted, Left = left, Bottom = bottom, Right = right, Top = top, Levels = [.. levels] };
		return record with
		{
			Realities =
			[
				.. (record.Realities ?? []).Select(own => own.Layer != reality ? own
					: own with { Painted = painted, Left = left, Bottom = bottom, Right = right, Top = top, Levels = [.. levels] }),
			],
		};
	}
}

/// <summary>What is left of a <see cref="WorldReach"/> once another is added to it.</summary>
public static class WorldReaches
{
	/// <summary>The reach that holds both; the one there is when the other is null.</summary>
	public static WorldReach? With(this WorldReach? reach, WorldReach? other) => (reach, other) switch
	{
		(null, _) => other,
		(_, null) => reach,
		_ => new(Math.Min(reach.Left, other.Left), Math.Min(reach.Bottom, other.Bottom), Math.Max(reach.Right, other.Right),
			Math.Max(reach.Top, other.Top), [.. reach.Levels.Union(other.Levels).Order()]),
	};
}

/// <summary>
/// What is painted or set for one reality of a map, laid over its ordinary land:
/// <list type="table">
///   <item><term><c>world.reality.tile</c></term><description><see cref="WorldGrid.LandKey(long, ushort)"/>, then as <c>world.tile</c>. Terrain 0 or an open edge sets nothing; <see cref="WorldEdge.Cleared"/> opens an edge.</description></item>
///   <item><term><c>world.reality.place</c></term><description>The same, as <c>world.place</c>.</description></item>
///   <item><term><c>world.reality.link</c></term><description>The same, as <c>world.link</c>.</description></item>
/// </list>
/// A reality's number is its place in <see cref="WorldMapRecord.Realities"/>.
/// </summary>
public sealed partial class WorldStore
{
	private readonly TableDef _realityTiles;
	private readonly TableDef _realityPlaces;
	private readonly TableDef _realityLinks;

	/// <summary>Where one land of a map is stored: the ordinary one, or what is set for a reality.</summary>
	/// <param name="Key">What its keys begin with.</param>
	/// <param name="Space">The space of the map, whose sides a reality's edges are read by; empty for the ordinary land, which lies over nothing.</param>
	private sealed record WorldPlane(TableDef Tiles, TableDef Places, TableDef Links, TableDef Details, byte[] Key, string Space);

	/// <summary>
	/// The record of <paramref name="land"/>'s map with its box and levels as that reality has them: the ordinary ones and
	/// those painted for it. Null when it is no stored map.
	/// </summary>
	public WorldMapRecord? Map(WorldLand land) => _store.Read(tx => LandIn(tx, land));

	private WorldMapRecord? LandIn(ITx tx, WorldLand land) => MapIn(tx, land.Map) is not { } record ? null
		: WorldReach.Of(record, land.Reality) is { } own ? WorldReach.Set(record, null, WorldReach.Of(record, null).With(own))
		: record;

	private WorldPlane Ordinary(long map) => new(_tiles, _places, _links, _details, WorldGrid.LandKey(map), "");

	private WorldPlane Reality(long map, WorldMapRecord record, int number) =>
		new(_realityTiles, _realityPlaces, _realityLinks, _realityDetails, WorldGrid.LandKey(map, (ushort)number), record.Space);

	/// <summary>The planes that make up <paramref name="land"/>: the ordinary one, then the reality's when anything was ever set for it.</summary>
	private IReadOnlyList<WorldPlane> PlanesIn(ITx tx, WorldLand land)
	{
		var ordinary = Ordinary(land.Map.Number);
		return land.Reality is not null && MapIn(tx, land.Map) is { } record && Number(record, land.Reality) is var number and >= 0
			? [ordinary, Reality(land.Map.Number, record, number)]
			: [ordinary];
	}

	private static int Number(WorldMapRecord record, string? reality) =>
		reality is null ? -1 : record.Realities?.FindIndex(own => own.Layer == reality) ?? -1;

	/// <summary>Whether <paramref name="land"/> is the ordinary land of a map, or a reality something was ever set for.</summary>
	private bool KnownIn(ITx tx, WorldLand land) =>
		land.Reality is null || MapIn(tx, land.Map) is not { } record || Number(record, land.Reality) >= 0;

	/// <summary>
	/// The plane a change to <paramref name="land"/> is stored on, and the map's record; a reality nothing was set for before
	/// is given its number first. Null when it is no stored map.
	/// </summary>
	private (WorldMapRecord Record, WorldPlane Plane)? StoreIn(ITx tx, WorldLand land)
	{
		if (MapIn(tx, land.Map) is not { } record) return null;
		if (land.Reality is not { } reality) return (record, Ordinary(land.Map.Number));
		var number = Number(record, reality);
		if (number < 0)
		{
			number = record.Realities?.Count ?? 0;
			record = record with { Realities = [.. record.Realities ?? [], new WorldRealityRecord(reality)] };
			Put(tx, land.Map.Number, record);
		}
		return (record, Reality(land.Map.Number, record, number));
	}

	/// <summary>A place with what is set for a reality over it.</summary>
	private static WorldCell Over(WorldCell under, WorldCell own) =>
		new(own.Terrain == 0 ? under.Terrain : own.Terrain, WorldGrid.Over(under.Edges, own.Edges));

	/// <summary>
	/// What is kept about a place with what is set for a reality over it: its name in place of the other (<c>none</c> for no name), its data merged
	/// into the other's, the reasons and keys of the <paramref name="sides"/> it sets, and what sight does at each side it says so of.
	/// </summary>
	private static WorldPlaceRecord? Over(WorldPlaceRecord? under, WorldPlaceRecord? own, IEnumerable<string> sides)
	{
		var set = sides.ToList();
		if (under is null || (own is null && set.Count == 0)) return MapRealities.IsNone(own?.Name) ? own! with { Name = null } : own ?? under;
		return new WorldPlaceRecord(MapRealities.IsNone(own?.Name) ? null : own?.Name ?? under.Name, Data(), Sides(under.Reasons, own?.Reasons))
		{
			Keys = Sides(under.Keys, own?.Keys),
			Sight = Sight(),
			Secrets = [.. (under.Secrets ?? []).Where(side => !set.Contains(side)), .. (own?.Secrets ?? []).Where(set.Contains)],
		};

		string? Data() => (WorldPlaceData.Parse(under.Data), WorldPlaceData.Parse(own?.Data)) switch
		{
			(_, null) => under.Data,
			(null, _) => own!.Data,
			var (ordinary, patch) => WorldPlaceData.Merge(ordinary, patch).ToJsonString(),
		};

		Dictionary<string, string>? Sight()
		{
			if (own?.Sight is not { } given) return under.Sight;
			var sight = new Dictionary<string, string>(under.Sight ?? []);
			foreach (var (side, state) in given) sight[side] = state;
			return sight;
		}

		Dictionary<string, string>? Sides(Dictionary<string, string>? ordinary, Dictionary<string, string>? given)
		{
			if (set.Count == 0) return ordinary;
			var texts = (ordinary ?? []).Where(entry => !set.Contains(entry.Key))
				.Concat((given ?? []).Where(entry => set.Contains(entry.Key)))
				.ToDictionary(entry => entry.Key, entry => entry.Value);
			return texts.Count > 0 ? texts : null;
		}
	}
}
