using System.Net;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Client.Models;

public partial class TerminalLine
{
	/// <summary>
	/// Creates a line whose HTML rendering is the HTML-encoded plain text (for system/local/plain
	/// server lines that carry no markup).
	/// </summary>
	public TerminalLine(DateTime timestamp, string text, TerminalLineSource source)
		: this(timestamp, text, WebUtility.HtmlEncode(text), source)
	{
	}

	/// <summary>
	/// Creates a line with an explicit, already-safe HTML rendering (used for markup server lines
	/// rendered from an <c>MString</c> via the MarkupString HTML renderer).
	/// </summary>
	public TerminalLine(DateTime timestamp, string text, string html, TerminalLineSource source)
	{
		Timestamp = timestamp;
		Text = text;
		Html = TerminalTiles.Mark(html);
		Heavy = IsHeavy(html);
		Source = source;
	}

	public DateTime Timestamp { get; }

	/// <summary>The plain (unstyled) text of the line — used for correlation, copy, and accessibility.</summary>
	public string Text { get; }

	/// <summary>Safe HTML for display. Always HTML-encoded or produced by a trusted markup renderer,
	/// with a map's tiles marked (<see cref="TerminalTiles"/>).</summary>
	public string Html { get; }

	public TerminalLineSource Source { get; }

	/// <summary>
	/// The line is drawn with so many elements (a map of picture tiles, or of coloured characters) that a terminal
	/// empties it while it is far from the view. Never a line that would lose something by being drawn again: one that
	/// acts when it is drawn, or holds what the reader set (a form, a tab, a sorted table).
	/// </summary>
	public bool Heavy { get; }

	/// <summary>The elements a line has to hold to be heavy: a map of ten tiles by ten.</summary>
	public const int HeavyElements = 100;

	private static bool IsHeavy(string html) =>
		html.Length > HeavyElements * 3
		&& OpeningTag().Count(html) >= HeavyElements
		&& !ReaderState().IsMatch(html)
		&& !TerminalScrollback.ActsWhenRendered(html);

	[System.Text.RegularExpressions.GeneratedRegex("<[a-z]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
	private static partial System.Text.RegularExpressions.Regex OpeningTag();

	// A picture that floats (data-align left or right) stands beside the lines after it, so its own line's height is not
	// all it takes up.
	[System.Text.RegularExpressions.GeneratedRegex("<(?:input|form|select|textarea|details)\\b|\\bms-sortable\\b|\\bdata-align=\"(?:left|right)\"",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
	private static partial System.Text.RegularExpressions.Regex ReaderState();

	/// <summary>
	/// The line is a channel line or a page, as the engine marked it, which Play
	/// can keep out of its main output.
	/// </summary>
	public TerminalLineComm Comm { get; init; }

	/// <summary>
	/// The number of the frame the line came in, as the server counts a session's frames; 0 for a line that
	/// came in no numbered frame (the portal's own lines, a screen restored after a reload).
	/// </summary>
	public long Seq { get; init; }

	/// <summary>
	/// Another tab showing the same character sounds, notifies and keeps the saved log for this line, so this tab only
	/// shows it (and marks its own tab).
	/// </summary>
	public bool HeardElsewhere { get; init; }

	/// <summary>How the player's highlight rules (<see cref="HighlightRule"/>) made the whole line look.</summary>
	public HighlightLook Highlight { get; set; } = HighlightLook.None;

	/// <summary>The line's HTML with the parts the rules marked or rewrote, or none when they left its text as sent.</summary>
	public string? MarkedHtml { get; set; }

	/// <summary>The HTML to show: <see cref="MarkedHtml"/> when the rules marked the line, else <see cref="Html"/>.</summary>
	public string ShownHtml => MarkedHtml ?? Html;

	/// <summary>A highlight rule hides the line.</summary>
	public bool Hidden { get; set; }
}

/// <summary>What kind of conversation a server line belongs to.</summary>
public enum TerminalLineComm
{
	None,
	Channel,
	Page
}

public enum TerminalLineSource
{
	Server,
	Client,
	System
}
