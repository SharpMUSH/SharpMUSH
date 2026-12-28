using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Common;

/// <summary>What <c>worldcell()</c>, <c>worldrow()</c> and <c>worlddraw()</c> tell of a place.</summary>
public enum WorldPlaceField
{
	/// <summary>Its terrain type.</summary>
	Type,

	/// <summary>Its type's label, from the map's legend.</summary>
	Label,

	/// <summary>The character a text drawing shows for its type.</summary>
	Char,

	/// <summary>Its own icon, else its type's.</summary>
	Icon,

	/// <summary>Its own tone, else its type's.</summary>
	Tone,

	/// <summary>Its own picture.</summary>
	Image,

	/// <summary>The name it was given.</summary>
	Name,

	/// <summary>Whether its type is closed: 1 or 0.</summary>
	Closed,

	/// <summary>Why its type is closed.</summary>
	Reason,

	/// <summary>Its id, as a mapper keys it.</summary>
	Id,

	/// <summary>The room standing on it; reading this lends none.</summary>
	Room,

	/// <summary>Its sides that are not open, each as <c>&lt;side&gt;:&lt;state&gt;</c>.</summary>
	Walls,

	/// <summary>The level it is on.</summary>
	Level,

	/// <summary>How far east it is.</summary>
	X,

	/// <summary>How far north it is.</summary>
	Y,

	/// <summary>What <c>@world/data</c> keeps there, as JSON.</summary>
	Data,

	/// <summary>Whether the room on it was placed there to stay.</summary>
	Permanent,

	/// <summary>The ways out of it <c>worldway()</c> takes.</summary>
	Ways,

	/// <summary>Where it is, as <c>x,y,z</c>.</summary>
	Coords,

	/// <summary>What its type does to sight: <c>clear</c>, <c>near</c> or <c>blocked</c>.</summary>
	Sight,

	/// <summary>How high its ground is: its own height, else its type's.</summary>
	Height,

	/// <summary>Its sides sight does not pass, by letter.</summary>
	Screens,

	/// <summary>Its sides where sight is set apart from the map's rules, each as <c>&lt;side&gt;:&lt;clear or blocked&gt;</c>.</summary>
	Panes,

	/// <summary>The picture chosen for it, with its size after a <c>*</c>.</summary>
	Tile,

	/// <summary>The ground chosen for under its road, bridge or picture.</summary>
	Ground,

	/// <summary>Whether the trees and other things the tile set puts on the ground are drawn there: <c>all</c> or <c>none</c>.</summary>
	Decor,
}

/// <summary>What there is to know of a <see cref="WorldPlaceField"/>.</summary>
public static class WorldPlaceFields
{
	/// <summary>
	/// What <c>json</c> alone gives of a place: every field but its ways, which are the same for most places of a map, its
	/// position a second time, what it does to sight, and how it is drawn with a tile set.
	/// </summary>
	public static readonly IReadOnlyList<WorldPlaceField> All = [.. Enum.GetValues<WorldPlaceField>().Where(field => field < WorldPlaceField.Ways)];

	/// <summary>Whether the field is read from, or hidden by, what is kept about a place beyond its terrain.</summary>
	public static bool NeedsRecords(WorldPlaceField field) => field is WorldPlaceField.Icon or WorldPlaceField.Tone
		or WorldPlaceField.Image or WorldPlaceField.Name or WorldPlaceField.Room or WorldPlaceField.Walls or WorldPlaceField.Data
		or WorldPlaceField.Permanent or WorldPlaceField.Height or WorldPlaceField.Screens or WorldPlaceField.Panes
		or WorldPlaceField.Tile or WorldPlaceField.Ground or WorldPlaceField.Decor;
}

/// <summary>How the World plugin's sides are given to <see cref="MapSight"/>.</summary>
public static class WorldSight
{
	/// <summary>What stands on an edge, as <see cref="MapWallKinds"/>; null for an open one.</summary>
	public static string? Kind(WorldEdge edge) => edge switch
	{
		WorldEdge.Wall => MapWallKinds.Wall,
		WorldEdge.Lock => MapWallKinds.Lock,
		WorldEdge.OneWayOut or WorldEdge.OneWayIn => MapWallKinds.OneWay,
		_ => null,
	};

	/// <summary>The side of a place in <paramref name="space"/> that the step (dx, dy) leads through.</summary>
	public static WorldSide Side(string space, int dx, int dy) => (dx, dy) switch
	{
		(0, 1) => space == MapSpaces.PointyHex ? WorldSide.PointyNorthEast : WorldSide.North,
		(0, -1) => space == MapSpaces.PointyHex ? WorldSide.PointySouthWest : WorldSide.South,
		(1, 0) => space == MapSpaces.Hex ? WorldSide.NorthEast : WorldSide.East,
		(-1, 0) => space == MapSpaces.Hex ? WorldSide.SouthWest : WorldSide.West,
		(1, -1) => WorldSide.SouthEast,
		_ => WorldSide.NorthWest,
	};
}

