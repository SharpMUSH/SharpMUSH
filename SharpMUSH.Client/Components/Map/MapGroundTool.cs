using System.Globalization;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A form that paints an area of a map of coordinates. It reads what is there, and which terrain the map's tile set has pictures for.</summary>
public abstract class MapGroundTool(WorldMapService api, LandArea area) : MapAreaTool(area)
{
	private (MapPlan Plan, int Level, string? Reality, LandArea Area, IReadOnlyList<MapCellsDto> Read)? _stored;
	private IReadOnlyList<TileMapSummaryDto>? _sets;

	private protected async Task ReadSetsAsync() => _sets ??= await api.TileSetsAsync() is TileMapsResponse installed ? installed.Sets : null;

	/// <summary>The terrain types the level's tile set has pictures for; null when it has no tile set, and so no limit.</summary>
	private protected HashSet<string>? Drawn(MapDto map, int level) => map.Tiles?.At(level).Set is { } key && _sets?.FirstOrDefault(set => set.Key == key) is { } found
		? [.. found.Grounds.SelectMany(ground => ground.Types), .. map.Legend.Where(entry => entry.Tile is not null).Select(entry => entry.Type)]
		: null;

	/// <summary>The rectangle around the area and the places beside it, which the new land is matched to.</summary>
	private protected (int Left, int Bottom, int Right, int Top) Reach()
	{
		var places = Area.Places.ToList();
		return (places.Min(place => place.X) - LandMaker.Rim, places.Min(place => place.Y) - LandMaker.Rim,
			places.Max(place => place.X) + LandMaker.Rim, places.Max(place => place.Y) + LandMaker.Rim);
	}

	/// <summary>The places stored in the area and beside it. They are read once for each area; null when the server did not answer.</summary>
	private protected async Task<IReadOnlyList<MapCellsDto>?> StoredAsync(MapPlan plan, int level)
	{
		if (_stored is { } kept && kept.Plan == plan && kept.Level == level && kept.Reality == plan.Reality && kept.Area == Area) return kept.Read;
		var (area, reality) = (Area, plan.Reality);
		var (map, id) = (plan.Map, int.Parse(plan.Map.Map.Id.TrimStart('#'), CultureInfo.InvariantCulture));
		if (map.Space is not { Levels.Count: > 0 } space) return [];
		// On a hex map the rectangle also covers many places outside the area, so windows without any place of the area are not read.
		var windows = area.Places
			.SelectMany(place => ((int X, int Y)[])[(-LandMaker.Rim, -LandMaker.Rim), (LandMaker.Rim, -LandMaker.Rim), (-LandMaker.Rim, LandMaker.Rim), (LandMaker.Rim, LandMaker.Rim)],
				(place, step) => (X: Window(place.X + step.X), Y: Window(place.Y + step.Y)))
			.Distinct().Select(window => (Left: window.X * MapCellsDto.MaxSide, Bottom: window.Y * MapCellsDto.MaxSide))
			.Where(window => window.Left <= space.Right && window.Left + MapCellsDto.MaxSide > space.Left && window.Bottom <= space.Top && window.Bottom + MapCellsDto.MaxSide > space.Bottom);
		var read = await Task.WhenAll(windows.Select(window => api.CellsAsync(id, level, window.Left, window.Bottom, window.Left + MapCellsDto.MaxSide - 1,
			window.Bottom + MapCellsDto.MaxSide - 1, map.Realities.Count > 0 ? map.Reality ?? MapRealities.Every : null)));
		if (read.Any(cells => cells is not MapCellsDto)) return null;
		List<MapCellsDto> places = [.. read.Select(cells => cells is MapCellsDto found ? found : null).OfType<MapCellsDto>()];
		_stored = (plan, level, reality, area, places);
		return places;

		static int Window(int at) => (int)Math.Floor(at / (double)MapCellsDto.MaxSide);
	}
}
