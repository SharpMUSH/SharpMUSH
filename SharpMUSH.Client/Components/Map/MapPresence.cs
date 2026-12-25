using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// Who is in each room of a map and what packages mark the rooms with, which is read again while the map itself stays as
/// it was read.
/// </summary>
public sealed class MapPresence
{
	private readonly Dictionary<string, MapRoomNowDto> _rooms;

	private MapPresence(IEnumerable<MapRoomNowDto> rooms) => _rooms = rooms.ToDictionary(room => room.Id);

	/// <summary>As the map was read.</summary>
	public static MapPresence Of(MapDto map) => new(map.Rooms
		.Where(room => room.Figures.Count > 0 || room.Marks.Any(mark => mark.Package is not null))
		.Select(room => new MapRoomNowDto(room.Id, room.Figures, [.. room.Marks.Where(mark => mark.Package is not null)])));

	public static MapPresence Of(MapNowDto now) => new(now.Rooms);

	public IReadOnlyList<MapPersonDto> People(string room) => _rooms.GetValueOrDefault(room)?.People ?? [];

	/// <summary>What <paramref name="room"/> offers: its own sign, then what packages mark it with.</summary>
	public IReadOnlyList<MapMarkDto> Marks(MapRoomDto room) =>
		[.. room.Sign is { } sign ? [sign] : Array.Empty<MapMarkDto>(), .. _rooms.GetValueOrDefault(room.Id)?.Marks ?? []];

	/// <summary>Whether someone or something is in a room that <paramref name="map"/> does not have: one made or put on it since it was read.</summary>
	public bool Outgrows(MapDto map)
	{
		if (map.Truncated) return false;
		var known = map.Rooms.Select(room => room.Id).ToHashSet();
		return _rooms.Keys.Any(room => !known.Contains(room));
	}

	/// <summary>Whether <paramref name="other"/> says the same.</summary>
	public bool Same(MapPresence other) => _rooms.Count == other._rooms.Count && _rooms.Values.All(room =>
		other._rooms.TryGetValue(room.Id, out var there) && room.People.SequenceEqual(there.People) && room.Marks.SequenceEqual(there.Marks));
}