/// <summary>
/// The levels a view reads, both ends included: looked down through, or each as a <paramref name="Layered">layer</paramref>
/// of its own, from <paramref name="First"/> to <paramref name="Last"/>.
/// </summary>
public readonly record struct WorldLevels(int First, int Last, bool Layered = false)
{
	/// <summary>What stands between the ends of a range of layers.</summary>
	public const string LayerMark = "..";

	public int Low => Math.Min(First, Last);

	public int High => Math.Max(First, Last);

	/// <summary>Each level on its own, from <see cref="First"/> to <see cref="Last"/>.</summary>
	public IEnumerable<int> Layers()
	{
		for (var step = 0; step <= High - Low; step++) yield return First <= Last ? First + step : First - step;
	}

	/// <summary>The most levels one view looks through.</summary>
	public const int Most = 100;

	/// <summary>
	/// <c>z</c>, <c>low:high</c> in either order to look down through, <c>first..last</c> for layers, or nothing for level 0;
	/// null otherwise, or past reach or <see cref="Most"/>.
	/// </summary>
	public static WorldLevels? Parse(string text)
	{
		if (text.Length == 0) return new WorldLevels(0, 0);
		var layered = text.Contains(LayerMark);
		var parts = text.Split(layered ? LayerMark : ":", StringSplitOptions.TrimEntries);
		if (parts.Length > 2 || Level(parts[0]) is not { } first || Level(parts[^1]) is not { } last) return null;
		var levels = new WorldLevels(first, last, layered);
		return levels.High - levels.Low < Most ? levels : null;
	}

	private static int? Level(string text) =>
		int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level) && WorldGrid.InReach(0, 0, level)
			? level
			: null;
}

