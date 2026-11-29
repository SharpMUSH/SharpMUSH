using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Renderers.Html;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Softcode;
using SharpMUSH.Library.Services.Interfaces;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

/// <summary>
/// Renders a help entry to HTML for the web portal, from the same markdown and through the same
/// syntax extensions the terminal renderer uses (<see cref="RecursiveMarkdownHelper.ConfigureHelpSyntax"/>).
/// </summary>
/// <remarks>
/// The one thing that has to differ is what a topic reference points at. In game, <c>[@mail]</c>
/// becomes an OSC 8 hyperlink whose target is the command <c>help @mail</c>; in a browser it has to
/// become a portal URL. So this renderer parses with the shared extensions and then rewrites the
/// synthetic <c>help &lt;topic&gt;</c> URLs the parser produced, rather than re-deciding what a
/// topic link is.
/// <para>
/// Raw HTML is <b>not</b> disabled. Unlike wiki pages, help files are not user-authored content —
/// they ship with the server, and the index deliberately uses <c>&lt;br&gt;</c> for its layout.
/// Anyone who can edit <c>TextFiles/</c> already has the server's filesystem.
/// </para>
/// </remarks>
public static class HelpHtmlRenderer
{
	/// <summary>The URL scheme the shared <c>[topic]</c> parser emits: <c>help &lt;topic&gt;</c>.</summary>
	private const string TopicUrlPrefix = "help ";

	private static readonly MarkdownPipeline Pipeline =
		RecursiveMarkdownHelper.ConfigureHelpSyntax(new MarkdownPipelineBuilder().UseAutoLinks()).Build();

	/// <summary>The class a header-less table gets: a list of names in columns, drawn without borders.</summary>
	public const string ListTableClass = "help-list";

	/// <summary>The class a paragraph laid out in columns of spaces gets, so the portal sets it monospaced.</summary>
	public const string AlignedClass = "help-aligned";

	/// <summary>The class of the spaces that indent a line inside a paragraph, which the portal keeps as written.</summary>
	public const string IndentClass = "help-indent";

	/// <summary>The class of the list an index's two-column list table becomes (<see cref="RenderIndexToHtml"/>).</summary>
	public const string CardsClass = "help-cards";

	/// <summary>The table of contents' visible label, which also names its landmark.</summary>
	public const string ContentsLabel = "Contents";

	/// <summary>A gap of three or more spaces inside a line: text lined up in columns.</summary>
	private static readonly Regex WideGap = new(@"\S {3,}\S", RegexOptions.Compiled);

	/// <summary>A gap of two or more spaces inside a line.</summary>
	private static readonly Regex Gap = new(@"\S {2,}\S", RegexOptions.Compiled);

	/// <summary>
	/// Renders help markdown to an HTML fragment.
	/// </summary>
	/// <param name="markdown">The entry body as the resolver returned it.</param>
	/// <param name="topicHref">
	/// Maps a topic name to the URL a reader should be sent to. Called for every <c>[topic]</c>
	/// reference in the body; return <see langword="null"/> to leave the reference as plain text.
	/// </param>
	/// <param name="article">The article the entry belongs to, whose sections get ids and a table of contents.</param>
	/// <param name="parser">
	/// Colours <c>sharp</c> code blocks with the semantic tokens the terminal colours them by
	/// (<see cref="SharpCodeLine"/>); without one they stay plain.
	/// </param>
	public static string RenderToHtml(string markdown, Func<string, string?> topicHref, HelpArticle? article = null,
		IMUSHCodeParser? parser = null) =>
		Render(markdown, topicHref, article, cards: false, parser);

	/// <summary>
	/// Renders a corpus's index entry to HTML, as <see cref="RenderToHtml"/> does, except that each list table of
	/// two columns, a description beside the topic it names (<c>| How to read the help files: | help [newbie] |</c>),
	/// becomes a list of cards (<see cref="CardsClass"/>): the description as the card's name, the topic or command
	/// below it, the whole card a link when the row links a topic.
	/// </summary>
	public static string RenderIndexToHtml(string markdown, Func<string, string?> topicHref) =>
		Render(markdown, topicHref, null, cards: true, parser: null);

	private static string Render(string markdown, Func<string, string?> topicHref, HelpArticle? article, bool cards,
		IMUSHCodeParser? parser)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		ArgumentNullException.ThrowIfNull(topicHref);

