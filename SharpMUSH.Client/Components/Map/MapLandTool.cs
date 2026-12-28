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
public sealed class MapLandTool(WorldMapService api) : MapGroundTool(api, new(MapSpaces.Square, 0, 0, NewWidth, NewHeight))
{
	/// <summary>The size of the area the form starts with on an empty map.</summary>
	private const int NewWidth = 48, NewHeight = 32;

	private int _asked;
	private (int Level, string? Reality) _madeOn;

	public LandRecipe Recipe { get; set; } = new(1);

	/// <summary>Whether places with a name, an item or a permanent room keep their terrain.</summary>
	public bool Keep { get; set; } = true;

	/// <summary>The key of this land's change in the plan, which is replaced when a setting changes; null when the next land will be a new change.</summary>
	public string? Made { get; private set; }

	/// <summary>
	/// Opens the form with the settings the map's land was last made with. The area is the whole of <paramref name="space"/> if that is not too
	/// large.
	/// </summary>
	/// <param name="middle">The place in the middle of the view. On a map that is too large, the area is placed around it.</param>
	public void Show(MapSpaceDto space, string? written, (int X, int Y)? middle)
	{
		Show();
		if (Area.Space == space.Kind && Made is not null) return;
		if (written is not null && LandRecipe.Read(written) is LandRecipe last) Recipe = last;
		else Recipe = Recipe with { Seed = Next() };
		var (x, y) = middle ?? (0, 0);
		Area = LandArea.Whole(space) is { Fits: true } whole ? whole
			: LandArea.Whole(space) is null ? new(space.Kind, -NewWidth / 2, -NewHeight / 2, NewWidth, NewHeight)
			: new(space.Kind, x - NewWidth / 2, y - NewHeight / 2, NewWidth, NewHeight);
	}

	/// <summary>Land made in the old area stays in the plan, and what is made next is a new change.</summary>
	private protected override void Moved() => Made = null;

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
		await ReadSetsAsync();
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
		await ReadSetsAsync();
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
}
