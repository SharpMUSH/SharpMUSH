using System.Globalization;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The result of making land.</summary>
public enum MapLandState
{
	/// <summary>The land was added to the plan.</summary>
	Made,

	/// <summary>Nothing to change: every place already has the terrain it would get.</summary>
	Same,

	/// <summary>The map's tile set has no pictures for a terrain that this kind of land needs.</summary>
	NoTerrain,

	/// <summary>The server did not return the places of the map.</summary>
	Unread,

	/// <summary>The builder changed a setting again before this land was finished.</summary>
	Overtaken,
}

/// <summary>The state of the form that makes land: the area, the settings, and the change it made in the plan.</summary>
public sealed class MapLandTool(WorldMapService api)
{
	/// <summary>The size of the area the form starts with on an empty map.</summary>
	private const int NewWidth = 48, NewHeight = 32;

	private int _asked;
	private (int Level, string? Reality) _madeOn;
	private (int X, int Y)? _corner;
	private (MapPlan Plan, int Level, string? Reality, LandArea Area, IReadOnlyList<MapCellsDto> Read)? _stored;
	private IReadOnlyList<TileMapSummaryDto>? _sets;

	public bool Open { get; private set; }

	public LandArea Area { get; private set; } = new(MapSpaces.Square, 0, 0, NewWidth, NewHeight);

	public LandRecipe Recipe { get; set; } = new(1);

	/// <summary>Whether places with a name, an item or a permanent room keep their terrain.</summary>
	public bool Keep { get; set; } = true;

	/// <summary>The key of this land's change in the plan, which is replaced when a setting changes; null when the next land will be a new change.</summary>
	public string? Made { get; private set; }

	/// <summary>Whether the builder is choosing the two corners of the area on the map.</summary>
	public bool Picking { get; private set; }

	/// <summary>Whether the first corner has been chosen.</summary>
	public bool HasCorner => _corner is not null;

	/// <summary>The area to outline on the map. While the corners are being chosen, this is the first corner only.</summary>
	public LandArea? Outline => !Open ? null : !Picking ? Area : _corner is { } corner ? LandArea.Between(Area.Space, corner, corner) : null;

	/// <summary>
	/// Opens the form with the settings the map's land was last made with. The area is the whole of <paramref name="space"/> if that is not too
	/// large.
	/// </summary>
	/// <param name="middle">The place in the middle of the view. On a map that is too large, the area is placed around it.</param>
	public void Show(MapSpaceDto space, string? written, (int X, int Y)? middle)
	{
		Open = true;
		if (Area.Space == space.Kind && Made is not null) return;
		if (written is not null && LandRecipe.Read(written) is LandRecipe last) Recipe = last;
		else Recipe = Recipe with { Seed = Next() };
		var (x, y) = middle ?? (0, 0);
		Area = LandArea.Whole(space) is { Fits: true } whole ? whole
			: LandArea.Whole(space) is null ? new(space.Kind, -NewWidth / 2, -NewHeight / 2, NewWidth, NewHeight)
			: new(space.Kind, x - NewWidth / 2, y - NewHeight / 2, NewWidth, NewHeight);
	}

	public void Hide() => (Open, Picking, _corner) = (false, false, null);

	/// <summary>Sets another area. Land already made on the old area stays in the plan, and the next land is a new change.</summary>
	public void Move(LandArea area)
	{
		if (area == Area) return;
		(Area, Made) = (area, null);
	}

	public void Pick() => (Picking, _corner) = (true, null);

	public void StopPicking() => (Picking, _corner) = (false, null);

	/// <summary>Uses a clicked place as the first corner, or as the second.</summary>
	public void Choose(int x, int y)
	{
		if (_corner is not { } corner)
		{
			_corner = (x, y);
			return;
		}

		Move(LandArea.Between(Area.Space, corner, (x, y)));
		StopPicking();
	}

	/// <summary>A random seed.</summary>
	public static int Next() => Random.Shared.Next(1, 100_000);

	/// <summary>Whether the land made last is still in <paramref name="plan"/>, so that new settings replace it.</summary>
	public bool IsIn(MapPlan plan, int level)
	{
		if (Made is not null && (!plan.Has(Made) || _madeOn != (level, plan.Reality))) Made = null;
		return Made is not null;
	}

	/// <summary>Removes the land made last from the plan.</summary>
	public void TakeOut(MapPlan plan)
	{
		if (Made is { } made) plan.Drop(made);
		Made = null;
	}

