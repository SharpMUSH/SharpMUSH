using ColorCode;
using ColorCode.Common;
using ColorCode.Compilation;
using ColorCode.Parsing;
using ColorCode.Styling;
using Markdig.Extensions.CustomContainers;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Block = MarkupString.Layout.Block;
using System.Drawing;
using System.Text.RegularExpressions;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

/// <summary>
/// Recursive renderer core: dispatch, document, and inline traversal.
/// </summary>
public partial class RecursiveMarkdownRenderer
{
	protected readonly Ansi _dimStyle = Ansi.Create(faint: true);
	private readonly Ansi _underlineStyle = Ansi.Create(underlined: true);
	private readonly Ansi _strikeStyle = Ansi.Create(strikeThrough: true);
	private int _maxWidth;
	private readonly IMUSHCodeParser? _mushParser;

	/// <summary>
	/// The width this render is laid out to — the one the caller asked for, which is not necessarily the
	/// reader's terminal width, narrowed to a column's width while a flex item renders. Exposed to subclasses because a renderer that lays a block out for itself
	/// has to work to the same budget as everything around it.
	/// </summary>
	protected int MaxWidth => _maxWidth;

	/// <summary>
	/// <paramref name="block"/> laid out at the render width (<see cref="ServerLayout.Build"/>); a flex item
	/// that takes the result in draws it again at the item's width.
	/// </summary>
	protected MString Laid(Block block) => ServerLayout.Build(block, _maxWidth, _mushParser?.HouseLook() ?? ServerLayout.DefaultLook);

	private const int START_BORDER_WIDTH = 2; // "| "
	private const int END_BORDER_WIDTH = 2; // " |"
	private const int COLUMN_SEPARATOR_WIDTH = 3; // " | "

