using System.Text.Json;
using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// The World map page (<c>/map</c>) without its markup: the map on show, the part of it in view, what is chosen on it and, through
/// <see cref="Editing"/>, the plan of a builder. The page shows what is here and passes on what the reader does; what only a page can do is
/// asked of <see cref="IMapScreen"/>.
/// </summary>
public sealed partial class WorldMapState
{
	private readonly WorldMapService _game;
	private readonly PreferencesService _preferences;
	private readonly IAccountAuthState _account;
	private readonly IStringLocalizer<SharedResource> _loc;
	private readonly IMapScreen _screen;

	public WorldMapState(WorldMapService game, GameCommandService commands, PreferencesService preferences, IAccountAuthState account, IStringLocalizer<SharedResource> loc, IMapScreen screen)
	{
		(_game, _preferences, _account, _loc, _screen) = (game, preferences, account, loc, screen);
		Pictures = new(this, game, screen);
		Way = new(this, game, commands, account, loc);
		Editing = new(this, game, commands, loc, screen);
	}

	/// <summary>The pictures the map's tile set draws it with.</summary>
	public MapTilePictures Pictures { get; }

	/// <summary>The way from where the character stands to the room chosen.</summary>
	public MapWay Way { get; }

	/// <summary>What a builder changes on the map.</summary>
	public MapEditing Editing { get; }

	/// <summary>The dbref number of the map to show; null when none was asked for.</summary>
	public int? Id { get; set; }

	/// <summary>The game's maps; null until they are read, and empty with <see cref="ListFailed"/> when they could not be.</summary>
	public IReadOnlyList<MapSummaryDto>? Maps { get; private set; }

	/// <summary>The map each map is inside, by id.</summary>
	public IReadOnlyDictionary<string, string?> Parents { get; private set; } = new Dictionary<string, string?>();

	public bool ListFailed { get; private set; }

	/// <summary>Where the character stands; null while that is not known.</summary>
	public MapHereDto? Here { get; private set; }

	/// <summary>The map as the game has it; null while none is read.</summary>
	public MapLayout? Layout { get; private set; }

	public bool Loading { get; private set; }

	/// <summary>There is no such map, or none the character may see.</summary>
	public bool Missing { get; private set; }

	/// <summary>Who is where on the map and what its rooms offer, as last told.</summary>
	public MapPresence? Presence { get; private set; }

	/// <summary>The stored places read around the view, on any level; null when none are.</summary>
	public MapCellsDto? Cells { get; private set; }

	/// <summary>The places the frame shows, which <see cref="Cells"/> are read for.</summary>
	public (int Left, int Bottom, int Right, int Top)? Around { get; internal set; }

	/// <summary>The views plugins add beside the flat map.</summary>
	public IReadOnlyList<MapViewDto> Views { get; private set; } = [];

	/// <summary>The terrain types and icons of the places the view has read, on any level, for the legend and its credits.</summary>
	public HashSet<string> ViewTypes { get; } = [];
	public HashSet<string> ViewIcons { get; } = [];

	/// <summary>The view this browser last chose; none is the flat map.</summary>
	private string? _viewKey;

	/// <summary>The map last opened, so that a page drawn again with the same one does not read it again.</summary>
	private int? _opened;

	/// <summary>The reality to read the map in, as a switch chose it; null for the one the character last chose, which the game knows.</summary>
	private string? _reality;
	private int _realityAsked;
	private int _cellsAsked;

	/// <summary>The map on show: as the plan will leave it while editing, else as it is.</summary>
	public MapLayout Shown => Editing.Active && Editing.Preview is not null ? Editing.Preview : Layout!;

	public string? CharacterId => _account.ActiveCharacter is { } acting ? $"#{acting.DbrefNumber}:{acting.CreationTime}" : null;

	/// <summary>
	/// What every read of the map on show names: its reality, or <see cref="MapRealities.Every"/> for the land a builder
	/// changes for every one. Null when there is none to choose.
	/// </summary>
	public string? Reality => Layout?.Map is { Realities.Count: > 0 } map ? map.Reality ?? MapRealities.Every : null;

	public string? RealityName(string? layer) => Layout?.Map.Realities.FirstOrDefault(reality => reality.Layer == layer)?.Name;

	public IReadOnlyList<(string Key, string Label)> RealityChips => Editing.Active
		? [(MapRealities.Every, _loc["NavMapRealityEvery"].Value), .. Layout!.Map.Realities.Select(reality => (reality.Layer, _loc["NavMapRealityOnly", reality.Name].Value))]
		: [.. Layout!.Map.Realities.Select(reality => (reality.Layer, reality.Name))];

	/// <summary>The plugin view on show; null for the flat map, which is also what a builder edits on.</summary>
	public MapViewDto? View => Editing.Active ? null : Views.FirstOrDefault(view => view.Key == _viewKey);