	/// <summary>Makes the land and adds it to the plan. If the land made last is still in the plan, it is replaced.</summary>
	public async Task<MapLandState> MakeAsync(MapPlan plan, int level)
	{
		var asked = ++_asked;
		_sets ??= await api.TileSetsAsync() is TileMapsResponse installed ? installed.Sets : null;
		var read = await StoredAsync(plan, level);
		if (asked != _asked) return MapLandState.Overtaken;
		if (read is null) return MapLandState.Unread;
		var again = IsIn(plan, level) ? Made : null;
		var (left, bottom, right, top) = Reach();
		var stored = read.SelectMany(cells => cells.Cells).ToDictionary(cell => (cell.X, cell.Y), cell => cell.Type);
		foreach (var (place, type) in plan.Ground(level, left, bottom, right, top, before: again).Places)
			if (type is null) stored.Remove(place);
			else stored[place] = type;
		var planned = plan.Preview();
		var types = new LandTypes(Recipe, planned.Legend.Select(entry => entry.Type).Concat(stored.Values).ToHashSet(StringComparer.Ordinal), Drawn(planned, level));
		if (types.Missing.Count > 0) return MapLandState.NoTerrain;
		var kept = Keep ? read.SelectMany(cells => plan.Preview(cells).Cells).Where(Stands).SelectMany(Under).ToHashSet() : [];
		var changed = LandMaker.Make(Recipe, types, Area.Space, [.. Area.Places], stored).Places
			.Where(place => !kept.Contains(place.Key) && stored.GetValueOrDefault(place.Key) != place.Value).ToDictionary();
		if (changed.Count == 0)
		{
			TakeOut(plan);
			return MapLandState.Same;
		}

		(Made, _madeOn) = (plan.MakeLand(changed, level, Recipe, again), (level, plan.Reality));
		return MapLandState.Made;
	}

	/// <summary>Selects a cave when the map's tile set has pictures for caves but not for open land, unless the map has land settings already.</summary>
	public async Task SuitAsync(MapPlan plan, int level, string? written)
	{
		if (written is not null || Made is not null) return;
		_sets ??= await api.TileSetsAsync() is TileMapsResponse installed ? installed.Sets : null;
		var planned = plan.Preview();
		if (Lacks(LandKinds.Land) && !Lacks(LandKinds.Cave)) Recipe = Recipe with { Kind = LandKinds.Cave };

		bool Lacks(string kind) =>
			new LandTypes(Recipe with { Kind = kind }, planned.Legend.Select(entry => entry.Type).ToHashSet(StringComparer.Ordinal), Drawn(planned, level)).Missing.Count > 0;
	}

	/// <summary>Whether a place has a name, an item or a permanent room.</summary>
	private static bool Stands(MapCellDto cell) => cell.Name is not null || cell.Tile is not null || cell is { Room: not null, Permanent: true };

	/// <summary>A place, and for an item larger than usual also the places around it that its picture covers.</summary>
	private static IEnumerable<(int X, int Y)> Under(MapCellDto cell)
	{
		var around = cell is { Tile: not null, TileSize: > 1 and var size } ? (int)Math.Ceiling(size) : 0;
		return from x in Enumerable.Range(cell.X - around, 2 * around + 1) from y in Enumerable.Range(cell.Y - around, 2 * around + 1) select (x, y);
	}

	/// <summary>The terrain types the level's tile set has pictures for; null when it has no tile set, and so no limit.</summary>
	private HashSet<string>? Drawn(MapDto map, int level) => map.Tiles?.At(level).Set is { } key && _sets?.FirstOrDefault(set => set.Key == key) is { } found
		? [.. found.Grounds.SelectMany(ground => ground.Types), .. map.Legend.Where(entry => entry.Tile is not null).Select(entry => entry.Type)]
		: null;

	/// <summary>The rectangle around the area and the places beside it, which the new land is matched to.</summary>
	private (int Left, int Bottom, int Right, int Top) Reach()
	{
		var places = Area.Places.ToList();
		return (places.Min(place => place.X) - LandMaker.Rim, places.Min(place => place.Y) - LandMaker.Rim,
			places.Max(place => place.X) + LandMaker.Rim, places.Max(place => place.Y) + LandMaker.Rim);
	}

	/// <summary>The places stored in the area and beside it. They are read once for each area; null when the server did not answer.</summary>
	private async Task<IReadOnlyList<MapCellsDto>?> StoredAsync(MapPlan plan, int level)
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
