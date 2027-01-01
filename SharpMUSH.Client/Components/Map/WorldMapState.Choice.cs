using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <remarks>What is chosen on the map, and the level and zoom it is shown at.</remarks>
public sealed partial class WorldMapState
{
	public const double ZoomStep = 1.25;
	public const double MinZoom = 0.04;
	public const double MaxZoom = 4;

	/// <summary>The most a map is enlarged to fit its frame, so a map of two rooms is not drawn as two posters.</summary>
	private const double MaxFit = 2;

	/// <summary>The room chosen; null when none or several are (<see cref="MapEditing.Group"/>).</summary>
	public string? Selected { get; internal set; }

	/// <summary>The stored place chosen.</summary>
	public (int X, int Y)? Place { get; internal set; }

	/// <summary>The cell a builder chose.</summary>
	public (double X, double Y)? Cell { get; internal set; }

	public int Level { get; internal set; }

	public double Zoom { get; private set; } = 1;

	/// <summary>The zoom that last fitted the map to its frame.</summary>
	private double? _fitted;

	/// <summary>The map is to be fitted to its frame once it is drawn.</summary>
	public bool Fit { get; internal set; }

	/// <summary>Whether the map stands at the zoom it was opened at, and fits its frame again once its pictures say how far they reach.</summary>
	public bool Untouched { get; internal set; }

	/// <summary>The room to bring to the middle of the view once the map is drawn.</summary>
	public string? Centre { get; internal set; }

	/// <summary>
	/// The reader has asked for the details of what is chosen. On a wide page they lie over the map, so those of the room a
	/// character stands in, which every map opens with, wait until they are asked for; below the map they are always there.
	/// </summary>
	public bool Details { get; private set; }

	/// <summary>Details were just opened: once drawn, they move to the side of the map away from what is chosen.</summary>
	public bool PlaceDetails { get; internal set; }

	/// <summary>The reader chose a room on the map, which opens its details.</summary>
	public async Task ChooseRoomAsync(string id)
	{
		Editing.Choices++;
		OpenDetails();
		await Select(id);
	}

	public async Task Select(string id)
	{
		(Selected, Cell, Place) = (id, null, null);
		Editing.Group.Clear();
		if (Editing.Active) return;
		Pictures.Freshen();
		await Way.FindAsync(id);
	}

	/// <summary>Shows the level that <paramref name="id"/> is on and chooses the room there.</summary>
	public async Task ClimbAsync(string id)
	{
		if (!Shown.Rooms.TryGetValue(id, out var room)) return;
		await ShowLevelAsync(room.Level);
		await ChooseRoomAsync(id);
	}

	public Task SelectPlace(MapCellDto place)
	{
		(Place, Selected) = ((place.X, place.Y), null);
		Way.Forget();
		OpenDetails();
		return Editing.Active ? Editing.SelectCell((place.X, place.Y)) : Task.CompletedTask;
	}

	/// <summary>A room chosen in a view: its level comes to the front with it. A region opens, as its link on the flat map does.</summary>
	public async Task ChooseInViewAsync(string id)
	{
		if (Layout?.Rooms.TryGetValue(id, out var room) != true) return;
		if (room!.Region)
		{
			_screen.OpenMap(id);
			return;
		}
		Level = room.Level;
		await ChooseRoomAsync(id);
	}

	public async Task ChooseInViewAsync(MapViewPlace place)
	{
		((Place, Selected), Level) = (((place.X, place.Y), null), place.Level);
		Way.Forget();
		OpenDetails();
		// Around the place, for its panel; the view reads the rest of what it draws itself.
		Around = (place.X - 8, place.Y - 8, place.X + 8, place.Y + 8);
		await ReadCellsAsync();
	}

	/// <summary>Selects a room on this map, changing to its level, and moves focus to it.</summary>
	public async Task GoToRoomAsync(string id)
	{
		if (Layout?.Rooms.TryGetValue(id, out var room) != true) return;
		(Selected, Level, Place) = (id, room!.Level, null);
		OpenDetails();
		await ReadCellsAsync();
		_screen.Redraw();
		await Task.Yield();
		await _screen.CentreAsync(id);
		await Way.FindAsync(id);
	}

	private void OpenDetails() => (Details, PlaceDetails) = (true, true);

	public async Task CloseDetailsAsync()
	{
		(Details, Selected, Place) = (false, null, null);
		Pictures.Freshen();
		Way.Forget();
		// The button that had focus is gone.
		await _screen.FocusMapAsync();
	}

	/// <summary>The level <paramref name="by"/> places above (or below) the one on show, among the levels that have rooms or places.</summary>
	public async Task StepLevel(int by)
	{
		if (Layout is null) return;
		var at = Shown.Levels.ToList().IndexOf(Level) + by;
		if (at < 0 || at >= Shown.Levels.Count) return;
		Level = Shown.Levels[at];
		await ReadCellsAsync();
	}

	public async Task SelectLevel(string key)
	{
		if (int.TryParse(key, System.Globalization.CultureInfo.InvariantCulture, out var level)) await ShowLevelAsync(level);
	}

	public async Task ShowLevelAsync(int level)
	{
		Level = level;
		await ReadCellsAsync();
	}

	public void ZoomBy(double factor)
	{
		Untouched = false;
		Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
		Pictures.Freshen();
	}

	/// <summary>The map fits its frame at <paramref name="zoom"/>, or at the nearest it may be drawn at.</summary>
	public void FitTo(double zoom)
	{
		Zoom = Math.Clamp(zoom, MinZoom, MaxFit);
		_fitted = Zoom;
		Pictures.Freshen();
	}

	/// <summary>The map's frame changes width when editing starts or stops. A map the reader has not zoomed is fitted to the new width.</summary>
	public void FitAgain() => Fit |= Zoom == _fitted && View is null;

	/// <summary>The other realities the place at (x, y) on show is otherwise in, by name; null when it is the same in each.</summary>
	public string? Elsewhere(int x, int y) =>
		Cells?.Level == Level && Cells.Elsewhere.FirstOrDefault(place => place.X == x && place.Y == y) is { } place ? RealityNames(place.Realities) : null;

	/// <summary>Whether the character has seen the place at (x, y) but does not see it now.</summary>
	public bool Remembered(int x, int y) => View is null
		&& Cells?.Level == Level && Cells.Explored?.Remembered.Any(run => run.Y == y && x >= run.From && x <= run.To) == true;

	public string RealityNames(IEnumerable<string> layers) => string.Join(", ", layers.Select(layer => RealityName(layer) ?? layer));
}
