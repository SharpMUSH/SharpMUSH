using System.Text.Json;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The pictures the World map's tile set draws the places or rooms in view with, and the palette and effects over them: as the map has them, or as a builder's plan will leave them.</summary>
public sealed class MapTilePictures(WorldMapState map, WorldMapService game, IMapScreen screen)
{
	/// <summary>The most characters of what the plan paints that are sent in an address; more is posted.</summary>
	private const int MostInAddress = 1000;

	/// <summary>How often the map asks which palette it should show, so evening falls on a page left open.</summary>
	private static readonly TimeSpan PaletteWait = TimeSpan.FromMinutes(1);

	/// <summary>The sizes pictures are asked for at. A few, so that a small step of zoom does not read them again.</summary>
	private static readonly int[] Sizes = [16, 24, 32, 48, 64, 96, 128];

	/// <summary>What pictures were asked for with.</summary>
	private sealed record Asked(int Map, int Level, (int Left, int Bottom, int Right, int Top) Window, int Detail, string Set, int? Seed, string? Edge, string Details, string Own, string Types, string Heights, string? Reality, string Ground, string RoomTiles, int? Spacing, IReadOnlyList<MapRoomDto>? Rooms, MapExploredDto? Explored, string Open, string? Here);

	/// <summary>The pictures as last read; null when the map is drawn plain.</summary>
	public MapPicturesDto? Read { get; private set; }

	/// <summary>The palette a builder has open, as its editor has it; null when none is.</summary>
	public MapPaletteDto? Tried { get; set; }

	private Asked? _of;
	private int _asked;

	/// <summary>An effect a builder has open, as its editor has it; null when none is.</summary>
	private MapOwnEffectDto? _triedEffect;

	/// <summary>The effects of the plan over the pictures here; null while they are the map's own.</summary>
	private MapEffectsDto? _effects;
	private int _effectsAsked;

	private (MapLayout? Stored, MapLayout? Planned, bool Moved) _replanned;
	private MapEffectKinds? _kinds;

	/// <summary>The pixels of the screen to each of the page's; the canvas draws at most two.</summary>
	private double? _density;

	/// <summary>The map's tile settings on show, for the level on show: as a builder's plan will leave them, else as they are.</summary>
	public MapTilesDto? Tiles => map.Layout is null ? null : map.Shown.Map.Tiles?.At(map.Level);

	/// <summary>Whether the plan changes where the rooms of a map of rooms are, their size, or their exits, so that a tile set would draw it differently.</summary>
	public bool TownReplanned
	{
		get
		{
			if (!map.Editing.Active || map.Layout is not { IsGraph: false, Space: null } stored || map.Editing.Preview is not { } planned || Tiles?.Set is null) return false;
			if (!ReferenceEquals(_replanned.Stored, stored) || !ReferenceEquals(_replanned.Planned, planned)) _replanned = (stored, planned, !Laid(stored.Map).SetEquals(Laid(planned.Map)));
			return _replanned.Moved;

			static HashSet<string> Laid(MapDto map) =>
			[
				.. map.Rooms.Select(room => $"{room.Id} {string.Join(',', room.Position ?? [])} {string.Join(',', room.Size ?? [])}"),
				.. map.Exits.Select(exit => $"{exit.Source} {exit.Destination} {CompassPlaces.Direction(exit)}"),
			];
		}
	}

	/// <summary>The pictures to draw the map with. Those of a map of rooms are left out while the plan moves its rooms or exits: they show the town as it is stored.</summary>
	public MapPicturesDto? Current() => TownReplanned ? null : _effects is { } planned && Read is { } pictures ? pictures with { Effects = planned } : Read;

	/// <summary>The palette to show the pictures in: the one being edited, unchanged, else the chosen one as the map's night effects change it.</summary>
	public MapPaletteDto? Palette() => map.Editing.Active && Tried is not null ? Tried
		: ChosenPalette() is { } chosen ? MapNight.Over(chosen, Read!.Palettes, Current()?.Effects) : null;

