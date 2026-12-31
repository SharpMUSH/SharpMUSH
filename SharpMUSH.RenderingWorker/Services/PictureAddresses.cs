namespace SharpMUSH.RenderingWorker.Services;

/// <summary>
/// The pictures of a client that draws none, written as their addresses. A description is for a screen reader;
/// anyone else gets the address, which they can open and which many clients preview as a picture of their own.
/// </summary>
public static class PictureAddresses
{
	/// <summary>One line of a picture's description, and the markup on it apart from the picture.</summary>
	private readonly record struct Piece(int Start, int End, ImageMarkup Image, string Address, IMarkup[] Markups);

	private readonly record struct Edit(int Start, int End, MarkupText Shown);

	/// <summary>
	/// <paramref name="text"/> with each picture's description (an inline picture's text, or the description a
	/// figure without art is drawn as) replaced by its address: as it is when absolute, else the game's own at
	/// <paramref name="website"/> (<see cref="ClientFetchedPictures.Resolve"/>). A description wrapped over several
	/// lines is one picture and one address, and the lines that held only the rest of it are left out. A figure's
	/// art is kept, and so is a description whose address the client could not open.
	/// </summary>
	public static MarkupText Shown(MarkupText text, string? website)
	{
		if (text.Runs.IsDefaultOrEmpty) return text;
		var pieces = Pieces(text, website);
		if (pieces.Count == 0) return text;

		var edits = new List<Edit>();
		var rest = new List<Piece>();
		for (var i = 0; i < pieces.Count; i++)
		{
			Piece? next = i + 1 < pieces.Count ? pieces[i + 1] : null;
			if (Continues(text.Text, i == 0 ? null : pieces[i - 1], pieces[i])) rest.Add(pieces[i]);
			else edits.Add(Addressed(text.Text, pieces[i], next?.Start ?? text.Length, wrapped: next is { } line && Continues(text.Text, pieces[i], line)));
		}
		foreach (var line in rest.GroupBy(piece => text.Text.LastIndexOf('\n', piece.Start)))
			edits.AddRange(WithoutRest(text.Text, line.Key, [.. line], pieces));

		foreach (var edit in edits.OrderByDescending(edit => edit.Start))
			text = text.Replace(edit.Start, edit.End - edit.Start, edit.Shown);
		return text;
	}

	private static List<Piece> Pieces(MarkupText text, string? website)
	{
		var pieces = new List<Piece>();
		foreach (var run in text.Runs)
		{
			if (Described(run) is not { } image || ClientFetchedPictures.Resolve(image.Source, website) is not { } address) continue;
			foreach (var (start, end) in Lines(text.Text, run.Start, run.End))
			{
				if (pieces is [.., var last] && last.End == start && Equals(last.Image, image))
					pieces[^1] = last with { End = end };
				else
					pieces.Add(new Piece(start, end, image, address, [.. run.Markups.Where(markup => markup is not ImageMarkup)]));
			}
		}
		return pieces;
	}

	/// <summary>The parts of <paramref name="text"/> between two places, one for each line that has text there.</summary>
	private static IEnumerable<(int Start, int End)> Lines(string text, int start, int end)
	{
		while (start < end)
		{
			var lineBreak = text.IndexOf('\n', start, end - start);
			var lineEnd = lineBreak < 0 ? end : lineBreak;
			if (lineEnd > start) yield return (start, lineEnd);
			start = lineEnd + 1;
		}
	}

	/// <summary>The picture whose description <paramref name="run"/> holds, or null.</summary>
	private static ImageMarkup? Described(Run run) =>
		run.Markups.OfType<ImageMarkup>().FirstOrDefault(image => image is { Source.Length: > 0, Row: null or { IsDescription: true } });

	/// <summary>
	/// Whether <paramref name="piece"/> goes on with the description that <paramref name="before"/> began. A figure
	/// numbers its rows; an inline picture was wrapped when only a line break, blanks and a box's sides are between the two.
	/// </summary>
	private static bool Continues(string text, Piece? before, Piece piece)
	{
		if (piece.Image.Row is { } row) return row.Row > 0;
		if (before is not { } last || !Equals(last.Image, piece.Image)) return false;
		var gap = text.AsSpan(last.End, piece.Start - last.End);
		return gap.Count('\n') == 1 && OnlySides(gap);
	}

	/// <summary>
	/// The address in place of the first line of a description. In a column it takes the room of the blanks after the
	/// description too, so that what follows on the line, such as a box's side, stays where it was if there is room.
	/// </summary>
	private static Edit Addressed(string text, Piece piece, int limit, bool wrapped)
	{
		var end = piece.End;
		while (end < limit && text[end] == ' ') end++;
		var endsLine = end == text.Length || text[end] is '\r' or '\n';
		var inColumn = !endsLine && (wrapped || piece.Image.Row is not null || end - piece.End > 1);

		var shown = piece.Address;
		end = inColumn ? Math.Clamp(piece.Start + shown.Length, piece.End, Math.Max(piece.End, end - 1)) : piece.End;
		if (inColumn) shown = shown.PadRight(end - piece.Start);
		return new Edit(piece.Start, end, piece.Markups.Length == 0 ? MarkupText.Plain(shown) : MarkupText.Wrap(MarkupSet.Of(piece.Markups), shown));
	}

	/// <summary>
	/// Leaves out the line after <paramref name="lineBreak"/>, which holds later parts of descriptions, or only those
	/// parts, the <paramref name="rest"/>, when the line has something else on it, such as another picture's address.
	/// </summary>
	private static IEnumerable<Edit> WithoutRest(string text, int lineBreak, Piece[] rest, List<Piece> pieces)
	{
		var end = text.IndexOf('\n', lineBreak + 1);
		if (end < 0) end = text.Length;
		var others = text[(lineBreak + 1)..end].ToCharArray();
		foreach (var piece in rest) Array.Fill(others, ' ', piece.Start - lineBreak - 1, piece.End - piece.Start);
		var alone = pieces.Count(piece => piece.Start > lineBreak && piece.Start < end) == rest.Length;

		return alone && OnlySides(others)
			? [new Edit(Math.Max(lineBreak, 0), end, MarkupText.Empty)]
			: rest.Select(piece => new Edit(piece.Start, piece.End, MarkupText.Plain(new string(' ', piece.End - piece.Start))));
	}

	/// <summary>
	/// Whether <paramref name="text"/> is only blanks and the sides of boxes: a bar, or a box-drawing or block
	/// character, that stands by itself. Several in a row are art.
	/// </summary>
	private static bool OnlySides(ReadOnlySpan<char> text)
	{
		var afterSide = false;
		foreach (var character in text)
		{
			var blank = char.IsWhiteSpace(character);
			if (!blank && (afterSide || character is not ('|' or (>= '\u2500' and <= '\u259F')))) return false;
			afterSide = !blank;
		}
		return true;
	}
}
