using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The state of the form that makes a dungeon: the area, the settings, and the change it made in the plan.</summary>
public sealed class MapDungeonTool(WorldMapService api) : MapGroundTool(api, new(MapSpaces.Square, 0, 0, NewWidth, NewHeight))
{
	/// <summary>The size of the area the form starts with.</summary>
	private const int NewWidth = 32, NewHeight = 20;

	/// <summary>The space left between a new dungeon and what is painted on the map.</summary>
	private const int Beside = 3;

	private int _asked;
	private (int Level, string? Reality) _madeOn;

	public DungeonRecipe Recipe { get; set; } = new(1);

	/// <summary>The dungeon made last; null when there is none, or its area was changed.</summary>
	public MadeDungeon? Dungeon { get; private set; }

	/// <summary>The key of this dungeon's change in the plan, which is replaced when a setting changes; null when the next one will be a new change.</summary>
	public string? Made { get; private set; }

	/// <summary>Whether a dungeon can have the size of the area.</summary>
	public bool Fits => Area is { Width: >= DungeonRecipe.LeastSide and <= DungeonRecipe.MostSide, Height: >= DungeonRecipe.LeastSide and <= DungeonRecipe.MostSide };

	/// <summary>Opens the form, with an area beside everything that is painted on the map.</summary>
	public void Show(MapSpaceDto space)
	{
		Show();
		if (Made is not null) return;
		Recipe = Recipe with { Seed = Next() };
		Area = LandArea.Whole(space) is { } whole ? new(space.Kind, whole.X + whole.Width + Beside, whole.Y, NewWidth, NewHeight) : new(space.Kind, 0, 0, NewWidth, NewHeight);
	}

	/// <summary>A dungeon made in the old area stays in the plan, and what is made next is a new change.</summary>
	private protected override void Moved() => (Made, Dungeon) = (null, null);

	/// <summary>Whether the dungeon made last is still in <paramref name="plan"/>, so that new settings replace it.</summary>
	public bool IsIn(MapPlan plan, int level)
	{
		if (Made is not null && (!plan.Has(Made) || _madeOn != (level, plan.Reality))) Moved();
		return Made is not null;
	}

	/// <summary>Removes the dungeon made last from the plan.</summary>
	public void TakeOut(MapPlan plan)
	{
		if (Made is { } made) plan.Drop(made);
		Moved();
	}

	/// <summary>Makes the dungeon and adds it to the plan. If the one made last is still in the plan, it is replaced.</summary>
	public async Task<MapLandState> MakeAsync(MapPlan plan, int level)
	{
		var asked = ++_asked;
		await ReadSetsAsync();
		var read = await StoredAsync(plan, level);
		if (asked != _asked) return MapLandState.Overtaken;
		if (read is null) return MapLandState.Unread;
		var types = new DungeonTypes(Recipe, Drawn(plan.Preview(), level));
		if (!types.HasFloor) return MapLandState.NoTerrain;
		var recipe = types.In(Recipe with { Width = Area.Width, Height = Area.Height });
		var again = IsIn(plan, level) ? Made : null;
		Dungeon = DungeonMaker.Make(recipe, types, Area.X, Area.Y);
		(Made, _madeOn) = (plan.MakeDungeon(Dungeon, Area, level, recipe, Stood(plan, level, read, again), again), (level, plan.Reality));
		return MapLandState.Made;
	}

	/// <summary>The walls and doors on the sides of the area's places, with the changes in the plan before this dungeon.</summary>
	private MapCellsDto Stood(MapPlan plan, int level, IReadOnlyList<MapCellsDto> read, string? again)
	{
		var (right, top) = (Area.X + Area.Width - 1, Area.Y + Area.Height - 1);
		var stored = new MapCellsDto(level, Area.X, Area.Y, right, top, [], [.. read.SelectMany(cells => cells.Walls).Distinct().Where(wall => Touches(wall.X, wall.Y, wall.Side))], false)
		{
			Panes = [.. read.SelectMany(cells => cells.Panes).Distinct().Where(pane => Touches(pane.X, pane.Y, pane.Side))],
		};
		var planned = plan.SidesBefore(stored, again);
		return planned with
		{
			Walls = [.. planned.Walls.Where(wall => Touches(wall.X, wall.Y, wall.Side))],
			Panes = [.. planned.Panes.Where(pane => Touches(pane.X, pane.Y, pane.Side))],
		};

		bool Touches(int x, int y, string side)
		{
			if (side is "u" or "d") return false;
			var (beyondX, beyondY, _) = MapSides.Beyond(Area.Space, x, y, side);
			return Within(x, y) || Within(beyondX, beyondY);
		}

		bool Within(int x, int y) => x >= Area.X && x <= right && y >= Area.Y && y <= top;
	}
}
