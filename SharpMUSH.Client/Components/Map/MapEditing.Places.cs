using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <remarks>Maps whose places are joined by ways: choosing, adding, joining and moving the places.</remarks>
public sealed partial class MapEditing
{
	/// <summary>The joined place that the next one added is joined to: the one added last, else the one chosen.</summary>
	public (int X, int Y)? JoinFrom => _lastAdded ?? (map.Cell is var (x, y) ? ((int)x, (int)y) : null);

	/// <summary>A tool was chosen. New places start with the terrain of the place chosen, else the first the map has.</summary>
	public void PlaceTool()
	{
		Note = null;
		if (Draw.Terrain.Length > 0 || ShownCells() is not { } cells) return;
		Draw.Terrain = cells.Cells.FirstOrDefault(cell => JoinFrom == (cell.X, cell.Y))?.Type ?? MapTerrainSelect.Known(map.Shown.Map.Legend, cells).FirstOrDefault() ?? "";
	}

	/// <summary>Joined places were drawn, chosen or joined with a tool.</summary>
	private async Task DrawPlacesAsync(MapDrawn drawn)
	{
		if (ShownCells() is not { } cells || cells.Level != map.Level) return;
		switch (drawn.Shape)
		{
			case MapDrawShape.Choose:
				ChoosePlaces(drawn.Add ? [.. PlacesChosen(), .. drawn.Cells] : drawn.Cells);
				// What was chosen is dragged next.
				if (!drawn.Add && Places.Count > 1) Draw.Use(null);
				break;
			case MapDrawShape.Connect when drawn.Cells.Count < 2:
				Note = loc["NavMapSpotsConnectTwo"];
				break;
			case MapDrawShape.Connect:
				Note = Plan!.ConnectPlaces(cells, drawn.Cells, Draw.OneWay) is > 0 and var joined ? loc["NavMapSpotsConnected", joined] : loc["NavMapSpotsConnectNone"];
				await PlanChangedAsync(null);
				break;
			case MapDrawShape.Path when drawn.Cells is [var pressed] && cells.Cells.Any(cell => (cell.X, cell.Y) == pressed):
				ChoosePlaces([pressed]);
				break;
			case MapDrawShape.Path or MapDrawShape.Block:
				await AddPlacesAsync(cells, drawn.Cells, drawn.Shape == MapDrawShape.Block, drawn.Mouse);
				break;
		}
		if (Note is { } note) await screen.AnnounceAsync(note);
	}

	private async Task AddPlacesAsync(MapCellsDto cells, IReadOnlyList<(int X, int Y)> spots, bool block, bool mouse)
	{
		if (Draw.Terrain.Trim().Length == 0 || !MapTerrainSelect.Valid(Draw.Terrain))
		{
			Note = loc["NavMapSpotsTerrainFirst"];
			return;
		}
		if (MapPlan.RoomNameProblem(Draw.Pattern) == "character") return;
		// A line that starts on a place goes on from there.
		var from = !block && cells.Cells.Any(cell => (cell.X, cell.Y) == spots[0]) ? null : JoinFrom;
		var added = Plan!.AddPlaces(cells, spots, block, Draw.Apart, Draw.Terrain, Draw.Pattern, from, Draw.OneWay);
		await PlanChangedAsync(null);
		if (added.Places.Count == 0)
		{
			Note = added.Joined > 0 ? loc["NavMapSpotsConnected", added.Joined] : loc["NavMapSpotsConnectNone"];
			return;
		}
		ChoosePlaces(added.Places);
		if (!block) _lastAdded = spots[^1];
		// The name is typed right away, over the one the place got.
		if (added.Places.Count > 1) Note = loc["NavMapSpotsAdded", added.Places.Count];
		else if (mouse) screen.Builder?.NameNext();
	}

	/// <summary>Adds a place on the free spot chosen, joined to none.</summary>
	public async Task AddPlaceHereAsync()
	{
		if (map.Cell is not var (x, y) || ShownCells() is not { } cells || cells.Level != map.Level) return;
		Plan!.AddPlaces(cells, [((int)x, (int)y)], false, 1, Draw.Terrain, "", null, false);
		Choices++;
		await PlanChangedAsync(null);
		ChoosePlaces([((int)x, (int)y)]);
	}

