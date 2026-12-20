using System.Text;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The rules a theme style choice's stylesheet keeps beyond any package stylesheet's: it may not use <c>!important</c>
/// or an at-rule that names something for the whole page, and the animations it declares are its own.
/// </summary>
public static class ThemeStyleChoiceCss
{
	/// <summary>
	/// Why a choice's stylesheet is refused: <see cref="PackageStyles.Check"/>'s errors, <c>!important</c>, and any
	/// at-rule but the conditional ones and <c>@keyframes</c> (which <see cref="OwnKeyframes"/> makes the choice's own).
	/// The portal loads every installed choice whether a theme picks it or not, so an <c>@property</c> or
	/// <c>@font-face</c> in one would change every theme.
	/// </summary>
	public static IReadOnlyList<string> Problems(string css)
	{
		var problems = PackageStyles.Check(css, global: true).Errors.ToList();
		if (problems.Count > 0)
		{
			return problems;
		}

		var scanned = Scan(css);
		if (scanned.Important)
		{
			problems.Add("!important is not allowed in a style choice: it would beat the portal's Reduce motion.");
		}

		problems.AddRange(scanned.AtRules
			.Where(rule => !PackageStyles.AllowedAtRules.Contains(rule) && rule is not ("keyframes" or "-webkit-keyframes"))
			.Distinct()
			.Select(rule => $"@{rule} is not allowed in a style choice: it applies to the whole page, not only to the themes that pick the choice."));
		problems.AddRange(scanned.UnnamedKeyframes
			.Distinct()
			.Select(name => $"@keyframes {name} is not allowed in a style choice: name it with a plain word, such as @keyframes glow, so it stays the choice's own."));
		problems.AddRange(scanned.Keyframes
			.Where(name => ReservedKeyframeNames.Contains(name))
			.Select(name => $"@keyframes {name} is not allowed in a style choice: '{name}' is also a word of the animation property, so name it another way."));
		problems.AddRange(scanned.UnnamedAnimations
			.Distinct()
			.Select(name => $"{name} is not allowed in an animation value of a style choice: name the animation with a plain word, as its @keyframes is named."));
		return problems;
	}

	/// <summary>
	/// <paramref name="css"/> with every <c>@keyframes</c> it declares renamed to start with <paramref name="prefix"/>,
	/// and every use of those names in an animation's value (<c>animation</c>, <c>animation-name</c> or a custom
	/// property such as <c>--select-mark-motion</c>) renamed to match; the same word as a property name, a selector or a
	/// unit is left alone. Keyframe names are global even inside <c>@scope</c>, so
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

