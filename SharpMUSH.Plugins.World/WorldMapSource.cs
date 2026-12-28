using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World;

/// <summary>
/// The World map's view of the stored maps: the space a map's places are in, and a window of them as a viewer may see
/// them. Reads only. A place whose data hides it (<c>render.hidden</c>) is drawn as its bare terrain, with none of its
/// walls, for a viewer who may not examine the map. On a map its characters explore (<see cref="WorldExplored"/>), the
/// places such a viewer has not seen are left out, and named as unexplored whether anything is there or not.
/// </summary>
public sealed class WorldMapSource(WorldStore store, IAttributeService attributes, IPermissionService permissions, WorldExplored explored) : IWorldMapRealitySource
{
	public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct) => SpaceAsync(map, null, ct);

	public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, string? reality, CancellationToken ct)
	{
		var land = new WorldLand(map.Object().DBRef, reality);
		return ValueTask.FromResult<Found<MapSpaceDto>>(store.Map(land) is { } record
			? Leaning(land, new MapSpaceDto(record.Space, record.Left, record.Bottom, record.Right, record.Top, record.Levels))
			: new NotFound());
	}

	private MapSpaceDto Leaning(WorldLand land, MapSpaceDto space) =>
		MapSpaces.IsHex(space.Kind) && store.Lean(land, space.Kind) is var (least, most)
			? space with { LeanLeast = least, LeanMost = most }
			: space;

	public ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct) =>
		HiddenAsync(viewer, map, x, y, level, null, ct);

	public async ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, string? reality, CancellationToken ct) =>
		WorldPlaceData.Hidden(WorldPlaceData.Parse(store.Place(new WorldLand(map.Object().DBRef, reality), x, y, level)?.Data))
		&& !await permissions.CanExamine(viewer, map);

	public async ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> SeenAsync(AnySharpObject viewer, AnySharpObject map, string? reality,
		IReadOnlyCollection<(int X, int Y, int Level)> places, CancellationToken ct)
	{
		if (await permissions.CanExamine(viewer, map)) return new NotFound();
		return await explored.KnownOfAsync(viewer, map, reality, places, ct) is { } known ? new(known) : new(new NotFound());
	}

	public async ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> InSightAsync(AnySharpObject viewer, AnySharpObject map,
		IReadOnlyList<string> realities, CancellationToken ct)
	{
		if (await permissions.CanExamine(viewer, map)) return new NotFound();
		var dbref = map.Object().DBRef;
		var at = await explored.StandsAsync(viewer, dbref);
		var seen = new HashSet<(int X, int Y, int Level)>();
		foreach (var reality in realities.Count == 0 ? [null] : realities.Cast<string?>())
		{
			if (await explored.RadiusAsync(map, reality) is not { } radius) return new NotFound();
			if (at is { } from) seen.UnionWith((await explored.SightAsync(map, new(dbref, reality), from, radius)).Select(place => (place.X, place.Y, from.Z)));
		}
		return seen;
	}

	public async ValueTask<MapMarksDto> MarksAsync(AnySharpObject map, AnySharpObject? character, string? reality, MapWindow window, CancellationToken ct)
	{
		var land = new WorldLand(map.Object().DBRef, reality);
		return new(WorldExplored.Runs(await explored.MarkedAsync((character ?? map).Object().DBRef, land, window, ct)));
	}

	public async ValueTask<Found<string>> LentNameAsync(AnySharpObject map, int x, int y, int level, string? reality, CancellationToken ct)
	{
		var land = new WorldLand(map.Object().DBRef, reality);
		return store.StandingAt(land.Map, x, y, level) is { } room && store.Room(room) is { Permanent: false }
			&& await WorldRooms.NameAsync(store, new WorldLegend(attributes, map, reality), land, new(x, y, level)) is { } name
			? name
			: new NotFound();
	}

	public ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct) =>
		CellsAsync(viewer, map, window, null, [], ct);

	public async ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, string? reality,
		IReadOnlyList<string> others, CancellationToken ct)
	{
		var examine = await permissions.CanExamine(viewer, map);
		var shown = await ReadAsync(viewer, map, window, reality, examine, ct);
		if (shown.Truncated || store.Map(map.Object().DBRef)?.Realities is not { Count: > 0 } painted) return shown;

		// Two realities with nothing painted for either alone have the same land.
		bool Own(string? layer) => layer is not null && painted.Any(own => own.Layer == layer);
		var elsewhere = new Dictionary<(int X, int Y), List<string>>();
		foreach (var other in others.Where(layer => layer != reality && (Own(layer) || Own(reality))))
		{
			var there = await ReadAsync(viewer, map, window, other, examine, ct);
			var unknown = Unexplored(shown).Union(Unexplored(there)).ToHashSet();
			foreach (var place in Differing(shown, there).Where(place => !unknown.Contains(place)))
			{
				if (!elsewhere.TryGetValue(place, out var layers)) elsewhere[place] = layers = [];
				layers.Add(other);
			}
		}

		return shown with
		{
			Elsewhere =
			[
				.. elsewhere.OrderByDescending(entry => entry.Key.Y).ThenBy(entry => entry.Key.X)
					.Select(entry => new MapElsewhereDto(entry.Key.X, entry.Key.Y, entry.Value)),
			],
		};
	}

	private static IEnumerable<(int X, int Y)> Unexplored(MapCellsDto cells) =>
		(cells.Explored?.Unexplored ?? []).SelectMany(run => Enumerable.Range(run.From, run.To - run.From + 1).Select(x => (x, run.Y)));

	/// <summary>
	/// The places one drawing of a window has otherwise than another. What a legend says of a type differs wherever the type
	/// stands, so it marks no place; what is painted on a place does.
	/// </summary>
	private static HashSet<(int X, int Y)> Differing(MapCellsDto one, MapCellsDto other)
	{
		var places = Changed(one.Cells, other.Cells, cell => (cell.X, cell.Y, ""),
			(a, b) => a with { Closed = false, Reason = null, Info = [] } == b with { Closed = false, Reason = null, Info = [] } && a.Info.SequenceEqual(b.Info));
		places.UnionWith(Changed(one.Walls, other.Walls, wall => (wall.X, wall.Y, wall.Side), (a, b) => a.Kind == b.Kind));
		places.UnionWith(Changed(one.Panes, other.Panes, pane => (pane.X, pane.Y, pane.Side), (a, b) => a.Sight == b.Sight));
		places.UnionWith(Changed(one.Links, other.Links, link => (link.X, link.Y, link.Way), (a, b) => a with { Reason = null } == b with { Reason = null }));
		return places;
	}

	private static HashSet<(int X, int Y)> Changed<T>(IReadOnlyList<T> one, IReadOnlyList<T> other, Func<T, (int X, int Y, string Of)> key,
		Func<T, T, bool> same) where T : class
	{
		var left = other.ToDictionary(key);
		var changed = new HashSet<(int X, int Y)>();
		foreach (var item in one)
		{
			var (x, y, _) = key(item);
			if (!left.Remove(key(item), out var twin) || !same(item, twin)) changed.Add((x, y));
		}
		changed.UnionWith(left.Keys.Select(at => (at.X, at.Y)));
		return changed;
	}

	private async ValueTask<MapCellsDto> ReadAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, string? reality, bool examine, CancellationToken ct)
	{
		var (level, left, bottom, right, top) = (window.Level, window.Left, window.Bottom, window.Right, window.Top);
		var empty = new MapCellsDto(level, left, bottom, right, top, [], [], false);
		if (window.Cells > MapWindow.MaxCells) return empty with { Truncated = true };
		var dbref = map.Object().DBRef;
		var land = new WorldLand(dbref, reality);
		// The window reads a row more above it: a hex place's northwest edge is stored on the place up and to the left.
		if (store.Window(land, level, left, bottom, right, top + 1) is not { } read) return empty;
		var space = read.Map.Space;

		var legend = new WorldLegend(attributes, map, reality);
		bool Inside(int x, int y) => x >= left && x <= right && y >= bottom && y <= top;
		// One place more on every side, for the walls between the window and the places beside it.
		var knowledge = examine ? null : await explored.KnownAsync(viewer, map, reality, level, left - 1, bottom - 1, right + 1, top + 1, ct);
		bool Known(int x, int y) => knowledge?.Holds(x, y) ?? true;

		var cells = new List<MapCellDto>();
		foreach (var ((x, y), cell) in read.Cells.OrderByDescending(entry => entry.Key.Y).ThenBy(entry => entry.Key.X))
		{
			if (!Inside(x, y) || !Known(x, y) || read.Map.Type(cell.Terrain) is not { } type) continue;
			var place = read.Places.GetValueOrDefault((x, y));
			var data = WorldPlaceData.Parse(place?.Data);
			// A hidden place reads as bare terrain: nothing of the place itself shows.
			var detail = read.Details.GetValueOrDefault((x, y));
			if (!examine && WorldPlaceData.Hidden(data)) (place, data, detail) = (null, null, default);
			var terrain = await legend.TerrainAsync(type);
			var shown = new MapCellDto(x, y, type)
			{
				Id = WorldPlaceId.Of(dbref, x, y, level),
				Name = place?.Name,
				Closed = terrain.Closed is not null,
				Reason = terrain.Closed,
				Icon = WorldPlaceData.Render(data, "icon"),
				Tone = WorldPlaceData.Render(data, "tone")?.ToLowerInvariant(),
				Label = WorldPlaceData.Render(data, "label"),
				Badge = WorldPlaceData.Render(data, "badge"),
				Image = WorldPlaceData.Render(data, "image"),
				Info = WorldPlaceData.Info(data),
			};
			cells.Add(MapDetail.Kinds.Aggregate(shown, (cell, kind) => cell.With(kind, detail[kind])));
		}

		bool HiddenAt(int x, int y) =>
			!examine && WorldPlaceData.Hidden(WorldPlaceData.Parse(read.Places.GetValueOrDefault((x, y))?.Data));

		var walls = new List<MapWallDto>();
		foreach (var ((x, y), cell) in read.Cells)
		{
			if (cell.Edges == 0 || HiddenAt(x, y)) continue;
			var reasons = read.Places.GetValueOrDefault((x, y))?.Reasons;
			foreach (var owned in WorldGrid.Owned(space))
			{
				var (dx, dy, _) = WorldGrid.Step(owned);
				if (Inside(x, y) || (owned != WorldSide.Up && Inside(x + dx, y + dy))) Add(x, y, owned);
			}

			void Add(int ax, int ay, WorldSide owned)
			{
				var edge = WorldGrid.Edge(cell.Edges, owned);
				var reason = reasons?.GetValueOrDefault(WorldGrid.Letter(owned));
				var (dx, dy, _) = WorldGrid.Step(owned);
				if (owned != WorldSide.Up && HiddenAt(x + dx, y + dy)) return;
				// A wall between two places is sent when either has been seen.
				if (!Known(x, y) && (owned == WorldSide.Up || !Known(x + dx, y + dy))) return;
				switch (edge)
				{
					case WorldEdge.Wall:
						var secret = examine && read.Places.GetValueOrDefault((x, y))?.Secrets?.Contains(WorldGrid.Letter(owned)) == true;
						walls.Add(new MapWallDto(ax, ay, WorldGrid.Letter(owned), secret ? MapWallKinds.Secret : MapWallKinds.Wall, reason));
						break;
					case WorldEdge.Lock:
						var anyone = read.Places.GetValueOrDefault((x, y))?.Keys?.GetValueOrDefault(WorldGrid.Letter(owned)) == WorldGround.AnyoneKey;
						walls.Add(new MapWallDto(ax, ay, WorldGrid.Letter(owned), anyone ? MapWallKinds.Door : MapWallKinds.Lock, reason));
						break;
					case WorldEdge.OneWayOut:
						walls.Add(new MapWallDto(ax, ay, WorldGrid.Letter(owned), MapWallKinds.OneWay, reason));
						break;
					// One way in from above is the level above's to draw, as a way down.
					case WorldEdge.OneWayIn when owned != WorldSide.Up:
						walls.Add(new MapWallDto(ax + dx, ay + dy, WorldGrid.Letter(WorldGrid.Opposite(owned)), MapWallKinds.OneWay, reason));
						break;
				}
			}
		}

		// A place's down side is the up side of the place below it, which the level below holds.
		if (store.Window(land, level - 1, left, bottom, right, top) is { } below)
		{
			foreach (var ((x, y), cell) in below.Cells)
			{
				if (!Inside(x, y) || !Known(x, y) || cell.Edges == 0) continue;
				if (!examine && WorldPlaceData.Hidden(WorldPlaceData.Parse(below.Places.GetValueOrDefault((x, y))?.Data))) continue;
				var reason = below.Places.GetValueOrDefault((x, y))?.Reasons?.GetValueOrDefault(WorldGrid.Letter(WorldSide.Up));
				var kind = WorldGrid.Edge(cell.Edges, WorldSide.Up) switch
				{
					WorldEdge.Wall => MapWallKinds.Wall,
					WorldEdge.Lock => MapWallKinds.Lock,
					// One way in from above leads down out of this place.
					WorldEdge.OneWayIn => MapWallKinds.OneWay,
					_ => null,
				};
				if (kind is not null) walls.Add(new MapWallDto(x, y, WorldGrid.Letter(WorldSide.Down), kind, reason));
			}
		}

		var links = new List<MapLinkDto>();
		if (space == MapSpaces.Graph)
		{
			foreach (var cell in cells)
			{
				var at = new WorldPosition(cell.X, cell.Y, level);
				foreach (var link in store.Links(land, cell.X, cell.Y, level).Where(link => WorldWays.Visible(store, land, examine, at, link)))
				{
					if (knowledge is not null && !await LeadsToKnownAsync(link)) continue;
					var kind = link.Edge switch
					{
						WorldEdge.Wall => MapWallKinds.Wall,
						WorldEdge.Lock => MapWallKinds.Lock,
						_ => null,
					};
					links.Add(new MapLinkDto(cell.X, cell.Y, link.Way, link.Names, link.X, link.Y, link.Z, kind, kind is null ? null : link.Reason));
				}
			}
		}

		// What sight does at a side is the map's keeping: a player learns of it by looking.
		var panes = examine
			? read.Places.Where(entry => entry.Value.Sight is not null).OrderByDescending(entry => entry.Key.Y).ThenBy(entry => entry.Key.X)
				.SelectMany(entry => entry.Value.Sight!.Select(side => new MapPaneDto(entry.Key.X, entry.Key.Y, side.Key, side.Value)))
			: [];
		return empty with { Cells = cells, Walls = walls, Links = links, Panes = [.. panes], Explored = knowledge is null ? null : Told(knowledge) };

		async ValueTask<bool> LeadsToKnownAsync(WorldLinkRecord link) => link.Z == level && Inside(link.X, link.Y)
			? Known(link.X, link.Y)
			: await explored.KnownAsync(viewer, map, reality, link.Z, link.X, link.Y, link.X, link.Y, ct) is { } end && end.Holds(link.X, link.Y);

		MapExploredDto Told(WorldKnown known)
		{
			var window = Enumerable.Range(bottom, top - bottom + 1).SelectMany(y => Enumerable.Range(left, right - left + 1).Select(x => (X: x, Y: y))).ToList();
			return new(WorldExplored.Runs(window.Where(place => !known.Holds(place.X, place.Y))),
				WorldExplored.Runs(window.Where(place => known.Explored.Contains(place) && !known.InSight.Contains(place))));
		}
	}
}
