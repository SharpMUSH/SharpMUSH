using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// The solid shape of one variant of a picture that has a depth. Every pixel of such a picture is a point in space: its column, its distance behind the front, and its
/// height, which is its row from the bottom less that distance. The 3D view puts the picture on the surface these points make.
/// </summary>
internal sealed class TileSolid
{
	/// <summary>How many pixels the depth of a pixel may be from the straight line through its surface.</summary>
	private const double Slack = 0.8;

	/// <summary>The most that the depth changes from one row to the next on one surface.</summary>
	private const int Step = 3;

	/// <summary>The fewest rows of a wall that are drawn again where the picture shows no wall.</summary>
	private const int LeastWall = 3;

	/// <summary>How many pixels at the edge of a wall are left out when it is drawn again, because they are usually a dark outline.</summary>
	private const int Outline = 2;

	/// <summary>How many rows at the top of a picture say whether it ends in a slope, and how much further back a roof goes for each of its rows: a steeper one is a wall, and a flatter one a flat roof.</summary>
	private const int Top = 8;
	private const double Steep = 0.12, Flat = 0.72;

	/// <summary>
	/// The part of the columns whose backs must be in one line, and that part and the same of the fronts together. A house that stands at an angle has neither.
	/// </summary>
	private const double Alike = 0.4, Straight = 1.3;

	/// <summary>One of how many columns of a house may be a spire or a flagpole on its roof.</summary>
	private const int Spire = 12;

	/// <summary>How far from the middle of a house its ridge may be, as a part of half its depth.</summary>
	private const double Halfway = 0.45;

	/// <summary>How many columns a picture has for each pixel that two backs or fronts in one line may be apart.</summary>
	private const int Across = 24;

	/// <summary>A flat surface of one column, from its lowest row, counted from the bottom, to the row after its last, and its distance behind the front at those two.</summary>
	private readonly record struct Part(int From, int To, int Near, int Far)
	{
		public bool Wall => To - From >= LeastWall && 4 * (Far - Near) <= To - From;
	}

	/// <summary>How many pixels over the ground the lowest part of a wall may be and still stand on it.</summary>
	private const int Ground = 2;

	/// <summary>The part of a wall's picture on each side of a column that counts when the gap between two battlements, or the place of a chimney, is closed: one in so many.</summary>
	private const int Gap = 10;

	/// <summary>How far behind the front the top of a wall from the south may start at the rounded corner of its outline: one part of its place in so many.</summary>
	private const int Corner = 8;

	private readonly TileSet.Cover _cover;
	private readonly TileSolid? _face;
	private readonly int _left, _even;
	private readonly List<Part>[] _columns;
	private readonly int[][] _heights;

	/// <summary>The size of the pictures of its sides: its distance from front to back, and its height.</summary>
	public int Deep { get; }
	public int Tall { get; }

	/// <param name="wide">How many columns of the picture it is.</param>
	/// <param name="face">For a piece of a wall, that wall from the front, which its sides are drawn like.</param>
	private TileSolid(TileSet.Cover cover, int left, int wide, TileSet.WallFace? face = null)
	{
		(_cover, _left, _even, _face) = (cover, left, Math.Max(1, (int)Math.Round((double)cover.Width / Across)), face is null ? null : new(face.Cover, face.First, face.Side));
		_columns = [.. Enumerable.Range(0, wide).Select(Column)];
		var middle = face is null ? null : Middle(face);
		if (middle is { } far) _columns = [.. _columns.Select(column => InFront(column, far))];
		else if (face is { Square: true }) _columns = [.. _columns.Select(column => FromFront(column, face.Side))];
		var parts = _columns.SelectMany(column => column).ToList();
		Tall = Math.Max(1, parts.Select(part => Math.Max(part.From - part.Near, part.To - part.Far)).DefaultIfEmpty(0).Max());
		Ends = face is null ? Backs() : Pieces(face, middle);
		Deep = Math.Max(1, parts.Select(part => part.Far).Concat(Ends.Where((_, at) => at % 4 == 2)).DefaultIfEmpty(0).Max());
		_heights = [.. _columns.Select(Heights)];
	}

