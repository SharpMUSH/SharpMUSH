using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Editing the World map: the plan of changes, what is chosen together, and the tools over the map.</summary>
public sealed partial class MapEditing(WorldMapState map, WorldMapService game, GameCommandService commands, IStringLocalizer<SharedResource> loc, IMapScreen screen)
{
	/// <summary>The map is being edited.</summary>
	public bool Active { get; private set; }

	/// <summary>The changes planned; null while the map is not being edited.</summary>
	public MapPlan? Plan { get; private set; }

	/// <summary>The map as the plan will leave it.</summary>
	public MapLayout? Preview { get; private set; }

	/// <summary>What became of each change of the plan that ran last; null when none ran.</summary>
	public IReadOnlyList<MapApplied>? Applied { get; internal set; }

	/// <summary>A plan that ran, and what was chosen on the map then.</summary>
	public sealed record Ran(MapRun Run, MapPlan? Plan, int Level, string? Selected, IReadOnlyList<string> Group, (double X, double Y)? Cell);

	/// <summary>The plan that ran last, while the map could not be read again since.</summary>
	public Ran? Unread { get; internal set; }

	/// <summary>What was painted is being undone.</summary>
	public bool PuttingBack { get; private set; }

	/// <summary>The rooms chosen together, when there is more than one; <see cref="WorldMapState.Selected"/> is null then.</summary>
	public HashSet<string> Group { get; } = [];

	/// <summary>The places of a map of joined places chosen together, when there is more than one; <see cref="WorldMapState.Cell"/> is null then.</summary>
	public HashSet<(int X, int Y)> Places { get; } = [];

	/// <summary>How many times something was chosen on the map while editing.</summary>
	public int Choices { get; internal set; }

	public MapWallTool Walls { get; private set; } = new();

	public MapDrawTool Draw { get; } = new();

	/// <summary>Draws the area for a new town or building.</summary>
	public MapDrawTool Box { get; } = new();

	/// <summary>What the last drag did, or why it did nothing, for the bar over the map.</summary>
	public string? Note { get; internal set; }

	/// <summary>The reality that was on show when editing began, to go back to.</summary>
	private string? _looked;
	private bool _starting;

	/// <summary>Where the last place was added along a line: the next one is joined to it.</summary>
	private (int X, int Y)? _lastAdded;

	/// <summary>Changes planned and not yet applied, which nothing but this page holds.</summary>
	public bool Unapplied => Active && Plan?.Changes.Count > 0 || Unread is { Plan: not null, Run.Left.Count: > 0 };

	/// <summary>The places read for the view, with what the plan puts on them.</summary>
	public MapCellsDto? ShownCells()
	{
		if (!Active || Plan is null || map.Cells is null) return map.Cells;
		Plan.Stored = map.Cells;
		return Plan.Preview(map.Cells);
	}

	/// <summary>
	/// Starts editing. Someone looking at the first reality changes the map for every one, as on a map with none; someone
	/// looking at another changes that one.
	/// </summary>
	public async Task StartAsync()
	{
		// A press while an earlier one is still reading the map starts nothing again.
		if (map.Layout is null || Active || _starting) return;
		// A plan is made on the map as the game has it, never on one kept from before the browser was reloaded.
		_starting = true;
		await game.CheckedAsync();
		await map.Refreshing;
		_starting = false;
		if (map.Layout is null) return;
		_looked = map.Layout.Map.Reality;
		if (_looked is not null && _looked == map.Layout.Map.Realities[0].Layer)
		{
			_starting = true;
			var read = await map.ShowRealityAsync(MapRealities.Every);
			_starting = false;
			if (!read) screen.Fail(loc["WidUnavailable"]);
			// Nor does it start when the reader chose another reality meanwhile.
			if (map.Reality != MapRealities.Every) return;
		}
		Start();
	}

	private void Start()
	{
		if (map.Layout is null) return;
		(Active, Plan, map.Cell, Applied) = (true, new MapPlan(map.Layout.Map), null, null);
		map.Way.Forget();
		Preview = new MapLayout(Plan.Preview());
		map.FitAgain();
		map.Pictures.Freshen();
	}

	/// <summary>Stops editing, and goes back to the reality that was on show before.</summary>
	public async Task LeaveAsync()
	{
		Stop();
		if (_looked is { } looked && looked != map.Reality) await map.ShowRealityAsync(looked);
	}

	/// <summary>Drops the plan, and everything chosen and drawn for it.</summary>
	public void Stop()
	{
		Walls = new();
		Draw.Use(null);
		Note = null;
		Group.Clear();
		Places.Clear();
		_lastAdded = null;
		(Active, Plan, Preview, map.Cell, Sight) = (false, null, null, null, null);
		(SeenBy, _seen, SeenProblem) = (null, null, null);
		map.Pictures.Unplan();
		map.FitAgain();
		map.Pictures.Freshen();
	}

	/// <summary>The map is shown in another reality, as <paramref name="read"/>: the plan goes on over it.</summary>
	public void Turn(MapDto read)
	{
		if (Plan is null) return;
		Plan.Turn(read);
		Preview = new MapLayout(Plan.Preview());
	}