	/// <summary>The palette planned, else the one the map asks for. Softcode is worked out once it is applied.</summary>
	private MapPaletteDto? ChosenPalette()
	{
		if (Read?.Palettes is not { Count: > 0 } palettes) return null;
		var asked = palettes.FirstOrDefault(palette => palette.Id == Read.Palette) ?? palettes[0];
		if (!map.Editing.Active || Tiles is not { } planned) return asked;
		var id = planned.OwnPalette == map.Layout!.Map.Tiles?.OwnPalette ? asked.Id : planned.OwnPalette ?? palettes[0].Id;
		return planned.OwnPalettes.FirstOrDefault(own => string.Equals(own.Id, id, StringComparison.OrdinalIgnoreCase)) is { } own
			&& MapPaletteSpec.Read(own.Text) is MapPaletteSpec spec
			? spec.Of(own.Id, [.. palettes.Where(palette => !palette.Defined)])
			: palettes.FirstOrDefault(palette => string.Equals(palette.Id, id, StringComparison.OrdinalIgnoreCase)) ?? asked;
	}

	/// <summary>Another map or reality is to be shown: the pictures here, and any still on their way, are not of it.</summary>
	public void Drop()
	{
		(Read, _of, _effects) = (null, null, null);
		_asked++;
	}

	/// <summary>The colours or the effect being tried are open no longer. An answer still on its way is for them.</summary>
	public void StopTrying()
	{
		(Tried, _triedEffect) = (null, null);
		_effectsAsked++;
	}

	/// <summary>There is no plan any more: the pictures have the map's own colours and effects again.</summary>
	public void Unplan()
	{
		StopTrying();
		_effects = null;
	}

	/// <summary>Reads the pictures over the places on show, without holding up what asked: the map is drawn plain until they come.</summary>
	public void Freshen() => _ = ReadAsync();

	/// <param name="again">Read them even when they are the ones already here: the game has dropped some since, or their places changed.</param>
	public async Task ReadAsync(bool again = false)
	{
		// Asked first, so that what is read below is the map and the plan of one moment.
		var density = _density ??= await screen.DensityAsync();
		if (map.Editing.Active) await KindsAsync();
		if (map.View is not null || map.Id is not { } id || map.Layout is null) return;
		// A map of rooms has no stored places: its tile set draws the rooms of the level.
		var cells = map.Cells;
		var over = cells is null ? map.Shown.RoomWindow(map.Level, map.Around) : cells.Level == map.Level ? (cells.Left, cells.Bottom, cells.Right, cells.Top) : null;
		if (over is not { } window) return;
		if (Tiles?.Set is not { } set)
		{
			// Pictures still on their way are dropped too, or they would come back over the plain map.
			_asked++;
			if (Read is null && _of is null) return;
			(Read, _of, _effects) = (null, null, null);
			screen.Redraw();
			return;
		}
		var stored = map.Layout.Map.Tiles!.At(map.Level);
		var read = Ask(id, window, Detail(density), set, Tiles, stored);
		if (read == _of && !again)
		{
			if (map.Editing.Active) await ReadEffectsAsync();
			return;
		}
		(_of, var asked) = (read, ++_asked);
		var changed = set == stored.Set ? null : set;
		var result = read.Ground.Length == 0 && read.Details.Length <= MostInAddress
			? await screen.LoadingAsync(game.PicturesAsync(id, read.Level, read.Window, read.Detail, changed, read.Seed, edge: read.Edge, details: read.Details, own: read.Own, types: read.Types, heights: read.Heights, reality: read.Reality, rooms: read.RoomTiles, spacing: read.Spacing, open: read.Open, keep: !map.Editing.Active))
			: await screen.LoadingAsync(game.TryPicturesAsync(id, new(read.Level, window.Left, window.Bottom, window.Right, window.Top, read.Detail, NullIfEmpty(read.Ground))
			{
				Tiles = changed, Seed = read.Seed, Edge = read.Edge, Details = NullIfEmpty(read.Details), Own = NullIfEmpty(read.Own), Types = NullIfEmpty(read.Types), Heights = NullIfEmpty(read.Heights), Rooms = NullIfEmpty(read.RoomTiles), Spacing = read.Spacing, Reality = read.Reality, Open = NullIfEmpty(read.Open),
			}));
		if (asked != _asked) return;
		Read = result is MapPicturesDto pictures ? pictures : null;
		if (map.Untouched && Read is not null) (map.Untouched, map.Fit) = (false, true);
		await ReadEffectsAsync();
		screen.Redraw();
	}

