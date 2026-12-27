using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// One press or drag of a drawing tool, in the drawing's own units: the cells or rooms it takes in, by its <see cref="MapDrawShape"/>. No UI
/// state, so the map and the tests share it.
/// </summary>
/// <param name="size">How many places wide a brush is.</param>
/// <param name="spots">On a map of joined places, where its places are; null elsewhere.</param>
/// <param name="apart">How many cells apart the places added there are.</param>
/// <param name="slanting">Whether a brush one place wide goes straight from corner to corner in a slanting drag, as a wall does, and does not fill the steps.</param>
public sealed class MapDrawStroke(MapLayout layout, int level, MapDrawShape shape, double x, double y, int size = 1, MapWallGround? ground = null, IReadOnlySet<(int X, int Y)>? spots = null, int apart = 1, bool slanting = false)
{
	/// <summary>The most places one drag takes in, as <c>@world/paint</c> allows far more than a browser draws at once.</summary>
	public const int MostPlaces = 20000;

	/// <summary>How far apart the points looked at along a fast drag are, so that it skips no cell.</summary>
	private const double Step = MapLayout.Cell / 8;

	/// <summary>A pointer that moved less than this has clicked.</summary>
	private const double Still = MapLayout.Cell / 12;

	/// <summary>How near its edge a path must come into a cell to take it, as a part of the cell: passing over a corner takes no cell beside it.</summary>
	private const double Rim = 0.2;

	/// <summary>How near its middle a slanting drag must come to a cell, as a part of the cell, to turn there.</summary>
	private const double Near = 0.3;

	/// <summary>How near the drag has come to the middle of the last cell, as a part of the cell.</summary>
	private double _nearest;

	private readonly List<(int X, int Y)> _path = [layout.PlaceAt(x, y)];
	private readonly List<string> _rooms = RoomAt(layout, level, x, y) is { } room ? [room] : [];
	private (double X, double Y) _at = (x, y);

	public bool Dragged { get; private set; }

	/// <summary>Where the drag started and where it is.</summary>
	public (double X1, double Y1, double X2, double Y2) Line => (x, y, _at.X, _at.Y);

	/// <summary>The box dragged so far, for the shape that is drawn as one.</summary>
	public (double Left, double Top, double Right, double Bottom)? Box => Dragged && shape == MapDrawShape.Choose
		? (Math.Min(x, _at.X), Math.Min(y, _at.Y), Math.Max(x, _at.X), Math.Max(y, _at.Y))
		: null;

