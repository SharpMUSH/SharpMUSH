namespace SharpMUSH.Client.Components.Map;

/// <remarks>Copying, cutting, pasting and erasing what is chosen.</remarks>
public sealed partial class MapEditing
{
	public bool CanCopy => Walling ? LandChosen().Count > 0
		: Joining ? PlacesChosen().Count > 0
		: RoomsChosen().Any(id => map.Shown.Rooms.TryGetValue(id, out var room) && room is { Placed: true, Region: false } && room.Level == map.Level);

	/// <summary>The chosen place or cell, to paste on without a pointer. A map of joined places has it only where no place is.</summary>
	public (double X, double Y)? PasteSpot => map.Shown.IsGraph || Joining && map.Cell is var (x, y) && ShownCells()?.Cells.Any(cell => (cell.X, cell.Y) == ((int)x, (int)y)) == true ? null : map.Cell;

	/// <summary>What was copied can be pasted on the map on show.</summary>
	private bool Fits => Draw.Copied?.Kind == MapStamp.KindOf(map.Shown);

	/// <summary>Why no places are cut or erased: the places of a world map belong to every reality, not to the one being changed.</summary>
	public string? CutProblem => Walling && Plan!.Reality is not null ? loc["NavMapCutReality"].Value : null;

	/// <summary>The places of a world map that are copied, cut or erased: those chosen with the box, else the one place chosen.</summary>
	private IReadOnlySet<(int X, int Y)> LandChosen() => DrawTool.Chosen.Count > 0 ? Draw.Chosen
		: map.Cell is var (x, y) && ShownCells() is { } cells && cells.Cells.Any(cell => (cell.X, cell.Y) == ((int)x, (int)y)) ? new HashSet<(int, int)> { ((int)x, (int)y) }
		: new HashSet<(int, int)>();

	private IReadOnlySet<string> RoomsChosen() => map.Selected is { } one ? new HashSet<string> { one } : Group;

	/// <summary>Starts choosing or pasting places on the map, or stops when that is what goes on.</summary>
	public Task UsePasteAsync(MapDrawShape shape)
	{
		Draw.Use(Draw.Shape == shape ? null : shape);
		Walls.Use(null);
		Note = null;
		return Task.CompletedTask;
	}

	public void TurnCopied(Func<string, MapTurn> by) => (Draw.Copied, Note) = (Draw.Copied?.Turned(by), null);

	/// <summary>The builder typed the corners of the box of places to choose.</summary>
	public async Task ChooseAreaAsync((int X, int Y, int ToX, int ToY) box)
	{
		if (!Walling || ShownCells() is not { } cells) return;
		if (Draw.Shape != MapDrawShape.Places) await UsePasteAsync(MapDrawShape.Places);
		ChooseLand(cells.Cells.Select(cell => (cell.X, cell.Y)).Where(cell => cell.X >= Math.Min(box.X, box.ToX) && cell.X <= Math.Max(box.X, box.ToX)
			&& cell.Y >= Math.Min(box.Y, box.ToY) && cell.Y <= Math.Max(box.Y, box.ToY)), add: false);
		await SayAsync(Note);
	}

	/// <summary>Chooses those of <paramref name="places"/> that the map has. With <paramref name="add"/> they are added to those chosen, or taken out when all were chosen already.</summary>
	private void ChooseLand(IEnumerable<(int X, int Y)> places, bool add)
	{
		if (ShownCells() is not { } cells || cells.Level != map.Level) return;
		var there = cells.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
		there.IntersectWith(places);
		var known = DrawTool.Chosen;
		var chosen = !add ? there : there.Count > 0 && there.All(known.Contains) ? known.Except(there) : known.Union(there);
		Choose([]);
		Draw.Choose(chosen);
		Note = Draw.Chosen.Count > 0 ? loc["NavMapCopyChosen", Draw.Chosen.Count.ToString("N0")] : loc["NavMapCopyChosenNone"];
	}

	public async Task CopyAsync() => await CopyChosenAsync();