	/// <summary>What to ask for the pictures with now: the map as it is, and where a plan differs from it, what the plan has.</summary>
	private Asked Ask(int id, (int Left, int Bottom, int Right, int Top) window, int detail, string set, MapTilesDto planned, MapTilesDto stored)
	{
		var (now, then, plan, cells) = (map.Shown.Map, map.Layout!.Map, map.Editing.Plan, map.Cells);
		var asked = new Asked(id, map.Level, window, detail, set,
			Seed: planned.Seed == stored.Seed ? null : planned.Seed,
			Edge: null, Details: "", Own: "", Types: "", Heights: "",
			Reality: map.Reality,
			Ground: "", RoomTiles: "",
			Spacing: now.Spacing == then.Spacing ? null : now.Spacing,
			Rooms: cells is null ? then.Rooms : null,
			Explored: cells?.Explored,
			Open: cells is null ? OpenRoofs() : "",
			Here: cells is null ? then.Here : null);
		return plan is null ? asked : asked with
		{
			Edge = PlannedEdge(planned, _triedEffect, stored, map.Level, _kinds ?? MapEffectKinds.BuiltIn),
			Details = cells is null ? "" : plan.Painting(cells).Write(),
			Own = PlannedPictures(planned, stored),
			Types = PlannedTypes(now.Legend, then.Legend),
			Heights = PlannedHeights(now.Legend, then.Legend),
			Ground = cells is null ? "" : plan.Ground(cells).Write(),
			RoomTiles = plan.RoomTiles(),
		};
	}

	public async Task<MapPicturesDto?> ReadForViewAsync(int level, (int Left, int Bottom, int Right, int Top) window, int detail) =>
		map.Id is { } id && map.Layout?.Map.Tiles?.At(level).Set is not null && await game.PicturesAsync(id, level, window, detail, apart: true, reality: map.Reality, open: OpenRoofs()) is MapPicturesDto pictures ? pictures : null;

	public Task TryEffectAsync(MapOwnEffectDto? effect)
	{
		if (effect == _triedEffect) return Task.CompletedTask;
		_triedEffect = effect;
		return ReadAsync();
	}

	/// <summary>Reads how the effects the plan leaves, and the one being edited, lie over the pictures on show.</summary>
	private async Task ReadEffectsAsync()
	{
		var asked = ++_effectsAsked;
		if (!map.Editing.Active || map.Id is not { } id || Read is not { } over || _of is not { } read || Tiles is not { } planned || map.Layout?.Map.Tiles?.At(map.Level) is not { } stored
			|| _triedEffect is null && planned.OwnEffects.SequenceEqual(stored.OwnEffects))
		{
			_effects = null;
			return;
		}
		var effects = planned.OwnEffects.ToDictionary(effect => effect.Id, effect => effect.Text, StringComparer.OrdinalIgnoreCase);
		if (_triedEffect is { } tried) effects[tried.Id] = tried.Text;
		var (left, bottom, right, top) = read.Window;
		var result = await game.TryEffectsAsync(id, new(over.Level, left, bottom, right, top, read.Detail, planned.Set == stored.Set ? null : planned.Set, effects, read.Seed, read.Reality)
		{
			Ground = read.Ground.Length == 0 ? null : read.Ground,
			Details = read.Details.Length == 0 ? null : read.Details,
			Pictures = read.Own.Length == 0 ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(read.Own),
			Types = read.Types.Length == 0 ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(read.Types),
			Heights = read.Heights.Length == 0 ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(read.Heights),
			Rooms = read.RoomTiles.Length == 0 ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(read.RoomTiles),
			Spacing = read.Spacing,
		});
		if (asked != _effectsAsked) return;
		// What was there stays when the game does not answer; the next change asks again.
		if (result is MapEffectsDto laid) _effects = laid;
		screen.Redraw();
	}

	/// <summary>Asks for the palette and what the effects say, over a single picture, while pictures are on show.</summary>
	public async Task FollowPaletteAsync(CancellationToken closed)
	{
		using var timer = new PeriodicTimer(PaletteWait);
		try
		{
			while (await timer.WaitForNextTickAsync(closed))
			{
				if (map.Editing.Active || map.Id is not { } id || Read is not { } shown) continue;
				if (await game.PicturesAsync(id, shown.Level, (0, 0, 0, 0), reality: map.Reality) is not MapPicturesDto { Palette: var palette, Stamp: var stamp } || Read != shown) continue;
				if (shown.Stamp != stamp)
				{
					await ReadAsync(again: true);
					continue;
				}
				if (shown.Palette == palette) continue;
				if (shown.Under is not null)
				{
					// The floors that show through may be in other colours too.
					await ReadAsync(again: true);
					continue;
				}
				Read = shown with { Palette = palette };
				screen.Redraw();
			}
		}
		catch (OperationCanceledException)
		{
			// The page was left.
		}
	}

