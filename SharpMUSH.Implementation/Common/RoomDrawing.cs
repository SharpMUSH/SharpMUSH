using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Implementation.Common;

/// <summary>A kind of room on a drawing: the character it is drawn as, and what the map calls it.</summary>
public sealed record DrawnKind(string Char, string Label);

/// <summary>
/// A map of rooms drawn as text: a room is <c>[ ]</c> with its kind's character inside, four characters and two lines from
/// the next, and an exit is a line of <c>-</c>, <c>|</c>, <c>/</c> and <c>\</c> as long as the way between its rooms. Lines
/// that cross are <c>+</c>, or <c>X</c> when one is a diagonal. Braces, <c>{ }</c>, mark a cell more than one room is stored on.
/// </summary>
/// <param name="Text">The drawing, lines joined by a new line, no wider or taller than asked for.</param>
/// <param name="Level">The level drawn: the one the centre room is on.</param>
/// <param name="Rooms">The dbrefs of the rooms drawn, the lowest first.</param>
/// <param name="Hidden">The rooms in view that are not drawn, because another is stored on their cell.</param>
/// <param name="Exits">The rooms at each end of an exit that could not be drawn, both of them being in view.</param>
/// <param name="Kinds">The kinds of the rooms drawn other than the centre, by label.</param>
public sealed record RoomDrawing(string Text, int Level, IReadOnlyList<string> Rooms, IReadOnlyList<string> Hidden,
	IReadOnlyList<(string From, string To)> Exits, IReadOnlyList<DrawnKind> Kinds)
{
	/// <summary>How many characters and lines there are from one cell to the next.</summary>
	private const int CellWidth = 4;
	private const int CellHeight = 2;

	/// <summary>How many of a picture map's pixels make a cell: a room's width on the World map.</summary>
	private const double PixelsPerCell = 96;

	/// <summary>How far, in cells, a room of a picture map is moved to a free cell when another is drawn on its own.</summary>
	private const int Aside = 2;

	/// <summary>The longest exit drawn, in cells: more than the largest drawing holds, so both ends of a longer one are never in view.</summary>
	private const int LongestDrawn = 256;

	/// <summary>A room to draw: the cells it covers from its south-west one, x to the east and y to the north.</summary>
	private sealed record Box(MapRoomDto Room, int X, int Y, int Width, int Height)
	{
		public string Id => Room.Id;
		public int Right => X + Width - 1;
		public int Top => Y + Height - 1;

		public IEnumerable<(int X, int Y)> Cells =>
			from x in Enumerable.Range(X, Width) from y in Enumerable.Range(Y, Height) select (x, y);
	}

	/// <summary>
	/// Draws the rooms of <paramref name="map"/> on the level of room <paramref name="centre"/>, in at most
	/// <paramref name="width"/> by <paramref name="height"/> characters. A map that fits is drawn whole; a larger one is
	/// drawn around the centre. Null when the map does not place that room.
	/// </summary>
	public static RoomDrawing? Of(MapDto map, string centre, int width, int height, string mark)
	{
		if (Place(map, centre) is not var (level, boxes, strays)) return null;
		var taken = new Dictionary<(int X, int Y), Box>();
		var hidden = new List<Box>();
		foreach (var box in boxes)
		{
			if (box.Cells.Any(taken.ContainsKey)) hidden.Add(box);
			else foreach (var cell in box.Cells) taken[cell] = box;
		}

		var here = boxes[0];
		var (columns, rows) = (Math.Max(1, (width + 1) / CellWidth), Math.Max(1, (height + 1) / CellHeight));
		var left = Edge(here.X, columns, boxes.Min(box => box.X), boxes.Max(box => box.Right));
		var bottom = Edge(here.Y, rows, boxes.Min(box => box.Y), boxes.Max(box => box.Top));
		var canvas = new Canvas(left, bottom + rows - 1, columns, rows);
		bool InView(Box box) => box.X < left + columns && box.Right >= left && box.Y < bottom + rows && box.Top >= bottom;

		var shown = taken.Values.Distinct().ToDictionary(box => box.Id);
		var known = boxes.ToDictionary(box => box.Id);
		var joined = new HashSet<(string, string)>();
		var missed = new List<(Box From, Box To)>();
		var pairs = map.Exits
			.Where(exit => exit.Destination is { } to && to != exit.Source && known.ContainsKey(exit.Source) && known.ContainsKey(to))
			.Select(exit => (From: known[exit.Source], To: known[exit.Destination!], Strays: strays.Contains(exit.Id)))
			.Where(pair => InView(pair.From) || InView(pair.To))
			.OrderBy(pair => pair.Strays).ThenBy(pair => Distance(pair.From, pair.To)).ThenBy(pair => Number(pair.From.Id)).ThenBy(pair => Number(pair.To.Id));
		foreach (var (from, to, stray) in pairs)
		{
			if (!joined.Add(Number(from.Id) < Number(to.Id) ? (from.Id, to.Id) : (to.Id, from.Id))) continue;
			if (stray || !Drawable(from, to) || !Ways(from, to).Any(way => canvas.Draw(way, cell => taken.ContainsKey(cell)))) missed.Add((from, to));
		}

		var glyphs = map.Legend.ToDictionary(entry => entry.Type, entry => new DrawnKind(Glyph(entry), entry.Label));
		var drawn = shown.Values.Where(InView).OrderBy(box => Number(box.Id)).ToList();
		var stacked = hidden.SelectMany(box => box.Cells).Where(taken.ContainsKey).Select(cell => taken[cell].Id).ToHashSet();
		foreach (var box in drawn) canvas.Draw(box.X, box.Top, box.Width, box.Height, box == here ? mark : Kind(box)?.Char ?? " ", stacked.Contains(box.Id));
		return new(canvas.ToString(), level, [.. drawn.Select(box => box.Id)],
			[.. hidden.Where(InView).Select(box => box.Id)],
			[.. missed.Where(pair => InView(pair.From) && InView(pair.To)).Select(pair => (pair.From.Id, pair.To.Id))],
			[.. drawn.Where(box => box != here).Select(Kind).OfType<DrawnKind>().Distinct().OrderBy(kind => kind.Label, StringComparer.OrdinalIgnoreCase)]);

		bool Drawable(Box from, Box to) => shown.ContainsKey(from.Id) && shown.ContainsKey(to.Id) && Distance(from, to) <= LongestDrawn;

		DrawnKind? Kind(Box box) => box.Room.Environment is not { } type ? null
			: glyphs.TryGetValue(type, out var listed) ? listed
			: new(type[..1].ToUpperInvariant(), type);
	}

	/// <summary>The rooms on the centre's level, the centre first and then by dbref, and the exits that lead another way than their name says.</summary>
	private static (int Level, List<Box> Boxes, IReadOnlySet<string> Strays)? Place(MapDto map, string centre)
	{
		var rooms = map.Rooms.DistinctBy(room => room.Id).OrderBy(room => room.Id == centre ? 0 : 1).ThenBy(room => Number(room.Id)).ToList();
		if (rooms.Count == 0 || rooms[0].Id != centre) return null;
		if (map.Map.Kind == MapKinds.Graph) return OnPicture(rooms) is { } picture ? (0, picture, new HashSet<string>()) : null;

		var places = map.Map.Kind == MapKinds.Compass ? CompassPlaces.Of(map) : null;
		(int X, int Y, int Z)? Cell(MapRoomDto room) => places is null ? CompassPlaces.StoredCell(room) : places.Cells[room.Id];
		if (Cell(rooms[0]) is not { } start) return null;
		var boxes = new List<Box>();
		foreach (var room in rooms)
		{
			if (Cell(room) is { } cell && cell.Z == start.Z) boxes.Add(OnGrid(room, cell.X, cell.Y, map.Space?.Kind));
		}
		return (start.Z, boxes, places?.Strays ?? new HashSet<string>());
	}

	/// <summary>
	/// A room at a cell of the map, on the drawing's square grid. Hexagons go on every other cell of it: those of a
	/// flat-topped map are two cells apart going north and touch corners going northeast; a pointy-topped map is that on its side.
	/// </summary>
	private static Box OnGrid(MapRoomDto room, int x, int y, string? space) => space switch
	{
		MapSpaces.Hex => new(room, x, 2 * y + x, 1, 1),
		MapSpaces.PointyHex => new(room, 2 * x + y, y, 1, 1),
		_ => new(room, x, y, CompassPlaces.CellsOf(room, 0), CompassPlaces.CellsOf(room, 1)),
	};

	/// <summary>
	/// The rooms of a picture map, whose points are pixels down from the top, on a grid with the first in the middle of its
	/// cell. A room whose cell is taken moves to the nearest free one: the builder placed it beside the other, not on it.
	/// </summary>
	private static List<Box>? OnPicture(List<MapRoomDto> rooms)
	{
		if (rooms[0].Position is not [var x0, var y0, ..]) return null;
		var taken = new HashSet<(int, int)>();
		var boxes = new List<Box>();
		foreach (var room in rooms)
		{
			if (room.Position is not [var px, var py, ..]) continue;
			var (x, y) = ((px - x0) / PixelsPerCell, (y0 - py) / PixelsPerCell);
			var (column, row) = ((int)Math.Clamp(Math.Round(x), -CompassPlaces.Furthest, CompassPlaces.Furthest), (int)Math.Clamp(Math.Round(y), -CompassPlaces.Furthest, CompassPlaces.Furthest));
			var spots = from dx in Enumerable.Range(-Aside, 2 * Aside + 1)
									from dy in Enumerable.Range(-Aside, 2 * Aside + 1)
									let cell = (X: column + dx, Y: row + dy)
									where !taken.Contains(cell)
									orderby Math.Pow(cell.X - x, 2) + Math.Pow(cell.Y - y, 2), dx, dy
									select cell;
			var at = taken.Contains((column, row)) ? spots.FirstOrDefault((column, row)) : (column, row);
			taken.Add(at);
			boxes.Add(new(room, at.Item1, at.Item2, 1, 1));
		}
		return boxes;
	}

	/// <summary>The first cell shown on an axis: the lowest one when they all fit, else one that keeps the centre in the middle.</summary>
	private static int Edge(int centre, int cells, int lowest, int highest) =>
		highest - lowest < cells ? lowest : Math.Clamp(centre - cells / 2, lowest, highest - cells + 1);

	private static int Distance(Box a, Box b) => Math.Max(Gap(a.X, a.Right, b.X, b.Right), Gap(a.Y, a.Top, b.Y, b.Top));

	/// <summary>How far apart two spans are; 0 when they are level with each other somewhere.</summary>
	private static int Gap(int low, int high, int otherLow, int otherHigh) => Math.Max(0, Math.Max(otherLow - high, low - otherHigh));

	/// <summary>
	/// The ways a line may go from one room to the other, each a list of cells next to each other: straight when they are in
	/// line, else a diagonal and then straight on, or the other way about.
	/// </summary>
	private static IEnumerable<List<(int X, int Y)>> Ways(Box from, Box to)
	{
		var (fromX, toX) = Facing(from.X, from.Right, to.X, to.Right);
		var (fromY, toY) = Facing(from.Y, from.Top, to.Y, to.Top);
		var (dx, dy) = (toX - fromX, toY - fromY);
		var (across, up) = (Math.Abs(dx), Math.Abs(dy));
		var slant = Math.Min(across, up);
		var straight = Math.Max(across, up) - slant;
		yield return Walk(slantFirst: true);
		if (slant > 0 && straight > 0) yield return Walk(slantFirst: false);

		List<(int X, int Y)> Walk(bool slantFirst)
		{
			var cells = new List<(int X, int Y)> { (fromX, fromY) };
			for (var step = 0; step < slant + straight; step++)
			{
				var slanting = slantFirst ? step < slant : step >= straight;
				var (x, y) = cells[^1];
				cells.Add((x + (slanting || across > up ? Math.Sign(dx) : 0), y + (slanting || up > across ? Math.Sign(dy) : 0)));
			}
			return cells;
		}
	}

	/// <summary>The sides of two spans that face each other, or the first place where they are level.</summary>
	private static (int From, int To) Facing(int low, int high, int otherLow, int otherHigh) =>
		otherLow > high ? (high, otherLow)
		: otherHigh < low ? (low, otherHigh)
		: (Math.Max(low, otherLow), Math.Max(low, otherLow));

	/// <summary>
	/// The character a kind is drawn as: its <c>CHAR</c>, else its icon when that is a character or two, else the first
	/// letter of its label.
	/// </summary>
	private static string Glyph(MapLegendDto entry) =>
		entry.Char is { Length: > 0 } set ? StringInfo.GetNextTextElement(set)
		: entry.Icon is { Length: > 0 } icon && new StringInfo(icon).LengthInTextElements <= 2 ? StringInfo.GetNextTextElement(icon)
		: entry.Label is { Length: > 0 } label ? label[..1].ToUpperInvariant() : " ";

	private static int Number(string dbref) => int.TryParse(dbref.AsSpan(1), out var number) ? number : int.MaxValue;

	/// <summary>The characters of a drawing whose top-left cell is (<paramref name="left"/>, <paramref name="top"/>).</summary>
	private sealed class Canvas(int left, int top, int columns, int rows)
	{
		private readonly string[][] _lines =
			[.. Enumerable.Range(0, rows * CellHeight - 1).Select(_ => Enumerable.Repeat(" ", columns * CellWidth - 1).ToArray())];

		/// <summary>The lines drawn so far, in view or not, so that one never runs along another.</summary>
		private readonly Dictionary<(int Column, int Line), char> _marks = [];

		/// <summary>Where a line turns: one that crossed it there could not be told from it.</summary>
		private readonly HashSet<(int Column, int Line)> _turns = [];

		/// <summary>The character in the middle of a cell.</summary>
		private (int Column, int Line) Middle((int X, int Y) cell) => ((cell.X - left) * CellWidth + 1, (top - cell.Y) * CellHeight);

		/// <summary>
		/// Draws a line through the middle of each of <paramref name="cells"/>. False, with nothing drawn, when a room stands
		/// on one between its ends or it would run along another line.
		/// </summary>
		public bool Draw(List<(int X, int Y)> cells, Func<(int X, int Y), bool> occupied)
		{
			var marks = new List<(int Column, int Line, char Mark, bool Turn)>();
			for (var at = 1; at < cells.Count; at++)
			{
				var (from, to) = (cells[at - 1], cells[at]);
				var mark = Stroke(from, to);
				var (column, line) = Middle(from);
				var (endColumn, endLine) = Middle(to);
				if (at > 1)
				{
					if (occupied(from)) return false;
					var before = Stroke(cells[at - 2], from);
					// A turn is drawn level or upright, whichever of its two halves is.
					marks.Add((column, line, mark is '-' or '|' ? mark : before, before != mark));
				}
				if (mark == '-')
				{
					for (var each = Math.Min(column, endColumn) + 1; each < Math.Max(column, endColumn); each++) marks.Add((each, line, mark, false));
				}
				else marks.Add(((column + endColumn) / 2, (line + endLine) / 2, mark, false));
			}
			if (marks.Any(mark => _marks.TryGetValue((mark.Column, mark.Line), out var other)
				&& (other == mark.Mark || other is '+' or 'X' || mark.Turn || _turns.Contains((mark.Column, mark.Line))))) return false;
			foreach (var (column, line, mark, turn) in marks)
			{
				var crossed = !_marks.TryGetValue((column, line), out var other) ? mark : (mark, other) is ('-', '|') or ('|', '-') ? '+' : 'X';
				_marks[(column, line)] = crossed;
				if (turn) _turns.Add((column, line));
				Put(column, line, crossed.ToString());
			}
			return true;
		}

		private static char Stroke((int X, int Y) from, (int X, int Y) to) => (to.X - from.X, to.Y - from.Y) switch
		{
			(_, 0) => '-',
			(0, _) => '|',
			var (dx, dy) => dx == dy ? '/' : '\\',
		};

		/// <summary>Draws a room over the lines that reach it, <paramref name="glyph"/> in its middle; a large one is brackets around all its cells.</summary>
		public void Draw(int x, int roomTop, int width, int height, string glyph, bool stacked)
		{
			var (column, first) = Middle((x, roomTop));
			var (start, end) = (column - 1, column + (width - 1) * CellWidth + 1);
			var (last, middle) = (first + (height - 1) * CellHeight, (start + end) / 2);
			for (var line = first; line <= last; line++)
			{
				Put(start, line, stacked ? "{" : "[");
				for (var each = start + 1; each < end; each++) Put(each, line, " ");
				Put(end, line, stacked ? "}" : "]");
			}
			// A room cut off by the side of the drawing keeps its character on the part in view.
			Put(Math.Clamp(middle, 0, _lines[0].Length - 1), Math.Clamp((first + last) / 2, 0, _lines.Length - 1), glyph);
		}

		private void Put(int column, int line, string text)
		{
			if (line >= 0 && line < _lines.Length && column >= 0 && column < _lines[line].Length) _lines[line][column] = text;
		}

		public override string ToString()
		{
			var lines = _lines.Select(line => string.Concat(line).TrimEnd()).ToList();
			var filled = lines.Where(line => line.Length > 0).ToList();
			if (filled.Count == 0) return string.Empty;
			var indent = filled.Min(line => line.Length - line.TrimStart().Length);
			return string.Join('\n', lines.SkipWhile(line => line.Length == 0).Reverse().SkipWhile(line => line.Length == 0).Reverse()
				.Select(line => line.Length > indent ? line[indent..] : string.Empty));
		}
	}
}