/// <summary>
/// The places from (left, bottom) to (right, top) of a stored map as a reader may see them, looking down through
/// <paramref name="levels"/>. A level is read whole the first time a place on it is asked for, so a drawing of any size
/// costs one read a level, not one a place.
/// </summary>
/// <param name="examine">Whether the reader may examine the map, and so sees the places its data hides.</param>
/// <param name="records">Whether to read what is kept about the places beyond their terrain and edges.</param>
/// <param name="known">The places the reader has seen on each painted level; null when the map shows them everything.</param>
public sealed class WorldView(WorldStore store, WorldLand map, WorldMapRecord record, bool examine, WorldLevels levels,
	int left, int bottom, int right, int top, bool records, IReadOnlyDictionary<int, WorldKnown>? known = null)
{
	private Dictionary<int, WorldWindowRead?> _levels = [];
	private readonly int[] _painted = [.. record.Levels.Where(level => level >= levels.Low && level <= levels.High).OrderDescending()];

	/// <summary>The same view of <paramref name="level"/> alone, sharing what is read.</summary>
	public WorldView Layer(int level) =>
		new(store, map, record, examine, new WorldLevels(level, level), left, bottom, right, top, records, known) { _levels = _levels };

	/// <summary>Whether the reader has seen a place, painted or not.</summary>
	public bool Knows(WorldPosition at) => known is null || (known.GetValueOrDefault(at.Z)?.Holds(at.X, at.Y) ?? false);

	/// <summary>The highest place painted at (x, y) on the levels looked through that the reader has seen; null when none is.</summary>
	public WorldPosition? Top(int x, int y)
	{
		foreach (var level in _painted)
		{
			var at = new WorldPosition(x, y, level);
			if (Knows(at) && record.Type(Cell(at).Terrain) is not null) return at;
		}
		return null;
	}

	/// <summary>The terrain and owned edges of a place in the view, or of one beside it.</summary>
	public WorldCell Cell(WorldPosition at) => Level(at.Z)?.Cells.GetValueOrDefault((at.X, at.Y)) ?? default;

	/// <summary>What is kept about a place, as the reader may see it: nothing for a hidden one.</summary>
	public WorldPlaceRecord? Place(WorldPosition at) => Hidden(at) ? null : Record(at);

	/// <summary>Whether the place's data hides it from the reader.</summary>
	public bool Hidden(WorldPosition at) => !examine && WorldPlaceData.Hidden(WorldPlaceData.Parse(Record(at)?.Data));

	/// <summary>A text the place's data gives under <c>render</c>, or null.</summary>
	public string? Render(WorldPosition at, string key) => WorldPlaceData.Render(WorldPlaceData.Parse(Place(at)?.Data), key);

	/// <summary>The height, picture and other details of a place, as the reader may see them: nothing for a hidden one.</summary>
	public WorldDetail Detail(WorldPosition at) => Hidden(at) ? default : Level(at.Z)?.Details.GetValueOrDefault((at.X, at.Y)) ?? default;

	/// <summary>
	/// The place's sides that are not open, as it sees them, with the state of each: <c>wall</c> (or a one-way side the
	/// wrong way round), <c>secret</c> for a secret door when the reader may read the map, <c>oneway</c>, <c>door</c> or <c>lock</c>. A side shared with a hidden place is left out, and a hidden place
	/// has none.
	/// </summary>
	public IReadOnlyList<(string Side, string State)> Walls(WorldPosition at) => Hidden(at)
		? []
		: [.. WorldGrid.Sides(record.Space)
			.Select(side => (Side: side, State: State(at, side)))
			.Where(entry => entry.State is not null && !Hidden(at.Toward(entry.Side)))
			.Select(entry => (WorldGrid.Letter(entry.Side), entry.State!))];

	/// <summary>
	/// The place's sides, but up and down, that sight does not pass, given the map's rules for walls and locked sides. As
	/// with <see cref="Walls"/>, nothing is told of a side a hidden place shares.
	/// </summary>
	public IReadOnlyList<string> Screens(WorldPosition at, (string? Wall, string? Lock) rules) => Hidden(at)
		? []
		: [.. WorldGrid.Sides(record.Space)
			.Where(side => side is not (WorldSide.Up or WorldSide.Down) && Shut(at, side, rules) && !Hidden(at.Toward(side)))
			.Select(WorldGrid.Letter)];

	/// <summary>
	/// The place's sides where <c>@world/sight</c> says what sight does, and what. As with <see cref="Walls"/>, nothing is
	/// told of a side a hidden place shares.
	/// </summary>
	public IReadOnlyList<(string Side, string Sight)> Panes(WorldPosition at)
	{
		if (Hidden(at)) return [];
		var panes = new List<(string, string)>();
		foreach (var side in WorldGrid.Sides(record.Space))
		{
			var (x, y, z, owned, _) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
			if (z == at.Z && Record(new WorldPosition(x, y, z))?.Sight?.GetValueOrDefault(WorldGrid.Letter(owned)) is { } sight && !Hidden(at.Toward(side)))
				panes.Add((WorldGrid.Letter(side), sight));
		}
		return panes;
	}

	/// <summary>Whether sight does not pass a side of the place, whoever asks.</summary>
	internal bool Shut(WorldPosition at, WorldSide side, (string? Wall, string? Lock) rules)
	{
		var (x, y, z, owned, _) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
		var owner = new WorldPosition(x, y, z);
		return MapSight.Shut(WorldSight.Kind(WorldGrid.Edge(Cell(owner).Edges, owned)),
			Record(owner)?.Sight?.GetValueOrDefault(WorldGrid.Letter(owned)), rules.Wall, rules.Lock);
	}

	/// <summary>
	/// What can be seen on one level of the view, which must have been read with its records. It answers for the places as
	/// they are, hidden ones too: a wall no one is told of still hides what is behind it.
	/// </summary>
	public async ValueTask<MapSight> SightAsync(WorldLegend legend, int level)
	{
		var kinds = new Dictionary<ushort, MapSightPlace>();
		foreach (var terrain in (Level(level)?.Cells.Values ?? []).Select(cell => cell.Terrain).Distinct())
		{
			if (record.Type(terrain) is { } type) kinds[terrain] = await legend.SightAsync(type);
		}
		var rules = await legend.SightRulesAsync();
		return new MapSight(record.Space, (x, y) =>
			{
				var kind = kinds.GetValueOrDefault(Cell(new WorldPosition(x, y, level)).Terrain);
				return Level(level)?.Details.GetValueOrDefault((x, y)).Level is { } height ? kind with { Height = height } : kind;
			},
			(x, y, dx, dy) => Shut(new WorldPosition(x, y, level), WorldSight.Side(record.Space, dx, dy), rules));
	}

	private string? State(WorldPosition at, WorldSide side)
	{
		var (x, y, z, owned, flipped) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
		var edge = WorldGrid.Edge(Cell(new WorldPosition(x, y, z)).Edges, owned);
		return (flipped ? WorldGrid.Flip(edge) : edge) switch
		{
			WorldEdge.Wall when examine && Record(new WorldPosition(x, y, z))?.Secrets?.Contains(WorldGrid.Letter(owned)) == true => MapWallKinds.Secret,
			WorldEdge.Wall or WorldEdge.OneWayIn => "wall",
			WorldEdge.OneWayOut => "oneway",
			WorldEdge.Lock when Record(new WorldPosition(x, y, z))?.Keys?.GetValueOrDefault(WorldGrid.Letter(owned)) == WorldGround.AnyoneKey => MapWallKinds.Door,
			WorldEdge.Lock => "lock",
			_ => null,
		};
	}

	private WorldPlaceRecord? Record(WorldPosition at) => Level(at.Z)?.Places.GetValueOrDefault((at.X, at.Y));

	/// <summary>One level of the view, with a row more above it: a hex place's northwest edge is stored up and to the left.</summary>
	private WorldWindowRead? Level(int level)
	{
		if (!_levels.TryGetValue(level, out var read)) _levels[level] = read = store.Window(map, level, left, bottom, right, top + 1, records);
		return read;
	}
}