	/// <summary>
	/// Words an <c>animation</c> value reads as something other than a name (timing, direction, fill, play state and
	/// the CSS-wide keywords), so a keyframes rule named one could not be renamed safely everywhere it appears.
	/// </summary>
	private static readonly HashSet<string> ReservedKeyframeNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"none", "auto", "default", "initial", "inherit", "unset", "revert", "revert-layer",
		"ease", "ease-in", "ease-out", "ease-in-out", "linear", "step-start", "step-end",
		"infinite", "normal", "reverse", "alternate", "alternate-reverse",
		"forwards", "backwards", "both", "running", "paused",
	};

	/// <summary>
	/// The prefix <see cref="OwnKeyframes"/> gives a choice's animations: its setting, package and name, apart by <c>_</c>,
	/// which none of them may hold, so no two choices share one.
	/// </summary>
	public static string PrefixFor(string setting, string package, string name) => $"choice-{setting}_{package}_{name}--";

	private sealed record Scanned(bool Important, IReadOnlyList<string> AtRules, IReadOnlySet<string> Keyframes, IReadOnlyList<string> UnnamedKeyframes, IReadOnlyList<string> UnnamedAnimations, IReadOnlyList<(int Start, int Length)> Idents);

	/// <summary>
	/// Reads the sheet as a browser tokenizes it, far enough to find its at-rules, the names its <c>@keyframes</c> rules
	/// declare, any <c>!important</c>, quoted or escaped names in an animation value (in a custom property only those naming one of its own <c>@keyframes</c>), and the plain identifiers that could name an animation: those in the value of
	/// <c>animation</c>, <c>animation-name</c> or a custom property (outside comments, strings, <c>url()</c>, <c>#</c>
	/// hashes, a number's unit and a function's name, such as <c>steps(</c>). An identifier with an escape in it is skipped, so it is never renamed.
	/// </summary>
	private static Scanned Scan(string css)
	{
		var important = false;
		var keyframes = new HashSet<string>(StringComparer.Ordinal);
		var idents = new List<(int, int)>();
		var pending = new List<(int, int)>();
		var atRules = new List<string>();
		var unnamedKeyframes = new List<string>();
		var unnamedAnimations = new List<(string Raw, string? Name)>();
		var pendingUnnamed = new List<(string Raw, string? Name)>();
		var afterKeyframes = false;
		string? lastIdent = null;
		var animationValue = false;
		var animationProperty = false;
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
				var stringStart = i;
				i = SkipString(css, i);
				if (afterKeyframes)
				{
					unnamedKeyframes.Add(css[stringStart..i]);
				}
				else if (animationValue)
				{
					// Null: animation and animation-name refuse every quoted name; a custom property only one naming its own @keyframes.
					pendingUnnamed.Add((css[stringStart..i], animationProperty ? null : Unescape(css[(stringStart + 1)..Math.Max(stringStart + 1, i - 1)])));
				}

				afterKeyframes = false;
				lastIdent = null;
				continue;
			}

			if (c == '@')
			{
				i++;
				var (start, length, _) = ReadIdent(css, ref i);
				var name = Unescape(css.Substring(start, length)).ToLowerInvariant();
				atRules.Add(name);
				afterKeyframes = name.EndsWith("keyframes", StringComparison.Ordinal);
				lastIdent = null;
				continue;
			}

			if (c == '#')
			{
				i++;
				ReadIdent(css, ref i);
				lastIdent = null;
				continue;
			}

			if (c == '!')
			{
				i = SkipSpaceAndComments(css, i + 1);
				var (start, length, _) = ReadIdent(css, ref i);
				important |= string.Equals(Unescape(css.Substring(start, length)), "important", StringComparison.OrdinalIgnoreCase);
				lastIdent = null;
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

				var unit = start > 0 && (char.IsAsciiDigit(css[start - 1]) || css[start - 1] == '.');
				var function = At(css, i) == '(';
				if (escaped && afterKeyframes)
				{
					unnamedKeyframes.Add(css.Substring(start, length));
				}
				else if (escaped && animationValue && !function)
				{
					pendingUnnamed.Add((css.Substring(start, length), animationProperty ? null : Unescape(css.Substring(start, length))));
				}

				if (!escaped && !unit && (afterKeyframes || (animationValue && !function)))
				{
					if (afterKeyframes)
					{
						idents.Add((start, length));
						keyframes.Add(css.Substring(start, length));
					}
					else
					{
						pending.Add((start, length));
					}
				}

				lastIdent = escaped ? Unescape(css.Substring(start, length)) : css.Substring(start, length);
				afterKeyframes = false;
				continue;
			}

			if (c == ':' && !animationValue && lastIdent is { } property)
			{
				animationProperty = property.Equals("animation", StringComparison.OrdinalIgnoreCase)
					|| property.Equals("animation-name", StringComparison.OrdinalIgnoreCase);
				animationValue = animationProperty || property.StartsWith("--", StringComparison.Ordinal);
			}
			else if (c is ';' or '{' or '}')
			{
				// A declaration ends at ';' or '}'; a '{' shows the "property:" was a selector such as .animation:empty.
				if (c != '{')
				{
					idents.AddRange(pending);
					unnamedAnimations.AddRange(pendingUnnamed);
				}

				pending.Clear();
				pendingUnnamed.Clear();
				animationValue = false;
				animationProperty = false;
			}

			if (!char.IsWhiteSpace(c))
			{
				afterKeyframes = false;
				lastIdent = null;
			}

			i++;
		}

		idents.AddRange(pending);
		unnamedAnimations.AddRange(pendingUnnamed);
		idents.Sort();
		var refused = unnamedAnimations
			.Where(reference => reference.Name is not { } name || keyframes.Contains(name))
			.Select(reference => reference.Raw)
			.ToList();
		return new Scanned(important, atRules, keyframes, unnamedKeyframes, refused, idents);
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