	private IReadOnlyList<(int X, int Y)> PlacesChosen() => map.Cell is var (x, y) ? [((int)x, (int)y)] : [.. Places];

	/// <summary>The place at (x, y), chosen from a list beside the map.</summary>
	public void ChoosePlace((int X, int Y) place) => (map.Cell, map.Place, map.Selected) = (place, place, null);

	/// <summary>Chooses these joined places and nothing else; several of them together.</summary>
	private void ChoosePlaces(IReadOnlyList<(int X, int Y)> places)
	{
		var chosen = places.Distinct().ToList();
		Choose([]);
		if (chosen is [var one]) (map.Cell, map.Place) = (one, one);
		else Places.UnionWith(chosen);
	}

	/// <summary>Takes a joined place into those chosen, or out when it is one of them.</summary>
	public void AddToPlaces((int X, int Y) place)
	{
		var chosen = PlacesChosen().Where(there => ShownCells()?.Cells.Any(cell => (cell.X, cell.Y) == there) == true).ToHashSet();
		if (!chosen.Remove(place)) chosen.Add(place);
		ChoosePlaces([.. chosen]);
	}

	/// <summary>A joined place was dragged, or moved by keys, and the others chosen with it move along.</summary>
	public async Task<bool> MovePlaceAsync((int X, int Y) place, int east, int north)
	{
		if (!Places.Contains(place)) ChoosePlaces([place]);
		var moved = await MoveChosenAsync(east, north, 0);
		// The map asks for an answer, so nothing else redraws the page.
		screen.Redraw();
		return moved;
	}

	public Task MovePlacesAsync((int East, int North, int Up) by) => MoveChosenAsync(by.East, by.North, by.Up);

	private async Task<bool> MoveChosenAsync(int east, int north, int up)
	{
		if (Plan is null || ShownCells() is not { } cells || cells.Level != map.Level || (east, north, up) == (0, 0, 0)) return false;
		var chosen = PlacesChosen().ToHashSet();
		Note = null;
		if (await BeyondAsync(cells, chosen) || !cells.Cells.Any(cell => chosen.Contains((cell.X, cell.Y)))) return false;
		if (cells.Cells.Count(cell => chosen.Contains((cell.X, cell.Y))) > MapPlan.MostMoved)
		{
			Note = loc["NavMapSpotsTooMany", MapPlan.MostMoved];
			await screen.AnnounceAsync(Note);
			return false;
		}
		if (Plan.MovePlaces(cells, chosen, east, north, up) is var (x, y))
		{
			Note = loc["NavMapSpotsBlocked", x, y];
			await screen.AnnounceAsync(Note);
			return false;
		}
		map.Level += up;
		ChoosePlaces([.. chosen.Select(place => (place.X + east, place.Y + north))]);
		await PlanChangedAsync(null);
		return true;
	}

	/// <summary>
	/// Whether some of the places <paramref name="chosen"/> are outside the part of the map that was read, because the view went elsewhere. A
	/// change would then reach only the others, so the builder is told and nothing changes.
	/// </summary>
	private async Task<bool> BeyondAsync(MapCellsDto cells, HashSet<(int X, int Y)> chosen)
	{
		var there = cells.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
		if (!chosen.Any(place => (place.X < cells.Left || place.X > cells.Right || place.Y < cells.Bottom || place.Y > cells.Top) && !there.Contains(place))) return false;
		Note = loc["NavMapSpotsBeyond"];
		await screen.AnnounceAsync(Note);
		return true;
	}

	public async Task ErasePlacesAsync()
	{
		var chosen = PlacesChosen().ToHashSet();
		if (Plan is null || ShownCells() is not { } cells || cells.Level != map.Level || await BeyondAsync(cells, chosen) || !cells.Cells.Any(cell => chosen.Contains((cell.X, cell.Y)))) return;
		Plan.ErasePlaces(cells, chosen);
		ChoosePlaces([]);
		await PlanChangedAsync(null);
		Note = loc["NavMapSpotsErased", chosen.Count];
		await screen.AnnounceAsync(Note);
	}
}
