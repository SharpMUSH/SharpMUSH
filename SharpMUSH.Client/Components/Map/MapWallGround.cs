using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The places the wall tools draw around, and what is drawn on their sides already.</summary>
/// <param name="cells">The loaded places of the level on show; null when none are.</param>
public sealed class MapWallGround(MapLayout layout, MapCellsDto? cells)
{
	private readonly Dictionary<(int X, int Y), string> _terrain = cells?.Cells.ToDictionary(place => (place.X, place.Y), place => place.Type) ?? [];
	private readonly Dictionary<MapSide, MapSide> _standing = Standing(layout, cells);
	private ILookup<Corner, MapSide>? _corners;
	private IReadOnlySet<(int X, int Y)> _area = new HashSet<(int, int)>();

	/// <summary>Whether the map has a place at x and y.</summary>
	public bool Has((int X, int Y) place) => _terrain.ContainsKey(place);

	/// <summary>Whether what is at x and y is known: it is loaded, or outside the map.</summary>
	public bool Knows((int X, int Y) place) =>
		cells is null || place.X >= cells.Left && place.X <= cells.Right && place.Y >= cells.Bottom && place.Y <= cells.Top
		|| layout.Space is not { } space || place.X < space.Left || place.X > space.Right || place.Y < space.Bottom || place.Y > space.Top;

	/// <summary>The place that owns a side, with the side as that place has it.</summary>
	public MapSide Owner(MapSide side)
	{
		var (x, y, owned) = MapSides.Owner(layout.SpaceKind, side.X, side.Y, side.Side);
		return new(x, y, owned);
	}

	/// <summary>Whether something is drawn on a side: a wall, a door, a window or a curtain.</summary>
	public bool Stands(MapSide side) => _standing.ContainsKey(Owner(side));

	/// <summary>The side with the place a one-way door there leads out of, or the place that owns it.</summary>
	public MapSide Facing(MapSide side) => _standing.GetValueOrDefault(Owner(side), side);

	/// <summary>The sides with something on them whose middle is inside a box of the drawing.</summary>
	public IEnumerable<MapSide> StandingIn(double left, double top, double right, double bottom) => _standing.Keys.Where(side =>
		layout.SideLine(side.X, side.Y, side.Side) is var (x1, y1, x2, y2, _, _)
		&& (x1 + x2) / 2 >= left && (x1 + x2) / 2 <= right && (y1 + y2) / 2 >= top && (y1 + y2) / 2 <= bottom);

	/// <summary><paramref name="side"/> and all sides with something on them that it leads to, corner to corner.</summary>
	public IReadOnlyList<MapSide> Joined(MapSide side)
	{
		if (!Stands(side)) return [];
		_corners ??= _standing.Keys.SelectMany(stands => Ends(stands).Select(corner => (Corner: corner, Side: stands))).ToLookup(end => end.Corner, end => end.Side);
		var joined = new HashSet<MapSide> { Owner(side) };
		var waiting = new Queue<MapSide>(joined);
		while (waiting.TryDequeue(out var next))
		{
			foreach (var beside in Ends(next).SelectMany(corner => _corners[corner]).Where(joined.Add)) waiting.Enqueue(beside);
		}
		return [.. joined];
	}

	/// <summary>The place at x and y and all places of the same terrain joined to it by their sides; none where the map has no place.</summary>
	public IReadOnlySet<(int X, int Y)> Area((int X, int Y) place)
	{
		if (_area.Contains(place)) return _area;
		if (!_terrain.TryGetValue(place, out var terrain)) return new HashSet<(int, int)>();
		var area = new HashSet<(int X, int Y)> { place };
		var waiting = new Queue<(int X, int Y)>(area);
		while (waiting.TryDequeue(out var next))
		{
			foreach (var side in layout.Sides)
			{
				var (x, y, _) = MapSides.Beyond(layout.SpaceKind, next.X, next.Y, side);
				if (_terrain.GetValueOrDefault((x, y)) == terrain && area.Add((x, y))) waiting.Enqueue((x, y));
			}
		}
		return _area = area;
	}

	private IEnumerable<Corner> Ends(MapSide side) =>
		layout.SideLine(side.X, side.Y, side.Side) is var (x1, y1, x2, y2, _, _) ? [Corner.At(x1, y1), Corner.At(x2, y2)] : [];

	private static Dictionary<MapSide, MapSide> Standing(MapLayout layout, MapCellsDto? cells)
	{
		var standing = new Dictionary<MapSide, MapSide>();
		if (cells is null) return standing;
		foreach (var side in cells.Walls.Select(wall => new MapSide(wall.X, wall.Y, wall.Side)).Concat(cells.Panes.Select(pane => new MapSide(pane.X, pane.Y, pane.Side))))
		{
			// A side up or down has no line on the drawing.
			if (layout.SideLine(side.X, side.Y, side.Side) is null) continue;
			var (x, y, owned) = MapSides.Owner(layout.SpaceKind, side.X, side.Y, side.Side);
			standing.TryAdd(new(x, y, owned), side);
		}
		return standing;
	}
}