		var document = Markdown.Parse(markdown, Pipeline);
		KeepTagsAsText(document);
		if (parser is not null)
		{
			HighlightSharpCode(document, parser);
		}
		var sectionLabels = new Dictionary<string, string>(StringComparer.Ordinal);
		if (article is not null)
		{
			foreach (var heading in document.OfType<HeadingBlock>())
			{
				var section = article.Sections.FirstOrDefault(section =>
					section.Heading == HelpArticleParser.HeadingText(markdown, heading));
				if (section is not null)
				{
					heading.GetAttributes().Id = section.Id;
					sectionLabels[section.Id] = HeadingLabel(heading.Inline?.FirstChild);
				}
			}
		}

		foreach (var table in document.Descendants<Table>().ToList())
		{
			MarkHeaderlessList(table);
		}

		foreach (var paragraph in document.Descendants<ParagraphBlock>().ToList())
		{
			KeepTerminalSpacing(paragraph, markdown);
		}

		foreach (var link in document.Descendants<LinkInline>())
		{
			if (link.Url?.StartsWith(TopicUrlPrefix, StringComparison.Ordinal) == true)
			{
				var topic = link.Url[TopicUrlPrefix.Length..];
				link.Url = topicHref(topic) ?? string.Empty;
			}
			else if (!link.IsImage && Uri.TryCreate(link.Url, UriKind.Absolute, out var external)
				&& external.Scheme is "http" or "https")
			{
				var attributes = link.GetAttributes();
				attributes.Properties?.RemoveAll(property =>
					property.Key.Equals("target", StringComparison.OrdinalIgnoreCase)
					|| property.Key.Equals("rel", StringComparison.OrdinalIgnoreCase));
				attributes.AddProperty("target", "_blank");
				attributes.AddProperty("rel", "noopener noreferrer");
			}
		}

		if (cards)
		{
			foreach (var table in document.Descendants<Table>().Where(IsCardList).ToList())
			{
				var parent = table.Parent!;
				var at = parent.IndexOf(table);
				parent.RemoveAt(at);
				parent.Insert(at, new HtmlBlock(null)
				{
					Type = HtmlBlockType.NonInterruptingBlock,
					Lines = new StringLineGroup(Cards(table))
				});
			}
		}

		if (article is { Sections.Count: > 0 })
		{
			// Under the article's title, so a page that shows the title itself can still drop the repeat.
			var at = document.FirstOrDefault() is HeadingBlock { Level: 1 } ? 1 : 0;
			document.Insert(at, new HtmlBlock(null)
			{
				Type = HtmlBlockType.NonInterruptingBlock,
				Lines = new StringLineGroup(Contents(article, topicHref, sectionLabels))
			});
		}

