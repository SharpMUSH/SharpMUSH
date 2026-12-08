using System.Text;
using System.Text.RegularExpressions;
using Markdig.Extensions.CustomContainers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services;

/// <summary>
/// One <c>::: embed</c> block's fence line: the page (and heading) it shows, and how.
/// </summary>
/// <param name="Target">The page as a link names it, <c>Lore:Dragons</c> or <c>Lore:Dragons#habitat</c>.</param>
/// <param name="Quiet">A reader who may not see it gets nothing, not the notice.</param>
/// <param name="ShowHeading">The section's heading line is shown above its text.</param>
/// <param name="Level">The level the section's top heading is moved to, deeper headings with it; null keeps them.</param>
/// <param name="UntilAny">The section ends at the next heading of any level, not only of the same or a higher one.</param>
/// <param name="Arguments">The values the embedded page's <c>{{name}}</c> marks are given, as plain text.</param>
/// <param name="ShowSource">A line naming the page (and heading) it is from, linked to it, is shown above its text.</param>
public sealed record WikiEmbedSpec(string Target, bool Quiet, bool ShowHeading, int? Level, bool UntilAny,
	IReadOnlyDictionary<string, string> Arguments, bool ShowSource = false);

/// <summary>What one embed shows a reader, set on its block before the page is rendered.</summary>
public abstract record WikiEmbedAnswer
{
	private WikiEmbedAnswer()
	{
	}

	/// <summary>
	/// The embedded text, already in the block. <paramref name="Page"/> names the page for <c>@wiki</c>
	/// (<c>Lore:Dragons</c>), <paramref name="Title"/> is its title in the language shown, <paramref name="Section"/>
	/// the heading's text and <paramref name="Href"/> the portal address of the page or heading.
	/// <paramref name="ShowSource"/> draws the line naming them above the text (the embed's <c>source</c> option).
	/// </summary>
	public sealed record Shown(string Page, string Title, string? Section, string? SectionId, string Href,
		bool ShowSource = false) : WikiEmbedAnswer;

	/// <summary>The reader may not see it: the block holds the notice, or the author's own text in its place.</summary>
	public sealed record Hidden : WikiEmbedAnswer;

	/// <summary>The reader may not see it and the embed is <c>quiet</c>: nothing is shown.</summary>
	public sealed record Quiet : WikiEmbedAnswer;
}

/// <summary>
/// <c>::: embed Page#heading</c>: a page shows another page's body, or one heading's section of it, answered for each
/// reader when the page is shown. The page's stored HTML and text hold only the block's place
/// (<see cref="SlotClass"/>), never the embedded text.
/// </summary>
/// <remarks>
/// This class reads the fence and puts an answer into a parsed page; deciding the answer for a reader is the embed
/// service's (<c>IWikiEmbedService</c>), since it needs the wiki and its permissions.
/// </remarks>
public static partial class WikiEmbeds
{
	/// <summary>The block's name: <c>::: embed</c>.</summary>
	public const string Name = "embed";

	/// <summary>What a reader who may not see an embed is shown. It never names the page.</summary>
	public const string Notice = "Part of this page is hidden from you.";

	/// <summary>Nested embeds stop this many levels below the page being read.</summary>
	public const int MaxDepth = 3;

	/// <summary>The most embeds one view answers, at every level together.</summary>
	public const int MaxEmbeds = 16;

	/// <summary>The most embedded Markdown one view shows, in characters.</summary>
	public const int MaxCharacters = 256 * 1024;

	/// <summary>The most arguments one embed passes.</summary>
	public const int MaxArguments = 16;

	/// <summary>The longest argument value, in characters.</summary>
	public const int MaxArgumentLength = 256;

	/// <summary>Shown in place of an embed past <see cref="MaxDepth"/>.</summary>
	public static string DepthLimit => $"Embeds go deeper than {MaxDepth} levels here.";

	/// <summary>Shown in place of an embed of a page already shown on the way down to it.</summary>
	public const string LoopLimit = "This embed repeats a part already shown above.";

	/// <summary>Shown in place of an embed past <see cref="MaxEmbeds"/> or <see cref="MaxCharacters"/>.</summary>
	public const string CountLimit = "Too many embeds on this page.";

	/// <summary>The class of the empty element that stands where an unanswered embed is, in stored HTML.</summary>
	public const string SlotClass = "wiki-embed-slot";

	/// <summary>The class of a shown or hidden embed's element in a page answered for its reader.</summary>
	public const string BlockClass = "wiki-embed";

	private static readonly object AnswerKey = new();

	[GeneratedRegex(@"^[A-Za-z0-9_-]{1,32}$")]
	private static partial Regex ArgumentName();

	/// <summary>Whether <paramref name="container"/> is an embed block.</summary>
	public static bool IsEmbed(CustomContainer container)
		=> string.Equals(WikiFence.Of(container).Name, Name, StringComparison.OrdinalIgnoreCase);

