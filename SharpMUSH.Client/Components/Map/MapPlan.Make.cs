using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Adding a made town or building to the plan.</summary>
public sealed partial class MapPlan
{
	/// <summary>Whether the plan digs <paramref name="room"/>.</summary>
	public bool Digs(string room) => _dug.ContainsKey(room);

	/// <summary>
	/// The rooms on the map as planned, by each cell they cover, as the room maker needs them. A room without a type counts as a street.
	/// </summary>
	public static IReadOnlyDictionary<(int X, int Y, int Level), RoomThere> RoomsThere(MapLayout drawn) =>
		drawn.Levels.SelectMany(level => RoomCells(drawn, level).Select(cell => (At: (cell.Key.X, cell.Key.Y, level), Room: Seen(cell.Value.Room))))
			.ToDictionary(cell => cell.At, cell => cell.Room);

	private static RoomThere Seen(MapRoomDto room)
	{
		var terrain = room.Environment is { } type ? StandardTypes.Of(type)?.Name ?? type : null;
		return new(room.Editable, room.Landmark is null && terrain is null or "city" or "town" or "corridor" || room.Landmark == RoomMaker.GateType, terrain is "water");
	}

	/// <summary>Digs the rooms of a made town or building and joins them, to each other and to the rooms on the map beside them.</summary>
	/// <param name="drawn">The map as planned.</param>
	/// <param name="names">The name of each room.</param>
	/// <returns>The keys of the new rooms, in the order of <see cref="MadeRooms.Rooms"/>.</returns>
	public IReadOnlyList<string> DigMade(MapLayout drawn, MadeRooms made, IReadOnlyList<string> names)
	{
		var ways = new Ways(drawn.Map);
		var cells = made.Joins.Select(join => made.Rooms[join.Room].Level).Distinct().ToDictionary(level => level, level => RoomCells(drawn, level));
		// Each room is dug from the first of the rooms before it that it is joined to.
		var before = made.Ways.Select(way => way.From < way.To ? way : way with { From = way.To, To = way.From, East = -way.East, North = -way.North, Up = -way.Up })
			.GroupBy(way => way.To).ToDictionary(group => group.Key, group => group.MinBy(way => way.From)!);
		var terrain = made.Rooms.Any(room => room.Part is MadeRoomPart.Square or MadeRoomPart.Street or MadeRoomPart.Gate) ? "city" : "inside";
		var keys = new List<string>();
		foreach (var (at, room) in made.Rooms.Index())
		{
			var key = DigNext(at, room);
			keys.Add(key);
			// A type that is no standard one is a landmark of the builder's own.
			var landmark = StandardTypes.Of(room.Type) is null or { Landmark: true };
			SetRoomType(key, landmark ? terrain : room.Type);
			if ((landmark ? room.Type : room.Landmark) is { } stands) SetRoomLandmark(key, stands);
			if (room is not { Width: 1, Height: 1 }) Size(key, room.Width, room.Height);
		}

		foreach (var way in made.Ways) LinkRooms(ways, keys[way.From], keys[way.To], DirectionNames(way.East, way.North, way.Up), false, way.Street);
		foreach (var join in made.Joins)
			if (Other(join) is { } other) LinkRooms(ways, keys[join.Room], other.Room.Id, DirectionNames(Side(join).East, Side(join).North, 0), false);
		return keys;

		string DigNext(int at, MadeRoom room)
		{
			var cell = (room.X, room.Y, room.Level);
			if (before.GetValueOrDefault(at) is { } way) return DigBeside(ways, names[at], cell, keys[way.From], DirectionNames(way.East, way.North, way.Up), true, false, way.Street);
			if (made.Joins.FirstOrDefault(join => join.Room == at) is { } join && Other(join) is { } other)
				return DigBeside(ways, names[at], cell, other.Room.Id, DirectionNames(-Side(join).East, -Side(join).North, 0), drawn.Spot(other) == (join.X, join.Y, room.Level), false);
			return Dig(names[at], room.X, room.Y, room.Level, null, "", null, Map.Map.Kind == MapKinds.Compass && drawn.Rooms.Count == 0 && cell == (0, 0, 0));
		}

		MapPlacement? Other(MadeJoin join) => cells[made.Rooms[join.Room].Level].GetValueOrDefault((join.X, join.Y));

		// The step from the made room to the other one.
		(int East, int North) Side(MadeJoin join)
		{
			var room = made.Rooms[join.Room];
			return (join.X < room.X ? -1 : join.X >= room.X + room.Width ? 1 : 0, join.Y < room.Y ? -1 : join.Y >= room.Y + room.Height ? 1 : 0);
		}
	}
}
