using Markdig.Extensions.CustomContainers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Markup;
using MarkupString.Layout;
using Block = MarkupString.Layout.Block;
using System.Collections.Immutable;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

public partial class RecursiveMarkdownRenderer
{
	protected virtual MString RenderHeading(HeadingBlock heading)
	{
		var content = MarkupText.Plain(RenderInlines(heading.Inline).ToPlainText());
		return heading.Level switch
		{
			1 or 2 => MarkupText.Wrap(_underlineStyle, Strong(content)),
			3 => MarkupText.Wrap(_underlineStyle, content),
			_ => content
		};
	}

	private MString RenderParagraph(ParagraphBlock para)
	{
		if (LoneImage(para) is { } image)
		{
			return RenderFigure(image, RenderInlines(image.FirstChild));
		}

		// Trim trailing whitespace because EnableTrackTrivia appends a soft
		// LineBreakInline (rendered as " ") at the end of many paragraphs.
		var content = RenderInlines(para.Inline);
		return content.Trim(TrimType.TrimEnd, " ");
	}

	/// <summary>The image a paragraph holds and nothing else but space, or null.</summary>
	private static LinkInline? LoneImage(ParagraphBlock para)
	{
		LinkInline? image = null;
		for (var inline = para.Inline?.FirstChild; inline is not null; inline = inline.NextSibling)
		{
			switch (inline)
			{
				case LinkInline { IsImage: true } link when image is null:
					image = link;
					break;
				case LineBreakInline:
				case LiteralInline literal when literal.Content.IsEmptyOrWhitespace():
					break;
				default:
					return null;
			}
		}
		return image;
	}

	/// <summary>
	/// A See Also footer (<see cref="SeeAlsoBlock"/>) as PennMUSH prints it: the label, then the topics
	/// separated by commas, wrapped at a comma with the continuation lines under the first topic.
	/// </summary>
	protected virtual MString RenderSeeAlso(SeeAlsoBlock seeAlso)
	{
		var label = $"{HelpSeeAlsoExtension.Label}: ";
		if (seeAlso.Items is null)
		{
			// An item says more than its name, so the contents print as written, under the label.
			return MarkupText.Concat([Strong(MarkupText.Plain(label.TrimEnd())), MarkupText.Plain("\n"),
				RenderContainerBlock(seeAlso)]);
		}

		var indent = MarkupText.Plain("\n" + new string(' ', label.Length));
		var parts = new List<MString> { Strong(MarkupText.Plain(label.TrimEnd())), MarkupText.Plain(" ") };
		var column = label.Length;
		var items = RenderSeeAlsoItems(seeAlso);
		for (var i = 0; i < items.Count; i++)
		{
			var width = items[i].ToPlainText().Length;
			if (i > 0)
			{
				parts.Add(MarkupText.Plain(","));
				column++;
				var trailingComma = i < items.Count - 1 ? 1 : 0;
				if (column + 1 + width + trailingComma > _maxWidth)
				{
					parts.Add(indent);
					column = label.Length;
				}
				else
				{
					parts.Add(MarkupText.Plain(" "));
					column++;
				}
			}
			parts.Add(items[i]);
			column += width;
		}
		return MarkupText.Concat(parts);
	}

	/// <summary>
	/// Each topic of a See Also footer of bare names, rendered (none if an item says more). A topic link is named bare (<c>@lock</c>, not
	/// <c>help @lock</c>): the label already says these are help topics, as in PennMUSH.
	/// </summary>
	protected IReadOnlyList<MString> RenderSeeAlsoItems(SeeAlsoBlock seeAlso)
	{
		_bareCommandLabels = true;
		try
		{
			return (seeAlso.Items ?? []).Select(Render).ToList();
		}
		finally
		{
			_bareCommandLabels = false;
		}
	}

