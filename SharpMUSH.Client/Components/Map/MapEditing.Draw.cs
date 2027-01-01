using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <remarks>The tools over the map, and choosing, digging and joining rooms with them.</remarks>
public sealed partial class MapEditing
{
	/// <summary>An item is being placed, or a corner of an area, so a press on the map goes to the builder's panel.</summary>
	public bool Placing => Active && screen.Builder is { Placing: true };

	/// <summary>The wall tools are over the map: it is being edited, and its places have sides to draw on.</summary>
	public bool Walling => Active && Plan is not null && map.Shown is { Space: not null, HasWays: false } && !Placing && screen.Builder is not { Reviewing: true };

	/// <summary>The room tools are over the map: it is being edited, and it is a map of rooms.</summary>
	public bool Rooming => Active && Plan is not null && map.Shown.Space is null && !Placing && screen.Builder is not { Reviewing: true };

	/// <summary>The tools for joined places are over the map: it is being edited, and its places are joined by ways.</summary>
	public bool Joining => Active && Plan is not null && map.Shown is { Space: not null, HasWays: true } && !Placing && screen.Builder is not { Reviewing: true };

	public bool DrawingArea => Active && screen.Builder is { DrawsArea: true };

	/// <summary>The drawing tools, on the map, level and reality on show.</summary>
	public MapDrawTool DrawTool => Draw.On(map.Shown.Map.Map.Id, map.Level, map.Reality);

	/// <summary>A wall tool was chosen. Choosing one ends placing an item and painting.</summary>
	public void WallTool()
	{
		Draw.Use(null);
		Note = null;
		if (screen.Builder is { Placing: true } builder) builder.StopPlacing();
	}

	/// <summary>The builder started or stopped placing an item, which ends drawing walls; starting scrolls the map into view.</summary>
	public async Task PlacingAsync()
	{
		if (Draw.Paints) Walls.Use(null);
		if (Draw.Paints) Note = null;
		if (!Placing) return;
		Walls.Use(null);
		Draw.Use(null);
		Box.Use(MapDrawShape.Frame);
		// The page draws the bar over the map first.
		await Task.Yield();
		await screen.ScrollToPlacingAsync();
	}

	public Task SelectCell((double X, double Y) cell)
	{
		Choices++;
		map.Cell = cell;
		Group.Clear();
		Places.Clear();
		_lastAdded = null;
		if (Joining)
		{
			// A free spot is marked too: the panel offers a place on it.
			(map.Place, map.Selected) = (((int)cell.X, (int)cell.Y), null);
			PlaceTool();
		}
		return screen.Builder is { Placing: true } builder && map.Layout?.Space is not null ? builder.PlaceAsync((int)cell.X, (int)cell.Y) : Task.CompletedTask;
	}

	/// <summary>A builder dragged a room or its corner, or moved it by keys: the plan takes its new place, and size if that changed.</summary>
	public async Task ReshapeAsync((string Room, MapReshape To) change)
	{
		if (Plan is null) return;
		var (room, to) = change;
		Plan.Move(Preview ?? new MapLayout(Plan.Preview()), room, to.X, to.Y, to.Z);
		if (to.Width is { } width && to.Height is { } height) Plan.Size(room, width, height);
		map.Cell = null;
		await PlanChangedAsync(room);
	}

	/// <summary>A builder dragged what stands on a place to another.</summary>
	public Task MoveItemAsync((MapCellDto From, int X, int Y) move)
	{
		if (Plan is null || ShownCells()?.Cells.FirstOrDefault(cell => cell.X == move.X && cell.Y == move.Y) is not { } to) return Task.CompletedTask;
		Plan.MoveItem(move.From, to, map.Level);
		ChoosePlace((move.X, move.Y));
		return PlanChangedAsync(null);
	}

	/// <summary>Something was drawn with a tool: rooms are dug, joined or chosen, or terrain is painted.</summary>
	public async Task DrawAsync(MapDrawn drawn)
	{
		if (Plan is null) return;
		Note = null;
		if (DrawingArea)
		{
			await screen.Builder!.AreaDrawnAsync(drawn.Cells);
			return;
		}
		if (drawn.Shape == MapDrawShape.Paste)
		{
			if (drawn.Point is { } point) await PasteAsync(point);
			else if (drawn.Cells is [var (x, y)]) await PasteAsync((x, y));
			return;
		}
		if (Joining)
		{
			await DrawPlacesAsync(drawn);
			return;
		}
		switch (drawn.Shape)
		{
			case MapDrawShape.Choose:
				Choose(drawn.Add ? [.. Group, .. map.Selected is { } one ? [one] : Array.Empty<string>(), .. drawn.Rooms] : drawn.Rooms);
				// What was chosen is dragged next.
				if (!drawn.Add && Group.Count > 1) Draw.Use(null);
				break;
			case MapDrawShape.Places:
				ChooseLand(drawn.Cells, drawn.Add);
				break;
			case MapDrawShape.Connect:
				await ConnectAsync(drawn.Rooms);
				break;
			case MapDrawShape.Path or MapDrawShape.Block:
				await DigAsync(drawn);
				break;
			default:
				if (screen.Builder is not null) await screen.Builder.PaintAsync(drawn.Cells);
				break;
		}
		if (Note is { } note) await screen.AnnounceAsync(note);
	}

