using System.Text;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The rules a theme style choice's stylesheet keeps beyond any package stylesheet's: it may not use <c>!important</c>,
/// and the animations it declares are its own.
/// </summary>
public static class ThemeStyleChoiceCss
{
	/// <summary>Why a choice's stylesheet is refused: <see cref="PackageStyles.Check"/>'s errors, and <c>!important</c>.</summary>
	public static IReadOnlyList<string> Problems(string css)
	{
		var problems = PackageStyles.Check(css, global: true).Errors.ToList();
		if (problems.Count == 0 && Scan(css).Important)
		{
			problems.Add("!important is not allowed in a theme style choice: it would beat the portal's Reduce motion.");
		}

		return problems;
	}

	/// <summary>
	/// <paramref name="css"/> with every <c>@keyframes</c> it declares renamed to start with <paramref name="prefix"/>,
	/// and every use of those names in it renamed to match. Keyframe names are global even inside <c>@scope</c>, so
	/// without this two choices that both declare <c>@keyframes pulse</c> would play whichever came last, and a choice
	/// could replace one of the portal's own animations. Names the sheet uses but does not declare, such as the
	/// portal's <c>theme-rise</c>, are left as they are.
	/// </summary>
	public static string OwnKeyframes(string css, string prefix)
	{
		var scanned = Scan(css);
		var declared = scanned.Keyframes;
		if (declared.Count == 0)
		{
			return css;
		}

		var result = new StringBuilder(css.Length + declared.Count * prefix.Length * 2);
		var last = 0;
		foreach (var (start, length) in scanned.Idents)
		{
			if (declared.Contains(css.Substring(start, length)))
			{
				result.Append(css, last, start - last).Append(prefix);
				last = start;
			}
		}

		return result.Append(css, last, css.Length - last).ToString();
	}

	/// <summary>The prefix <see cref="OwnKeyframes"/> gives a choice's animations: its setting and name.</summary>
	public static string PrefixFor(string setting, string name) => $"choice-{setting}-{name}--";

	private sealed record Scanned(bool Important, IReadOnlySet<string> Keyframes, IReadOnlyList<(int Start, int Length)> Idents);

	/// <summary>
	/// Reads the sheet as a browser tokenizes it, far enough to find its plain identifiers (outside comments, strings,
	/// <c>url()</c> and <c>#</c> hashes), the names its <c>@keyframes</c> rules declare, and any <c>!important</c>.
	/// An identifier with an escape in it is skipped, so it is never renamed.
	/// </summary>
	private static Scanned Scan(string css)
	{
		var important = false;
		var keyframes = new HashSet<string>(StringComparer.Ordinal);
		var idents = new List<(int, int)>();
		var afterKeyframes = false;
		var i = 0;
		while (i < css.Length)
		{
			var c = css[i];
			if (c == '/' && At(css, i + 1) == '*')
			{
				var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
				i = end < 0 ? css.Length : end + 2;
				continue;
			}

			if (c is '"' or '\'')
			{
				i = SkipString(css, i);
				afterKeyframes = false;
				continue;
			}

			if (c == '@')
			{
				i++;
				var (start, length, _) = ReadIdent(css, ref i);
				var name = css.Substring(start, length);
				afterKeyframes = name.EndsWith("keyframes", StringComparison.OrdinalIgnoreCase);
				continue;
			}

			if (c == '#')
			{
				i++;
				ReadIdent(css, ref i);
				continue;
			}

			if (c == '!')
			{
				i = SkipSpaceAndComments(css, i + 1);
				var (start, length, _) = ReadIdent(css, ref i);
				important |= string.Equals(Unescape(css.Substring(start, length)), "important", StringComparison.OrdinalIgnoreCase);
				continue;
			}

			if (IsIdentStart(css, i))
			{
				var (start, length, escaped) = ReadIdent(css, ref i);
				if (At(css, i) == '(' && string.Equals(css.Substring(start, length), "url", StringComparison.OrdinalIgnoreCase))
				{
					i = SkipUrl(css, i + 1);
					continue;
				}

				if (!escaped)
				{
					idents.Add((start, length));
					if (afterKeyframes)
					{
						keyframes.Add(css.Substring(start, length));
					}
				}

				afterKeyframes = false;
				continue;
			}

			if (!char.IsWhiteSpace(c))
			{
				afterKeyframes = false;
			}

			i++;
		}

		return new Scanned(important, keyframes, idents);
	}