	/// <summary>
	/// A list as <see cref="Bullets"/>: each item after its marker, an ordered list numbering from its own
	/// start, and a wrapped line hanging under the item's text rather than its marker.
	/// </summary>
	protected virtual MString RenderList(ListBlock list)
	{
		// An item's blocks are laid out to the width left beside its marker, so a code block's padded
		// lines fit there rather than wrapping.
		var listItems = list.OfType<ListItemBlock>().ToList();
		var marker = list.IsOrdered ? $"{FirstItemIndex(list) + listItems.Count}. ".Length : "* ".Length;
		var outer = _maxWidth;
		_maxWidth = Math.Max(1, outer - marker);
		ImmutableArray<Block> items;
		try
		{
			items = listItems
				.Select(listItem => ItemBody(MarkupText.Join(MarkupText.NewLine, listItem
					.Select(child => (Code: child is CodeBlock, Rendered: Render(child)))
					.Where(part => IsNonWhitespace(part.Rendered))
					// Text keeps no spaces round it; code keeps its indentation, and a nested layout is left
					// whole, so it is still a layout.
					.Select(part => !part.Code && BlockLayout.AsBlock(part.Rendered) is TextBlock
						? part.Rendered.Trim(TrimType.TrimBoth, " ")
						: part.Rendered))))
				.ToImmutableArray();
		}
		finally
		{
			_maxWidth = outer;
		}

		if (items.IsEmpty) return MarkupText.Empty;

		// Star, not a styled custom marker: the portal draws a custom marker as an inline box ahead of the
		// item's text block, which puts the text on the line below it.
		return Laid(new Bullets(items) { Style = list.IsOrdered ? BulletStyle.Number : BulletStyle.Star, Start = FirstItemIndex(list) + 1 });
	}

	/// <summary>
	/// Rendered markdown as one block: each layout it holds (a nested list, a table) as its tree, so it is
	/// drawn again at the width it is given, and the text between them as text.
	/// </summary>
	protected static Block ItemBody(MString rendered)
	{
		var blocks = BlockLayout.Blocks(rendered);
		return blocks.Count switch
		{
			0 => new TextBlock(MarkupText.Empty),
			1 => blocks[0],
			_ => new Stack([.. blocks])
		};
	}

	/// <summary>
	/// The zero-based index the first item counts from, so the 1-based number every consumer derives
	/// as <c>index + 1</c> is the one the source asked for. Falls back to 1.
	/// </summary>
	protected static int FirstItemIndex(ListBlock list)
		=> list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? start - 1 : 0;

	protected MString ListMarker(int index, bool isOrdered)
		=> MarkupText.Wrap(_dimStyle, isOrdered ? $"{index + 1}. " : "* ");

	/// <summary>
	/// An item's rendered content, WITHOUT its marker, so a renderer that supplies its own marker —
	/// a <c>RENDERMARKUP`LISTITEM</c> template — does not end up prefixing two.
	/// </summary>
	protected MString RenderListItemContent(ListItemBlock listItem)
	{
		var parts = listItem
			.Select(child => Render(child))
			.Where(rendered => rendered.Length > 0)
			.ToList();

		return MarkupText.Concat(parts).Trim(TrimType.TrimBoth, " ");
	}

	protected virtual MString RenderListItem(ListItemBlock listItem, int index = 0, bool isOrdered = false)
		=> MarkupText.Concat(ListMarker(index, isOrdered), RenderListItemContent(listItem));

	protected virtual MString RenderQuote(QuoteBlock quote)
	{
		var parts = quote
			.Select(Render)
			.Where(rendered => rendered.Length > 0)
			.ToList();

		var content = MarkupText.Join(MarkupText.Plain("\n"), parts);

		// Indent every line by two columns. MarkupText.Split carries the markup across, so a
		// quote keeps its styling; going through ToPlainText here used to throw all of it away.
		if (content.Length == 0) return MarkupText.Empty;

		var indent = MarkupText.Plain("  ");
		var indented = content
			.Split("\n")
			.Select(line => MarkupText.Concat(indent, line))
			.ToArray();

		return MarkupText.Join(MarkupText.NewLine, indented);
	}

	private MString RenderThematicBreak()
		=> Laid(new Rule().Colored(_dimStyle));

	/// <summary>Wiki directive names that render live listings.</summary>
	private static readonly HashSet<string> WikiDirectiveNames =
		new(StringComparer.OrdinalIgnoreCase) { "category", "pagelist", "recent", FactsContainerName };

	/// <summary>The container that lists the pages a fact query finds: <c>::: facts &lt;conditions&gt;</c>.</summary>
	public const string FactsContainerName = "facts";

	/// <summary>The container that centres its contents: <c>::: center</c>.</summary>
	public const string CenterContainerName = "center";

	/// <summary>
	/// What each live listing block shows, answered before the body is rendered, by <see cref="LiveBlockKey"/>. A block
	/// missing from it shows as a placeholder naming the listing.
	/// </summary>
	public IReadOnlyDictionary<string, MString> LiveBlocks { get; init; } = new Dictionary<string, MString>();