	/// <summary>
	/// The solid of a variant of a picture. Null for a picture that has no depth, is not on the ground, has soft sides that run into the land, or moves in a way that
	/// changes its shape, for one that its set wants drawn as a picture, and for one whose back cannot be told from it, such as a house that stands at an angle.
	/// A piece of a wall whose places join is always solid: it does not turn to face the reader, so slices of it would be seen from the side.
	/// </summary>
	/// <param name="face">For such a piece, what its sides look like; null for any other picture.</param>
	public static TileSolid? Of(TileSet.Cover cover, int variant, TileSet.WallFace? face = null)
	{
		if (face?.Cover.Back is null) face = null;
		if (cover.Back is not { } back || !cover.Spec.Solid && face is null || cover.Spec.Float > 0 || cover.Spec.Soft > 0) return null;
		var picture = back.Width * cover.Height;
		for (var at = picture; at < back.Pixels.Length; at++)
			if (back.Pixels[at] != back.Pixels[at % picture]) return null;
		var solid = new TileSolid(cover, variant * cover.Width, cover.Width, face);
		return solid.Ends.Count > 0 ? solid : null;
	}

	/// <summary>
	/// The back of each group of columns that touch: four numbers for each, its first column and how many there are, how far behind the front it ends, and 1 when that
	/// is the ridge of a roof or the middle of a round tower, behind which it is as it is in front, or 0 for a straight wall. Empty when that cannot be told of one of them.
	/// </summary>
	public IReadOnlyList<int> Ends { get; }

	private List<int> Backs()
	{
		var backs = new List<int>();
		for (var first = 0; first < _columns.Length; first++)
		{
			if (_columns[first].Count == 0) continue;
			var after = first;
			while (after < _columns.Length && _columns[after].Count > 0) after++;
			var group = _columns[first..after];
			var even = InLine(group, column => column[^1].Far);
			if (even.Count < Alike * group.Length || even.Count + InLine(group, column => column[0].Near).Count < Straight * group.Length) return [];
			var far = even.Max(column => column[^1].Far);
			var (end, ridge) = Keep(group, far) ?? Turned(group, even, far) ?? Ridge(group, far) ?? (far, 0);
			backs.AddRange([first, group.Length, end, ridge]);
			first = after;
		}

		return backs;
	}

	/// <summary>The straight back of a keep behind the towers of its gate, which goes further back than twice their middle; null for no keep.</summary>
	private (int Far, int Ridge)? Keep(List<Part>[] group, int far)
	{
		var behind = group.Where(column => column[^1].Far > 2 * far).ToArray();
		return 3 * behind.Length >= group.Length ? (InLine(behind, column => column[^1].Far).Max(column => column[^1].Far), 0) : null;
	}

	/// <summary>
	/// The middle of a round tower, or the ridge of a roof that most columns slope up to; null for neither. The sides of a round tower are halfway back
	/// where its wall ends. A round table shows all of its top, so its back is where that ends.
	/// </summary>
	private (int Far, int Ridge)? Turned(List<Part>[] group, List<List<Part>> even, int far)
	{
		var round = Math.Min(group[0][0].Near, group[^1][0].Near) * 2 >= far && 2 * even.Count(Level) <= even.Count;
		return round || 2 * even.Count(Slopes) > even.Count ? (far, 1) : null;
	}

	/// <summary>
	/// How far back the ridge is of a roof that slopes to all four sides, whose ends show how deep the house is: its highest columns slope up to about the middle. Null for any other roof.
	/// </summary>
	private (int Far, int Ridge)? Ridge(List<Part>[] group, int far)
	{
		var highest = group.OrderByDescending(column => column[^1].To - column[^1].Far).Skip(group.Length / Spire).Take(Math.Max(1, group.Length / 4)).ToList();
		if (4 * highest.Count(Slopes) < 3 * highest.Count) return null;
		var ridge = highest.Select(column => column[^1].Far).Order().ElementAt(highest.Count / 2);
		return Math.Abs(2.0 * ridge / far - 1) < Halfway ? (ridge, 1) : null;
	}

