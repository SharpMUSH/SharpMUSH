using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>How a kind of land affects the view.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum MapSightKind
{
	/// <summary>It does not block the view.</summary>
	Clear,

	/// <summary>It can be seen, but it hides what is behind it, as the edge of a forest does.</summary>
	Near,

	/// <summary>It cannot be seen from outside, and it hides what is behind it.</summary>
	Blocked,
}

/// <summary>How one place affects the view.</summary>
/// <param name="Height">How high its ground is. Whoever stands on it sees from one above that.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct MapSightPlace(MapSightKind Sight, int Height);

/// <summary>The result of checking the line between two places.</summary>
/// <param name="Clear">Whether each end sees the other.</param>
/// <param name="Places">The places the line crosses, the last of them its far end, without the place it begins on.</param>
/// <param name="Stop">The first of <paramref name="Places"/> that blocks the line; null when it is clear.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct MapSightLine(bool Clear, IReadOnlyList<(int X, int Y)> Places, (int X, int Y)? Stop);

/// <summary>
/// What can be seen on one level of a map of square or hex places. A line runs from the middle of one place to the middle
/// of another. If one place can see another, the other can see it too. Whether people can walk there does not matter
/// here. The server and the map editor both use this class, so the editor's preview matches the game.
/// </summary>
/// <param name="space">One of <see cref="MapSpaces"/>; a graph map has no lines, and each of its places sees only itself.</param>
/// <param name="place">How a place affects the view.</param>
/// <param name="shut">Whether the side of the place at x and y in direction (dx, dy) cannot be seen through.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class MapSight(string space, Func<int, int, MapSightPlace> place, Func<int, int, int, int, bool> shut)
{
	/// <summary>A map's legend setting for how a kind affects the view: <c>MAP`LEGEND`&lt;type&gt;`SIGHT</c>, one of <see cref="MapSightKind"/>.</summary>
	public const string LegendSight = "SIGHT";

	/// <summary>How high a kind's ground is: <c>MAP`LEGEND`&lt;type&gt;`HEIGHT</c>, a whole number.</summary>
	public const string LegendHeight = "HEIGHT";

	/// <summary>Whether walls can be seen through: <c>clear</c> or <c>blocked</c> (the default).</summary>
	public const string WallAttribute = "MAP`SIGHT`WALL";

	/// <summary>Whether locked sides can be seen through: <c>clear</c> or <c>blocked</c> (the default).</summary>
	public const string LockAttribute = "MAP`SIGHT`LOCK";

	/// <summary>
	/// How many places far a character sees on the map, 1 to <see cref="MostExplore"/>: it then shows them only what they have
	/// seen. Unset, it shows everyone all its land.
	/// </summary>
	public const string ExploreAttribute = "MAP`EXPLORE";

	/// <summary>The furthest a character sees on a map they explore.</summary>
	public const int MostExplore = 20;

	/// <summary>How far <paramref name="text"/> lets a character see; null when it is no whole number above 0, which shows all the land.</summary>
	public static int? Explore(string? text) =>
		int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var radius) && radius > 0 ? Math.Min(radius, MostExplore) : null;

	/// <summary>The values of a view setting for a side.</summary>
	public const string Clear = "clear", Near = "near", Blocked = "blocked";

	/// <summary>The highest and, below zero, the lowest ground there is.</summary>
	public const int MostHeight = 1000;

	/// <summary>The furthest apart two places may be for a line between them, in steps.</summary>
	public const int MostDistance = 100;

	private readonly Dictionary<(int, int, int, int), bool> _lines = [];

	/// <summary>The kind <paramref name="text"/> names; <see cref="MapSightKind.Clear"/> for anything else.</summary>
	public static MapSightKind Kind(string? text) => text?.Trim().ToLowerInvariant() switch
	{
		Near => MapSightKind.Near,
		Blocked => MapSightKind.Blocked,
		_ => MapSightKind.Clear,
	};

	/// <summary>The height <paramref name="text"/> gives; 0 for anything that is no whole number.</summary>
	public static int Height(string? text) =>
		int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var height)
			? Math.Clamp(height, -MostHeight, MostHeight)
			: 0;

	/// <summary>
	/// Whether a side blocks the view. The side's own setting decides; without one, the map's setting for the wall or lock
	/// there does. Open and one-way sides never block the view.
	/// </summary>
	/// <param name="kind">One of <see cref="MapWallKinds"/>; null for an open side.</param>
	/// <param name="own">What the side itself is set to.</param>
	/// <param name="wall">What <see cref="WallAttribute"/> holds.</param>
	/// <param name="locked">What <see cref="LockAttribute"/> holds.</param>
	public static bool Shut(string? kind, string? own, string? wall, string? locked) => own switch
	{
		Clear => false,
		Blocked => true,
		_ => kind switch
		{
			MapWallKinds.Wall or MapWallKinds.Secret => !Clears(wall),
			MapWallKinds.Lock or MapWallKinds.Door => !Clears(locked),
			_ => false,
		},
	};

	private static bool Clears(string? rule) => string.Equals(rule?.Trim(), Clear, StringComparison.OrdinalIgnoreCase);

	/// <summary>How many steps apart two places are, corner steps on a square map counting as one.</summary>
	public static int Distance(string space, int dx, int dy) => MapSpaces.IsHex(space)
		? (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dx + dy)) / 2
		: Math.Max(Math.Abs(dx), Math.Abs(dy));

	/// <summary>Whether a place (dx, dy) away is within <paramref name="radius"/>: steps on a hex map, a circle on a square one.</summary>
	public static bool Within(string space, int dx, int dy, int radius) => MapSpaces.IsHex(space)
		? Distance(space, dx, dy) <= radius
		: (long)dx * dx + (long)dy * dy <= (long)radius * radius + radius;

	/// <summary>
	/// Whether two places can see each other. A place that hides what is behind it can also be seen when open ground right in front of it
	/// can be seen, so the whole edge of a forest shows.
	/// </summary>
	public bool Sees(int x, int y, int toX, int toY) =>
		Direct(x, y, toX, toY) || Edge(x, y, toX, toY) || Edge(toX, toY, x, y);

	/// <summary>The line from one place to another.</summary>
	public MapSightLine Line(int x, int y, int toX, int toY)
	{
		if ((x, y) == (toX, toY)) return new(true, [], null);
		if (space == MapSpaces.Graph) return new(false, [], null);
		var line = MapSpaces.IsHex(space) ? Hex(x, y, toX, toY) : Square(x, y, toX, toY);
		return line.Clear || !Sees(x, y, toX, toY) ? line : line with { Clear = true, Stop = null };
	}

	/// <summary>The places within <paramref name="radius"/> that the place at x and y sees, itself among them.</summary>
	public IReadOnlySet<(int X, int Y)> From(int x, int y, int radius)
	{
		var seen = new HashSet<(int X, int Y)> { (x, y) };
		if (space == MapSpaces.Graph) return seen;
		for (var dx = -radius; dx <= radius; dx++)
		{
			for (var dy = -radius; dy <= radius; dy++)
			{
				if (Within(space, dx, dy, radius) && Sees(x, y, x + dx, y + dy)) seen.Add((x + dx, y + dy));
			}
		}
		return seen;
	}

	/// <summary>Whether the line itself is clear; the same either way, so each pair is worked out once.</summary>
	private bool Direct(int x, int y, int toX, int toY)
	{
		if ((x, y) == (toX, toY)) return true;
		if (space == MapSpaces.Graph) return false;
		var key = (x, y).CompareTo((toX, toY)) < 0 ? (x, y, toX, toY) : (toX, toY, x, y);
		if (!_lines.TryGetValue(key, out var clear))
			_lines[key] = clear = (MapSpaces.IsHex(space) ? Hex(x, y, toX, toY) : Square(x, y, toX, toY)).Clear;
		return clear;
	}

	/// <summary>Whether the place at toX and toY hides what is behind it, and open ground in front of it that is no higher can be seen.</summary>
	private bool Edge(int x, int y, int toX, int toY)
	{
		var edge = place(toX, toY);
		if (edge.Sight != MapSightKind.Near || place(x, y).Sight == MapSightKind.Blocked) return false;
		var away = Away(toX - x, toY - y);
		for (var dx = -1; dx <= 1; dx++)
		{
			for (var dy = -1; dy <= 1; dy++)
			{
				if (Distance(space, dx, dy) != 1 || Away(toX + dx - x, toY + dy - y) >= away || !Facing(dx, dy)) continue;
				var (frontX, frontY) = (toX + dx, toY + dy);
				var front = place(frontX, frontY);
				if (front.Sight == MapSightKind.Clear && front.Height <= edge.Height && Direct(frontX, frontY, toX, toY) && Direct(x, y, frontX, frontY))
					return true;
			}
		}
		return false;

		// On a square map a place faces whoever looks with one side or two, and the corner between them.
		bool Facing(int dx, int dy) => MapSpaces.IsHex(space) || ((dx == 0 || dx == Math.Sign(x - toX)) && (dy == 0 || dy == Math.Sign(y - toY)));
	}

	/// <summary>The square of the straight distance, for comparing distances.</summary>
	private long Away(int dx, int dy) => (long)dx * dx + (long)dy * dy + (MapSpaces.IsHex(space) ? (long)dx * dy : 0);

	/// <summary>Whether the place at either end of a line cannot be seen from outside.</summary>
	private bool Closed(int x, int y, int toX, int toY) =>
		place(x, y).Sight == MapSightKind.Blocked || place(toX, toY).Sight == MapSightKind.Blocked;

	/// <summary>
	/// Whether a place on a line blocks it: its ground is higher than the line there, or it is land that hides what is
	/// behind it and the line is no higher than the head of someone standing in it.
	/// </summary>
	/// <param name="from">The height the line begins at, and <paramref name="to"/> the one it ends at.</param>
	/// <param name="along">How far along the place is, of <paramref name="length"/>.</param>
	private static bool Stops(MapSightPlace over, int from, int to, long along, long length)
	{
		var line = from * length + (to - from) * along;
		return over.Height * length > line || (over.Sight != MapSightKind.Clear && (over.Height + 1) * length >= line);
	}

	/// <summary>
	/// The line between two square places: every place and every side it crosses. A line through a corner is clear
	/// if it is clear past either of the two places beside the corner.
	/// </summary>
	private MapSightLine Square(int fromX, int fromY, int toX, int toY)
	{
		var (nx, ny) = (Math.Abs((long)toX - fromX), Math.Abs((long)toY - fromY));
		var (sx, sy) = (Math.Sign(toX - fromX), Math.Sign(toY - fromY));
		var (eye, target, length) = (place(fromX, fromY).Height + 1, place(toX, toY).Height + 1, nx * nx + ny * ny);
		var places = new List<(int X, int Y)>();
		(int X, int Y)? stop = null;
		var (x, y, ix, iy) = (fromX, fromY, 0L, 0L);
		while (ix < nx || iy < ny)
		{
			var side = (1 + 2 * ix) * ny - (1 + 2 * iy) * nx;
			bool passes;
			if (side < 0)
			{
				passes = !shut(x, y, sx, 0);
				(x, ix) = (x + sx, ix + 1);
			}
			else if (side > 0)
			{
				passes = !shut(x, y, 0, sy);
				(y, iy) = (y + sy, iy + 1);
			}
			else
			{
				passes = (!shut(x, y, sx, 0) && !shut(x + sx, y, 0, sy) && !Stops(place(x + sx, y), eye, target, (ix + 1) * nx + iy * ny, length))
					|| (!shut(x, y, 0, sy) && !shut(x, y + sy, sx, 0) && !Stops(place(x, y + sy), eye, target, ix * nx + (iy + 1) * ny, length));
				(x, y, ix, iy) = (x + sx, y + sy, ix + 1, iy + 1);
			}
			places.Add((x, y));
			if (!passes || ((x, y) != (toX, toY) && Stops(place(x, y), eye, target, ix * nx + iy * ny, length))) stop ??= (x, y);
		}
		if (stop is null && Closed(fromX, fromY, toX, toY)) stop = place(fromX, fromY).Sight == MapSightKind.Blocked ? places[0] : (toX, toY);
		return new(stop is null, places, stop);
	}

	/// <summary>
	/// The line between two hex places: one place for each step. A line that runs along the side between two places is clear if either
	/// of them is clear.
	/// </summary>
	private MapSightLine Hex(int fromX, int fromY, int toX, int toY)
	{
		var line = Ray(1);
		return line.Clear || Ray(-1) is not { Clear: true } other ? line : other;

		MapSightLine Ray(int nudge)
		{
			var steps = Distance(space, toX - fromX, toY - fromY);
			var (eye, target) = (place(fromX, fromY).Height + 1, place(toX, toY).Height + 1);
			var places = new List<(int X, int Y)>(steps);
			(int X, int Y)? stop = null;
			var (x, y) = (fromX, fromY);
			for (var step = 1; step <= steps; step++)
			{
				// Eighths of a step, so the nudge that settles which side of a border the line runs on is exact.
				var (dx, dy) = Round((long)(toX - fromX) * step * 8 + nudge, (long)(toY - fromY) * step * 8 + 2 * nudge, 8L * steps);
				var (nextX, nextY) = (fromX + (int)dx, fromY + (int)dy);
				var passes = !shut(x, y, nextX - x, nextY - y);
				(x, y) = (nextX, nextY);
				places.Add((x, y));
				if (!passes || (step < steps && Stops(place(x, y), eye, target, step, steps))) stop ??= (x, y);
			}
			if (stop is null && Closed(fromX, fromY, toX, toY)) stop = place(fromX, fromY).Sight == MapSightKind.Blocked ? places[0] : (toX, toY);
			return new(stop is null, places, stop);
		}
	}

	/// <summary>The hex place that holds the point (x / of, y / of).</summary>
	private static (long X, long Y) Round(long x, long y, long of)
	{
		var z = -x - y;
		var (nearX, nearY, nearZ) = (Near(x), Near(y), Near(z));
		var (offX, offY, offZ) = (Math.Abs(nearX * of - x), Math.Abs(nearY * of - y), Math.Abs(nearZ * of - z));
		if (offX > offY && offX > offZ) nearX = -nearY - nearZ;
		else if (offY > offZ) nearY = -nearX - nearZ;
		return (nearX, nearY);

		long Near(long value) => Math.DivRem(2 * value + of, 2 * of) is var (whole, rest) && rest < 0 ? whole - 1 : whole;
	}
}