	/// <summary>The most live listing blocks one text shows; the rest show as a placeholder, a repeated block included.</summary>
	public const int MaxLiveBlocks = 8;

	private readonly HashSet<CustomContainer> _shownLiveBlocks = [];

	/// <summary>Whether <paramref name="name"/> is a live listing block's name.</summary>
	public static bool IsLiveBlock(string name) => WikiDirectiveNames.Contains(name);

	/// <summary>The <see cref="LiveBlocks"/> key of a <c>::: name arg</c> block.</summary>
	public static string LiveBlockKey(string name, string arg) => $"{name.ToLowerInvariant()} {arg}";

	/// <summary>
	/// What <see cref="LiveBlocks"/> answers for <paramref name="container"/>, or null when it is not a live listing, was
	/// not answered, or comes after the first <see cref="MaxLiveBlocks"/> shown.
	/// </summary>
	protected MString? LiveBlock(CustomContainer container, string name, string arg)
	{
		if (!IsLiveBlock(name) || !LiveBlocks.TryGetValue(LiveBlockKey(name, arg), out var shown)) return null;
		if (!_shownLiveBlocks.Contains(container) && _shownLiveBlocks.Count >= MaxLiveBlocks) return null;
		_shownLiveBlocks.Add(container);
		return shown;
	}

	/// <summary>
	/// Renders a <c>::: name args</c> custom container. A callout (<c>:::warning[Title]</c>) is a bar in its kind's
	/// colour down the left of its title and contents, and a spoiler a show/hide in a browser and one line naming it for every other client. The wiki's live listing blocks
	/// (category/pagelist/recent/facts) show what <see cref="LiveBlocks"/> answers for them, and
	/// otherwise a dimmed placeholder describing the listing.
	/// <c>::: center</c> centres each line of its contents in the render width, as the
	/// portal centres it in the page. Any other custom container renders its children
	/// like a normal block.
	/// </summary>
	protected virtual MString RenderCustomContainer(CustomContainer container)
	{
		var fence = WikiFence.Of(container);
		if (WikiCallouts.Kind(fence.Name) is { } kind)
		{
			return RenderCallout(container, kind, fence.Title);
		}

		if (WikiCallouts.IsSpoiler(fence.Name))
		{
			return RenderSpoiler(container, fence.Title);
		}

		if (string.Equals(fence.Name, WikiEmbeds.Name, StringComparison.OrdinalIgnoreCase))
		{
			return RenderEmbed(container, WikiEmbeds.AnswerOf(container));
		}

		var (name, arg) = Fence(container);

		if (LiveBlock(container, name, arg) is { } shown)
		{
			return shown;
		}

		if (IsLiveBlock(name))
		{
			var label = string.IsNullOrEmpty(arg) ? name : $"{name} {arg}";
			return MarkupText.Wrap(_dimStyle, $"[live listing: {label} — see the web portal]");
		}

		var parts = container
			.Select(child => Render(child))
			.Where(IsNonWhitespace)
			.ToList();
		var content = MarkupText.Join(MarkupText.Plain("\n"), parts);
		return name.Equals(CenterContainerName, StringComparison.OrdinalIgnoreCase) ? Centered(content) : content;
	}

	/// <summary>
	/// An embed as its answer says: the embedded text under a dimmed line naming the page it is from
	/// (<see cref="EmbedSource"/>), the notice or the author's own text, or nothing. An embed answered for no one (a help
	/// file, or text rendered without a reader) is the notice.
	/// </summary>
	protected virtual MString RenderEmbed(CustomContainer container, WikiEmbedAnswer? answer)
	{
		switch (answer)
		{
			case WikiEmbedAnswer.Quiet:
				return MarkupText.Empty;
			case null:
				return MarkupText.Wrap(_dimStyle, MarkupText.Plain(WikiEmbeds.Notice));
		}

		var parts = container
			.Select(child => Render(child))
			.Where(IsNonWhitespace)
			.ToList();
		if (answer is WikiEmbedAnswer.Shown shown)
			parts.Insert(0, EmbedSource(shown));
		return MarkupText.Join(MarkupText.Plain("\n"), parts);
	}

	/// <summary>The dimmed line above an embed's text: <c>From Dragons › Habitat</c> (<c>&gt;</c> without UTF-8).</summary>
	protected virtual MString EmbedSource(WikiEmbedAnswer.Shown shown)
		=> MarkupText.Wrap(_dimStyle, EmbedSourceText(shown));