	/// <summary>
	/// How far back the ridge of a gate or the middle of a tower is, behind which it is as it is in front; null for a piece that shows how far back it goes. The middle
	/// columns of a roof end halfway across the place.
	/// </summary>
	private int? Middle(TileSet.WallFace face)
	{
		if (face.Part is not (TileWallPart.Gate or TileWallPart.Tower)) return null;
		var edge = _columns.Length / 3;
		int[] ends = [.. _columns[edge..^edge].Where(column => column.Count > 0).Select(column => column[^1].Far).Order()];
		return ends.Length > 0 && ends[ends.Length / 2] is var far && 16 * far <= 9 * face.Side ? far : null;
	}

	/// <summary>The part of a column in front of the middle of a tower. The picture shows a little of what is behind that at its sides.</summary>
	private static List<Part> InFront(List<Part> column, int middle) => [.. column.Where(part => part.Near < middle).Select(part => part.Far <= middle ? part
		: part with { To = part.From + Math.Max(1, (part.To - part.From) * (middle - part.Near) / (part.Far - part.Near)), Far = middle })];

	/// <summary>A column of the top of a wall that comes from the south, from the front of its place: the rounded corner of a picture's outline is no gap in the wall.</summary>
	private static List<Part> FromFront(List<Part> column, int side) =>
		column is [{ Wall: false } top, .. var rest] && top.From - top.Near > Ground && top.Near > 0 && Corner * top.Near <= side ? [top with { Near = 0 }, .. rest] : column;

	/// <summary>
	/// The backs of a piece of a wall. The wall may go any way, so each column has its own, and gaps between battlements do not make it thinner. A wall that goes
	/// on to the north ends at the next place: the top of the picture cuts off the last of it, most of all in small pictures.
	/// </summary>
	private List<int> Pieces(TileSet.WallFace face, int? middle)
	{
		int?[] ends = [.. _columns.Select(column => column.Count == 0 ? null : middle ?? (int?)column[^1].Far)];
		if (middle is null) ends = Over(Over(ends, Enumerable.Max), Enumerable.Min);
		if (face.Square) ends = [.. ends.Select(end => 4 * end >= 3 * face.Side ? face.Side : end)];
		var backs = new List<int>();
		for (var (first, after) = (0, 0); first < ends.Length; first = after)
		{
			for (after = first + 1; after < ends.Length && ends[after] == ends[first];) after++;
			if (ends[first] is { } far) backs.AddRange([first, after - first, far, middle is null ? 0 : 1]);
		}

		return backs;

		static int?[] Over(int?[] all, Func<IEnumerable<int>, int> pick)
		{
			var gap = Math.Max(1, all.Length / Gap);
			return [.. all.Select((end, x) => end is null ? null : (int?)pick(all[Math.Max(0, x - gap)..Math.Min(all.Length, x + gap + 1)].OfType<int>()))];
		}
	}

	/// <summary>The most columns that are as far behind the front as each other at one point of theirs.</summary>
	private List<List<Part>> InLine(List<Part>[] group, Func<List<Part>, int> at)
	{
		var line = group.Select(at).MaxBy(place => group.Count(column => Math.Abs(at(column) - place) <= _even));
		return [.. group.Where(column => Math.Abs(at(column) - line) <= _even)];
	}

	/// <summary>Whether the top of a column goes back as it goes up, as a roof does.</summary>
	private bool Slopes(List<Part> column)
	{
		var (last, from, near) = (column[^1], column[^1].From, column[^1].Near);
		for (var at = column.Count - 2; at >= 0 && last.To - from < Top && column[at].To == from && !column[at].Wall && Math.Abs(column[at].Far - near) <= _even; at--) (from, near) = (column[at].From, column[at].Near);
		return 2 * (last.To - from) >= Top && (double)(last.Far - near) / (last.To - from) is > Steep and < Flat;
	}