	/// <summary>The plan changed: draw the map as it now will be, and choose the room it names, on its level.</summary>
	public Task PlanChangedAsync(string? room)
	{
		if (Plan is null) return Task.CompletedTask;
		Plan.Keep();
		var bare = map.Shown.Space is { Levels.Count: 0 };
		Preview = new MapLayout(Plan.Preview());
		// On an empty map, zoom to show all of the new land.
		if (bare && Preview.Space is { Levels.Count: > 0 }) (map.Fit, map.Around) = (true, WorldMapState.FirstView(Preview));
		// A world map's place stays chosen, for the next change to it; elsewhere the cell is dug or left.
		if (Preview.Space is null) map.Cell = null;
		if (room is not null && Preview.Rooms.TryGetValue(room, out var placed))
		{
			(map.Selected, map.Level) = (room, placed.Placed ? placed.Level : map.Level);
			Group.Clear();
		}
		// A room taken off the map, or one whose digging was undone, is chosen no longer.
		if (map.Selected is { } chosen && !Preview.Rooms.ContainsKey(chosen)) map.Selected = null;
		if (Group.RemoveWhere(id => !Preview.Rooms.ContainsKey(id)) > 0 && Group.Count < 2) Choose([.. Group]);
		if (!Preview.Levels.Contains(map.Level) && Preview.Rooms.Count > 0) map.Level = Preview.Levels[0];
		// A joined place whose adding or moving was undone is chosen no longer.
		if (Joining && map.Cells?.Level == map.Level && ShownCells() is { } shown)
		{
			var there = shown.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
			if (Places.RemoveWhere(place => !there.Contains(place)) > 0 && Places.Count < 2) ChoosePlaces([.. Places]);
			if (_lastAdded is { } last && !there.Contains(last)) _lastAdded = null;
		}
		// New land can make the map larger, so read the places again up to the new edges.
		return map.ReadCellsAsync();
	}

	public Task UndoAsync() => Plan?.Undo() == true ? TurnedAsync() : Task.CompletedTask;

	public Task RedoAsync() => Plan?.Redo() == true ? TurnedAsync() : Task.CompletedTask;

	private Task TurnedAsync()
	{
		// The walls drawn or changed last may have been selected.
		Walls.Selected.Clear();
		Note = null;
		// Colours or an effect being tried were for the plan as it was.
		map.Pictures.StopTrying();
		return PlanChangedAsync(null);
	}

	/// <summary>The plan ran, all of it or a part: read the map again and keep editing it from there, with the changes that did not run.</summary>
	public Task AppliedAsync(MapRun run) => CarryOnAsync(new(run, Plan, map.Level, map.Selected, [.. Group], map.Cell));

	public async Task CarryOnAsync(Ran ran)
	{
		var (run, plan, level, selected, group, cell) = ran;
		var applied = run.Applied;
		await map.LoadMapAsync();
		(Applied, map.Fit, map.Untouched) = (applied, false, false);
		if (map.Layout is null)
		{
			// The plan waits until the map can be read, unless the map is gone.
			if (!map.Missing) Unread = ran;
			return;
		}
		if (map.Layout.Levels.Contains(level)) map.Level = level;
		Start();
		if (plan is not null && run.Left.Count > 0)
		{
			Plan = plan.Left(map.Layout.Map, run.Made, run.Left);
			Preview = new MapLayout(Plan.Preview());
		}
		if (group.Count > 0) Choose([.. group.Select(Real)]);
		else if (selected is not null && map.Shown.Rooms.ContainsKey(Real(selected))) map.Selected = Real(selected);
		if (map.Layout.Space is not null) map.Cell = cell;
		Applied = applied;

		// A room that was dug is chosen as the room it became.
		string Real(string room) => run.Made.TryGetValue(room, out var id) ? id.Split(':')[0] : room;
	}

	/// <summary>Undoes the painting of <paramref name="applied"/>, last change first. Stops at the first step the game refuses.</summary>
	public async Task PutBackAsync(IReadOnlyList<MapApplied> applied)
	{
		PuttingBack = true;
		var undone = new List<MapApplied>();
		foreach (var change in applied.Where(change => change.Undo.Count > 0).Reverse())
		{
			var title = loc["NavMapUndone", change.Title].Value;
			if (undone.LastOrDefault() is { State: not MapAppliedState.Done })
			{
				undone.Add(new(title, MapAppliedState.NotRun, null));
				continue;
			}

			var error = await RunStepsAsync(change.Undo);
			undone.Add(new(title, error is null ? MapAppliedState.Done : MapAppliedState.Failed, error));
		}

		PuttingBack = false;
		await AppliedAsync(new(undone, new Dictionary<string, string>(), new HashSet<string>()));
	}

	/// <summary>Runs <paramref name="steps"/> as the character. Null when every step worked, otherwise the game's message.</summary>
	private async Task<string?> RunStepsAsync(IReadOnlyList<MapStep> steps)
	{
		foreach (var step in steps)
		{
			switch (await commands.RunAsync(step.Command, step.Check, map.CharacterId))
			{
				case PortalCommandResponse answer when MapPlan.Worked(step, answer.Result): break;
				case PortalCommandResponse answer: return answer.Output.LastOrDefault() ?? step.Command;
				case ApiFailure failure: return failure.Message;
			}
		}

		return null;
	}
}