	public IReadOnlyList<(string Key, string Label)> ViewChips =>
		[("", _loc["NavMapViewFlat"].Value), .. Views.Select(view => (view.Key, view.Label))];

	public IReadOnlyList<(string Key, string Label)> LevelChips =>
		Layout is null ? [] : Shown.Levels.Select(level => (level.ToString(System.Globalization.CultureInfo.InvariantCulture), LevelName(level))).ToList();

	public string LevelName(int level) =>
		Layout?.Map.LevelNames.TryGetValue(level, out var name) == true ? name : _loc["NavMapLevel", level].Value;

	/// <summary>The regions this map is inside, outermost first.</summary>
	public List<MapSummaryDto> Trail()
	{
		var trail = new List<MapSummaryDto>();
		if (Maps is null || Layout is null) return trail;
		var byId = Maps.ToDictionary(map => map.Id);
		for (var at = Parents.GetValueOrDefault(Layout.Map.Map.Id); at is not null && byId.TryGetValue(at, out var map);
			 at = Parents.GetValueOrDefault(at))
		{
			trail.Insert(0, map);
		}
		return trail;
	}

	/// <summary>
	/// Reads the open map again in reality <paramref name="layer"/> and draws that in its place, on the same level, zoom and
	/// choice; what a builder has planned stays. False when it could not be read.
	/// </summary>
	public async Task<bool> ShowRealityAsync(string layer)
	{
		if (Id is not { } id) return true;
		var asked = ++_realityAsked;
		var result = await _game.GetAsync(id, layer);
		if (asked != _realityAsked || id != Id || Layout is null) return true;
		if (result is not MapDto map) return false;
		(Layout, _reality, Presence) = (new MapLayout(map), layer, MapPresence.Of(map));
		Pictures.Drop();
		ViewTypes.Clear();
		ViewIcons.Clear();
		Editing.Turn(map);
		if (!Shown.Levels.Contains(Level) && Shown.Levels.Count > 0) Level = Shown.Levels[0];
		if (Selected is { } chosen && !Shown.Rooms.ContainsKey(chosen))
		{
			Selected = null;
			Way.Forget();
		}
		Pictures.StopTrying();
		var before = Cells;
		await ReadCellsAsync(again: true);
		// The places of the reality left are not this one's, when its own could not be read or none are in view.
		if (asked == _realityAsked && ReferenceEquals(Cells, before)) Cells = null;
		return true;
	}

	/// <summary>Another reality was chosen: to look at, which the game remembers for the character, or for a builder's next changes.</summary>
	public async Task ChooseRealityAsync(string layer)
	{
		if (layer == Reality) return;
		if (!Editing.Active) _ = RememberRealityAsync(layer);
		if (!await ShowRealityAsync(layer)) _screen.Fail(_loc["WidUnavailable"]);
	}

	/// <summary>Softcode that draws a map draws the same reality. The map changes whether or not the game could keep the choice.</summary>
	private Task RememberRealityAsync(string layer) =>
		_preferences.SetAsync(MapPreferences.GroupId, new Dictionary<string, JsonElement>
		{
			[MapPreferences.Reality] = JsonSerializer.SerializeToElement(layer),
		});

	/// <summary>The page was opened on map <paramref name="id"/>, or drawn again with it.</summary>
	public async Task OpenAsync(int? id)
	{
		Id = id;
		if (id == _opened) return;
		(_opened, _reality) = (id, null);
		(Details, PlaceDetails) = (false, false);
		await LoadMapAsync();
	}

	/// <summary>Another character is played: everything is read again as that one.</summary>
	public async Task ChangeCharacterAsync()
	{
		(_opened, _reality) = (null, null);
		(Details, PlaceDetails) = (false, false);
		Maps = null;
		_screen.Redraw();
		await Task.WhenAll(LoadListAsync(), LoadHereAsync());
		_opened = Id;
		await LoadMapAsync();
		_screen.Redraw();
	}

	/// <summary>The reader changed the marker over their own room, and the open map shows it at once.</summary>
	public void Mark(MapMarkerDto marker)
	{
		if (Layout is { } open) Layout = new MapLayout(open.Map with { Marker = marker });
	}

	/// <summary>The last <see cref="RefreshAsync"/>, which editing waits for before it starts.</summary>
	public Task Refreshing { get; set; } = Task.CompletedTask;

	public async Task LoadListAsync()
	{
		if (_account.ActiveCharacter is null) return;
		var result = await _game.ListAsync(keep: true);
		(Maps, ListFailed) = result switch
		{
			IReadOnlyList<MapSummaryDto> maps => (maps, false),
			_ => ((IReadOnlyList<MapSummaryDto>)[], true),
		};
		Parents = MapTree.Parents(Maps);
	}