	/// <summary>Whether a column ends in a top that is as high at its back as at its front.</summary>
	private static bool Level(List<Part> column) => column[^1] is var top && top.To - top.From >= LeastWall && Math.Abs(top.To - top.From - (top.Far - top.Near)) <= 1;

	/// <summary>
	/// Its surfaces, each as wide as it is the same: six numbers for each, its first column and how many there are, its lowest row from the bottom and the row
	/// after its last, and how far behind the front it is at those two.
	/// </summary>
	public IReadOnlyList<int> Surfaces()
	{
		var made = new List<int>();
		var open = new Dictionary<Part, int>();
		for (var x = 0; x <= _columns.Length; x++)
		{
			var here = x < _columns.Length ? _columns[x] : [];
			foreach (var (part, from) in open.Where(one => !here.Contains(one.Key)).ToList())
			{
				made.AddRange([from, x - from, part.From, part.To, part.Near, part.Far]);
				open.Remove(part);
			}

			foreach (var part in here) open.TryAdd(part, x);
		}

		return made;
	}

	/// <summary>The picture of its two ends, from its front on the left to its back on the right: more of the walls that the picture shows.</summary>
	/// <param name="shade">Takes a pixel and gives the darker pixel used in shadow.</param>
	public TileSet.Art Side(Func<int, int> shade) => Painted(Deep, (back, up) =>
	{
		if (_face is not null) return _face.Along(back, up);
		int[] columns = [.. Enumerable.Range(0, _columns.Length).Where(x => _heights[x][Math.Min(back, Deep)] > up)];
		if (columns.Length == 0) columns = [.. Enumerable.Range(0, _columns.Length).Where(x => _heights[x].Max() > up)];
		return columns.Length == 0 ? null : (columns[Math.Min(columns.Length - 1, Outline + back % Math.Max(1, columns.Length - 2 * Outline))], up, this);
	}, shade);

	/// <summary>The picture of its back, in the columns of the front.</summary>
	/// <param name="shade">Takes a pixel and gives the darker pixel used in shadow.</param>
	public TileSet.Art Rear(Func<int, int> shade) => Painted(_columns.Length, (x, up) => _columns[x].Count == 0 ? null : _face is not null && !_columns[x].Any(part => part.Wall) ? _face.Along(x, up) : (x, up, this), shade);

	/// <summary>The point of a wall that runs on past this picture of it, at a distance along it and a height; null in its archway.</summary>
	private (int Column, int Up, TileSolid Of)? Along(int along, int up) =>
		_columns[along % _columns.Length] is [var low, ..] && (low.From - low.Near is var foot && (foot <= Ground || foot <= up)) ? (along % _columns.Length, up, this) : null;

	/// <summary>A picture as high as the solid in every frame, whose pixels are those of the wall at a column and a height.</summary>
	private TileSet.Art Painted(int width, Func<int, int, (int Column, int Up, TileSolid Of)?> from, Func<int, int> shade)
	{
		var frames = _cover.Spec.Frames;
		var art = new TileSet.Art(width, Tall * frames, new int[width * Tall * frames]);
		for (var up = 0; up < Tall; up++)
			for (var x = 0; x < width; x++)
			{
				if (from(x, up) is not { } point || Row(point.Of._columns[point.Column], point.Up) is not { } row) continue;
				for (var frame = 0; frame < frames; frame++)
					art.Pixels[(frame * Tall + Tall - 1 - up) * width + x] = shade(point.Of.Pixel(point.Column, row, frame));
			}

		return art;
	}

	private int Pixel(int column, int row, int frame) => _cover.Picture.At(_left + column, (frame % _cover.Spec.Frames + 1) * _cover.Height - 1 - row);