	// Cached compiled regex patterns for performance
	private static readonly Regex ColorAttributeRegex = new(@"color\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex StyleAttributeRegex = new(@"style\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex StyleColorRegex = new(@"color\s*:\s*([^;]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex StyleBackgroundColorRegex = new(@"background-color\s*:\s*([^;]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex ColorTagRegex = new(@"<color\s+([^>]+)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	// ColorCode.Core language parser and style dictionary for standard-language code blocks.
	// Shared across all renderer instances; lazy-initialised on first use.
	// The lock is held as a named static field (process lifetime) so the compiler's
	// CA2000 disposable-not-disposed analysis is satisfied. As a process-lifetime
	// singleton, it is cleaned up when the process exits.
	private static readonly ReaderWriterLockSlim _colorCodeLock = new();
	private static readonly Lazy<LanguageParser> ColorCodeParser = new(() =>
	{
		var compiler = new LanguageCompiler([], _colorCodeLock);
		var repo = new LanguageRepository(Languages.All.ToDictionary(l => l.Id, l => l));
		return new LanguageParser(compiler, repo);
	});
	private static readonly StyleDictionary ColorCodeStyles = StyleDictionary.DefaultDark;

	// Dark-grey background applied to every line of every highlighted code block,
	// giving a subtle "gutter" effect that visually separates code from prose.
	// #2D2D2D is slightly lighter than a typical #1E1E1E terminal background.
	// Including a default foreground (#D4D4D4 light-grey, matching VS Code DefaultDark) is
	// essential: MString's WrapAndRestore restores the OUTER markup after each inner coloured
	// span, so if the outer style only has background the foreground from the inner span
	// bleeds into the following plain-text segment.  With both fg+bg in the outer style,
	// WrapAndRestore re-applies both after every inner span, keeping colours correct.
	private static readonly Ansi CodeBackgroundStyle = Ansi.Create(
		foreground: Color.FromArgb(0xD4, 0xD4, 0xD4).ToAnsiColor(),
		background: Color.FromArgb(0x2D, 0x2D, 0x2D).ToAnsiColor());

	private readonly Ansi _boldStyle = Ansi.Create(bold: true);

	/// <summary>
	/// <paramref name="text"/> in bold, in the reader's text colour (<c>tone(strong)</c>). The bold is also plain
	/// markup under the tone, so output rendered without the rendering worker (<c>render()</c>, the Discord
	/// bridge) still carries it.
	/// </summary>
	protected MString Strong(MString text) => MarkupText.Wrap(_boldStyle, Toned("strong", text));

	/// <summary>
	/// <paramref name="text"/> in the tone <c>tone()</c> calls <paramref name="name"/>, so each reader sees it in
	/// their own theme, light or dark (<see cref="ToneMarkup"/>). A reader with no theme is sent the game's
	/// <c>layout_theme</c> colour, or a standard colour, as <c>tone()</c> sends them.
	/// </summary>
	protected MString Toned(string name, MString text)
	{
		var tone = ToneMarkup.Tones[name];
		var palette = _mushParser?.ServiceProvider.GetService<IHouseLookService>()?.Palette;
		return ToneMarkup.Build(tone, text, palette?[tone.Role] ?? ToneMarkup.Standard(tone.Role));
	}

	/// <summary>
	/// Initializes a new instance of the RecursiveMarkdownRenderer
	/// </summary>
	/// <param name="maxWidth">Maximum width for rendered output. Tables will fit to this width with nice column spacing. Default is 78.</param>
	/// <param name="mushParser">
	/// Optional MUSH code parser used to apply syntax highlighting to
	/// <c>sharp</c> fenced code blocks. When <c>null</c>, those blocks are
	/// rendered as plain indented text.
	/// </param>
	public RecursiveMarkdownRenderer(int maxWidth = 78, IMUSHCodeParser? mushParser = null)
	{
		_maxWidth = maxWidth > 0 ? maxWidth : 78;
		_mushParser = mushParser;
	}

	/// <summary>
	/// Main entry point - renders any MarkdownObject to MString
	/// </summary>
	public MString Render(MarkdownObject obj)
	{
		return obj switch
		{
			MarkdownDocument doc => RenderDocument(doc),
			SeeAlsoBlock seeAlso => RenderSeeAlso(seeAlso),
			FlexBlock flex => RenderFlex(flex),
			HeadingBlock heading => RenderHeading(heading),
			ParagraphBlock para => RenderParagraph(para),
			CodeBlock code => RenderCodeBlock(code),
			ListBlock list => RenderList(list),
			ListItemBlock listItem => RenderListItem(listItem),
			QuoteBlock quote => RenderQuote(quote),
			ThematicBreakBlock => RenderThematicBreak(),
			HtmlBlock html => RenderHtmlBlock(html),
			CustomContainer custom => RenderCustomContainer(custom),
			Table table => RenderTable(table),
			TableRow row => RenderTableRow(row),
			TableCell cell => RenderTableCell(cell),

			// Inline elements - specific types first, then base ContainerInline
			WikiLinkInline wikiLink => RenderWikiLink(wikiLink),
			WikiArgumentInline argument => argument.Default is { } fallback
				? MarkupText.Plain(fallback)
				: MarkupText.Wrap(_dimStyle, MarkupText.Plain(argument.Name)),
			TaskList task => RenderTaskList(task),
			LiteralInline literal => RenderLiteral(literal),
			CodeInline code => RenderCodeInline(code),
			EmphasisInline emphasis => RenderEmphasis(emphasis),
			LineBreakInline lb => RenderLineBreak(lb),
			LinkInline link => RenderLink(link, RenderInlines(link.FirstChild)),
			AutolinkInline autolink => RenderAutolink(autolink),
			HtmlInline html => RenderHtmlInline(html),
			HtmlEntityInline entity => RenderHtmlEntity(entity),
			DelimiterInline delimiter => RenderDelimiter(delimiter),
			ContainerInline container => RenderContainerInline(container),

			// Default case - try to render children if it's a container block
			ContainerBlock container => RenderContainerBlock(container),

			_ => MarkupText.Empty
		};
	}

	/// <summary>Whether <paramref name="block"/> is a callout or a spoiler, which keep no trivia but always stand apart.</summary>
	private static bool IsBox(Markdig.Syntax.Block block)
		=> block is CustomContainer container && WikiFence.Of(container).Name is var name
			&& (WikiCallouts.Kind(name) is not null || WikiCallouts.IsSpoiler(name) || string.Equals(name, WikiEmbeds.Name, StringComparison.OrdinalIgnoreCase));

	private static bool IsNonWhitespace(MString rendered)
		=> rendered.Length > 0 && !string.IsNullOrWhiteSpace(rendered.ToPlainText());

	private MString RenderContainerBlock(ContainerBlock container)
	{
		var parts = container
			.Select(child => Render(child))
			.Where(IsNonWhitespace)
			.ToList();
		return MarkupText.Join(MarkupText.Plain("\n"), parts);
	}

	private MString RenderDocument(MarkdownDocument doc) => RenderSpaced(doc);

	/// <summary>
	/// <paramref name="blocks"/> one after another, spaced as the source spaces them.
	/// </summary>
	protected MString RenderSpaced(IEnumerable<Markdig.Syntax.Block> blocks)
	{
		// EnableTrackTrivia records blank lines from the source as LinesBefore /
		// LinesAfter trivia on each block. Use that to reproduce the original
		// vertical spacing: a single "\n" always separates adjacent blocks, plus
		// one extra "\n" for every blank line the author placed between them.
		// A block that shows nothing (a quiet embed) leaves its neighbours' blank lines on both sides of where it stood;
		// one of them is enough.
		var all = blocks.Select(child => (block: child, rendered: Render(child))).ToList();
		var items = all
			.Select((x, index) => (x.block, x.rendered, afterGap: index > 0 && !IsNonWhitespace(all[index - 1].rendered)))
			.Where(x => IsNonWhitespace(x.rendered))
			.ToList();

		if (items.Count == 0) return MarkupText.Empty;

		var result = new List<MString> { items[0].rendered };
		for (var i = 1; i < items.Count; i++)
		{
			var after = TrailingBlankLines(items[i - 1].block);
			var before = items[i].block.LinesBefore?.Count ?? 0;
			var blankLines = items[i].afterGap ? Math.Max(after, before) : after + before;
			// Pipe tables and flex layouts keep no trivia, but either always stands apart from its neighbours in
			// the source; and a heading starts a section, which a blank line sets off from the one before.
			if (blankLines == 0 && (items[i - 1].block is Table or FlexBlock || IsBox(items[i - 1].block)
				|| items[i].block is Table or FlexBlock or HeadingBlock || IsBox(items[i].block)))
			{
				blankLines = 1;
			}
			var delimiter = "\n" + new string('\n', blankLines);
			result.Add(MarkupText.Plain(delimiter));
			result.Add(items[i].rendered);
		}

		return MarkupText.Concat(result);
	}

	/// <summary>
	/// The blank lines after <paramref name="block"/>. Markdig keeps those that end a list or a quote on the
	/// innermost block it closes (a list's last item's last paragraph), not on the container itself.
	/// </summary>
	private static int TrailingBlankLines(Markdig.Syntax.Block block) => block switch
	{
		// An embed holds another page's text, whose trailing lines are not this page's; it stands apart as a box does.
		CustomContainer embed when WikiEmbeds.IsEmbed(embed) => 0,
		{ LinesAfter.Count: > 0 and var count } => count,
		ContainerBlock { LastChild: { } last } => TrailingBlankLines(last),
		_ => 0
	};

	private MString RenderInlines(Inline? inline)
	{
		var parts = new List<MString>();
		while (inline != null)
		{
			var rendered = Render(inline);
			if (rendered.Length > 0)
			{
				parts.Add(rendered);
			}
			inline = inline.NextSibling;
		}
		return MarkupText.Concat(parts);
	}

	private MString RenderContainerInline(ContainerInline container)
	=> RenderInlines(container.FirstChild);

	// Soft line breaks (IsHard=false) are word-wrap points in Markdown and should
	// render as spaces in terminal output, not newlines. EnableTrackTrivia appends
	// them to every paragraph; rendering them as "\n" would produce double-newlines
	// between document blocks. Only hard breaks (two trailing spaces or backslash)
	// produce actual newlines.
	private MString RenderLineBreak(LineBreakInline lineBreak)
	=> lineBreak.IsHard ? MarkupText.Plain("\n") : MarkupText.Plain(" ");
}
