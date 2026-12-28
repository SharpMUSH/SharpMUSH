using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What a plugin's view or overlay is told of the open map, made again only when the page shows something else.</summary>
public sealed class MapViewStates(Func<int, string> levelName)
{
	private static readonly IReadOnlyList<MapStepDto> NoSteps = [];
	private MapLayout? _placed;

	/// <summary>The page as it was last told; null before the first <see cref="Tell"/>.</summary>
	public MapViewState? State { get; private set; }

	/// <summary>Whether the page shows something it did not when it was last told.</summary>
	public bool Tell(MapLayout layout, int level, string? room, (int X, int Y)? place, IReadOnlyList<MapStepDto>? route)
	{
		var same = ReferenceEquals(_placed, layout) && State is not null;
		var rooms = same ? State!.Rooms : Rooms(layout);
		var levels = same ? State!.Levels : [.. layout.Levels.Select(of => new MapViewLevel(of, levelName(of)))];
		_placed = layout;
		var next = new MapViewState(layout.Map with { Marker = MapMarker.Resolved(layout.Map.Marker) }, rooms, levels, level, room,
			place is var (x, y) ? new MapViewPlace(x, y, level) : null, route ?? NoSteps)
		{ Strays = layout.StrayExits };
		if (next == State) return false;
		State = next;
		return true;
	}

	private static IReadOnlyList<MapViewRoom> Rooms(MapLayout layout) =>
		[.. layout.Rooms.Values.Where(room => room.Placed).Concat(layout.Levels.SelectMany(layout.Unplaced))
			.Select(room => new MapViewRoom(room.Room, room.X, room.Y, room.Width, room.Height, room.Level, room.Region, room.Placed))];
}
