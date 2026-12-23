using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Common;

/// <summary>A kind of room on a drawing: its type, the character it is drawn as, what the map calls it and its tone, if any.</summary>
public sealed record DrawnKind(string Type, string Char, string Label, string? Tone);

/// <summary>A room of a drawing.</summary>
/// <param name="Char">The character inside it: the mark for the centre, when there is one, else its kind's.</param>
/// <param name="X">Its south-west cell, x to the east and y to the north.</param>
/// <param name="Width">How many characters wide it is drawn, and <paramref name="Lines"/> how many lines tall.</param>
public sealed record DrawnRoom(string Id, DrawnKind? Kind, string Char, int X, int Y, int Width, int Lines);

/// <summary>An exit of a drawing, the exit the same way back when there is one, and a character its line is made of.</summary>
public sealed record DrawnExit(string Id, string? Back, char Char);

/// <summary>
/// A map of rooms drawn as text: a room is <c>[ ]</c> with its kind's character inside, four characters and two lines from
/// the next, and an exit is a line of <c>-</c>, <c>|</c>, <c>/</c> and <c>\</c> as long as the way between its rooms. Lines
/// that cross are <c>+</c>, or <c>X</c> when one is a diagonal. Braces, <c>{ }</c>, mark a cell more than one room is stored on.
/// </summary>
public sealed class RoomDrawing
{
	private readonly Canvas _canvas;
	private readonly List<(DrawnRoom Room, Box Box, bool Stacked)> _boxes;

	private RoomDrawing(Canvas canvas, List<(DrawnRoom Room, Box Box, bool Stacked)> boxes) => (_canvas, _boxes) = (canvas, boxes);

	/// <summary>The level drawn: the one the centre room is on.</summary>
	public required int Level { get; init; }

	/// <summary>The rooms drawn, by dbref, the lowest first.</summary>
	public IReadOnlyList<DrawnRoom> Rooms => [.. _boxes.Select(box => box.Room)];

	/// <summary>The rooms in view that are not drawn, because another is stored on their cell.</summary>
	public required IReadOnlyList<string> Hidden { get; init; }

	/// <summary>The rooms at each end of an exit that could not be drawn, both of them being in view.</summary>
	public required IReadOnlyList<(string From, string To)> Missed { get; init; }

	/// <summary>The kinds of the rooms drawn, but for one under the mark, by label.</summary>
	public required IReadOnlyList<DrawnKind> Kinds { get; init; }

	/// <summary>The exits with a character in view, once for each character their line is made of.</summary>
	public IReadOnlyList<DrawnExit> Strokes => _canvas.Strokes;

	/// <summary>
	/// The drawing, lines joined by a new line, no wider or taller than asked for. <paramref name="rooms"/> draws a room its
	/// own way, fitted to its width and lines, and <paramref name="strokes"/> a character of an exit; one with none is plain.
	/// </summary>
	public MString Text(IReadOnlyDictionary<string, MString>? rooms = null, IReadOnlyDictionary<DrawnExit, MString>? strokes = null)
	{
		_canvas.Clear();
		_canvas.DrawLines(strokes);
		foreach (var (room, box, stacked) in _boxes) _canvas.Draw(box.X, box.Top, box.Width, box.Height, room.Char, stacked, rooms?.GetValueOrDefault(room.Id));
		return _canvas.Text();
	}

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
	/// drawn around the centre. The centre has <paramref name="mark"/> in it, unless that is empty. Null when the map does not
	/// place that room.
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
		var back = map.Exits.Where(exit => exit.Destination is not null).GroupBy(exit => (exit.Source, exit.Destination!)).ToDictionary(way => way.Key, way => way.First().Id);
		var pairs = map.Exits
			.Where(exit => exit.Destination is { } to && to != exit.Source && known.ContainsKey(exit.Source) && known.ContainsKey(to))
			.Select(exit => (From: known[exit.Source], To: known[exit.Destination!], Strays: strays.Contains(exit.Id), exit.Id))
			.Where(pair => InView(pair.From) || InView(pair.To))
			.OrderBy(pair => pair.Strays).ThenBy(pair => Distance(pair.From, pair.To)).ThenBy(pair => Number(pair.From.Id)).ThenBy(pair => Number(pair.To.Id));
		foreach (var (from, to, stray, id) in pairs)
		{
			if (!joined.Add(Number(from.Id) < Number(to.Id) ? (from.Id, to.Id) : (to.Id, from.Id))) continue;
			if (stray || !Drawable(from, to) || !Ways(from, to).Any(way => canvas.Draw(way, cell => taken.ContainsKey(cell), id, back.GetValueOrDefault((to.Id, from.Id))))) missed.Add((from, to));
		}

