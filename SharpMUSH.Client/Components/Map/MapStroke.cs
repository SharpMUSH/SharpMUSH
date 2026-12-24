using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// One drag of the wall pen, in the drawing's own units. It draws either along the sides of places, from corner to corner, or
/// on the outline of the places inside a dragged box. A click draws the nearest side, or all sides of the clicked place. No UI state, so
/// the map and the tests share it.
/// </summary>
/// <param name="ground">Whether the map has a place at x and y: a side with none on either hand is left out.</param>
public sealed class MapStroke(MapLayout layout, bool around, Func<(int X, int Y), bool> ground, double x, double y)
{
	/// <summary>How far apart the points looked at along a fast drag are, so that it skips no corner.</summary>
	private const double Step = MapLayout.Cell / 8;

	private readonly List<Corner> _path = [layout.NearestCorner(x, y)];
	private (double X, double Y) _at = (x, y);

	/// <summary>The pointer went to (x, y). Going back over the last side takes it away again.</summary>
	public void To(double toX, double toY)
	{
		var (fromX, fromY) = _at;
		_at = (toX, toY);
		if (around) return;
		var steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY)) / Step));
		for (var i = 1; i <= steps; i++) Follow(layout.NearestCorner(fromX + (toX - fromX) * i / steps, fromY + (toY - fromY) * i / steps));
	}

	/// <summary>Along sides from the last corner to <paramref name="corner"/>, by way of those between when they do not touch.</summary>
	private void Follow(Corner corner)
	{
		while (_path[^1] != corner)
		{
			var last = _path[^1];
			var next = layout.CornersBeside(last).MinBy(beside => beside.Distance(corner));
			if (next.Distance(corner) >= last.Distance(corner)) return;
			if (_path.Count > 1 && _path[^2] == next) _path.RemoveAt(_path.Count - 1);
			else _path.Add(next);
		}
	}

	/// <summary>
	/// The sides drawn so far, each once, with the place a one-way side there leads out of: the one on the left of the drag,
	/// the clicked one, or the one inside the box.
	/// </summary>
	public IReadOnlyList<MapSide> Sides()
	{
		var sides = around ? Round() : _path.Count > 1 ? Along() : [NearestSide(x, y)];
		var seen = new HashSet<(int, int, string)>();
		return [.. sides.Where(side => Touches(side) && seen.Add(MapSides.Owner(layout.SpaceKind, side.X, side.Y, side.Side)))];
	}

	private bool Touches(MapSide side)
	{
		var (beyondX, beyondY, _) = MapSides.Beyond(layout.SpaceKind, side.X, side.Y, side.Side);
		return ground((side.X, side.Y)) || ground((beyondX, beyondY));
	}

	private IEnumerable<MapSide> Along() => _path.Zip(_path.Skip(1), (from, to) =>
	{
		// Just off the middle of the side, to the left of the way drawn (y runs down the screen).
		var (offX, offY) = ((to.Y - from.Y) * 0.1, (from.X - to.X) * 0.1);
		return NearestSide((from.X + to.X) / 2 + offX, (from.Y + to.Y) / 2 + offY);
	});

	/// <summary>The side of the place under (x, y) that is nearest to it.</summary>
	private MapSide NearestSide(double x, double y)
	{
		var (placeX, placeY) = layout.PlaceAt(x, y);
		return new(placeX, placeY, layout.Sides.MinBy(side => layout.SideLine(placeX, placeY, side) is var (x1, y1, _, _, dx, dy)
			? Math.Abs((x1 - x) * dx + (y1 - y) * dy) : double.MaxValue)!);
	}

	private IEnumerable<MapSide> Round()
	{
		var (left, right) = (Math.Min(x, _at.X), Math.Max(x, _at.X));
		var (top, bottom) = (Math.Min(y, _at.Y), Math.Max(y, _at.Y));
		var places = layout.PlacesOver(left, top, right, bottom).Where(ground).ToHashSet();
		if (places.Count == 0) places = [layout.PlaceAt(x, y)];
		return places.SelectMany(place => layout.Sides.Select(side => (Side: new MapSide(place.X, place.Y, side), Beyond: MapSides.Beyond(layout.SpaceKind, place.X, place.Y, side))))
			.Where(edge => !places.Contains((edge.Beyond.X, edge.Beyond.Y))).Select(edge => edge.Side);
	}
}

/// <summary>A corner where places meet, on the drawing.</summary>
public readonly record struct Corner(double X, double Y)
{
	/// <summary>A corner is the same whichever place it is worked out from.</summary>
	public static Corner At(double x, double y) => new(Math.Round(x, 1), Math.Round(y, 1));

	public double Distance(Corner other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}
