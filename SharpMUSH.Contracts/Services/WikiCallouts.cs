using Markdig.Extensions.CustomContainers;
using Markdig.Syntax;

namespace SharpMUSH.Library.Services;

/// <summary>The kinds of callout box a page can draw with <c>:::kind[Title]</c>.</summary>
public enum WikiCalloutKind
{
	Note,
	Tip,
	Important,
	Warning,
	Danger,
	Secret,
}

/// <summary>
/// A <c>:::</c> block's fence line read as <c>name[Title] rest</c>: the name, the title in square brackets right
/// after it (null when there is none), and whatever follows.
/// </summary>
public sealed record WikiFence(string Name, string? Title, string Rest)
{
	/// <summary>
	/// <paramref name="container"/>'s fence line. Markdig splits the line at its first space into Info and
	/// Arguments, so <c>:::note[Bridge out]</c> arrives as <c>note[Bridge</c> and <c>out]</c>; the two are read
	/// back as one line.
	/// </summary>
	public static WikiFence Of(CustomContainer container) => Parse($"{container.Info} {container.Arguments}");

	/// <summary><paramref name="line"/> read as <c>name[Title] rest</c>.</summary>
	public static WikiFence Parse(string line)
	{
		var text = line.Trim();
		var nameEnd = 0;
		while (nameEnd < text.Length && (char.IsAsciiLetterOrDigit(text[nameEnd]) || text[nameEnd] is '-' or '_'))
			nameEnd++;
		var name = text[..nameEnd];
		var rest = text[nameEnd..];

		if (rest.StartsWith('[') && TitleEnd(rest) is var close and > 0)
		{
			return new WikiFence(name, rest[1..close].Trim(), rest[(close + 1)..].Trim());
		}

		return new WikiFence(name, null, rest.Trim());
	}

	/// <summary>The index of the <c>]</c> that closes the <c>[</c> at the start of <paramref name="text"/>, or -1.</summary>
	private static int TitleEnd(string text)
	{
		var depth = 0;
		for (var i = 0; i < text.Length; i++)
		{
			switch (text[i])
			{
				case '\\':
					i++;
					break;
				case '[':
					depth++;
					break;
				case ']' when --depth == 0:
					return i;
			}
		}

		return -1;
	}
}

/// <summary>
/// The styled boxes a wiki page draws with <c>:::kind[Title]</c> (Docusaurus' form), and the <c>:::spoiler[Title]</c>
/// block a reader opens. The portal and <c>@wiki</c> read the same rules.
/// </summary>
/// <remarks>
/// Six kinds, two of them with a second name: <c>note</c> (also <c>info</c>), <c>tip</c>, <c>important</c>,
/// <c>warning</c> (also <c>caution</c>), <c>danger</c> and <c>secret</c>. A secret is a styled box like the others:
/// everyone who can read the page reads it. Blocks nest when the outer fence has more colons than the inner one.
/// </remarks>
public static class WikiCallouts
{
	/// <summary>The name of the block whose contents stay closed until the reader opens them.</summary>
	public const string SpoilerName = "spoiler";

	/// <summary>The callout kind <paramref name="name"/> names, or null when it names none.</summary>
	public static WikiCalloutKind? Kind(string name) => name.ToLowerInvariant() switch
	{
		"note" or "info" => WikiCalloutKind.Note,
		"tip" => WikiCalloutKind.Tip,
		"important" => WikiCalloutKind.Important,
		"warning" or "caution" => WikiCalloutKind.Warning,
		"danger" => WikiCalloutKind.Danger,
		"secret" => WikiCalloutKind.Secret,
		_ => null,
	};

	/// <summary>Whether <paramref name="name"/> is the spoiler block's.</summary>
	public static bool IsSpoiler(string name) => name.Equals(SpoilerName, StringComparison.OrdinalIgnoreCase);

	/// <summary>Whether <paramref name="container"/> is a spoiler block.</summary>
	public static bool IsSpoiler(CustomContainer container) => IsSpoiler(WikiFence.Of(container).Name);

	/// <summary>The lower-case name the kind is written with, as its CSS class uses it.</summary>
	public static string Name(WikiCalloutKind kind) => kind.ToString().ToLowerInvariant();

	/// <summary>The title a box shows when its fence gives none.</summary>
	public static string DefaultTitle(WikiCalloutKind kind) => kind.ToString();

	/// <summary>The title a spoiler shows when its fence gives none.</summary>
	public const string DefaultSpoilerTitle = "Spoiler";

	/// <summary>
	/// The spoiler blocks of <paramref name="document"/> in the order they appear, nested ones after the block
	/// holding them. <c>@wiki/spoiler &lt;page&gt;=&lt;n&gt;</c> numbers them from 1 in this order.
	/// </summary>
	public static IReadOnlyList<CustomContainer> Spoilers(MarkdownDocument document)
		=> document.Descendants<CustomContainer>().Where(IsSpoiler).ToList();
}