	/// <summary><see cref="EmbedSource"/>'s words, undimmed.</summary>
	protected static MString EmbedSourceText(WikiEmbedAnswer.Shown shown)
		=> shown.Section is { Length: > 0 } section
			? MarkupText.Concat([MarkupText.Plain($"From {shown.Title} "), MarkupText.StandIn(MarkupText.Plain("\u203A"), ">"), MarkupText.Plain($" {section}")])
			: MarkupText.Plain($"From {shown.Title}");

	/// <summary>
	/// A callout: its icon and title in its kind's tone, then its contents, all beside a bar in that tone. The icon
	/// stands in as an ASCII letter for a client without UTF-8 and is hidden from a screen reader, and the bar is <c>|</c> without UTF-8.
	/// </summary>
	protected virtual MString RenderCallout(CustomContainer container, WikiCalloutKind kind, string? title)
	{
		var tone = CalloutMarkup.Tone(kind);
		var head = CalloutMarkup.Head(kind, MarkupText.Wrap(_boldStyle, Title(title, WikiCallouts.DefaultTitle(kind))));
		return Barred(Toned(tone, head), container, Toned(tone, MarkupText.Plain(CalloutBar)));
	}

	/// <summary>
	/// A spoiler, as a show/hide a browser opens in place (a <see cref="Disclosure"/>), and for every other client a
	/// dimmed line naming it. Where <see cref="SpoilerCommand"/> opens it, the line carries the spoiler's number and is
	/// itself a link running that command. Only a browser is sent the contents; <see cref="RenderOpenedSpoiler"/> shows
	/// them to the others.
	/// </summary>
	protected virtual MString RenderSpoiler(CustomContainer container, string? title)
	{
		var number = NumbersSpoilers ? SpoilerNumber(container) : 0;
		var line = MarkupText.Wrap(_dimStyle, SpoilerHead(title, number));
		// A template that draws nothing still leaves the line, which is what carries the show/hide to a browser.
		var closed = ClosedSpoiler(line, number, title) is { Length: > 0 } drawn ? drawn : line;
		var parts = Contents(container, _maxWidth);
		Block content = parts.Count == 0 ? new Stack([]) : ItemBody(MarkupText.Join(MarkupText.Plain("\n\n"), parts));
		return Laid(new Disclosure(MarkupText.Plain(SpoilerName(title, number)), content) { Otherwise = new TextBlock(closed) });
	}

	/// <summary>
	/// <paramref name="spoiler"/> opened: its title, then its contents, beside a dimmed bar. A spoiler inside it stays
	/// closed, with its own link.
	/// </summary>
	public MString RenderOpenedSpoiler(CustomContainer spoiler)
	{
		var bar = MarkupText.Wrap(_dimStyle, MarkupText.Plain(CalloutBar));
		var number = NumbersSpoilers ? SpoilerNumber(spoiler) : 0;
		return Barred(MarkupText.Wrap(_boldStyle, SpoilerHead(WikiFence.Of(spoiler).Title, number)), spoiler, bar);
	}

	/// <summary>
	/// The command a closed spoiler's line runs when clicked: none here, since a help file or <c>rendermarkdown()</c>
	/// has nowhere to open it. <c>@wiki</c> runs its <c>@wiki/spoiler</c>.
	/// </summary>
	/// <param name="number">Its number among the page's spoilers, from 1 (<see cref="WikiCallouts.Spoilers"/>).</param>
	protected virtual string SpoilerCommand(int number) => string.Empty;

	/// <summary>
	/// Whether a spoiler's line carries its number: where something can open it by that number, as
	/// <see cref="SpoilerCommand"/> does.
	/// </summary>
	protected virtual bool NumbersSpoilers => SpoilerCommand(1).Length > 0;

	/// <summary>
	/// A closed spoiler's line as a client that cannot open it in place is sent it: <paramref name="line"/>, a link
	/// running <see cref="SpoilerCommand"/> where there is one.
	/// </summary>
	/// <param name="line">The dimmed line naming it.</param>
	/// <param name="number">Its number, or 0 where <see cref="NumbersSpoilers"/> is false.</param>
	/// <param name="title">Its title, if it has one.</param>
	protected virtual MString ClosedSpoiler(MString line, int number, string? title)
	{
		var command = SpoilerCommand(number);
		return command.Length > 0 ? MarkupText.Wrap(Ansi.Create(linkUrl: command, linkKind: LinkKind.Command), line) : line;
	}

	/// <summary>The bar down the left of a callout or an opened spoiler.</summary>
	private const string CalloutBar = CalloutMarkup.Bar;

