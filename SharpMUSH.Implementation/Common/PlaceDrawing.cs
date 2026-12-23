using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// The places of a world map drawn as text, one character each, as <c>worlddraw()</c> draws them: a hexagon map puts its
/// columns two characters apart and each half a row above the one to its left, a pointy one its rows a character further right.
/// </summary>
public sealed class PlaceDrawing : IMapDrawing
{
	/// <summary>The kind of a drawing of a world map's places.</summary>
	public const string Places = "places";

	/// <summary>The most characters across and lines down drawn, so that the places under them fit one read of any map.</summary>
	private const int MostCharacters = 120;

	private readonly IReadOnlyList<(DrawnRoom Room, int Column, int Line)> _places;
	private readonly View _view;
	private readonly string _mark;

	private PlaceDrawing(IReadOnlyList<(DrawnRoom, int, int)> places, View view, string mark) => (_places, _view, _mark) = (places, view, mark);

	public string Kind => Places;
	public int Level => _view.Centre.Z;
	public IReadOnlyList<DrawnRoom> Rooms => [.. _places.Select(place => place.Room)];
	public IReadOnlyList<string> Hidden => [];
	public IReadOnlyList<(string From, string To)> Missed => [];
	public IReadOnlyList<DrawnExit> Strokes => [];
	public required IReadOnlyList<DrawnType> Types { get; init; }

	public MString Text(IReadOnlyDictionary<string, MString>? rooms = null, IReadOnlyDictionary<DrawnExit, MString>? strokes = null,
		IReadOnlyDictionary<DrawnRoom, RoomLook>? looks = null)
	{
		var lines = Enumerable.Range(0, _view.Lines).Select(_ => new MString?[_view.Columns]).ToArray();
		if (_mark.Length > 0)
		{
			var (column, line) = _view.Of(_view.Centre.X, _view.Centre.Y);
			lines[line][column] = MarkupText.Plain(_mark);
		}
		foreach (var (room, column, line) in _places)
		{
			lines[line][column] = rooms?.GetValueOrDefault(room.Id) is { DisplayWidth: 1 } own ? own : MapDrawings.Dressed(room, looks);
		}
		return MapDrawings.Trimmed(lines);
	}

	/// <summary>The part of a map a drawing shows: characters across from <paramref name="Left"/>, lines up from <paramref name="Bottom"/>.</summary>
	public sealed record View(string Space, (int X, int Y, int Z) Centre, int Left, int Bottom, int Columns, int Lines, MapWindow Window)
	{
		/// <summary>The view of <paramref name="space"/> around <paramref name="centre"/>, a map that fits being shown whole.</summary>
		public static View Of(MapSpaceDto space, (int X, int Y, int Z) centre, int width, int height)
		{
			var (columns, lines) = (Math.Min(width, MostCharacters), Math.Min(height, MostCharacters));
			var middle = Spot(space.Kind, centre.X, centre.Y);
			var corners = (from x in new[] { space.Left, space.Right } from y in new[] { space.Bottom, space.Top } select Spot(space.Kind, x, y)).Append(middle).ToList();
			var left = MapDrawings.Edge(middle.Across, columns, corners.Min(spot => spot.Across), corners.Max(spot => spot.Across));
			var bottom = MapDrawings.Edge(middle.Up, lines, corners.Min(spot => spot.Up), corners.Max(spot => spot.Up));
			var (right, top) = (left + columns - 1, bottom + lines - 1);
			// The cells under the four corners of the view hold every cell in it.
			var (west, east, south, north) = space.Kind switch
			{
				MapSpaces.Hex => (Half(left), Half(right + 1), Half(bottom - Half(right + 1)), Half(top - Half(left) + 1)),
				MapSpaces.PointyHex => (Half(left - top), Half(right - bottom + 1), bottom, top),
				_ => (left, right, bottom, top),
			};
			return new(space.Kind, centre, left, bottom, columns, lines, new(centre.Z, Math.Max(west, space.Left), Math.Max(south, space.Bottom),
				Math.Min(east, space.Right), Math.Min(north, space.Top)));
		}

		/// <summary>Whether no place of the map is in view.</summary>
		public bool Empty => Window.Width < 1 || Window.Height < 1;

		public (int Column, int Line) Of(int x, int y)
		{
			var (across, up) = Spot(Space, x, y);
			return (across - Left, Bottom + Lines - 1 - up);
		}

		public bool Shows(int x, int y) => Of(x, y) is var (column, line) && column >= 0 && column < Columns && line >= 0 && line < Lines;

		private static (int Across, int Up) Spot(string space, int x, int y) => space switch
		{
			MapSpaces.Hex => (2 * x, 2 * y + x),
			MapSpaces.PointyHex => (2 * x + y, y),
			_ => (x, y),
		};

		private static int Half(int value) => (int)Math.Floor(value / 2.0);
	}

	/// <summary>
	/// The place <paramref name="centre"/> names: the one its room stands on, or its position. Null when the room stands on none.
	/// </summary>
	public static (int X, int Y, int Z)? Centre(MapDto map, MapCentre centre) => centre.Room is { } id
		? map.Rooms.FirstOrDefault(room => room.Id == id) is { Place: { } place } ? CompassPlaces.Cell((place[0], place[1], place[2])) : null
		: CompassPlaces.Cell(centre.At);

	/// <summary>Draws <paramref name="cells"/>, the places of <paramref name="view"/>, with <paramref name="mark"/> at the centre unless it is empty.</summary>
	public static PlaceDrawing Of(MapDto map, View view, IReadOnlyList<MapCellDto> cells, string mark)
	{
		var types = map.Legend.ToDictionary(entry => entry.Type, DrawnType.Of);
		var standing = map.Rooms.Where(room => room.Place is not null)
			.GroupBy(room => CompassPlaces.Cell((room.Place![0], room.Place[1], room.Place[2])))
			.ToDictionary(rooms => rooms.Key, rooms => rooms.First());
		var shown = cells.Where(cell => view.Shows(cell.X, cell.Y)).ToList();
		var places = shown.Select(cell =>
		{
			var type = Type(cell);
			var (column, line) = view.Of(cell.X, cell.Y);
			var room = standing.GetValueOrDefault((cell.X, cell.Y, view.Centre.Z));
			return (new DrawnRoom(cell.Id ?? "", type, Marked(cell) ? mark : type.Char, cell.X, cell.Y, 1, 1)
			{
				Name = cell.Name ?? room?.Name ?? type.Label,
				Standing = room?.Id,
			}, column, line);
		}).ToList();
		return new(places, view, mark)
		{
			Types = [.. shown.Select(Type).Distinct().OrderBy(type => type.Label, StringComparer.OrdinalIgnoreCase)],
		};

		bool Marked(MapCellDto cell) => mark.Length > 0 && (cell.X, cell.Y) == (view.Centre.X, view.Centre.Y);

		DrawnType Type(MapCellDto cell) => types.TryGetValue(cell.Type, out var listed) ? listed : DrawnType.Unlisted(cell.Type);
	}
}