	/// <summary>
	/// Where the character stands. With no map chosen, a character on a map is taken to it; one on no map is told so.
	/// </summary>
	public async Task LoadHereAsync()
	{
		Here = await _game.HereAsync() switch
		{
			MapHereDto here => here,
			_ => null,
		};
		if (Id is null && Here?.Map is { } map) _screen.OpenMap(map.Id, replace: true);
	}

	public async Task LoadMapAsync()
	{
		(Layout, Selected, Missing, Editing.Applied, Editing.Unread) = (null, null, false, null, null);
		(Cells, Around, Place) = (null, null, null);
		Pictures.Drop();
		ViewTypes.Clear();
		ViewIcons.Clear();
		Way.Forget();
		Editing.Stop();
		if (Id is not { } id || _account.ActiveCharacter is null) return;
		Loading = true;
		_realityAsked++;
		var result = await _game.GetAsync(id, _reality, keep: true);
		Loading = false;
		switch (result)
		{
			case MapDto map:
				(Layout, Presence, Fit, Untouched, Centre) = (new MapLayout(map), MapPresence.Of(map), true, true, map.Here);
				Selected = map.Here;
				Level = map.Here is { } here && Layout.Rooms.TryGetValue(here, out var room)
					? room.Level
					: map.Level is { } level && Layout.Levels.Contains(level) ? level
					: Layout.Levels.Contains(0) ? 0 : Layout.Levels[0];
				Around = FirstView(Layout);
				await ReadCellsAsync();
				break;
			case ApiFailure failure:
				Missing = failure.Status == System.Net.HttpStatusCode.NotFound;
				break;
		}
	}

	/// <summary>
	/// The cells to read places for before the frame reports its view: around the character's room when the map places
	/// it, else the middle of the stored places. Null for a map of rooms alone.
	/// </summary>
	public static (int Left, int Bottom, int Right, int Top)? FirstView(MapLayout layout)
	{
		if (layout.Space is not { } space) return null;
		var (x, y) = layout.Map.Here is { } here && layout.Rooms.TryGetValue(here, out var room) && room.Placed
			? ((int)layout.Spot(room).X, (int)layout.Spot(room).Y)
			: ((int)(((long)space.Left + space.Right) / 2), (int)(((long)space.Bottom + space.Top) / 2));
		return (x - 8, y - 8, x + 8, y + 8);
	}

	/// <summary>
	/// Reads the stored places around the view on the level on show. A read still out is dropped once another starts or
	/// the places already read hold the view, as they do on going back to a level before its read for elsewhere returns.
	/// </summary>
	/// <param name="again">Read them even when those here hold the view: they are of another reality.</param>
	public async Task ReadCellsAsync(bool again = false)
	{
		if (Layout is null || Id is not { } id) return;
		if (Around is not { } view)
		{
			// A map of rooms has pictures of its rooms before the frame reports its view.
			if (Shown.Space is null) Pictures.Freshen();
			return;
		}
		var (asked, level) = (++_cellsAsked, Level);
		if ((again || !Shown.Holds(Cells, level, view)) && Shown.Window(view) is var (left, bottom, right, top)
			&& await _screen.LoadingAsync(_game.CellsAsync(id, level, left, bottom, right, top, Reality, keep: true)) is MapCellsDto cells && asked == _cellsAsked) Cells = cells;
		await Editing.ReadSeenAsync();
		Pictures.Freshen();
	}

	/// <summary>The frame's view settled on other cells: read the places around it, unless those read already hold them.</summary>
	public async Task ViewAsync((int Left, int Bottom, int Right, int Top) view)
	{
		Around = view;
		await ReadCellsAsync();
	}

	/// <summary>Reads the map on show again, wherever the character is: it has got rooms since.</summary>
	private async Task ReadAgainAsync()
	{
		if (Id is not { } id) return;
		var reality = Reality;
		if (await _game.GetAsync(id, reality) is not MapDto fresh || Editing.Active || (id, reality) != (Id, Reality)) return;
		(Layout, Presence) = (new MapLayout(fresh), MapPresence.Of(fresh));
		if (Cells?.Explored is not null) await ReadCellsAsync(again: true);
		else Pictures.Freshen();
		_screen.Redraw();
	}

