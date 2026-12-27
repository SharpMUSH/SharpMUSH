using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Works out in the browser which places can be seen from a place, with the same code the game uses (<see cref="MapSight"/>).</summary>
public static class MapSightPreview
{
	/// <summary>
	/// The places among <paramref name="cells"/> that the one at x and y sees within <paramref name="radius"/>, by the legend and
	/// the rules of <paramref name="map"/>.
	/// </summary>
	public static IReadOnlySet<(int X, int Y)> From(MapDto map, string space, MapCellsDto cells, int x, int y, int radius)
	{
		var kinds = map.Legend.Where(entry => !entry.Inherited)
			.ToDictionary(entry => entry.Type, entry => new MapSightPlace(MapSight.Kind(entry.Sight), entry.Height ?? 0), StringComparer.OrdinalIgnoreCase);
		var places = cells.Cells.GroupBy(cell => (cell.X, cell.Y)).ToDictionary(group => group.Key, group => group.First());
		var walls = cells.Walls.Where(wall => wall.Kind is MapWallKinds.Wall or MapWallKinds.Lock)
			.GroupBy(wall => MapSides.Owner(space, wall.X, wall.Y, wall.Side)).ToDictionary(group => group.Key, group => group.First().Kind);
		var panes = cells.Panes.GroupBy(pane => (pane.X, pane.Y, pane.Side)).ToDictionary(group => group.Key, group => group.First().Sight);
		return new MapSight(space,
			(atX, atY) => places.TryGetValue((atX, atY), out var place) && kinds.GetValueOrDefault(place.Type) is var kind ? kind with { Height = place.Height ?? kind.Height } : default,
			(atX, atY, dx, dy) =>
			{
				var owner = MapSides.Owner(space, atX, atY, MapSides.Toward(space, dx, dy));
				return MapSight.Shut(walls.GetValueOrDefault(owner), panes.GetValueOrDefault(owner), map.Sight?.Wall, map.Sight?.Lock);
			}).From(x, y, radius);
	}
}