	/// <summary>Whether <paramref name="markdown"/> may hold an embed block, so a page without one keeps its stored HTML.</summary>
	public static bool MayHoldEmbed(string? markdown)
		=> markdown is not null && markdown.Contains(Name, StringComparison.OrdinalIgnoreCase) && markdown.Contains(":::", StringComparison.Ordinal);

	/// <summary>The embed blocks of <paramref name="document"/> in reading order, nested ones included.</summary>
	public static IReadOnlyList<CustomContainer> Blocks(ContainerBlock document)
		=> [.. document.Descendants<CustomContainer>().Where(IsEmbed)];

	/// <summary>The answer set on <paramref name="container"/>, or null when it was not answered.</summary>
	public static WikiEmbedAnswer? AnswerOf(CustomContainer container) => container.GetData(AnswerKey) as WikiEmbedAnswer;

	/// <summary>
	/// <paramref name="container"/>'s fence line read as an embed, or why it is not one: the target first (in double
	/// quotes when it holds a word that is also an option), then <c>quiet</c>, <c>heading</c>, <c>level=N</c>,
	/// <c>until=level</c> or <c>until=any</c>, and <c>name="value"</c> arguments.
	/// </summary>
	public static Result<WikiEmbedSpec> Read(CustomContainer container) => Read(WikiFence.Of(container).Rest);

	/// <inheritdoc cref="Read(CustomContainer)"/>
	public static Result<WikiEmbedSpec> Read(string line)
	{
		if (Tokens(line) is not { } tokens)
			return new Error<string>("a quoted value has no closing quote");
		if (tokens.Count == 0)
			return new Error<string>("it names no page");

		var target = new List<string>();
		var index = 0;
		if (tokens[0].Quoted)
		{
			target.Add(tokens[0].Text);
			index = 1;
		}
		else
		{
			for (; index < tokens.Count && !IsOption(tokens[index]); index++)
				target.Add(tokens[index].Text);
		}

		if (target.Count == 0 || string.Join(' ', target).Trim().Length == 0)
			return new Error<string>("it names no page");

		bool quiet = false, heading = false, untilAny = false, source = false;
		int? level = null;
		var arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		for (; index < tokens.Count; index++)
		{
			var token = tokens[index];
			var equals = token.Quoted ? -1 : token.Text.IndexOf('=');
			switch (equals < 0 ? token.Text.ToLowerInvariant() : token.Text[..equals].ToLowerInvariant())
			{
				case "quiet" when equals < 0:
					quiet = true;
					break;
				case "heading" when equals < 0:
					heading = true;
					break;
				case "source" when equals < 0:
					source = true;
					break;
				case "level" when equals > 0:
					if (!int.TryParse(token.Text[(equals + 1)..], out var n) || n is < 1 or > 6)
						return new Error<string>("level takes 1 to 6");
					level = n;
					break;
				case "until" when equals > 0:
					var rule = token.Text[(equals + 1)..].ToLowerInvariant();
					if (rule is not ("level" or "any"))
						return new Error<string>("until takes level or any");
					untilAny = rule == "any";
					break;
				case var name when equals > 0 && ArgumentName().IsMatch(name):
					var value = token.Value ?? token.Text[(equals + 1)..];
					if (value.Length > MaxArgumentLength)
						return new Error<string>($"the value of {name} is longer than {MaxArgumentLength} characters");
					arguments[token.Text[..equals]] = value;
					if (arguments.Count > MaxArguments)
						return new Error<string>($"it passes more than {MaxArguments} values");
					break;
				default:
					return new Error<string>($"{token.Text} is not an option");
			}
		}

		return new WikiEmbedSpec(string.Join(' ', target).Trim(), quiet, heading, level, untilAny, arguments, source);
	}

	private static bool IsOption(Token token)
		=> !token.Quoted && (token.Text.Equals("quiet", StringComparison.OrdinalIgnoreCase)
			|| token.Text.Equals("heading", StringComparison.OrdinalIgnoreCase)
			|| token.Text.Equals("source", StringComparison.OrdinalIgnoreCase)
			|| token.Text.IndexOf('=') > 0);

	/// <summary>A word of the fence line; <see cref="Value"/> is a <c>name="value"</c>'s value without its quotes.</summary>
	private sealed record Token(string Text, bool Quoted, string? Value);

	/// <summary>
	/// <paramref name="line"/> split at spaces. <c>"a b"</c> is one word, and so is <c>name="a b"</c>; a backslash
	/// keeps the character after it inside quotes. Null when a quote is left open.
	/// </summary>
	private static List<Token>? Tokens(string line)
	{
		var tokens = new List<Token>();
		var i = 0;
		while (i < line.Length)
		{
			if (char.IsWhiteSpace(line[i]))
			{
				i++;
				continue;
			}

			var word = new StringBuilder();
			string? value = null;
			var quoted = false;
			while (i < line.Length && !char.IsWhiteSpace(line[i]))
			{
				if (line[i] != '"')
				{
					word.Append(line[i++]);
					continue;
				}

				var inside = new StringBuilder();
				i++;
				while (i < line.Length && line[i] != '"')
				{
					if (line[i] == '\\' && i + 1 < line.Length) i++;
					inside.Append(line[i++]);
				}

				if (i >= line.Length) return null;
				i++;
				if (word.Length == 0) quoted = true;
				else value = inside.ToString();
				word.Append(inside);
			}

			tokens.Add(new Token(word.ToString(), quoted, value));
		}

		return tokens;
	}