	private async Task DigAsync(MapDrawn drawn)
	{
		var pattern = Draw.Pattern.Trim() is { Length: > 0 } typed ? typed : loc["NavMapDrawName"].Value;
		if (MapPlan.RoomNameProblem(pattern) is not null) return;
		IReadOnlyList<string> dug;
		if (!map.Shown.IsGraph) dug = Plan!.DigCells(map.Shown, map.Level, drawn.Cells, drawn.Shape == MapDrawShape.Block, pattern, map.Selected, Draw.OneWay);
		else if (drawn.Point is var (x, y))
		{
			var from = drawn.Rooms.FirstOrDefault() ?? map.Selected;
			dug = [Plan!.DigAt(map.Shown, x, y, pattern, from is not null && map.Shown.Rooms.TryGetValue(from, out var room) && room is { Region: false, Room.Editable: true } ? from : null, Draw.OneWay)];
		}
		else
		{
			if (drawn.Rooms.Count > 1) await ConnectAsync(drawn.Rooms);
			else if (drawn.Rooms is [var pressed]) Choose([pressed]);
			return;
		}
		if (dug.Count == 0 && drawn.Cells.Count == 1 && MapDrawStroke.RoomAt(map.Shown, map.Level, (drawn.Cells[0].X + 0.5) * MapLayout.Cell, -(drawn.Cells[0].Y + 0.5) * MapLayout.Cell) is { } there)
		{
			Choose([there]);
			return;
		}
		await PlanChangedAsync(dug is [var single] ? single : null);
		if (dug.Count == 0) return;
		Choose(dug);
		if (dug.Count == 1)
		{
			// The name is typed right away, over the one the room got.
			if (drawn.Mouse) screen.Builder?.NameNext();
		}
		else Note = loc["NavMapDrawDug", dug.Count];
	}

	private async Task ConnectAsync(IReadOnlyList<string> rooms)
	{
		if (rooms.Count < 2)
		{
			Note = loc["NavMapDrawConnectTwo"];
			return;
		}
		if (rooms.Any(id => map.Shown.Rooms.TryGetValue(id, out var room) && !room.Room.Editable))
		{
			Note = loc["NavMapDrawConnectLocked"];
			return;
		}
		var joined = Plan!.Connect(map.Shown, rooms, Draw.OneWay);
		Note = joined switch
		{
			0 => loc["NavMapDrawConnectNone"],
			1 when rooms.Count == 2 => loc["NavMapDrawConnected", map.Shown.Rooms[rooms[0]].Room.Name, map.Shown.Rooms[rooms[1]].Room.Name],
			_ => loc["NavMapDrawConnectedMany", joined],
		};
		await PlanChangedAsync(null);
	}

	/// <summary>Chooses these rooms and nothing else; several of them together.</summary>
	public void Choose(IReadOnlyList<string> rooms)
	{
		var chosen = rooms.Where(map.Shown.Rooms.ContainsKey).Distinct().ToList();
		Group.Clear();
		Places.Clear();
		_lastAdded = null;
		(map.Selected, map.Cell, map.Place) = (chosen is [var one] ? one : null, null, null);
		if (chosen.Count > 1) Group.UnionWith(chosen);
		Choices++;
	}

	/// <summary>Takes a room into those chosen, or out when it is one of them.</summary>
	public void AddToGroup(string room)
	{
		var chosen = map.Selected is { } one ? [one] : Group.ToHashSet();
		if (!chosen.Remove(room)) chosen.Add(room);
		Choose([.. chosen]);
	}

	public async Task MoveGroupAsync((double X, double Y) by)
	{
		if (Plan is null || by == (0, 0)) return;
		if (!Plan.MoveTogether(map.Shown, Group, by.X, by.Y))
		{
			Note = loc["NavMapGroupBlocked"];
			await screen.AnnounceAsync(Note);
			return;
		}
		Note = null;
		await PlanChangedAsync(null);
	}

	/// <summary>Takes the chosen rooms the builder may change off the map.</summary>
	private Task RemoveChosenAsync()
	{
		var rooms = (map.Selected is { } one ? [one] : Group.ToList()).Where(id => map.Shown.Rooms.TryGetValue(id, out var room) && room is { Region: false, Room.Editable: true }).ToList();
		foreach (var room in rooms) Plan!.Remove(room);
		if (rooms.Count > 0) Note = rooms.Count == 1 ? null : loc["NavMapGroupTakenOff", rooms.Count].Value;
		return rooms.Count > 0 ? PlanChangedAsync(null) : Task.CompletedTask;
	}

	public Task DrawWallsAsync(IReadOnlyList<MapSide> sides) => WallsAsync(Plan!.DrawSides(sides, map.Level, Walls.Brush, Walls.Reason));

	public Task ChangeWallsAsync(MapWallBrush brush)
	{
		var changed = Plan!.ChangeSides(Walls.Selected, map.Level, brush, "");
		if (brush == MapWallBrush.Erase) Walls.Selected.Clear();
		return WallsAsync(changed);
	}

	public Task TurnWallsAsync() => WallsAsync(Plan!.TurnSides(Walls.Selected, map.Level));

	private Task WallsAsync(bool changed) => changed ? PlanChangedAsync(null) : Task.CompletedTask;
}
