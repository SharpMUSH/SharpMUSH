using System.Text;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Models.Portal;

/// <summary>
/// One choice a theme style package adds to a <see cref="ThemeStyles"/> setting (<c>kind: theme_style</c>, format
/// 1.32): a name the setting's menu offers beside its built-in choices, and the CSS that applies while a theme has it.
/// </summary>
/// <param name="Setting">The setting it is a choice of, one of <see cref="ThemeStyles.Extensible"/>, such as <c>motion</c>.</param>
/// <param name="Name">
/// The value a theme stores for it, a lower-case slug: the portal puts <c>data-&lt;setting&gt;="&lt;name&gt;"</c> on the page
/// for a theme with it, as for a built-in choice.
/// </param>
/// <param name="Label">What the theme editor's menu calls it.</param>
/// <param name="Package">The package that installed it.</param>
public sealed partial record ThemeStyleChoice(string Setting, string Name, string Label, string Package)
{
	/// <summary>The longest name a choice may have.</summary>
	public const int MaxNameLength = 40;

	/// <summary>The longest label a choice may have.</summary>
	public const int MaxLabelLength = 40;

	/// <summary>The longest description a choice may have.</summary>
	public const int MaxDescriptionLength = 200;

	/// <summary>One sentence on what the choice does, for the theme editor; null for none.</summary>
	public string? Description { get; init; }

	/// <summary>The title of the package that adds it, as staff know it; null where only its id is known.</summary>
	public string? PackageTitle { get; init; }

	/// <summary>
	/// The choice's stylesheet as the package wrote it, its pictures pointed at where the game serves them. It applies
	/// only inside <see cref="ScopedCss"/>, where <c>:scope</c> is the element that carries the choice.
	/// </summary>
	public string Css { get; init; } = string.Empty;

	/// <summary>The data attribute the choice is keyed on, without <c>data-</c>: its setting.</summary>
	public string Attribute => Setting;

	/// <summary>
	/// <see cref="Css"/> as the portal applies it: in the <c>themes</c> layer with the built-in choices' rules, and inside
	/// an <c>@scope</c> that starts at an element carrying this choice and stops at one inside it that carries another
	/// choice of the same setting, so a theme preview with its own choice inherits nothing from the page.
	/// </summary>
	public string ScopedCss
	{
		get
		{
			if (string.IsNullOrWhiteSpace(Css))
			{
				return string.Empty;
			}

			var own = $"[data-{Attribute}=\"{Name}\"]";
			return new StringBuilder("@layer themes{@scope (").Append(own).Append(") to ([data-").Append(Attribute).Append("]:not(")
				.Append(own).Append(")){\n").Append(Css).Append("\n}}\n").ToString();
		}
	}

	/// <summary>Whether <paramref name="name"/> can name a choice: lower-case letters, digits and hyphens, starting with a letter.</summary>
	public static bool IsName(string? name) => name is { Length: > 0 and <= MaxNameLength } && NameRegex().IsMatch(name);

	[GeneratedRegex("^[a-z][a-z0-9-]*$")]
	private static partial Regex NameRegex();
}

/// <summary>
/// The choices every <see cref="ThemeStyles"/> setting offers on one game: the built-in ones and those the game's
/// theme style packages add (<see cref="ThemeStyleChoice"/>). Built-in choices come first, in their own order, so a
/// setting's default (its first choice) never changes.
/// </summary>
public sealed class ThemeStyleCatalog
{
	/// <summary>The built-in choices alone: a game with no theme style package.</summary>
	public static ThemeStyleCatalog BuiltIn { get; } = new([]);

	/// <summary>
	/// A catalog that takes any well-formed name on an <see cref="ThemeStyles.Extensible"/> setting as a choice, for
	/// reading a theme package before the game's packages are known. The installer checks each name against the game's
	/// catalog afterwards.
	/// </summary>
	public static ThemeStyleCatalog AnyAdded { get; } = new([], anyAdded: true);

	private readonly Dictionary<(string Setting, string Name), ThemeStyleChoice> _added;
	private readonly bool _anyAdded;

	public ThemeStyleCatalog(IEnumerable<ThemeStyleChoice> added) : this(added, anyAdded: false)
	{
	}

	private ThemeStyleCatalog(IEnumerable<ThemeStyleChoice> added, bool anyAdded)
	{
		_anyAdded = anyAdded;
		_added = [];
		foreach (var choice in added)
		{
			if (ThemeStyles.Extensible.Contains(choice.Setting) && ThemeStyleChoice.IsName(choice.Name)
				&& !ThemeStyles.Choices[choice.Setting].Contains(choice.Name))
			{
				_added.TryAdd((choice.Setting, choice.Name), choice);
			}
		}

		Added = [.. _added.Values];
		Choices = ThemeStyles.Choices.ToDictionary(c => c.Key,
			c => (IReadOnlyList<string>)[.. c.Value, .. Added.Where(a => a.Setting == c.Key).Select(a => a.Name)], StringComparer.Ordinal);
	}

	/// <summary>The choices packages add, in the order they were installed.</summary>
	public IReadOnlyList<ThemeStyleChoice> Added { get; }

	/// <summary>Every setting and part with its choices: <see cref="ThemeStyles.Choices"/>, then what packages add.</summary>
	public IReadOnlyDictionary<string, IReadOnlyList<string>> Choices { get; }

	/// <summary>Whether <paramref name="value"/> is one of <paramref name="key"/>'s choices on this game.</summary>
	public bool IsValid(string key, string? value)
		=> ThemeStyles.IsValid(key, value)
			|| (value is not null && (_anyAdded ? ThemeStyles.Extensible.Contains(key) && ThemeStyleChoice.IsName(value) : _added.ContainsKey((key, value))));

	/// <summary>The package choice <paramref name="value"/> names on <paramref name="key"/>, or null for a built-in or unknown one.</summary>
	public ThemeStyleChoice? Find(string key, string? value)
		=> value is not null && _added.TryGetValue((key, value), out var choice) ? choice : null;

	/// <summary>Every package choice's <see cref="ThemeStyleChoice.ScopedCss"/>, for pages that preview other themes.</summary>
	public string Css => string.Concat(Added.Select(choice => choice.ScopedCss));

	/// <summary>The <see cref="ThemeStyleChoice.ScopedCss"/> of each package choice <paramref name="parts"/> uses.</summary>
	public string CssFor(IReadOnlyDictionary<string, string> parts)
		=> string.Concat(parts.Select(part => Find(part.Key, part.Value)).OfType<ThemeStyleChoice>().Select(choice => choice.ScopedCss));
}
