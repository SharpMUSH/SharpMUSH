using System.Text.RegularExpressions;

namespace SharpMUSH.Client.Models;

/// <summary>
/// Marks the pictures of a line that stand side by side, linked or not, as a map's tiles (<c>ms-tile</c>), which
/// shell.css sets so the rows of a map meet.
/// </summary>
/// <remarks>
/// Marked once, when the line arrives, rather than found by a sibling <c>:has()</c> in the stylesheet: with one of
/// those, each new line makes the browser style every tile near it again, twenty thousand of them for fifty maps.
/// </remarks>
public static partial class TerminalTiles
{
	/// <summary>The HTML with each of its tiles marked. HTML marked already is returned as it is.</summary>
	public static string Mark(string html) =>
		html.Contains("ms-image", StringComparison.Ordinal)
			? Run().Replace(html, run => PictureClass().Replace(run.Value, "$0 ms-tile"))
			: html;

	// A tag's inside: anything up to its >, stepping over quoted values, which may hold one.
	private const string Inside = """(?>[^>"]+|"[^"]*")*""";

	private const string Picture = $"""<img\b(?>[^>"c]+|"[^"]*"|c(?!lass="ms-image[\s"]))*class="ms-image(?=[\s"])[^"]*"{Inside}>""";

	private const string Tile = $"(?:<a\\b{Inside}>\\s*(?:{Picture}\\s*)+</a>|{Picture})";

	// Two or more with nothing but spaces and line ends between them: pictures in a sentence are not tiles.
	[GeneratedRegex($"{Tile}(?:\\s*{Tile})+")]
	private static partial Regex Run();

	[GeneratedRegex("""(?<=\s)class="ms-image(?=[\s"])(?! ms-tile[\s"])""")]
	private static partial Regex PictureClass();
}