		var glyphs = map.Legend.ToDictionary(entry => entry.Type, entry => new DrawnKind(entry.Type, Glyph(entry), entry.Label, entry.Tone));
		var drawn = shown.Values.Where(InView).OrderBy(box => Number(box.Id)).ToList();
		var stacked = hidden.SelectMany(box => box.Cells).Where(taken.ContainsKey).Select(cell => taken[cell].Id).ToHashSet();
		var rooms = drawn.Select(box => (new DrawnRoom(box.Id, Kind(box), Marked(box) ? mark : Kind(box)?.Char ?? " ", box.X, box.Y,
			box.Width * CellWidth - 1, box.Height * CellHeight - 1), box, stacked.Contains(box.Id))).ToList();
		return new(canvas, rooms)
		{
			Level = level,
			Hidden = [.. hidden.Where(InView).Select(box => box.Id)],
			Missed = [.. missed.Where(pair => InView(pair.From) && InView(pair.To)).Select(pair => (pair.From.Id, pair.To.Id))],
			Kinds = [.. drawn.Where(box => !Marked(box)).Select(Kind).OfType<DrawnKind>().Distinct().OrderBy(kind => kind.Label, StringComparer.OrdinalIgnoreCase)],
		};

		bool Marked(Box box) => box == here && mark.Length > 0;

		bool Drawable(Box from, Box to) => shown.ContainsKey(from.Id) && shown.ContainsKey(to.Id) && Distance(from, to) <= LongestDrawn;

		DrawnKind? Kind(Box box) => box.Room.Environment is not { } type ? null
			: glyphs.TryGetValue(type, out var listed) ? listed
			: new(type, type[..1].ToUpperInvariant(), type, null);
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
		/// <summary>What stands at each character; null for none, and empty text after one two columns wide.</summary>
		private readonly MString?[][] _lines = [.. Enumerable.Range(0, rows * CellHeight - 1).Select(_ => new MString?[columns * CellWidth - 1])];

		/// <summary>The lines drawn so far, in view or not, so that one never runs along another, and the exit each is of.</summary>
		private readonly Dictionary<(int Column, int Line), (char Char, DrawnExit? Exit)> _marks = [];

		public IReadOnlyList<DrawnExit> Strokes =>
			[.. _marks.Where(mark => InView(mark.Key.Column, mark.Key.Line)).Select(mark => mark.Value.Exit).OfType<DrawnExit>().Distinct()];

		private bool InView(int column, int line) => line >= 0 && line < _lines.Length && column >= 0 && column < _lines[0].Length;

		public void Clear()
		{
			foreach (var line in _lines) Array.Clear(line);
		}

		/// <summary>Where a line turns: one that crossed it there could not be told from it.</summary>
		private readonly HashSet<(int Column, int Line)> _turns = [];

		/// <summary>The character in the middle of a cell.</summary>
		private (int Column, int Line) Middle((int X, int Y) cell) => ((cell.X - left) * CellWidth + 1, (top - cell.Y) * CellHeight);