	/// <summary>The pointer went to (x, y).</summary>
	public void To(double toX, double toY)
	{
		var (fromX, fromY) = _at;
		_at = (toX, toY);
		Dragged |= Math.Max(Math.Abs(toX - x), Math.Abs(toY - y)) > Still;
		if (shape is not (MapDrawShape.Path or MapDrawShape.Brush or MapDrawShape.Connect) || shape == MapDrawShape.Path && layout.IsGraph) return;
		var steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY)) / Step));
		for (var i = 1; i <= steps; i++)
		{
			var (atX, atY) = (fromX + (toX - fromX) * i / steps, fromY + (toY - fromY) * i / steps);
			if (spots is not null) PassSpot(atX, atY);
			else if (shape == MapDrawShape.Connect) Pass(atX, atY);
			else if (shape == MapDrawShape.Brush && slanting && size == 1 && !layout.IsHex) Slant(atX, atY);
			else if (shape == MapDrawShape.Brush) Take(layout.PlaceAt(atX, atY));
			else Follow(atX, atY);
		}
	}

	private void Pass(double atX, double atY)
	{
		if (RoomAt(layout, level, atX, atY) is { } room && _rooms.LastOrDefault() != room) _rooms.Add(room);
	}

	/// <summary>
	/// On a map of joined places, adds the place at a point of the drag or, with the tool that adds places, a free spot far enough from the last
	/// one and from the places around it. Going back to the one before the last takes the last away.
	/// </summary>
	private void PassSpot(double atX, double atY)
	{
		var spot = layout.PlaceAt(atX, atY);
		var last = _path[^1];
		if (spot == last) return;
		var (inX, inY) = (atX / MapLayout.Cell - Math.Floor(atX / MapLayout.Cell), atY / MapLayout.Cell - Math.Floor(atY / MapLayout.Cell));
		if (_path.Count > 1 && _path[^2] == spot) _path.RemoveAt(_path.Count - 1);
		// Passing over a corner takes no place.
		else if (_path.Count >= MapPlan.MostDug || inX is < Rim or > 1 - Rim || inY is < Rim or > 1 - Rim) return;
		else if (spots!.Contains(spot) || shape == MapDrawShape.Path && Far(spot, last) >= apart && Around(spot).All(near => near == last || !spots.Contains(near))) _path.Add(spot);

		static int Far((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

		IEnumerable<(int X, int Y)> Around((int X, int Y) at) =>
			from dx in Enumerable.Range(1 - apart, 2 * apart - 1) from dy in Enumerable.Range(1 - apart, 2 * apart - 1) select (at.X + dx, at.Y + dy);
	}

	/// <summary>The joined places inside the box, or the one clicked, from top to bottom.</summary>
	private IReadOnlyList<(int X, int Y)> Inside() => Box is var (left, top, right, bottom)
		? [.. spots!.Where(spot => layout.PlaceBox(spot.X, spot.Y) is var (atX, atY, width, height) && atX < right && left < atX + width && atY < bottom && top < atY + height)
			.OrderByDescending(spot => spot.Y).ThenBy(spot => spot.X)]
		: [.. _path.Take(1).Where(spots!.Contains)];

	private void Take((int X, int Y) place)
	{
		if (_path[^1] != place && _path.Count < MostPlaces) _path.Add(place);
	}

	/// <summary>Adds the cell at a point of the drag. The cell before it goes when the drag only passed a corner of it on the way to a cell diagonal to the one before that.</summary>
	private void Slant(double atX, double atY)
	{
		var cell = layout.PlaceAt(atX, atY);
		var (inX, inY) = (atX / MapLayout.Cell - Math.Floor(atX / MapLayout.Cell) - 0.5, atY / MapLayout.Cell - Math.Floor(atY / MapLayout.Cell) - 0.5);
		var near = Math.Sqrt(inX * inX + inY * inY);
		if (_path[^1] == cell)
		{
			_nearest = Math.Min(_nearest, near);
			return;
		}

		if (_path.Count > 1 && _nearest > Near && Math.Abs(cell.X - _path[^2].X) == 1 && Math.Abs(cell.Y - _path[^2].Y) == 1) _path.RemoveAt(_path.Count - 1);
		Take(cell);
		if (_path[^1] == cell) _nearest = near;
	}

	/// <summary>Adds the cell at a point of the drag to a path of cells, and those between when it does not touch the last. Going back over the last cell takes it away.</summary>
	private void Follow(double atX, double atY)
	{
		var cell = layout.PlaceAt(atX, atY);
		var last = _path[^1];
		if (cell == last) return;
		var (inX, inY) = (atX / MapLayout.Cell - Math.Floor(atX / MapLayout.Cell), atY / MapLayout.Cell - Math.Floor(atY / MapLayout.Cell));
		// Along the edge of a row the pointer is in no cell's middle: a cell is taken once the pointer has passed all of it.
		if ((inX is < Rim or > 1 - Rim || inY is < Rim or > 1 - Rim) && Math.Max(Math.Abs(cell.X - last.X), Math.Abs(cell.Y - last.Y)) < 2) return;
		while (_path[^1] != cell)
		{
			var from = _path[^1];
			var next = (X: from.X + Math.Sign(cell.X - from.X), Y: from.Y + Math.Sign(cell.Y - from.Y));
			if (_path.Count > 1 && _path[^2] == next) _path.RemoveAt(_path.Count - 1);
			else if (_path.Count >= MapPlan.MostDug) return;
			else _path.Add(next);
		}
	}

	/// <summary>The cells or places taken in so far, each once unless a path comes back to it. For a frame, two opposite corners.</summary>
	public IReadOnlyList<(int X, int Y)> Cells() => shape switch
	{
		MapDrawShape.Choose when spots is not null => Inside(),
		MapDrawShape.Connect when spots is not null => [.. _path.Where(spots.Contains)],
		MapDrawShape.Block when spots is not null => Rectangle(MapPlan.MostDug, apart),
		MapDrawShape.Path when !layout.IsGraph => _path,
		MapDrawShape.Block => Rectangle(MapPlan.MostDug),
		MapDrawShape.Frame => [_path[0], layout.PlaceAt(_at.X, _at.Y)],
		MapDrawShape.Area or MapDrawShape.Places => layout.IsHex ? Hexes() : Rectangle(MostPlaces),
		// It is pasted where the press ends. On a touch screen the copy is drawn while the finger moves, so the place can still be changed.
		MapDrawShape.Paste => [layout.PlaceAt(_at.X, _at.Y)],
		MapDrawShape.Brush => size == 1 ? [.. _path.Distinct()] : [.. _path.SelectMany(Wide).Distinct().Take(MostPlaces)],
		MapDrawShape.Fill => ground is null ? [] : [.. ground.Area(_path[0])],
		_ => [],
	};

	/// <summary>The rooms chosen or passed so far. For a room dug on a picture, the one the drag started on, and the one it is over.</summary>
	public IReadOnlyList<string> Rooms() => layout.IsGraph && shape == MapDrawShape.Path
		? RoomAt(layout, level, _at.X, _at.Y) is { } over && !_rooms.Contains(over) ? [.. _rooms, over] : _rooms
		: shape == MapDrawShape.Choose && Box is var (left, top, right, bottom)
		? [.. layout.On(level).Concat(layout.Unplaced(level)).Where(room => !room.Region && room.X < right && left < room.X + room.Width && room.Y < bottom && top < room.Y + room.Height)
			.OrderBy(room => room.Y).ThenBy(room => room.X).Select(room => room.Room.Id)]
		: _rooms;

	/// <summary>On a picture, where a room is dug or rooms are pasted: where the drag is. No room is dug where one is.</summary>
	public (double X, double Y)? Point => layout.IsGraph && shape == MapDrawShape.Paste ? _at : layout.IsGraph && shape == MapDrawShape.Path && RoomAt(layout, level, _at.X, _at.Y) is null ? _at : null;

	/// <summary>How the box or path measures, as columns and rows; null when it is one cell.</summary>
	public (int Columns, int Rows)? Extent => shape is MapDrawShape.Block or MapDrawShape.Frame or MapDrawShape.Area or MapDrawShape.Places && !layout.IsHex && layout.PlaceAt(_at.X, _at.Y) is var (toX, toY) && (toX, toY) != _path[0]
		? (Math.Abs(toX - _path[0].X) / Between + 1, Math.Abs(toY - _path[0].Y) / Between + 1)
		: null;

	private int Between => spots is null ? 1 : apart;

	/// <summary>
	/// The cells of the box from the first one to the pointer, from its first corner on, up to <paramref name="most"/> of them, every
	/// <paramref name="every"/>th in a row and column.
	/// </summary>
	private List<(int X, int Y)> Rectangle(int most, int every = 1)
	{
		var ((fromX, fromY), (toX, toY)) = (_path[0], layout.PlaceAt(_at.X, _at.Y));
		var columns = Math.Min(Math.Abs(toX - fromX) / every + 1, most);
		var rows = Math.Min(Math.Abs(toY - fromY) / every + 1, most / columns);
		var (east, north) = (toX < fromX ? -every : every, toY < fromY ? -every : every);
		return [.. from row in Enumerable.Range(0, rows) from column in Enumerable.Range(0, columns) select (fromX + column * east, fromY + row * north)];
	}

	/// <summary>The hexagons whose middle is inside the box as it is drawn on the screen.</summary>
	private List<(int X, int Y)> Hexes()
	{
		var (first, last) = (layout.PlaceCentre(_path[0].X, _path[0].Y), layout.PlaceAt(_at.X, _at.Y) is var (toX, toY) ? layout.PlaceCentre(toX, toY) : default);
		var (left, right) = (Math.Min(first.X, last.X) - MapLayout.Cell / 4, Math.Max(first.X, last.X) + MapLayout.Cell / 4);
		var (top, bottom) = (Math.Min(first.Y, last.Y) - MapLayout.Cell / 4, Math.Max(first.Y, last.Y) + MapLayout.Cell / 4);
		return [.. layout.PlacesOver(left, top, right, bottom).Where(place => layout.PlaceCentre(place.X, place.Y) is var (cx, cy) && cx >= left && cx <= right && cy >= top && cy <= bottom).Take(MostPlaces)];
	}

	/// <summary>The places a brush covers with its middle on <paramref name="place"/>.</summary>
	private IEnumerable<(int X, int Y)> Wide((int X, int Y) place)
	{
		var reach = size / 2;
		for (var dx = -reach; dx <= reach; dx++)
			for (var dy = -reach; dy <= reach; dy++)
				if (!layout.IsHex || Math.Abs(dx + dy) <= reach) yield return (place.X + dx, place.Y + dy);
	}

	/// <summary>The room drawn at a point of <paramref name="level"/>, the topmost when they overlap; null for none, and for a region.</summary>
	public static string? RoomAt(MapLayout layout, int level, double x, double y) =>
		layout.On(level).Concat(layout.Unplaced(level)).LastOrDefault(room => !room.Region && x >= room.X && x < room.X + room.Width && y >= room.Y && y < room.Y + room.Height)?.Room.Id;
}
