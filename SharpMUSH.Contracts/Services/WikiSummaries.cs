using System.Net;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Services;

/// <summary>The line about a page that a category's listing shows beside its title.</summary>
public static partial class WikiSummaries
{
	/// <summary>The longest line, in characters, before the "…" that says it was cut.</summary>
	public const int MaxLength = 160;

	[GeneratedRegex(@"<(?<tag>p|li)\b[^>]*>(?<text>.*?)</\k<tag>>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
	private static partial Regex Opening();

	[GeneratedRegex(@"<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
	private static partial Regex Tag();

	[GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
	private static partial Regex Whitespace();

	/// <summary>
	/// The first paragraph or list item with text in it in a page's rendered HTML, as plain text on one line, cut at a word; null when it
	/// has none.
	/// </summary>
	public static string? Of(string? html)
	{
		if (string.IsNullOrWhiteSpace(html)) return null;
		foreach (Match opening in Opening().Matches(html))
		{
			var text = Whitespace().Replace(WebUtility.HtmlDecode(Tag().Replace(opening.Groups["text"].Value, string.Empty)), " ").Trim();
			if (text.Length > 0) return Cut(text);
		}

		return null;
	}

	private static string Cut(string text)
	{
		if (text.Length <= MaxLength) return text;
		var space = text.LastIndexOf(' ', MaxLength);
		var end = space > 0 ? space : char.IsHighSurrogate(text[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
		return text[..end].TrimEnd(' ', ',', ';', ':', '.') + "…";
	}
}
