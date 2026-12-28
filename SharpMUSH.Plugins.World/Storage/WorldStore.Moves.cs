using SharpMUSH.Library.API;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Plugins.World.Common;

namespace SharpMUSH.Plugins.World.Storage;

/// <summary>What became of moving places.</summary>
public enum WorldMoving
{
	/// <summary>They are where they were to go.</summary>
	Moved,

	/// <summary>The map is no stored map.</summary>
	NotAMap,

	/// <summary>The map's places have sides, which belong to where they are.</summary>
	NotAGraph,

	/// <summary>Nothing is at one of the places.</summary>
	Nothing,

	/// <summary>Another place is where one of them would go.</summary>
	Taken,

	/// <summary>Nothing is painted where one of them would go, but a name, data, a detail, a way or a side is kept there.</summary>
	Kept,

	/// <summary>One of them would go further out than a place may be.</summary>
	TooFar,
}

/// <summary>How a move of places ended.</summary>
/// <param name="At">The place that stopped it; null when they moved.</param>
/// <param name="Rooms">The rooms standing on them, each with where it stood and stands now.</param>
public sealed record WorldMove(WorldMoving Result, WorldPosition? At, IReadOnlyList<(DBRef Room, WorldPosition From, WorldPosition To)> Rooms);

/// <summary>Moving the places of a graph map, whose ways lead to where they are.</summary>
public sealed partial class WorldStore
{
	/// <summary>The most places one move takes.</summary>
	public const int MaxMoved = 4096;

	/// <summary>
	/// Moves <paramref name="places"/> of a graph map by the same step, in every reality at once: their terrain, names, data, details, the ways out of
	/// them and into them, and the rooms standing on them. All of them move or none does.
	/// </summary>
	public ValueTask<WorldMove> MoveAsync(DBRef map, IReadOnlyCollection<WorldPosition> places, (int X, int Y, int Z) by) => _store.WriteAsync(tx =>
	{
		if (MapIn(tx, map) is not { } record) return Refused(WorldMoving.NotAMap);
		if (record.Space != MapSpaces.Graph) return Refused(WorldMoving.NotAGraph);
		List<(string? Reality, WorldPlane Plane)> planes =
			[(null, Ordinary(map.Number)), .. (record.Realities ?? []).Select((own, number) => ((string?)own.Layer, Reality(map.Number, record, number)))];
		var moving = places.ToHashSet();
		foreach (var place in moving)
		{
			var to = Moved(place);
			if (!WorldGrid.InReach(to.X, to.Y, to.Z)) return Refused(WorldMoving.TooFar, to);
			if (!Holds(place)) return Refused(WorldMoving.Nothing, place);
			if (!moving.Contains(to) && Holds(to)) return Refused(Stands(to) ? WorldMoving.Taken : WorldMoving.Kept, to);
		}
		if (by == default) return new WorldMove(WorldMoving.Moved, null, []);

		foreach (var (reality, plane) in planes)
		{
			var held = moving.Select(place => (To: Moved(place), Cell: CellIn(tx, plane, place.X, place.Y, place.Z), Place: PlaceIn(tx, plane, place.X, place.Y, place.Z),
				Details: DetailIn(tx, plane, place))).ToList();
			foreach (var (place, had) in moving.Zip(held))
			{
				foreach (var (kind, _) in had.Details) PutDetail(tx, plane, place, kind, 0);
				PutCell(tx, plane, place, default);
				PutPlace(tx, plane, place.X, place.Y, place.Z, WorldPlaceRecord.Empty);
			}
			foreach (var (to, cell, kept, details) in held)
			{
				if (!cell.IsEmpty) PutCell(tx, plane, to, cell);
				if (kept is not null) PutPlace(tx, plane, to.X, to.Y, to.Z, kept);
				foreach (var (kind, value) in details) PutDetail(tx, plane, to, kind, value);
			}
			var ways = PlaneLinks(tx, plane, plane.Key).Where(way => moving.Contains(way.From) || moving.Contains(To(way.Link))).ToList();
			foreach (var (from, link) in ways) tx.Delete(plane.Links, LinkKey(plane, from.X, from.Y, from.Z, link.Way));
			foreach (var (from, link) in ways)
			{
				var (starts, ends) = (moving.Contains(from) ? Moved(from) : from, moving.Contains(To(link)) ? Moved(To(link)) : To(link));
				PutLink(tx, plane, (starts.X, starts.Y, starts.Z), link with { X = ends.X, Y = ends.Y, Z = ends.Z });
			}
			record = WorldReach.Set(record, reality, ReachIn(tx, plane));
		}
		Put(tx, map.Number, record);

		var rooms = moving.Select(place => (Room: StandingIn(tx, map.Number, place.X, place.Y, place.Z), From: place, To: Moved(place)))
			.Where(stands => stands.Room is not null).Select(stands => (Room: stands.Room!.Value, stands.From, stands.To)).ToList();
		var records = rooms.Select(stands => RoomIn(tx, stands.Room)!).ToList();
		foreach (var (room, _, _) in rooms) ForgetRoomIn(tx, room.Number);
		foreach (var ((room, _, to), stood) in rooms.Zip(records)) StandIn(tx, room, stood with { X = to.X, Y = to.Y, Z = to.Z });
		return new WorldMove(WorldMoving.Moved, null, rooms);

		WorldPosition Moved(WorldPosition place) => new(place.X + by.X, place.Y + by.Y, place.Z + by.Z);

		static WorldPosition To(WorldLinkRecord link) => new(link.X, link.Y, link.Z);

		// A place is there once anything is kept about it, in any reality.
		bool Holds(WorldPosition at) => Stands(at) || planes.Any(each => !CellIn(tx, each.Plane, at.X, at.Y, at.Z).IsEmpty
			|| PlaceIn(tx, each.Plane, at.X, at.Y, at.Z) is not null || DetailIn(tx, each.Plane, at).Count > 0
			|| PlaneLinks(tx, each.Plane, WorldGrid.PlaceKey(each.Plane.Key, at.Z, at.X, at.Y)).Any());

		// It shows on the map: it has terrain in some reality, or a room.
		bool Stands(WorldPosition at) => StandingIn(tx, map.Number, at.X, at.Y, at.Z) is not null || planes.Any(each => CellIn(tx, each.Plane, at.X, at.Y, at.Z).Terrain != 0);

		static WorldMove Refused(WorldMoving why, WorldPosition? at = null) => new(why, at, []);
	});

	private static void PutCell(ITx tx, WorldPlane plane, WorldPosition at, WorldCell cell)
	{
		var ((tileX, column), (tileY, row)) = (WorldGrid.Split(at.X), WorldGrid.Split(at.Y));
		var key = WorldGrid.TileKey(plane.Key, at.Z, tileX, tileY);
		var tile = tx.TryGet(plane.Tiles, key, out var stored) ? stored : new byte[WorldGrid.TileBytes];
		WorldGrid.SetTerrain(tile, column, row, cell.Terrain);
		WorldGrid.SetEdges(tile, column, row, cell.Edges);
		PutTile(tx, plane, key, tile);
	}
}
