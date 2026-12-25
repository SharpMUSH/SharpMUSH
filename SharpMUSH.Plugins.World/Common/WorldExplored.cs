using System.Collections.Immutable;
using System.Globalization;
using Mediator;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Common;

/// <summary>The places of a window of one level that someone sees now, and those they have seen.</summary>
public sealed record WorldKnown(IReadOnlySet<(int X, int Y)> InSight, IReadOnlySet<(int X, int Y)> Explored)
{
	/// <summary>Whether they have seen a place or see it now.</summary>
	public bool Holds(int x, int y) => InSight.Contains((x, y)) || Explored.Contains((x, y));
}

/// <summary>
/// Explored land. A map that says how far characters see (<see cref="MapSight.ExploreAttribute"/>) shows each of them only
/// what they have seen: every place in sight when they arrive somewhere, or leave it, is marked in an id set on them, one
/// set for each reality of each map (<see cref="SetOf"/>), which the map owns. Marks in the set of that name on the map
/// itself count for everyone. Places are marked whether or not they are painted, so land painted later on a marked place shows at once.
/// </summary>
public sealed class WorldExplored(IMediator mediator, WorldStore store, IAttributeService attributes, IRealityPolicy policy, IRealityLayers layers)
	: IObjectMoveListener, IFreedObjectCleanup
{
	/// <summary>What the names of the sets begin with.</summary>
	private const string SetPrefix = "EXPLORED#";

	/// <summary>The reality layer objects are on by default. Its marks are also used while the game has reality turned off.</summary>
	private static readonly string OrdinaryLayer = RealityConfiguration.Default.Layers[0];

	/// <summary>How many containers deep a character inside something is still found on the map.</summary>
	private const int MaxDepth = 20;

	/// <summary>The most boxes of explored places counted.</summary>
	private const int MaxCounted = 200_000;

	/// <summary>The id set of the places of map <paramref name="map"/> explored in <paramref name="reality"/>.</summary>
	public static string SetOf(DBRef map, string? reality) => reality is null || reality == OrdinaryLayer
		? string.Create(CultureInfo.InvariantCulture, $"{SetPrefix}{map.Number}")
		: string.Create(CultureInfo.InvariantCulture, $"{SetPrefix}{map.Number}:{reality.ToUpperInvariant()}");

	/// <summary>How far characters see on <paramref name="map"/> in <paramref name="reality"/>; null when it shows all its land.</summary>
	public ValueTask<int?> RadiusAsync(AnySharpObject map, string? reality) => new WorldLegend(attributes, map, reality).ExploreAsync();

	/// <summary>
	/// The places <paramref name="viewer"/> has seen or sees now, from (left, bottom) to (right, top) on <paramref name="level"/>; null
	/// when the map shows all its land in <paramref name="reality"/>. The caller checks whether the viewer may examine the map, and then skips this.
	/// </summary>
	public async ValueTask<WorldKnown?> KnownAsync(AnySharpObject viewer, AnySharpObject map, string? reality, int level, int left, int bottom,
		int right, int top, CancellationToken ct = default)
	{
		if (await RadiusAsync(map, reality) is not { } radius) return null;
		var land = new WorldLand(map.Object().DBRef, reality);
		IReadOnlySet<(int X, int Y)> sight = ImmutableHashSet<(int X, int Y)>.Empty;
		if (await StandsAsync(viewer, land.Map) is { } at && at.Z == level
			&& at.X + radius >= left && at.X - radius <= right && at.Y + radius >= bottom && at.Y - radius <= top)
			sight = await SightAsync(map, land, at, radius);
		return new(sight, await ExploredAsync(viewer.Object().DBRef, land, level, left, bottom, right, top, ct));
	}

	/// <summary>Those of <paramref name="places"/>, on any level, that <paramref name="viewer"/> has seen or sees now; null when the map shows all its land.</summary>
	public async ValueTask<IReadOnlySet<(int X, int Y, int Level)>?> KnownOfAsync(AnySharpObject viewer, AnySharpObject map, string? reality,
		IReadOnlyCollection<(int X, int Y, int Level)> places, CancellationToken ct = default)
	{
		if (await RadiusAsync(map, reality) is not { } radius) return null;
		var land = new WorldLand(map.Object().DBRef, reality);
		var known = new HashSet<(int X, int Y, int Level)>();
		if (await StandsAsync(viewer, land.Map) is { } at)
			known.UnionWith((await SightAsync(map, land, at, radius)).Select(place => (place.X, place.Y, at.Z)));
		if (places.Count > 0)
		{
			var asked = IdSelection.Of([.. places.Distinct().Select(place => new IdBox(new(place.X, place.X), new(place.Y, place.Y), new(place.Level, place.Level)))]);
			var marks = await mediator.Send(new ScanIdSetsQuery(Marks(viewer.Object().DBRef, land, asked, asked.Boxes.Count)), ct);
			known.UnionWith(marks.Boxes.SelectMany(box => box.Each())
				.Select(place => ((int)place.Axes[0].First, (int)place.Axes[1].First, (int)place.Axes[2].First)));
		}
		known.IntersectWith(places);
		return known;
	}

	/// <summary>Where <paramref name="viewer"/> stands on <paramref name="map"/>, themselves or in something there; null when they are elsewhere.</summary>
	public async ValueTask<WorldPosition?> StandsAsync(AnySharpObject viewer, DBRef map)
	{
		var at = viewer;
		for (var depth = 0; depth < MaxDepth && !at.IsRoom; depth++) at = (await at.Where()).WithExitOption();
		return at.IsRoom && store.Room(at.Object().DBRef) is { } stands && stands.Map == map.Number ? new(stands.X, stands.Y, stands.Z) : null;
	}

	/// <summary>The places seen from <paramref name="at"/>, painted or not.</summary>
	public async ValueTask<IReadOnlySet<(int X, int Y)>> SightAsync(AnySharpObject map, WorldLand land, WorldPosition at, int radius)
	{
		if (store.Map(land) is not { } record) return ImmutableHashSet<(int X, int Y)>.Empty;
		if (record.Space == MapSpaces.Graph) return Along(land, at, radius);
		// One place more on every side: the terrain that blocks the view may be just outside.
		var view = new WorldView(store, land, record, examine: true, new WorldLevels(at.Z, at.Z), at.X - radius - 1, at.Y - radius - 1,
			at.X + radius + 1, at.Y + radius + 1, records: true);
		return (await view.SightAsync(new WorldLegend(attributes, map, land.Reality), at.Z)).From(at.X, at.Y, radius);
	}

	/// <summary>On a graph map a character sees the places they can reach along at most <paramref name="steps"/> ways, none of them past a wall.</summary>
	private HashSet<(int X, int Y)> Along(WorldLand land, WorldPosition from, int steps)
	{
		var seen = new HashSet<(int X, int Y)> { (from.X, from.Y) };
		IReadOnlyList<WorldPosition> reached = [from];
		for (var step = 0; step < steps && reached.Count > 0; step++)
		{
			reached = [.. reached.SelectMany(place => store.Links(land, place.X, place.Y, place.Z)
				.Where(link => link.Z == from.Z && link.Edge != WorldEdge.Wall && WorldWays.Visible(store, land, examine: false, place, link))
				.Select(link => new WorldPosition(link.X, link.Y, link.Z)))
				.Where(place => seen.Add((place.X, place.Y)))];
		}
		return seen;
	}

	private async ValueTask<IReadOnlySet<(int X, int Y)>> ExploredAsync(DBRef viewer, WorldLand land, int level, int left, int bottom,
		int right, int top, CancellationToken ct)
	{
		var window = new MapWindow(level, left, bottom, right, top);
		return Places(await mediator.Send(new ScanIdSetsQuery(Marks(viewer, land, Box(window), Most(window))), ct));
	}

	/// <summary>The places of <paramref name="window"/> marked on <paramref name="holder"/> itself: a character, or the map for everyone.</summary>
	public async ValueTask<IReadOnlySet<(int X, int Y)>> MarkedAsync(DBRef holder, WorldLand land, MapWindow window, CancellationToken ct) =>
		Places(await MarksAsync(holder, land, Box(window), Most(window), ct));

	private static IdSelection Box(MapWindow window) =>
		IdSelection.Of(new IdBox(new(window.Left, window.Right), new(window.Bottom, window.Top), new(window.Level, window.Level)));

	private static int Most(MapWindow window) => (int)Math.Min(window.Width * window.Height, int.MaxValue);

	private static HashSet<(int X, int Y)> Places(IdSetScanResult found) =>
		found.Boxes.SelectMany(box => box.Each()).Select(place => ((int)place.Axes[0].First, (int)place.Axes[1].First)).ToHashSet();

	/// <summary>The marks of <paramref name="viewer"/> together with those everyone has.</summary>
	private static IdSetScan Marks(DBRef viewer, WorldLand land, IdSelection within, int most) =>
		new([new(viewer, SetOf(land.Map, land.Reality)), new(land.Map, SetOf(land.Map, land.Reality))], IdSetFilter.Without, [], within, most);

	/// <summary>How many of the places painted on <paramref name="land"/> <paramref name="viewer"/> has explored.</summary>
	public async ValueTask<long> CountAsync(AnySharpObject viewer, WorldLand land, CancellationToken ct = default)
	{
		if (store.Map(land) is not { Painted: true } record) return 0;
		var painted = new IdBox(new(record.Left, record.Right), new(record.Bottom, record.Top), new(record.Levels.Min(), record.Levels.Max()));
		var marks = await mediator.Send(new ScanIdSetsQuery(Marks(viewer.Object().DBRef, land, IdSelection.Of(painted), MaxCounted)), ct);
		var count = 0L;
		foreach (var tile in marks.Boxes.SelectMany(Tiles).GroupBy(part => part.Tile))
		{
			ct.ThrowIfCancellationRequested();
			var (left, bottom) = (tile.Key.X * WorldGrid.TileSide, tile.Key.Y * WorldGrid.TileSide);
			var cells = store.Window(land, tile.Key.Level, left, bottom, left + WorldGrid.TileSide - 1, bottom + WorldGrid.TileSide - 1, records: false)?.Cells;
			// Boxes of one scan never overlap, so no place counts twice.
			count += tile.Sum(part => Within(part).LongCount(place => cells?.GetValueOrDefault(place).Terrain is > 0));
		}
		return count;

		IEnumerable<((int X, int Y, int Level) Tile, IdBox Box)> Tiles(IdBox box)
		{
			for (var level = box.Axes[2].First; level <= box.Axes[2].Last; level++)
				for (var x = Tile(box.Axes[0].First); x <= Tile(box.Axes[0].Last); x++)
					for (var y = Tile(box.Axes[1].First); y <= Tile(box.Axes[1].Last); y++) yield return ((x, y, (int)level), box);
		}

		static int Tile(long axis) => WorldGrid.Split((int)axis).Tile;

		static IEnumerable<(int X, int Y)> Within(((int X, int Y, int Level) Tile, IdBox Box) part)
		{
			var (left, bottom) = (part.Tile.X * WorldGrid.TileSide, part.Tile.Y * WorldGrid.TileSide);
			var (right, top) = (Math.Min(left + WorldGrid.TileSide - 1, (int)part.Box.Axes[0].Last), Math.Min(bottom + WorldGrid.TileSide - 1, (int)part.Box.Axes[1].Last));
			for (var y = Math.Max(bottom, (int)part.Box.Axes[1].First); y <= top; y++)
				for (var x = Math.Max(left, (int)part.Box.Axes[0].First); x <= right; x++) yield return (x, y);
		}
	}

	/// <summary>
	/// The realities of <paramref name="map"/> that <paramref name="viewer"/> sees: those they perceive it in, or while reality is off its
	/// ordinary land, null.
	/// </summary>
	public async ValueTask<IReadOnlyList<string?>> SeenInAsync(DBRef viewer, DBRef map, CancellationToken ct = default)
	{
		if (!await policy.IsEnabledAsync(ct)) return [null];
		return [.. await layers.PerceivedAsync(viewer, map, ct)];
	}

	/// <summary>Adds places to what <paramref name="holder"/>, a character or the map itself for everyone, has explored, or takes them away.</summary>
	public async ValueTask<Result<IdSetChanged>> ChangeAsync(DBRef holder, WorldLand land, IdSelection places, IdSetChange change, CancellationToken ct = default)
	{
		var set = SetOf(land.Map, land.Reality);
		if (await mediator.Send(new GetIdSetDefinitionQuery(set), ct) is not IdSetDefinition { Owner: var owner } || !owner.Equals(land.Map))
			await mediator.Send(new DefineIdSetCommand(set, land.Map), ct);
		return await mediator.Send(new ChangeIdSetCommand(new(holder, set), places, change), ct);
	}

	/// <summary>Everything <paramref name="from"/> has explored of <paramref name="within"/>, as places to add for another.</summary>
	public async ValueTask<IdSetScanResult> MarksAsync(DBRef from, WorldLand land, IdSelection within, int most, CancellationToken ct = default) =>
		await mediator.Send(new ScanIdSetsQuery(IdSetScan.Of(new(from, SetOf(land.Map, land.Reality)), within, most)), ct);

	/// <summary>
	/// Marks what the characters who moved see from their new place, and what they see from the place they left. A gate may have opened
	/// there since they arrived, so that they see more from it.
	/// </summary>
	public async ValueTask ObjectMovedAsync(ObjectMovedNotification moved, CancellationToken cancellationToken)
	{
		foreach (var room in new[] { moved.OldLocation, moved.NewLocation.Object().DBRef })
		{
			if (store.Room(room) is not { } stands) continue;
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef((int)stands.Map, stands.MapCreated)), cancellationToken) is not AnySharpObject map) continue;
			await foreach (var character in CharactersAsync(moved.Target.WithRoomOption(), 0, cancellationToken))
				await LookAsync(character, map, new(stands.X, stands.Y, stands.Z), cancellationToken);
		}
	}

	/// <summary>Marks what <paramref name="character"/> sees from <paramref name="at"/>, in each reality they see.</summary>
	private async ValueTask LookAsync(DBRef character, AnySharpObject map, WorldPosition at, CancellationToken ct)
	{
		foreach (var reality in await SeenInAsync(character, map.Object().DBRef, ct))
		{
			if (await RadiusAsync(map, reality) is not { } radius) continue;
			var land = new WorldLand(map.Object().DBRef, reality);
			var seen = await SightAsync(map, land, at, radius);
			// Only their own marks count here: places shown to everyone are marked for them too, and stay seen when staff stop showing those.
			var marked = await MarkedAsync(character, land, new(at.Z, at.X - radius, at.Y - radius, at.X + radius, at.Y + radius), ct);
			var found = seen.Where(place => !marked.Contains(place)).ToList();
			if (found.Count > 0) await ChangeAsync(character, land, IdSelection.Of(Boxes(found, at.Z)), IdSetChange.Add, ct);
		}
	}

	/// <summary><paramref name="places"/> of one level as boxes, one for each run along a row.</summary>
	public static IdBox[] Boxes(IEnumerable<(int X, int Y)> places, int level) =>
		[.. Runs(places).Select(run => new IdBox(new(run.From, run.To), new(run.Y, run.Y), new(level, level)))];

	/// <summary><paramref name="places"/> as runs along rows, north first and west first in each.</summary>
	public static IReadOnlyList<MapRunDto> Runs(IEnumerable<(int X, int Y)> places)
	{
		var runs = new List<MapRunDto>();
		foreach (var (x, y) in places.OrderByDescending(place => place.Y).ThenBy(place => place.X))
		{
			if (runs.Count > 0 && runs[^1] is var last && last.Y == y && last.To == x - 1) runs[^1] = last with { To = x };
			else runs.Add(new(y, x, x));
		}
		return runs;
	}

	/// <summary>The players among <paramref name="what"/> and what it carries: a boat takes its passengers along.</summary>
	private async IAsyncEnumerable<DBRef> CharactersAsync(AnySharpObject what, int depth,
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
	{
		if (what.IsPlayer) yield return what.Object().DBRef;
		if (depth == MaxDepth) yield break;
		await foreach (var inside in mediator.CreateStream(new GetContentsQuery(what.Object().DBRef), ct))
			await foreach (var character in CharactersAsync(inside.WithRoomOption(), depth + 1, ct)) yield return character;
	}

	/// <summary>When a map is destroyed its marks are removed from every character, so that a new object with the same number starts with none.</summary>
	public async ValueTask ObjectsFreedAsync(IReadOnlyCollection<DBRef> objids, CancellationToken cancellationToken = default)
	{
		var sets = objids.Select(objid => SetOf(objid, null)).ToHashSet(StringComparer.Ordinal);
		foreach (var definition in await mediator.Send(new GetIdSetDefinitionsQuery(), cancellationToken))
		{
			if (sets.Contains(definition.Name.Split(':')[0])) await mediator.Send(new UndefineIdSetCommand(definition.Name), cancellationToken);
		}
	}
}