	private static (int Start, int Length, bool Escaped) ReadIdent(string css, ref int i)
	{
		var start = i;
		var escaped = false;
		while (i < css.Length)
		{
			var c = css[i];
			if (c == '\\' && i + 1 < css.Length && css[i + 1] != '\n')
			{
				escaped = true;
				i++;
				var digits = 0;
				while (digits < 6 && i < css.Length && char.IsAsciiHexDigit(css[i]))
				{
					digits++;
					i++;
				}

				if (digits == 0)
				{
					i++;
				}
				else if (i < css.Length && char.IsWhiteSpace(css[i]))
				{
					i++;
				}
			}
			else if (c is '-' or '_' || char.IsAsciiLetterOrDigit(c) || c >= 0x80)
			{
				i++;
			}
			else
			{
				break;
			}
		}

		return (start, i - start, escaped);
	}

	/// <summary>
	/// The position after an unquoted <c>url(</c>'s closing parenthesis, as a browser reads it, or <paramref name="i"/>
	/// itself when the address is quoted: then it is a string inside a plain function, read like any other.
	/// </summary>
	private static int SkipUrl(string css, int i)
	{
		var at = i;
		while (at < css.Length && char.IsWhiteSpace(css[at]))
		{
			at++;
		}

		if (At(css, at) is '"' or '\'')
		{
			return i;
		}

		while (at < css.Length && css[at] != ')')
		{
			at += css[at] == '\\' ? 2 : 1;
		}

		return Math.Min(css.Length, at + 1);
	}

	/// <summary>The first position at or after <paramref name="i"/> that is neither white space nor inside a comment.</summary>
	private static int SkipSpaceAndComments(string css, int i)
	{
		while (i < css.Length)
		{
			if (char.IsWhiteSpace(css[i]))
			{
				i++;
			}
			else if (css[i] == '/' && At(css, i + 1) == '*')
			{
				var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
				i = end < 0 ? css.Length : end + 2;
			}
			else
			{
				break;
			}
		}

		return i;
	}

	/// <summary>
	/// The identifier a browser reads from <paramref name="ident"/>: <c>\69</c> (up to six hex digits and one white
	/// space after them) is the character with that code, and a backslash before any other character is that character.
	/// </summary>
	private static string Unescape(string ident)
	{
		if (!ident.Contains('\\'))
		{
			return ident;
		}

		var result = new StringBuilder(ident.Length);
		var i = 0;
		while (i < ident.Length)
		{
			if (ident[i] != '\\' || i + 1 >= ident.Length)
			{
				result.Append(ident[i++]);
				continue;
			}

			i++;
			var digits = 0;
			while (digits < 6 && i + digits < ident.Length && char.IsAsciiHexDigit(ident[i + digits]))
			{
				digits++;
			}

			if (digits == 0)
			{
				result.Append(ident[i++]);
				continue;
			}

			var code = Convert.ToInt32(ident.Substring(i, digits), 16);
			result.Append(code is 0 or > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF ? "\uFFFD" : char.ConvertFromUtf32(code));
			i += digits;
			if (i < ident.Length && char.IsWhiteSpace(ident[i]))
			{
				i++;
			}
		}

		return result.ToString();
	}

	private static bool IsIdentStart(string css, int i)
		=> css[i] is '_' or '\\' || char.IsAsciiLetter(css[i]) || css[i] >= 0x80
			|| (css[i] == '-' && At(css, i + 1) is { } next && (next is '-' or '_' or '\\' || char.IsAsciiLetter(next) || next >= 0x80));

	private static int SkipString(string css, int i)
	{
		var quote = css[i++];
		while (i < css.Length && css[i] != quote && css[i] != '\n')
		{
			i += css[i] == '\\' ? 2 : 1;
		}

		return Math.Min(css.Length, i + 1);
	}

	private static char? At(string css, int i) => i < css.Length ? css[i] : null;
}