	/// <summary>
	/// Puts <paramref name="section"/>, the embedded page's text parsed on its own, into <paramref name="container"/> in
	/// place of what the author wrote there. Its top heading is left out unless <see cref="WikiEmbedSpec.ShowHeading"/>;
	/// its headings move to <see cref="WikiEmbedSpec.Level"/>; their ids take <paramref name="idPrefix"/>, so they cannot
	/// clash with the page's own; and a link to a heading of the embedded page (<c>[see](#diet)</c>, <c>[[#diet]]</c>)
	/// points at that page, where the heading is.
	/// </summary>
	public static void Show(CustomContainer container, MarkdownDocument section, WikiEmbedSpec spec, bool isSection,
		string idPrefix, WikiPageAddress page, WikiEmbedAnswer.Shown answer)
	{
		var headings = section.Descendants<HeadingBlock>().ToList();
		// The level the section is cut at (its own heading's), or a whole page's highest.
		var topLevel = isSection && section.FirstOrDefault() is HeadingBlock cut ? cut.Level
			: headings.Count > 0 ? headings.Min(h => h.Level) : 1;
		if (isSection && !spec.ShowHeading && section.FirstOrDefault() is HeadingBlock top)
		{
			section.Remove(top);
			headings.Remove(top);
		}

		if (spec.Level is { } level && headings.Count > 0)
		{
			var shift = level - topLevel;
			foreach (var heading in headings)
				heading.Level = Math.Clamp(heading.Level + shift, 1, 6);
		}

		foreach (var attributes in headings.Select(heading => heading.GetAttributes()))
			if (attributes.Id is { Length: > 0 } id)
				attributes.Id = idPrefix + id;

		foreach (var link in section.Descendants<LinkInline>().Where(l => !l.IsImage && l.Url is ['#', ..]).ToList())
			link.Url = page.Href + link.Url;

		foreach (var link in section.Descendants<WikiLinkInline>().Where(l => l.Slug.Length == 0 && l.Heading is not null).ToList())
			link.ReplaceBy(new WikiLinkInline
			{
				Slug = page.Slug,
				Target = page.Reference,
				Heading = link.Heading,
				Href = page.Href + link.Href,
				Title = $"{page.Title}#{link.Heading}",
				DisplayText = link.DisplayText ?? link.Heading,
			});

		Fill(container, section);
		container.SetData(AnswerKey, answer);
	}

	/// <summary>
	/// Answers <paramref name="container"/> for a reader who may not see it: its own text when the author wrote some
	/// (any embed inside that text is dropped), else <paramref name="notice"/>; nothing at all when it is quiet.
	/// </summary>
	public static void Hide(CustomContainer container, WikiEmbedSpec? spec, string notice)
	{
		if (spec is { Quiet: true })
		{
			container.Clear();
			container.SetData(AnswerKey, new WikiEmbedAnswer.Quiet());
			return;
		}

		foreach (var nested in Blocks(container))
			nested.Parent?.Remove(nested);
		if (!container.Any(block => block is not LinkReferenceDefinitionGroup))
			Fill(container, NoticeDocument(notice));
		container.SetData(AnswerKey, new WikiEmbedAnswer.Hidden());
	}

	/// <summary>Answers <paramref name="container"/> with <paramref name="line"/>, shown to every reader, such as a limit reached.</summary>
	public static void Limit(CustomContainer container, string line)
	{
		Fill(container, NoticeDocument(line));
		container.SetData(AnswerKey, new WikiEmbedAnswer.Hidden());
	}

	private static MarkdownDocument NoticeDocument(string line)
	{
		var paragraph = new ParagraphBlock { Inline = new ContainerInline() };
		paragraph.Inline.AppendChild(new LiteralInline(line));
		var document = new MarkdownDocument();
		document.Add(paragraph);
		return document;
	}

	private static void Fill(CustomContainer container, MarkdownDocument from)
	{
		container.Clear();
		while (from.Count > 0)
		{
			var block = from[0];
			from.RemoveAt(0);
			container.Add(block);
		}
	}
}

/// <summary>How an embedded page is named and reached: <c>@wiki</c>'s reference, its slug key and its portal address.</summary>
/// <param name="Reference">The page as <c>@wiki</c> names it, <c>Lore:Dragons</c>.</param>
/// <param name="Slug">Its identity as a link holds it, <c>lore/dragons</c>.</param>
/// <param name="Href">Its portal address, without a fragment.</param>
/// <param name="Title">Its title as shown.</param>
public sealed record WikiPageAddress(string Reference, string Slug, string Href, string Title);
