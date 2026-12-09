using System.Globalization;
using System.Text;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The checks a package's stylesheet (<c>styles:</c>, format 1.28) passes before the portal serves it, and the one
/// sheet the portal reads them all from (<see cref="Compose"/>).
/// <para>
/// The portal puts each package's CSS inside an <c>@scope</c> rule for that package's content. The checks refuse CSS
/// that would end that rule early: it is read the way a browser tokenizes CSS (comments, strings, escapes), so a brace
/// inside a string or written as an escape is not counted as one, and a string may not run past its line (a browser
/// ends it there, and the braces after it would count). What reaches past the package's own content without breaking
/// the rule is a warning on the review: an at-rule other than the conditional ones (<c>@keyframes</c>,
/// <c>@font-face</c> and <c>@property</c> name things for the whole page, <c>@layer</c> reorders the cascade), a
/// function that loads something (<c>url()</c> and the image functions) and <c>!important</c>, which beats the
/// portal's own rules and the game's theme whatever their selectors.
/// </para>
/// </summary>
/// <summary>What <see cref="PackageStyles.Check"/> found: errors stop an install, warnings are for the admin.</summary>
public sealed record PackageStyleCheck(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

public static class PackageStyles
{
	/// <summary>The most CSS one package may ship, in characters, across all its stylesheets.</summary>
	public const int MaxLength = 32 * 1024;

	/// <summary>The most stylesheets one package may list.</summary>
	public const int MaxFiles = 8;

	/// <summary>The review's warning for every <c>global_styles:</c> sheet.</summary>
	public const string GlobalWarning =
		"This sheet applies to the whole portal, not only the package's own content: it can restyle any page, other packages' content and the game's theme.";

	/// <summary>The at-rules a package stylesheet may use: the conditional ones, which stay inside its scope.</summary>
	public static readonly IReadOnlySet<string> AllowedAtRules = new HashSet<string>(StringComparer.Ordinal)
	{
		"media", "supports", "container", "starting-style"
	};

	/// <summary>The functions that load something, or could: none may appear.</summary>
	private static readonly IReadOnlySet<string> LoadingFunctions = new HashSet<string>(StringComparer.Ordinal)
	{
		"url", "src", "image", "image-set", "-webkit-image-set", "cross-fade", "-webkit-cross-fade", "element", "-moz-element",
		"expression", "attr"
	};

	/// <summary>Properties older browsers ran code through.</summary>
	private static readonly IReadOnlySet<string> ScriptProperties = new HashSet<string>(StringComparer.Ordinal)
	{
		"behavior", "-moz-binding"
	};

	/// <summary>
	/// What is wrong with <paramref name="css"/> as one of a package's stylesheets. An error stops the install: the sheet
	/// is too long, or its brackets, comments, strings or escapes would end the package's <c>@scope</c> early and put the
	/// rest on the whole portal. A warning is shown on the review and the admin decides: a rule that reaches past the
	/// package (a global at-rule, <c>!important</c>, a loading function).
	/// </summary>
	/// <param name="css">The sheet's text.</param>
	/// <param name="global">
	/// True for a <c>global_styles:</c> sheet, which is not put in a scope: an at-rule is no warning there, since the
	/// whole sheet already reaches the whole portal (<see cref="GlobalWarning"/> says so once).
	/// </param>
	public static PackageStyleCheck Check(string css, bool global = false)
	{
		var problems = new List<string>();
		var warnings = new List<string>();
		if (css.Length > MaxLength)
		{
			problems.Add($"A package's stylesheets are at most {MaxLength} characters in all; this is {css.Length}.");
			return Done();
		}

		// The closer each open block is waiting for: an unfinished ( or [ would swallow the next package's scope.
		var open = new Stack<char>();
		var i = 0;
		while (i < css.Length)
		{
			var c = css[i];
			if (c == '/' && At(css, i + 1) == '*')
			{
				var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
				if (end < 0)
				{
					problems.Add("A comment is not closed: every /* needs its */.");
					return Done();
				}

				i = end + 2;
			}
			else if (c is '"' or '\'')
			{
				if (SkipString(css, ref i) is { } problem)
				{
					problems.Add(problem);
					return Done();
				}
			}
			else if (c is '{' or '(' or '[')
			{
				open.Push(c switch { '{' => '}', '(' => ')', _ => ']' });
				i++;
			}
			else if (c is '}' or ')' or ']')
			{
				if (!open.TryPop(out var expected))
				{
					problems.Add($"Brackets do not balance: a {c} closes nothing.");
					return Done();
				}

				if (expected != c)
				{
					problems.Add($"Brackets do not balance: a {c} comes where a {expected} should.");
					return Done();
				}

				i++;
			}
			else if (c == '<')
			{
				warnings.Add("'<' outside a string is not CSS; a browser drops the rule it is in.");
				i++;
			}
			else if (c == '@')
			{
				i++;
				var name = ReadIdent(css, ref i);
				if (!global && !AllowedAtRules.Contains(name))
				{
					warnings.Add($"@{name} reaches past the package's own content; the scoped at-rules are {string.Join(", ", AllowedAtRules.Select(rule => "@" + rule))}.");
				}
			}
			else if (c == '!')
			{
				i++;
				SkipSpaceAndComments(css, ref i);
				if (ReadIdent(css, ref i) == "important")
				{
					warnings.Add("!important beats the portal's own rules and the game's theme whatever their selectors.");
				}
			}
			else if (c == '\\')
			{
				if (At(css, i + 1) is null or '\n' or '\r' or '\f')
				{
					problems.Add("A \\ outside a string must escape a character on the same line.");
					return Done();
				}

				Ident(css, ref i, warnings);
			}
			else if (IsIdentCharacter(c))
			{
				Ident(css, ref i, warnings);
			}
			else
			{
				i++;
			}
		}

		if (open.TryPeek(out var missing))
		{
			problems.Add($"Brackets do not balance: a {missing} is missing at the end.");
		}

		return Done();

		PackageStyleCheck Done()
			=> new(problems.Distinct(StringComparer.Ordinal).ToList(), warnings.Distinct(StringComparer.Ordinal).ToList());
	}

	/// <summary>
	/// The one sheet the portal reads: each package's CSS inside an <c>@scope</c> rule for its own content, stopping at
	/// any other package's content nested there, in <paramref name="ordered"/>'s order.
	/// <para>
	/// The rules are not put in a cascade layer. The portal's components carry their own scoped rules
	/// (<c>.card[b-…]</c>), which are not in a layer either, and a rule in any layer loses to those whatever its
	/// selector; unlayered, a package's rule competes with them on specificity and order, as a theme's stylesheet does.
	/// Since a scope stops at the next package's content, an element is only ever styled by the package whose content it
	/// is, so the order between packages decides nothing on a page; dependency order keeps the sheet the same from one
	/// request to the next.
	/// </para>
	/// </summary>
	/// <param name="ordered">Package ids, each before the packages that depend on it, with each one's checked CSS.</param>
	/// <param name="global">
	/// The same for <c>global_styles:</c>. These come first and are not put in a scope, so they apply to the whole
	/// portal; a package's scoped rules come after them, so with equal selectors its own content keeps its own look.
	/// </param>
	public static string Compose(IReadOnlyList<(string Package, string Css)> ordered,
		IReadOnlyList<(string Package, string Css)>? global = null)
	{
		global ??= [];
		if (ordered.Count == 0 && global.Count == 0)
		{
			return "/* No installed package ships a stylesheet. */\n";
		}

		var sheet = new StringBuilder();
		foreach (var (package, css) in global)
		{
			sheet.Append("/* ").Append(package).Append(" (global) */\n")
				.Append(css.TrimEnd())
				.Append('\n');
		}

		foreach (var (package, css) in ordered)
		{
			sheet.Append("/* ").Append(package).Append(" */\n")
				.Append("@scope ([data-package=\"").Append(package).Append("\"]) to (:scope [data-package]) {\n")
				.Append(css.TrimEnd())
				.Append("\n}\n");
		}

		return sheet.ToString();
	}

	/// <summary>
	/// The sheet for what is installed now: every package that ships a stylesheet, global ones first, ordered by the dependencies of all
	/// installed packages (a dependency first, then by id), so a package always follows the packages it builds on.
	/// </summary>
	public static async Task<string> ReadAsync(IPackageRegistryService registry)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var styled = installed.Where(package => !string.IsNullOrEmpty(package.Styles))
			.ToDictionary(package => package.Id, package => package.Styles!, StringComparer.OrdinalIgnoreCase);
		var global = installed.Where(package => !string.IsNullOrEmpty(package.GlobalStyles))
			.ToDictionary(package => package.Id, package => package.GlobalStyles!, StringComparer.OrdinalIgnoreCase);
		if (styled.Count == 0 && global.Count == 0)
		{
			return Compose([]);
		}

		var edges = (await registry.GetAllPackageDependenciesAsync())
			.ToLookup(edge => edge.PackageId, edge => edge.DependsOnId, StringComparer.OrdinalIgnoreCase);
		var order = PackageDependencyOrder.For(installed.Select(package => package.Id).Order(StringComparer.Ordinal),
			id => edges[id].Order(StringComparer.Ordinal));
		return Compose(order.Ordered.Where(styled.ContainsKey).Select(id => (id, styled[id])).ToList(),
			order.Ordered.Where(global.ContainsKey).Select(id => (id, global[id])).ToList());
	}

	/// <summary>Reads an identifier (and, after it, whether it opens a function) and warns of a loading function or a scripting property.</summary>
	private static void Ident(string css, ref int i, List<string> warnings)
	{
		var start = i;
		var name = ReadIdent(css, ref i);
		if (i == start)
		{
			i++;
			return;
		}

		if (At(css, i) == '(' && LoadingFunctions.Contains(name))
		{
			warnings.Add(name == "attr"
				? "attr() reads the page's attributes into the style."
				: $"{name}() makes each player's browser load something, which can tell another site who is looking.");
		}
		else if (ScriptProperties.Contains(name))
		{
			warnings.Add($"{name} ran code in old browsers; current ones ignore it.");
		}
	}

	/// <summary>Moves past the string at <paramref name="i"/>; why it is not a string a browser reads to its quote, or null.</summary>
	private static string? SkipString(string css, ref int i)
	{
		var quote = css[i++];
		while (i < css.Length)
		{
			var c = css[i];
			if (c == quote)
			{
				i++;
				return null;
			}

			if (c is '\n' or '\r' or '\f')
			{
				return "A string must end on the line it starts on (write a line break in it as \\A).";
			}

			// An escape, including an escaped line break, which continues the string.
			i += c == '\\' ? 2 : 1;
		}

		return "A string is not closed.";
	}

	/// <summary>Moves past white space and comments.</summary>
	private static void SkipSpaceAndComments(string css, ref int i)
	{
		while (i < css.Length)
		{
			if (char.IsWhiteSpace(css[i]))
			{
				i++;
			}
			else if (css[i] == '/' && At(css, i + 1) == '*' && css.IndexOf("*/", i + 2, StringComparison.Ordinal) is var end and >= 0)
			{
				i = end + 2;
			}
			else
			{
				return;
			}
		}
	}

	/// <summary>The identifier at <paramref name="i"/>, its escapes decoded and in lower case; empty when there is none.</summary>
	private static string ReadIdent(string css, ref int i)
	{
		var name = new StringBuilder();
		while (i < css.Length)
		{
			var c = css[i];
			if (IsIdentCharacter(c))
			{
				name.Append(char.ToLowerInvariant(c));
				i++;
			}
			else if (c == '\\' && At(css, i + 1) is { } next && next is not ('\n' or '\r' or '\f'))
			{
				i++;
				var hex = 0;
				while (hex < 6 && i + hex < css.Length && Uri.IsHexDigit(css[i + hex]))
				{
					hex++;
				}

				if (hex == 0)
				{
					name.Append(char.ToLowerInvariant(css[i]));
					i++;
					continue;
				}

				var code = int.Parse(css.AsSpan(i, hex), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
				i += hex;
				if (At(css, i) is ' ' or '\t' or '\n' or '\f')
				{
					i++;
				}
				else if (At(css, i) == '\r')
				{
					i += At(css, i + 1) == '\n' ? 2 : 1;
				}

				name.Append(code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF)
					? char.ConvertFromUtf32(code).ToLowerInvariant()
					: "�");
			}
			else
			{
				break;
			}
		}

		return name.ToString();
	}

	private static bool IsIdentCharacter(char c) => c is '-' or '_' || char.IsAsciiLetterOrDigit(c) || c >= 0x80;

	private static char? At(string css, int i) => i < css.Length ? css[i] : null;
}