	/// <summary>A spoiler's line: <c>▸ Spoiler 2: Title</c>, its number left out when it is 0.</summary>
	private static MString SpoilerHead(string? title, int number)
		=> MarkupText.Concat([MarkupText.StandIn(MarkupText.Plain("▸"), ">"), MarkupText.Plain(" "),
			MarkupText.Plain(SpoilerName(title, number))]);

	/// <summary>A spoiler's name: <c>Spoiler 2: Title</c>, its number left out when it is 0.</summary>
	private static string SpoilerName(string? title, int number)
	{
		var name = number > 0 ? $"{WikiCallouts.DefaultSpoilerTitle} {number}" : WikiCallouts.DefaultSpoilerTitle;
		return string.IsNullOrWhiteSpace(title) ? name : $"{name}: {title}";
	}

	/// <summary><paramref name="container"/>'s number among its document's spoilers, from 1; 0 when it is in none.</summary>
	private static int SpoilerNumber(CustomContainer container)
	{
		Markdig.Syntax.Block root = container;
		while (root.Parent is { } parent) root = parent;
		return root is MarkdownDocument document ? WikiCallouts.Spoilers(document).ToList().IndexOf(container) + 1 : 0;
	}

	/// <summary>
	/// A title as one line of Markdown (<c>**bold**</c>, <c>`code`</c>), or <paramref name="fallback"/> when there is
	/// none. A title that Markdown reads as more than a paragraph is shown as its text.
	/// </summary>
	private MString Title(string? title, string fallback)
	{
		if (string.IsNullOrWhiteSpace(title)) return MarkupText.Plain(fallback);
		return RecursiveMarkdownHelper.Parse(title) is [ParagraphBlock paragraph]
			? RenderInlines(paragraph.Inline).Trim(TrimType.TrimEnd, " ")
			: MarkupText.Plain(title);
	}

	/// <summary>
	/// <paramref name="head"/> and <paramref name="container"/>'s contents beside <paramref name="bar"/>. The contents
	/// are laid out to the width left beside the bar, as a list item's are beside its marker.
	/// </summary>
	private MString Barred(MString head, CustomContainer container, MString bar)
	{
		const int padding = 1;
		var parts = Contents(container, Math.Max(1, _maxWidth - CalloutBar.Length - 2 * padding));
		Block body = parts.Count == 0
			? new TextBlock(head)
			: new Stack([new TextBlock(head), ItemBody(MarkupText.Join(MarkupText.Plain("\n\n"), parts))]);
		return Laid(new Frame(body) { Border = BorderStyle.None with { Left = bar }, Padding = padding });
	}

	/// <summary><paramref name="container"/>'s children rendered at <paramref name="width"/>, the empty ones left out.</summary>
	private List<MString> Contents(CustomContainer container, int width)
	{
		var outer = _maxWidth;
		_maxWidth = width;
		try
		{
			return container
				.Select(child => Render(child))
				.Where(IsNonWhitespace)
				.ToList();
		}
		finally
		{
			_maxWidth = outer;
		}
	}

	/// <summary>A container's name and the rest of its fence line, as in <c>::: category lore</c>.</summary>
	public static (string Name, string Arg) Fence(CustomContainer container)
	{
		// Depending on trivia tracking, Markdig may put the whole fence line in Info
		// or split it across Info/Arguments — normalise to "name" + "rest".
		var fenceLine = $"{container.Info} {container.Arguments}".Trim();
		var tokens = fenceLine.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return (tokens.Length > 0 ? tokens[0] : string.Empty, tokens.Length > 1 ? tokens[1] : string.Empty);
	}

	/// <summary>
	/// <paramref name="content"/> wrapped to the render width with each line centred in it: its text
	/// centred, and each layout it holds drawn with its text centred.
	/// </summary>
	private MString Centered(MString content)
		=> content.Length == 0 ? content : Laid(ItemBody(content).Aligned(Alignment.Center));

	private MString RenderHtmlBlock(HtmlBlock html)
	{
		// HtmlBlock is a LeafBlock — Markdig does not recurse into it or parse
		// child inlines. The raw HTML lines are all we have, so pass them through.
		var htmlContent = string.Join("\n", html.Lines.Lines
			.Take(html.Lines.Count)
			.Select(line => line.Slice.ToString()));
		return string.IsNullOrWhiteSpace(htmlContent)
			? MarkupText.Empty
			: MarkupText.Plain(htmlContent);
	}
}