	/// <summary>Every kind of effect the game has.</summary>
	private async ValueTask<MapEffectKinds> KindsAsync() =>
		_kinds ??= MapEffectKinds.BuiltIn.With(await game.TileSetsAsync() is TileMapsResponse installed ? installed.EffectKinds : []);

	/// <summary>
	/// The buildings to show the rooms of: every one for a builder, else the one with the chosen room. The game opens the one the character is in.
	/// </summary>
	private string OpenRoofs() => map.Editing.Active ? MapBuildingDto.All
		: map.Selected is { } id && map.Layout?.Rooms.GetValueOrDefault(id)?.Room.Environment is { } type && StandardTypes.Of(type)?.Group == StandardTypeGroup.Indoors ? id : "";

	/// <summary>How many pixels of the screen a place takes, nearly: a set's tile a little smaller than that is as sharp to the eye.</summary>
	private int Detail(double density)
	{
		var wanted = map.Shown.TileWidth * map.Zoom * density * 0.85;
		return Sizes.FirstOrDefault(detail => detail >= wanted, Sizes[^1]);
	}

	/// <summary>The pictures the plan adds to the map's own, changes or deletes, as a JSON object of what is written by id, empty text for a deleted one; empty when it does none of these.</summary>
	private static string PlannedPictures(MapTilesDto planned, MapTilesDto stored) =>
		planned.OwnPictures.Except(stored.OwnPictures)
			.Concat(stored.OwnPictures.ExceptBy(planned.OwnPictures.Select(own => own.Id), own => own.Id).Select(gone => gone with { Text = "" }))
			.ToDictionary(own => own.Id, own => own.Text) is { Count: > 0 } changed ? JsonSerializer.Serialize(changed) : "";

	/// <summary>What the plan draws terrain types as where that is not as stored, as a JSON object by type, empty text for as the set decides; empty when nothing differs.</summary>
	private static string PlannedTypes(IReadOnlyList<MapLegendDto> planned, IReadOnlyList<MapLegendDto> stored) => PlannedLegend(planned, stored, entry => entry.Tile);

	/// <summary>How high the plan makes terrain types where that is not as stored, in the same form.</summary>
	private static string PlannedHeights(IReadOnlyList<MapLegendDto> planned, IReadOnlyList<MapLegendDto> stored) => PlannedLegend(planned, stored, entry => entry.Height is null ? null : MapPlan.HeightText(entry.Height));

	private static string PlannedLegend(IReadOnlyList<MapLegendDto> planned, IReadOnlyList<MapLegendDto> stored, Func<MapLegendDto, string?> value)
	{
		var (next, before) = (Given(planned), Given(stored));
		var changed = next.Keys.Union(before.Keys).Order(StringComparer.Ordinal).Where(type => next.GetValueOrDefault(type) != before.GetValueOrDefault(type))
			.ToDictionary(type => type, type => next.GetValueOrDefault(type) ?? "");
		return changed.Count > 0 ? JsonSerializer.Serialize(changed) : "";

		Dictionary<string, string> Given(IReadOnlyList<MapLegendDto> legend) =>
			legend.Where(entry => value(entry) is not null).ToDictionary(entry => entry.Type, entry => value(entry)!, StringComparer.Ordinal);
	}

	/// <summary>
	/// The effect that puts ground past the edge of a level, as the plan and the effect being edited have it, or <c>none</c>; null
	/// when that is as the map itself has it.
	/// </summary>
	private static string? PlannedEdge(MapTilesDto planned, MapOwnEffectDto? tried, MapTilesDto stored, int level, MapEffectKinds kinds)
	{
		var (next, before) = (Edge(planned.OwnEffects.Where(effect => effect.Id != tried?.Id).Concat(tried is { } open ? [open] : [])), Edge(stored.OwnEffects));
		return next == before ? null : next ?? MapEffectSpec.None;

		string? Edge(IEnumerable<MapOwnEffectDto> own)
		{
			var effects = own.ToList();
			return effects.Concat(stored.InheritedEffects.Where(effect => effects.All(other => other.Id != effect.Id))).OrderBy(effect => effect.Id, StringComparer.Ordinal)
				.FirstOrDefault(effect => MapEffectSpec.IsWritten(effect.Text) && MapEffectSpec.Read(effect.Text, kinds) is MapEffectSpec spec
					&& (spec.Levels?.Holds(level) ?? true) && MapEdge.Of([spec]) is not null)?.Text;
		}
	}

	private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;
}
