using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The picture of a map that is inside another, and the place of the outer map it stands on: a tile of it, on a map of rooms.</summary>
/// <param name="Id">The inner map's dbref.</param>
/// <param name="Tile">The picture, as <see cref="TilePictureName"/> writes it.</param>
/// <param name="Size">How large it is, 1 for as large as on its own set's maps.</param>
/// <param name="Yields">Nobody chose the picture, so a town or a building that is on the place already stays there instead.</param>
/// <param name="Off">How far right of the middle of the place it stands, and how far below it, in tiles.</param>
public sealed record MapRegionSpot(string Id, int X, int Y, string Tile, double Size, bool Yields, (float Across, float Down) Off)
{
	/// <summary>
	/// Those of <paramref name="map"/>'s regions on <paramref name="level"/> that have a picture in <paramref name="set"/>. On a map of rooms drawn as
	/// the inside of a building there are none: a city does not stand in a corridor.
	/// </summary>
	internal static IReadOnlyList<MapRegionSpot> Of(TiledMap map, TileSet set, int level)
	{
		var source = map.Land.Source as RoomMapSource;
		var (rooms, spacing) = (source is not null, source?.Rooms.Spacing ?? 1);
		if (rooms && set.Spec.Rooms is null or { Indoors: true }) return [];
		var spots = new List<MapRegionSpot>();
		foreach (var region in map.Regions)
		{
			if (CompassPlaces.StoredCell(region) is not { } cell || cell.Z != level || Math.Abs(cell.X) > RoomPlan.Furthest || Math.Abs(cell.Y) > RoomPlan.Furthest
				|| Picture(region, set, map.Set) is not var (tile, size)) continue;
			var (wide, high) = rooms || map.Space.Kind == MapSpaces.Square ? (Side(region, 0), Side(region, 1)) : (1, 1);
			// Over a box of cells it stands in the middle. A map of rooms has tiles below that for its foot to go down to.
			var (x, y, tiles) = rooms
				? (cell.X * spacing, cell.Y * spacing - 1, spacing)
				: (cell.X, cell.Y, 1);
			var across = (wide - 1) * tiles;
			spots.Add(new(region.Id, x + across / 2, y + (high - 1) * tiles / 2, tile, size, region is { Tile: null, Landmark: null }, (across % 2 / 2f, 0)));
		}

		return spots;

		static int Side(MapRoomDto region, int axis) => region.Size is { Length: > 1 } size ? (int)Math.Clamp(Math.Ceiling(size[axis]), 1, RoomPlan.Furthest) : 1;
	}

	/// <summary>What <paramref name="region"/> is drawn as, and how large; null for an outline alone.</summary>
	private static (string Tile, double Size)? Picture(MapRoomDto region, TileSet set, string key)
	{
		if (MapRegionTiles.IsNone(region.Tile)) return null;
		if (region.Tile is { } tile && TilePictureName.ReadSized(tile) is { } named) return named;
		foreach (var type in new[] { region.Tile, region.Landmark }.OfType<string>())
			if (set.Landmark(type) is { } chosen) return ($"{key}/{chosen}", 1);
		// What someone chose stands on a region of any size.
		if (region is { Tile: null, Landmark: null, Size: [> 1, ..] or [_, > 1, ..] }) return null;
		return MapRegionTiles.Types.Select(set.Landmark).OfType<string>().FirstOrDefault() is { } usual ? ($"{key}/{usual}", 1) : null;
	}
}
