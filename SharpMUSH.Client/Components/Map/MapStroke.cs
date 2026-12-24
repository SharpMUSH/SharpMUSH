using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// One press or drag of the wall tools, in the drawing's own units: the sides it draws on or selects, by its
/// <see cref="MapWallShape"/>. No UI state, so the map and the tests share it.
/// </summary>
public sealed class MapStroke(MapLayout layout, MapWallShape shape, MapWallGround ground, double x, double y)
{
	/// <summary>How far apart the points looked at along a fast drag are, so that it skips no corner.</summary>
	private const double Step = MapLayout.Cell / 8;

	/// <summary>A pointer that moved less than this has clicked.</summary>
	private const double Still = MapLayout.Cell / 12;

	private readonly List<Corner> _path = [layout.NearestCorner(x, y)];
	private (double X, double Y) _at = (x, y);
	private bool _dragged;

	/// <summary>The box dragged so far; null for a click, or a shape that is not dragged as a box.</summary>
	public (double Left, double Top, double Right, double Bottom)? Box =>
		_dragged && shape is MapWallShape.Rectangle or MapWallShape.Ellipse or MapWallShape.Select
			? (Math.Min(x, _at.X), Math.Min(y, _at.Y), Math.Max(x, _at.X), Math.Max(y, _at.Y))
			: null;

	/// <summary>The outline leaves out sides where the loaded part of the map ends.</summary>
	public bool Cut { get; private set; }

	/// <summary>The pointer went to (x, y). A line that goes back over its last side takes that side away again.</summary>
	/// <param name="even">A box is kept as wide as it is tall.</param>
	public void To(double toX, double toY, bool even = false)
	{
		var (fromX, fromY) = _at;
		if (even && shape is MapWallShape.Rectangle or MapWallShape.Ellipse)
		{
			var side = Math.Max(Math.Abs(toX - x), Math.Abs(toY - y));
			(toX, toY) = (toX < x ? x - side : x + side, toY < y ? y - side : y + side);
		}
		_at = (toX, toY);
		_dragged |= Math.Max(Math.Abs(toX - x), Math.Abs(toY - y)) > Still;
		if (shape != MapWallShape.Line) return;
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
	/// The sides drawn on or selected so far, each once. A side drawn on is given with the place a one-way door there leads out
	/// of: the one on the left of a line, the clicked one, or the one inside the outline.
	/// </summary>
	public IReadOnlyList<MapSide> Sides()
	{
		var sides = shape switch
		{
			MapWallShape.Line => _path.Count > 1 ? Along() : [NearestSide(x, y)],
			MapWallShape.Rectangle => Around(Inside()),
			MapWallShape.Ellipse => Around(Inside(ellipse: true)),
			MapWallShape.Terrain => Around(ground.Area(layout.PlaceAt(x, y))),
			_ => Box is var (left, top, right, bottom) ? ground.StandingIn(left, top, right, bottom)
				: ground.Owner(NearestSide(x, y)) is var clicked && ground.Stands(clicked) ? [clicked] : [],
		};
		var seen = new HashSet<MapSide>();
		return [.. sides.Where(side => Touches(side) && seen.Add(ground.Owner(side)))];
	}

	private bool Touches(MapSide side)
	{
		var (beyondX, beyondY, _) = MapSides.Beyond(layout.SpaceKind, side.X, side.Y, side.Side);
		return ground.Has((side.X, side.Y)) || ground.Has((beyondX, beyondY));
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

	/// <summary>The places whose middle is inside the dragged box or its ellipse; the clicked place when there are none.</summary>
	private IReadOnlySet<(int X, int Y)> Inside(bool ellipse = false)
	{
		var (left, top, right, bottom) = Box ?? (x, y, x, y);
		var places = layout.PlacesOver(left, top, right, bottom).Where(ground.Has);
		if (ellipse) places = places.Where(place => Within(layout.PlaceCentre(place.X, place.Y)));
		var inside = places.ToHashSet();
		return inside.Count > 0 ? inside : new HashSet<(int X, int Y)> { layout.PlaceAt(x, y) };

		bool Within((double X, double Y) centre)
		{
			var (across, down) = ((2 * centre.X - left - right) / (right - left), (2 * centre.Y - top - bottom) / (bottom - top));
			return across * across + down * down <= 1;
		}
	}

	/// <summary>The sides of <paramref name="places"/> with none of them on the other side.</summary>
	private List<MapSide> Around(IReadOnlySet<(int X, int Y)> places)
	{
		var sides = new List<MapSide>();
		Cut = false;
		foreach (var (placeX, placeY) in places)
		{
			foreach (var side in layout.Sides)
			{
				var (beyondX, beyondY, _) = MapSides.Beyond(layout.SpaceKind, placeX, placeY, side);
				if (places.Contains((beyondX, beyondY))) continue;
				if (shape == MapWallShape.Terrain && !ground.Knows((beyondX, beyondY))) Cut = true;
				else sides.Add(new(placeX, placeY, side));
			}
		}
		return sides;
	}
}

/// <summary>A corner where places meet, on the drawing.</summary>
public readonly record struct Corner(double X, double Y)
{
	/// <summary>A corner is the same whichever place it is worked out from.</summary>
	public static Corner At(double x, double y) => new(Math.Round(x, 1), Math.Round(y, 1));

	public double Distance(Corner other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}