	/// <summary>Reads everything on show again: the list, the map, its places and its pictures.</summary>
	public async Task RefreshAsync()
	{
		await LoadListAsync();
		if (Id is not { } id || Layout is null || Editing.Active) return;
		var reality = Reality;
		var read = await _game.GetAsync(id, reality);
		if (Layout is null || Editing.Active || (id, reality) != (Id, Reality)) return;
		if (read is ApiFailure failure && KeptMaps.Refused(failure))
		{
			await LoadMapAsync();
		}
		else if (read is MapDto fresh)
		{
			var was = Layout.Map.Here;
			(Layout, Presence) = (new MapLayout(fresh), MapPresence.Of(fresh));
			if (Selected is { } chosen && !Layout.Rooms.ContainsKey(chosen)) (Selected, Details) = (null, false);
			if (fresh.Here != was && fresh.Here is { } here && Layout.Rooms.TryGetValue(here, out var room)) (Level, Centre) = (room.Level, here);
			else if (!Layout.Levels.Contains(Level)) Level = Layout.Levels[0];
			await ReadCellsAsync(again: true);
			await Pictures.ReadAsync(again: true);
		}
		_screen.Redraw();
	}

	/// <summary>The server said who is where. A map that has got another room since, or that the character moved on unnoticed, is read again.</summary>
	public async Task PresentAsync((int Map, string? Reality) of, MapNowDto now)
	{
		if (Editing.Active || Layout is null || of != (Id, Reality)) return;
		var presence = MapPresence.Of(now);
		if (now.Here is { } here && here != Layout.Map.Here)
		{
			await FollowAsync(here);
			return;
		}
		if (presence.Outgrows(Layout.Map))
		{
			await ReadAgainAsync();
			return;
		}
		if (Presence?.Same(presence) == true) return;
		Presence = presence;
		_screen.Redraw();
	}

	/// <summary>How often, and how far apart, the map asks again for a move the server has not finished telling it of.</summary>
	private const int FollowTries = 4;

	private static readonly TimeSpan FollowWait = TimeSpan.FromMilliseconds(250);

	/// <summary>
	/// The character moved. The map follows: to the map it reached, or on this one to its room, which comes to the
	/// middle of the view (and is chosen, unless the reader had chosen another). A map being edited stays as it is.
	/// </summary>
	public async Task FollowAsync(string room)
	{
		if (Editing.Active || _account.ActiveCharacter is null) return;
		// The move is told as it happens, so the first answer can still have the character where it was.
		for (var tries = 1; ; tries++)
		{
			Here = await _game.HereAsync() switch
			{
				MapHereDto told => told,
				_ => null,
			};
			if (Here?.Room == room || tries == FollowTries) break;
			await Task.Delay(FollowWait);
		}
		if (Here?.Map is not { } map || Editing.Active) return;
		if (map.Id != Layout?.Map.Map.Id)
		{
			_screen.OpenMap(map.Id);
			return;
		}
		var fresh = await ReadMapAsync();
		for (var tries = 1; fresh is not null && fresh.Here != room && tries < FollowTries; tries++)
		{
			await Task.Delay(FollowWait);
			fresh = await ReadMapAsync();
		}
		if (fresh is null || Editing.Active || fresh.Map.Id != Layout.Map.Map.Id) return;
		var followSelection = Selected is null || Selected == Layout.Map.Here;
		(Layout, Presence) = (new MapLayout(fresh), MapPresence.Of(fresh));
		if (fresh.Here is { } here && Layout.Rooms.TryGetValue(here, out var placed))
		{
			(Level, Centre) = (placed.Level, here);
			if (followSelection) await Select(here);
		}
		// Where the character stands says what they see, so the places are read again even when the view has not moved.
		if (Cells?.Explored is not null) await ReadCellsAsync(again: true);
		else Pictures.Freshen();
		_screen.Redraw();

		// An answer for a reality the reader has switched from meanwhile is not the map on show.
		async Task<MapDto?> ReadMapAsync()
		{
			while (true)
			{
				var reality = Reality;
				var read = await _game.GetAsync(Id!.Value, reality);
				if (reality == Reality) return read is MapDto map ? map : null;
			}
		}
	}

	public async Task LoadViewsAsync()
	{
		if (await _game.ViewsAsync() is not IReadOnlyList<MapViewDto> { Count: > 0 } views) return;
		_viewKey = await _screen.KeptViewAsync();
		Views = views;
	}

	public async Task ShowViewAsync(string key)
	{
		_viewKey = key;
		// The flat map comes back fitted to its frame, on whatever was chosen in the view.
		(Fit, Centre) = (View is null, Selected ?? Centre);
		if (View is null) await ReadCellsAsync();
		await _screen.KeepViewAsync(key);
	}

	public async Task<MapCellsDto?> ReadForViewAsync(int level, int left, int bottom, int right, int top) =>
		Id is { } id && await _game.CellsAsync(id, level, left, bottom, right, top, Reality) is MapCellsDto cells ? cells : null;

	public void NoteCells(MapCellsDto cells)
	{
		ViewTypes.UnionWith(cells.Cells.Select(place => place.Type));
		ViewIcons.UnionWith(cells.Cells.Select(place => place.Icon).OfType<string>());
	}
}