	/// <summary>Copies what is chosen on the map; false when nothing was.</summary>
	private async Task<bool> CopyChosenAsync()
	{
		MapStamp? copied;
		if (Rooming)
		{
			var rooms = RoomsChosen();
			if (rooms.Count > MapPlan.MostDug)
			{
				await SayAsync(loc["NavMapCopyTooManyRooms", MapPlan.MostDug]);
				return false;
			}
			copied = MapStamp.Copy(map.Shown, map.Level, rooms);
		}
		else
		{
			var chosen = Joining ? PlacesChosen().ToHashSet() : LandChosen().ToHashSet();
			if (ShownCells() is not { } cells || cells.Level != map.Level || await BeyondAsync(cells, chosen)) return false;
			var most = Joining ? MapPlan.MostDug : MapStamp.MostPlaces;
			if (chosen.Count > most)
			{
				await SayAsync(loc["NavMapCopyTooMany", most.ToString("N0")]);
				return false;
			}
			copied = MapStamp.Copy(map.Shown, cells, chosen);
		}
		if (copied is null) return false;
		Draw.Copied = copied;
		await SayAsync(loc[Rooming ? "NavMapCopiedRooms" : copied.Partial ? "NavMapCopiedPartial" : "NavMapCopied", copied.Count.ToString("N0")]);
		return true;
	}

	public async Task CutAsync()
	{
		if (!await CopyChosenAsync()) return;
		var (count, partial) = (Draw.Copied!.Count.ToString("N0"), Draw.Copied.Partial);
		if (Joining) await ErasePlacesAsync();
		else await EraseLandAsync();
		await SayAsync(loc[partial ? "NavMapCutPartial" : "NavMapCutDone", count]);
	}

	/// <summary>Erases the chosen places of a world map, with what is on them and on their sides.</summary>
	private async Task EraseLandAsync()
	{
		var chosen = LandChosen().ToHashSet();
		if (ShownCells() is not { } cells || cells.Level != map.Level || await BeyondAsync(cells, chosen)) return;
		Plan!.ErasePlacesAndSides(cells, chosen);
		Draw.Choose([]);
		await PlanChangedAsync(null);
		await SayAsync(loc["NavMapSpotsErased", chosen.Count.ToString("N0")]);
	}

	/// <summary>Pastes what was copied with its middle on a place, a cell or, on a picture, a point.</summary>
	public async Task PasteAsync((double X, double Y) at)
	{
		if (Plan is null || !Fits || Draw.Copied is not { } copied) return;
		if (Rooming)
		{
			if (Plan.PasteRooms(copied, map.Shown, at.X, at.Y, map.Level) is not { } rooms)
			{
				await SayAsync(loc["NavMapPasteBlockedRoom"]);
				return;
			}
			await PlanChangedAsync(null);
			Choose(rooms);
			await SayAsync(loc["NavMapPastedRooms", rooms.Count]);
			return;
		}
		if (ShownCells() is not { } cells || cells.Level != map.Level) return;
		var (x, y) = ((int)at.X, (int)at.Y);
		var ground = new MapWallGround(map.Shown, cells);
		if (!copied.Cells(x, y).All(ground.Knows))
		{
			await SayAsync(loc["NavMapPasteBeyond"]);
			return;
		}
		if (Joining && !Plan.PasteSpots(copied, cells, x, y))
		{
			await SayAsync(loc["NavMapPasteBlocked"]);
			return;
		}
		if (Walling && !Plan.PastePlaces(copied, cells, x, y))
		{
			await SayAsync(loc["NavMapPasteSame"]);
			return;
		}
		await PlanChangedAsync(null);
		if (Joining) ChoosePlaces([.. copied.Cells(x, y)]);
		await SayAsync(loc["NavMapPasted", copied.Count.ToString("N0")]);
	}

	/// <summary>Shows <paramref name="note"/> in the bar over the map and has a screen reader say it.</summary>
	private async Task SayAsync(string? note)
	{
		Note = note;
		if (note is not null) await screen.AnnounceAsync(note);
	}
}