		/// <summary>
		/// Lays a line through the middle of each of <paramref name="cells"/>. False, with nothing laid, when a room stands
		/// on one between its ends or it would run along another line.
		/// </summary>
		public bool Draw(List<(int X, int Y)> cells, Func<(int X, int Y), bool> occupied, string exit, string? back)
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
				&& (other.Char == mark.Mark || other.Char is '+' or 'X' || mark.Turn || _turns.Contains((mark.Column, mark.Line))))) return false;
			foreach (var (column, line, mark, turn) in marks)
			{
				// Where two cross belongs to neither.
				_marks[(column, line)] = !_marks.TryGetValue((column, line), out var other) ? (mark, new(exit, back, mark))
					: ((mark, other.Char) is ('-', '|') or ('|', '-') ? '+' : 'X', null);
				if (turn) _turns.Add((column, line));
			}
			return true;
		}

		/// <summary>Draws the lines laid, with the text <paramref name="strokes"/> has for a character when that is one column wide.</summary>
		public void DrawLines(IReadOnlyDictionary<DrawnExit, MString>? strokes)
		{
			foreach (var ((column, line), (mark, exit)) in _marks)
			{
				Put(column, line, exit is not null && strokes?.GetValueOrDefault(exit) is { DisplayWidth: 1 } own ? own : MarkupText.Plain(mark.ToString()));
			}
		}

		private static char Stroke((int X, int Y) from, (int X, int Y) to) => (to.X - from.X, to.Y - from.Y) switch
		{
			(_, 0) => '-',
			(0, _) => '|',
			var (dx, dy) => dx == dy ? '/' : '\\',
		};

		/// <summary>
		/// Draws a room over the lines that reach it, <paramref name="glyph"/> in its middle; a large one is brackets around all
		/// its cells. With <paramref name="own"/>, that text fills the room instead, a line for a line, each in the middle.
		/// </summary>
		public void Draw(int x, int roomTop, int width, int height, string glyph, bool stacked, MString? own)
		{
			var (column, first) = Middle((x, roomTop));
			var (start, end) = (column - 1, column + (width - 1) * CellWidth + 1);
			var (last, middle) = (first + (height - 1) * CellHeight, (start + end) / 2);
			for (var line = first; line <= last; line++)
			{
				for (var each = start; each <= end; each++) Put(each, line, MarkupText.Space);
				if (own is not null) continue;
				Put(start, line, MarkupText.Plain(stacked ? "{" : "["));
				Put(end, line, MarkupText.Plain(stacked ? "}" : "]"));
			}
			if (own is null)
			{
				// A room cut off by the side of the drawing keeps its character on the part in view.
				Put(Math.Clamp(middle, 0, _lines[0].Length - 1), Math.Clamp((first + last) / 2, 0, _lines.Length - 1), MarkupText.Plain(glyph));
				return;
			}
			var texts = MushText.Split(MarkupText.Plain("\n"), own);
			var above = Math.Max(0, (last - first + 1 - texts.Length) / 2);
			for (var each = 0; each < texts.Length && first + above + each <= last; each++) Write(texts[each], start, end, first + above + each);
		}

		/// <summary>Writes <paramref name="text"/> in the middle of the columns from <paramref name="start"/> to <paramref name="end"/>, as much as fits.</summary>
		private void Write(MString text, int start, int end, int line)
		{
			var column = start + Math.Max(0, (end - start + 1 - text.DisplayWidth) / 2);
			for (var at = 0; at < text.Length;)
			{
				var length = StringInfo.GetNextTextElementLength(text.Text, at);
				var piece = text.Substring(at, length);
				var wide = piece.DisplayWidth;
				at += length;
				if (wide == 0) continue;
				if (column + wide - 1 > end) return;
				if (InView(column, line) && InView(column + wide - 1, line))
				{
					Put(column, line, piece);
					for (var each = 1; each < wide; each++) Put(column + each, line, MarkupText.Empty);
				}
				column += wide;
			}
		}

		private void Put(int column, int line, MString text)
		{
			if (InView(column, line)) _lines[line][column] = text;
		}

		/// <summary>What is drawn, without the empty lines and columns around it.</summary>
		public MString Text()
		{
			var filled = _lines.Select(line => (First: Array.FindIndex(line, Drawn), Last: Array.FindLastIndex(line, Drawn))).ToList();
			var (top, bottom) = (filled.FindIndex(line => line.First >= 0), filled.FindLastIndex(line => line.First >= 0));
			if (top < 0) return MarkupText.Empty;
			var indent = filled.Where(line => line.First >= 0).Min(line => line.First);
			return MarkupText.Join(MarkupText.Plain("\n"), Enumerable.Range(top, bottom - top + 1).Select(line => MarkupText.Join(MarkupText.Empty,
				_lines[line].Take(filled[line].Last + 1).Skip(indent).Select(piece => piece ?? MarkupText.Space))));

			static bool Drawn(MString? piece) => piece is not null && !(piece.Text == " " && piece.Runs.Length == 0);
		}
	}
}