	/// <summary>The row whose pixel a wall has at a height: that of the wall there, or of the nearest wall repeated, or without any wall that of the nearest surface.</summary>
	private static int? Row(List<Part> column, int up)
	{
		if (column.Count == 0) return null;
		var walls = column.Where(part => part.Wall).ToList();
		if (walls.Count == 0) return column.Select(part => Math.Clamp(up + part.Near, part.From, part.To - 1)).MinBy(row => Math.Abs(row - up));
		var wall = walls.MinBy(part => Math.Max(Math.Max(part.From - part.Near - up, up - (part.To - part.Far - 1)), 0));
		var (low, high) = (wall.From - wall.Near, wall.To - wall.Far);
		// What is over a wall is like its upper part, for its foot often has stones or grass at it.
		if (up >= high && high - low > 2 * Outline)
		{
			var span = Math.Max(1, (high - low - Outline) * 2 / 3);
			up = high - Outline - span + (up - high) % span;
		}

		return Math.Clamp(Math.Clamp(up, low, Math.Max(low, high - 1)) + wall.Near, wall.From, wall.To - 1);
	}

	/// <summary>How high a column is at each distance behind the front; what it hides is as high as the next thing it shows.</summary>
	private int[] Heights(List<Part> column)
	{
		var heights = new int[Deep + 1];
		foreach (var part in column)
			for (var back = part.Near; back <= part.Far; back++)
				heights[back] = Math.Max(heights[back], part.Far == part.Near ? part.To - part.Far
					: (int)Math.Round(part.From - part.Near + (double)(part.To - part.From - part.Far + part.Near) * (back - part.Near) / (part.Far - part.Near)));
		if (column.Count == 0) return heights;
		var next = 0;
		for (var back = column.Max(part => part.Far); back >= column.Min(part => part.Near); back--)
			if (heights[back] == 0) heights[back] = next;
			else next = heights[back];
		return heights;
	}

	/// <summary>The surfaces of a column, from its lowest row up.</summary>
	private List<Part> Column(int x)
	{
		var parts = new List<Part>();
		var tall = _cover.Height;
		int Far(int row) => row < tall ? _cover.Back!.At(_left + x, tall - 1 - row) - 1 : -1;
		for (var row = 0; row < tall;)
		{
			if (Far(row) < 0)
			{
				row++;
				continue;
			}

			var (from, near, least, most) = (row, Far(row), double.NegativeInfinity, double.PositiveInfinity);
			for (; Far(row + 1) >= 0 && Math.Abs(Far(row + 1) - Far(row)) <= Step; row++)
			{
				var (rows, further) = (row + 1 - from, Far(row + 1) - near);
				var (low, high) = (Math.Max(least, (further - Slack) / rows), Math.Min(most, (further + Slack) / rows));
				// A wall ends where a flat roof begins, which goes further back with every row.
				if (low > high || rows >= LeastWall && Far(row) == near && Far(row + 1) != near && Far(row + 2) > Far(row + 1)) break;
				(least, most) = (low, high);
			}

			var slope = row == from || least <= 0 && most >= 0 ? 0 : Math.Clamp((double)(Far(row) - near) / (row - from), least, most);
			row++;
			parts.Add(new(from, row, near, Math.Max(0, (int)Math.Round(near + slope * (row - from)))));
		}

		// The outline over a roof is on that roof, whatever is behind it.
		if (parts.Count > 1 && parts[^1] is var edge && edge.To - edge.From == 1 && parts[^2] is { Wall: false } under && edge.From == under.To && edge.Near > under.Far + 1) parts[^1] = edge with { Near = under.Far, Far = under.Far };

		// The lowest edge of a flat roof is on the wall under it, not one pixel behind it.
		for (var at = 1; at < parts.Count; at++)
			if (parts[at - 1] is { Wall: true } wall && wall.Near == wall.Far && parts[at] is var roof && roof.Near == wall.Far + 1 && roof.To - roof.From == roof.Far - roof.Near)
				parts[at] = roof with { Near = roof.Near - 1, Far = roof.Far - 1 };
		return parts;
	}
}