		var writer = new StringWriter();
		var renderer = new HtmlRenderer(writer);
		Pipeline.Setup(renderer);
		renderer.Render(document);
		writer.Flush();
		return writer.ToString();
	}

	/// <summary>The class prefix of a coloured softcode token: <c>sx-function</c>, <c>sx-number</c>, ...</summary>
	public const string TokenClassPrefix = "sx-";

	/// <summary>The class a built-in function's name gets as well, which the terminal sets bold.</summary>
	public const string BuiltinClass = "sx-builtin";

	/// <summary>
	/// How many depth classes a matched delimiter cycles through (<c>sx-depth-0</c> to <c>sx-depth-2</c>),
	/// as many as the terminal's depth colours (<see cref="SemanticTokenAnsiPalette.BracketDepthColorCount"/>).
	/// </summary>
	private static readonly int BracketDepthClasses = SemanticTokenAnsiPalette.BracketDepthColorCount;

	/// <summary>
	/// Replaces each <c>sharp</c> fenced code block with the HTML Markdig writes for it, its tokens wrapped
	/// in <see cref="TokenClassPrefix"/> spans. The portal colours those classes from the theme's syntax tokens.
	/// </summary>
	private static void HighlightSharpCode(MarkdownDocument document, IMUSHCodeParser parser)
	{
		foreach (var fenced in document.Descendants<FencedCodeBlock>()
			.Where(block => string.Equals(block.Info, "sharp", StringComparison.OrdinalIgnoreCase) && block.Parent is not null)
			.ToList())
		{
			var lines = fenced.Lines.Lines?.Take(fenced.Lines.Count).Where(line => line.Slice.Text != null)
				.Select(line => RecursiveMarkdownRenderer.FencedLine(fenced, line)) ?? [];
			var html = new StringBuilder("<pre><code class=\"language-sharp\">");
			AppendSharpLines(html, parser, lines);
			html.Append("</code></pre>");

			var parent = fenced.Parent!;
			var at = parent.IndexOf(fenced);
			parent.RemoveAt(at);
			parent.Insert(at, new HtmlBlock(null)
			{
				Type = HtmlBlockType.NonInterruptingBlock,
				Lines = new StringLineGroup(html.ToString())
			});
		}
	}

	/// <summary>
	/// The inside of a <c>&lt;code&gt;</c> element for <paramref name="code"/>, a <c>sharp</c> block's text:
	/// every character HTML-encoded, each token in its <see cref="TokenClassPrefix"/> span. The portal
	/// colours a <c>sharp</c> block it rendered itself (a wiki page, the help drawer) with this.
	/// </summary>
	public static string HighlightSharp(string code, IMUSHCodeParser parser)
	{
		ArgumentNullException.ThrowIfNull(code);
		ArgumentNullException.ThrowIfNull(parser);
		var html = new StringBuilder();
		var text = code.EndsWith('\n') ? code[..^1] : code;
		AppendSharpLines(html, parser, text.Split('\n').Select(line => line.TrimEnd('\r')));
		return html.ToString();
	}

	private static void AppendSharpLines(StringBuilder html, IMUSHCodeParser parser, IEnumerable<string> lines)
	{
		foreach (var line in lines)
		{
			AppendSharpLine(html, SharpCodeLine.Parse(parser, line));
			html.Append('\n');
		}
	}

	/// <summary>
	/// Writes one code line: the prompt plain, each token in its class's span, and any text no token
	/// covers plain, so a token list that does not tile the line loses no characters. Plain text tokens
	/// stay unwrapped, as the terminal leaves them uncoloured, and neighbouring tokens of one class share a span.
	/// </summary>
	private static void AppendSharpLine(StringBuilder html, SharpCodeLine line)
	{
		html.Append(WebUtility.HtmlEncode(line.Prompt));
		var code = line.Code;
		var runs = new List<(int Start, int End, string? Class)>();
		var depths = line.Brackets.ToDictionary(bracket => bracket.Offset, bracket => bracket.Depth);
		var cursor = 0;
		foreach (var token in line.Tokens.Where(token => token.Range.Start.Line == 0))
		{
			var start = Math.Clamp(token.Range.Start.Character, cursor, code.Length);
			var end = token.Range.End.Line == 0 ? Math.Clamp(token.Range.End.Character, start, code.Length) : code.Length;
			if (end <= cursor)
			{
				continue;
			}
			AddRuns(runs, cursor, start, null, depths);
			AddRuns(runs, start, end, TokenClasses(token), depths);
			cursor = end;
		}
		AddRuns(runs, cursor, code.Length, null, depths);

		foreach (var (start, end, classes) in runs)
		{
			var text = WebUtility.HtmlEncode(code[start..end]);
			html.Append(classes is null ? text : $"<span class=\"{classes}\">{text}</span>");
		}
	}

	/// <summary>
	/// Adds <paramref name="start"/>..<paramref name="end"/> in <paramref name="classes"/>, except that each
	/// matched delimiter in it takes its depth's class, as <c>@examine</c> colours it in a terminal.
	/// </summary>
	private static void AddRuns(List<(int Start, int End, string? Class)> runs, int start, int end, string? classes,
		Dictionary<int, int> depths)
	{
		var from = start;
		for (var at = start; at < end; at++)
		{
			if (!depths.TryGetValue(at, out var depth))
			{
				continue;
			}
			AddRun(runs, from, at, classes);
			AddRun(runs, at, at + 1, $"{TokenClassPrefix}depth-{depth % BracketDepthClasses}");
			from = at + 1;
		}
		AddRun(runs, from, end, classes);
	}

	private static void AddRun(List<(int Start, int End, string? Class)> runs, int start, int end, string? classes)
	{
		if (end <= start)
		{
			return;
		}
		if (runs.Count > 0 && runs[^1].End == start && runs[^1].Class == classes)
		{
			runs[^1] = (runs[^1].Start, end, classes);
			return;
		}
		runs.Add((start, end, classes));
	}

	/// <summary>The classes of a token's span, or <see langword="null"/> for text the terminal leaves uncoloured.</summary>
	private static string? TokenClasses(SemanticToken token) => token.TokenType switch
	{
		SemanticTokenType.Text => null,
		SemanticTokenType.Function when token.Modifiers.HasFlag(SemanticTokenModifier.DefaultLibrary) =>
			$"{TokenClassPrefix}{TokenClass(token.TokenType)} {BuiltinClass}",
		_ => TokenClassPrefix + TokenClass(token.TokenType)
	};

	/// <summary>A token type as a class name: <c>UserFunction</c> is <c>user-function</c>.</summary>
	private static string TokenClass(SemanticTokenType type) =>
		Regex.Replace(type.ToString(), "(?<=[a-z])(?=[A-Z])", "-").ToLowerInvariant();

	/// <summary>A headerless list table (<see cref="MarkHeaderlessList"/>) whose every row is two cells.</summary>
	private static bool IsCardList(Table table) =>
		table.Parent is not null
		&& table.GetAttributes().Classes?.Contains(ListTableClass) == true
		&& table.OfType<TableRow>().Any()
		&& table.OfType<TableRow>().All(row => row.Count == 2);

	/// <summary>
	/// The rows of <paramref name="table"/> as cards: the first cell's text, without the colon that ends it in a
	/// terminal, over the second's. A second cell that links a topic makes the card that link.
	/// </summary>
	private static string Cards(Table table)
	{
		var html = new StringBuilder($"<ul class=\"{CardsClass}\">");
		foreach (var row in table.OfType<TableRow>())
		{
			var name = WebUtility.HtmlEncode(CellText(row[0]).Trim().TrimEnd(':').TrimEnd());
			var target = WebUtility.HtmlEncode(CellText(row[1]).Trim());
			var href = row[1].Descendants<LinkInline>().Select(link => link.Url).FirstOrDefault(url => !string.IsNullOrEmpty(url));
			var body = $"<span class=\"help-card-name\">{name}</span><span class=\"help-card-target\">{target}</span>";
			html.Append(href is null
				? $"<li><span class=\"help-card\">{body}</span></li>"
				: $"<li><a class=\"help-card\" href=\"{WebUtility.HtmlEncode(href)}\">{body}</a></li>");
		}
		return html.Append("</ul>").ToString();
	}

	/// <summary>A cell's text as a reader sees it: literals, code and link labels, without markup.</summary>
	private static string CellText(Block cell)
	{
		var text = new StringBuilder();
		foreach (var paragraph in cell.Descendants<ParagraphBlock>())
		{
			foreach (var inline in paragraph.Inline?.Descendants<Inline>() ?? [])
			{
				switch (inline)
				{
					case LiteralInline literal:
						text.Append(literal.Content);
						break;
					case CodeInline code:
						text.Append(code.Content);
						break;
					case HtmlEntityInline entity:
						text.Append(entity.Transcoded);
						break;
					case AutolinkInline autolink:
						text.Append(autolink.Url);
						break;
					case LineBreakInline:
						text.Append(' ');
						break;
				}
			}
		}
		return text.ToString();
	}

	/// <summary>The article's table of contents: a labelled nav linking each declared section.</summary>
	private static string Contents(HelpArticle article, Func<string, string?> topicHref, Dictionary<string, string> sectionLabels)
	{
		var href = WebUtility.HtmlEncode(topicHref(article.Lookup) ?? string.Empty);
		return $"<nav class=\"help-toc\" aria-label=\"{ContentsLabel}\"><span class=\"help-toc-label\">{ContentsLabel}</span><ol>"
			+ string.Concat(article.Sections.Select(section =>
				$"<li><a href=\"{href}#{WebUtility.HtmlEncode(section.Id)}\">{WebUtility.HtmlEncode(sectionLabels.GetValueOrDefault(section.Id, section.Heading))}</a></li>"))
			+ "</ol></nav>";
	}

	/// <summary>
	/// Turns raw HTML that is not markup (<see cref="RecursiveMarkdownRenderer.IsMarkupTag"/>) back into
	/// the text it was written as, as the terminal prints it. Helpfiles write argument names as tags,
	/// <c>*&lt;width&gt;*</c>: passed through, a browser hides them as unknown elements, and
	/// <c>&lt;title&gt;</c> or <c>&lt;body&gt;</c> swallow the rest of the page. A line that opens with
	/// such a tag starts an HTML block, which becomes a paragraph of its lines.
	/// </summary>
	private static void KeepTagsAsText(MarkdownDocument document)
	{
		foreach (var html in document.Descendants<HtmlInline>().Where(html => !RecursiveMarkdownRenderer.IsMarkupTag(html.Tag)).ToList())
		{
			html.ReplaceBy(new LiteralInline(html.Tag));
		}

		foreach (var block in document.Descendants<HtmlBlock>().Where(block => block.Type != HtmlBlockType.Comment).ToList())
		{
			if (block.Parent is not { } parent)
			{
				continue;
			}

			var inline = new ContainerInline();
			for (var i = 0; i < block.Lines.Count; i++)
			{
				if (i > 0)
				{
					inline.AppendChild(new HtmlInline("<br>"));
				}
				inline.AppendChild(new LiteralInline(block.Lines.Lines[i].Slice.ToString()));
			}

			var index = parent.IndexOf(block);
			parent.RemoveAt(index);
			parent.Insert(index, new ParagraphBlock { Inline = inline, Column = block.Column, Span = block.Span });
		}
	}

	/// <summary>
	/// A table whose header cells are all empty is a list laid out in columns, such as the topic index.
	/// The terminal prints it without borders or a header line (<see cref="RecursiveMarkdownRenderer"/>),
	/// so the empty header row is dropped here and the table marked <see cref="ListTableClass"/>.
	/// </summary>
	private static void MarkHeaderlessList(Table table)
	{
		var headers = table.OfType<TableRow>().Where(row => row.IsHeader).ToList();
		if (headers.Count == 0 || headers.SelectMany(row => row.OfType<TableCell>())
			.Any(cell => cell.Descendants<ParagraphBlock>().Any(paragraph => paragraph.Inline?.FirstChild is not null)))
		{
			return;
		}
		foreach (var header in headers)
		{
			table.Remove(header);
		}
		table.GetAttributes().AddClass(ListTableClass);
	}

	/// <summary>
	/// Shapes a paragraph so a browser lays it out the way the terminal renderer does. The portal shows
	/// paragraphs with <c>white-space: pre-wrap</c>, because helpfiles line text up with runs of spaces
	/// that a browser would otherwise collapse to one. That only works if the paragraph's HTML carries no
	/// newline the terminal would not print, so each line break becomes what the terminal makes of it: a
	/// soft break is a space, a soft break right after a <c>&lt;br&gt;</c> is nothing, and a hard break
	/// is a <c>&lt;br&gt;</c> with no newline after it. The first line, and each line that starts after a
	/// break, keeps the indentation the terminal prints (<see cref="Lead"/>, <see cref="Indentation"/>).
	/// A paragraph whose lines are columns of spaces is marked <see cref="AlignedClass"/>, since the
	/// columns only line up in a monospaced font.
	/// </summary>
	private static void KeepTerminalSpacing(ParagraphBlock paragraph, string markdown)
	{
		if (paragraph.Inline is null)
		{
			return;
		}

		var lead = Lead(paragraph);
		if (lead > 0 && paragraph.Inline.FirstChild is { } first)
		{
			first.InsertBefore(new HtmlInline(IndentSpan(lead)));
		}

		foreach (var lineBreak in paragraph.Inline.Descendants<LineBreakInline>().ToList())
		{
			if (lineBreak.IsHard)
			{
				lineBreak.ReplaceBy(new HtmlInline("<br />" + Indentation(paragraph, lineBreak, markdown)));
			}
			else if (lineBreak.PreviousSibling is HtmlInline { Tag: var tag } && IsBreakTag(tag))
			{
				var indentation = Indentation(paragraph, lineBreak, markdown);
				if (indentation.Length > 0)
				{
					lineBreak.ReplaceBy(new HtmlInline(indentation));
				}
				else
				{
					lineBreak.Remove();
				}
			}
			else
			{
				lineBreak.ReplaceBy(new LiteralInline(" "));
			}
		}

		var lines = new StringBuilder();
		AppendLineText(paragraph.Inline.FirstChild, lines);
		var text = lines.ToString().Split('\n');
		if (text.Any(WideGap.IsMatch) || text.Length > 1 && text.Any(Gap.IsMatch))
		{
			paragraph.GetAttributes().AddClass(AlignedClass);
		}
	}

	/// <summary>
	/// The indentation of the line a break starts, as HTML. Markdig drops the spaces that open each line
	/// of a paragraph, but the terminal prints them, and helpfiles use them to set a syntax line or an
	/// example under the sentence that introduces it. A paragraph inside a list item or a container counts
	/// from its own column, so it keeps only what its lines add (<see cref="Lead"/>). It is
	/// a <see cref="IndentClass"/> span the portal shows as written, since a list item is not laid out
	/// with <c>white-space: pre-wrap</c> and would collapse the spaces.
	/// </summary>
	private static string Indentation(ParagraphBlock paragraph, LineBreakInline lineBreak, string markdown)
	{
		var newline = lineBreak.Span.Start < 0 || lineBreak.Span.Start >= markdown.Length
			? -1
			: markdown.IndexOf('\n', lineBreak.Span.Start);
		if (newline < 0)
		{
			return string.Empty;
		}

		var column = 0;
		for (var i = newline + 1; i < markdown.Length; i++)
		{
			if (markdown[i] == ' ')
			{
				column++;
			}
			else if (markdown[i] == '\t')
			{
				column += 4 - column % 4;
			}
			else
			{
				break;
			}
		}

		var indent = column - paragraph.Column + Lead(paragraph);
		return indent > 0 ? IndentSpan(indent) : string.Empty;
	}

	/// <summary>
	/// How far a paragraph's first line is indented as the terminal prints it. A paragraph at the top of
	/// the entry keeps the column it is written at, as the help index's indented groups are; inside a
	/// list item or a container the indentation is the container's layout, so it counts from there.
	/// </summary>
	private static int Lead(ParagraphBlock paragraph) => paragraph.Parent is MarkdownDocument ? paragraph.Column : 0;

	private static string IndentSpan(int width) => $"<span class=\"{IndentClass}\">{new string(' ', width)}</span>";

	private static bool IsBreakTag(string tag) =>
		tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase) && tag.Length > 3 && tag[3] is '>' or '/' or ' ';

	/// <summary>The paragraph's text as a reader sees it, one <c>\n</c> per <c>&lt;br&gt;</c>.</summary>
	private static void AppendLineText(Inline? inline, StringBuilder text)
	{
		for (var child = inline; child is not null; child = child.NextSibling)
		{
			switch (child)
			{
				case LiteralInline literal:
					text.Append(literal.Content.AsSpan());
					break;
				case CodeInline code:
					text.Append(code.Content);
					break;
				case HtmlEntityInline entity:
					text.Append(entity.Transcoded.AsSpan());
					break;
				case HtmlInline html when IsBreakTag(html.Tag):
					text.Append('\n');
					break;
				case ContainerInline container:
					AppendLineText(container.FirstChild, text);
					break;
			}
		}
	}

	private static string HeadingLabel(Inline? inline)
	{
		var text = new StringBuilder();
		for (var child = inline; child is not null; child = child.NextSibling)
		{
			text.Append(child switch
			{
				LiteralInline literal => literal.Content.ToString(),
				CodeInline code => code.Content,
				HtmlEntityInline entity => entity.Transcoded.ToString(),
				AutolinkInline link => link.Url,
				LineBreakInline => " ",
				ContainerInline container => HeadingLabel(container.FirstChild),
				_ => string.Empty
			});
		}
		return text.ToString();
	}

	/// <summary>
	/// Strips markup to readable text — used for prerender meta descriptions and search snippets.
	/// </summary>
	public static string ExtractPlainText(string markdown, int maxLength = 300)
	{
		ArgumentNullException.ThrowIfNull(markdown);

		var document = Markdown.Parse(markdown, Pipeline);
		KeepTagsAsText(document);
		var sb = new StringBuilder();

		foreach (var literal in document.Descendants<LiteralInline>())
		{
			if (sb.Length > 0 && sb[^1] != ' ')
			{
				sb.Append(' ');
			}
			sb.Append(literal.Content);
			if (sb.Length >= maxLength)
			{
				break;
			}
		}

		var text = sb.ToString().Trim();
		return text.Length <= maxLength ? text : text[..maxLength].TrimEnd() + "…";
	}
}
