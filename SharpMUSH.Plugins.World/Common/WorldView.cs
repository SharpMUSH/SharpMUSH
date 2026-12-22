using System.Globalization;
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
}

/// <summary>What there is to know of a <see cref="WorldPlaceField"/>.</summary>
public static class WorldPlaceFields
{
	/// <summary>What <c>json</c> alone gives of a place: every field but its ways, which are the same for most places of a map.</summary>
	public static readonly IReadOnlyList<WorldPlaceField> All = [.. Enum.GetValues<WorldPlaceField>().Where(field => field != WorldPlaceField.Ways)];

	/// <summary>Whether the field is read from, or hidden by, what is kept about a place beyond its terrain.</summary>
	public static bool NeedsRecords(WorldPlaceField field) => field is WorldPlaceField.Icon or WorldPlaceField.Tone
		or WorldPlaceField.Image or WorldPlaceField.Name or WorldPlaceField.Room or WorldPlaceField.Walls or WorldPlaceField.Data
		or WorldPlaceField.Permanent;
}

/// <summary>The levels a view looks down through, both ends included.</summary>
public readonly record struct WorldLevels(int Low, int High)
{
	/// <summary>The most levels one view looks through.</summary>
	public const int Most = 100;

	/// <summary><c>z</c>, <c>low:high</c> in either order, or nothing for level 0; null otherwise, or past reach or <see cref="Most"/>.</summary>
	public static WorldLevels? Parse(string text)
	{
		if (text.Length == 0) return new WorldLevels(0, 0);
		var parts = text.Split(':', StringSplitOptions.TrimEntries);
		if (parts.Length > 2 || Level(parts[0]) is not { } first || Level(parts[^1]) is not { } last) return null;
		var levels = new WorldLevels(Math.Min(first, last), Math.Max(first, last));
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
public sealed class WorldView(WorldStore store, DBRef map, WorldMapRecord record, bool examine, WorldLevels levels,
	int left, int bottom, int right, int top, bool records)
{
	private readonly Dictionary<int, WorldWindowRead?> _levels = [];
	private readonly int[] _painted = [.. record.Levels.Where(level => level >= levels.Low && level <= levels.High).OrderDescending()];

	/// <summary>The highest place painted at (x, y) on the levels looked through; null when none is.</summary>
	public WorldPosition? Top(int x, int y)
	{
		foreach (var level in _painted)
		{
			var at = new WorldPosition(x, y, level);
			if (record.Type(Cell(at).Terrain) is not null) return at;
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

	/// <summary>
	/// The place's sides that are not open, as it sees them, with the state of each: <c>wall</c> (or a one-way side the
	/// wrong way round), <c>oneway</c> or <c>lock</c>. A side shared with a hidden place is left out, and a hidden place
	/// has none.
	/// </summary>
	public IReadOnlyList<(string Side, string State)> Walls(WorldPosition at) => Hidden(at)
		? []
		: [.. WorldGrid.Sides(record.Space)
			.Select(side => (Side: side, State: State(at, side)))
			.Where(entry => entry.State is not null && !Hidden(at.Toward(entry.Side)))
			.Select(entry => (WorldGrid.Letter(entry.Side), entry.State!))];

	private string? State(WorldPosition at, WorldSide side)
	{
		var (x, y, z, owned, flipped) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
		var edge = WorldGrid.Edge(Cell(new WorldPosition(x, y, z)).Edges, owned);
		return (flipped ? WorldGrid.Flip(edge) : edge) switch
		{
			WorldEdge.Wall or WorldEdge.OneWayIn => "wall",
			WorldEdge.OneWayOut => "oneway",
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
