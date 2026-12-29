using Markdig;
using Markdig.Helpers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text;

namespace SharpMUSH.Library.Services;

/// <summary>
/// A wiki page's sections. A section starts at a top-level heading and runs to the next top-level heading of the same
/// or a higher level, so the deeper headings under it are part of it. A heading inside a block (<c>::: center</c>, a
/// callout, a list) starts nothing: a section is always a run of whole top-level blocks.
/// </summary>
/// <remarks>
/// A heading is named by its id: the one the wiki gives it from its text (<c>## Where they live</c> is
/// <c>where-they-live</c>, a second heading with the same text <c>where-they-live-1</c>), or the one pinned with
/// <c>{#id}</c>. A link may also name it by its text, <c>[[Help:Dragons#Where they live]]</c>, which reads as the same id.
/// </remarks>
public static class WikiSections
{
	private static readonly Lazy<MarkdownPipeline> Pipeline = new(WikiMarkdigPipeline.CreatePipeline);

	/// <summary>
	/// The id <paramref name="anchor"/> names, as a link writes it into an address: the heading's text made into an id
	/// the way the wiki makes one (<c>Where they live</c> is <c>where-they-live</c>). An id is unchanged by it.
	/// </summary>
	public static string AnchorId(string anchor) => LinkHelper.Urilize(anchor.Trim(), true);

	/// <summary>
	/// How a link names <paramref name="heading"/>: its id (<see cref="AnchorId"/>), or, for a heading whose text makes
	/// no id (<c>## 2026</c>), the text itself, which <see cref="Find"/> still matches.
	/// </summary>
	public static string Anchor(string heading) => AnchorId(heading) is { Length: > 0 } id ? id : heading.Trim();

	/// <summary><see cref="Anchor"/> as the fragment of an address, after its <c>#</c>.</summary>
	public static string Fragment(string heading) => Uri.EscapeDataString(Anchor(heading));

	/// <summary>The id <paramref name="heading"/> was given, from its text or its <c>{#id}</c>; empty when it has none.</summary>
	public static string Id(HeadingBlock heading) => heading.GetAttributes().Id ?? string.Empty;

	/// <summary>
	/// The top-level heading of <paramref name="document"/> that <paramref name="anchor"/> names: by its id as written,
	/// by the id the anchor reads as (<see cref="AnchorId"/>), or by its text, which still names a heading whose id is
	/// pinned with <c>{#id}</c>. Null when no heading has it.
	/// </summary>
	public static HeadingBlock? Find(MarkdownDocument document, string anchor)
	{
		var headings = document.OfType<HeadingBlock>().ToList();
		var trimmed = anchor.Trim();
		var id = AnchorId(trimmed);
		// A name that makes no id (2026) is matched by the heading's text as written.
		if (id.Length == 0)
			return headings.FirstOrDefault(heading => heading.Inline is { } inline
				&& string.Equals(Text(inline), trimmed, StringComparison.OrdinalIgnoreCase));
		return headings.FirstOrDefault(heading => string.Equals(Id(heading), trimmed, StringComparison.Ordinal))
			?? headings.FirstOrDefault(heading => string.Equals(AnchorId(Id(heading)), id, StringComparison.Ordinal))
			?? headings.FirstOrDefault(heading => heading.Inline is { } inline && string.Equals(AnchorId(Text(inline)), id, StringComparison.Ordinal));
	}

	/// <summary>
	/// The Markdown of the section <paramref name="anchor"/> names in <paramref name="markdown"/>, heading line first,
	/// as written, followed by the page's link reference definitions from outside it; null when no top-level heading has that name. <paramref name="untilAny"/> ends it at the next heading
	/// of any level instead of the next of the same or a higher one.
	/// </summary>
	public static WikiSection? Cut(string markdown, string anchor, bool untilAny = false)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		var document = Markdown.Parse(markdown, Pipeline.Value);
		if (Find(document, anchor) is not { } heading) return null;

		var end = document.Skip(document.IndexOf(heading) + 1)
			.OfType<HeadingBlock>()
			.FirstOrDefault(next => untilAny || next.Level <= heading.Level) is { } stop
				? stop.Span.Start
				: markdown.Length;
		var title = heading.Inline is { } inline ? Text(inline) : string.Empty;
		// A reference link in the section ([map][atlas]) needs its definition, which may sit anywhere on the page:
		// the page's definitions outside the section follow it, so the section reads as it does on the page.
		var definitions = document.Descendants<LinkReferenceDefinition>()
			.Where(definition => !definition.Span.IsEmpty && (definition.Span.End < heading.Span.Start || definition.Span.Start >= end))
			.Select(definition => markdown[definition.Span.Start..Math.Min(definition.Span.End + 1, markdown.Length)].Trim())
			.Where(text => text.Length > 0)
			.ToList();
		var body = markdown[heading.Span.Start..end].TrimEnd();
		return new WikiSection(Id(heading), title, heading.Level,
			(definitions.Count == 0 ? body : $"{body}\n\n{string.Join("\n", definitions)}") + "\n");
	}

	/// <summary>
	/// The plain text of the first paragraph of <paramref name="markdown"/>, for a sentence or two about the page. Headings,
	/// pictures, callouts, spoilers, embeds and lists are passed over; empty when there is no paragraph.
	/// </summary>
	public static string Opening(string markdown)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		return Markdown.Parse(markdown, Pipeline.Value)
			.OfType<ParagraphBlock>()
			.Select(paragraph => paragraph.Inline is { } inline ? Text(inline, pictures: false) : string.Empty)
			.FirstOrDefault(text => text.Length > 0) ?? string.Empty;
	}

	// The heading's text as a reader sees it: a link gives its words, never its markup.
	private static string Text(ContainerInline inline, bool pictures = true)
	{
		var text = new StringBuilder();
		Append(inline, text, pictures);
		return text.ToString().Trim();
	}

	private static void AppendSlice(StringSlice slice, StringBuilder text)
	{
		if (slice.Length > 0)
			text.Append(slice.Text, slice.Start, slice.Length);
	}

	private static void Append(Inline inline, StringBuilder text, bool pictures)
	{
		switch (inline)
		{
			case WikiLinkInline link:
				text.Append(link.DisplayText ?? link.Title);
				break;
			case LiteralInline literal:
				AppendSlice(literal.Content, text);
				break;
			case CodeInline code:
				text.Append(code.Content);
				break;
			case HtmlEntityInline entity:
				AppendSlice(entity.Transcoded, text);
				break;
			case LineBreakInline:
				text.Append(' ');
				break;
			case LinkInline { IsImage: true } when !pictures:
				break;
			case ContainerInline container:
				foreach (var child in container) Append(child, text, pictures);
				break;
		}
	}
}

/// <summary>One section of a wiki page, cut by <see cref="WikiSections.Cut"/>.</summary>
/// <param name="Id">Its heading's id.</param>
/// <param name="Title">Its heading's text.</param>
/// <param name="Level">Its heading's level, 1 to 6.</param>
/// <param name="Markdown">Its Markdown, heading line first, as the page writes it.</param>
public sealed record WikiSection(string Id, string Title, int Level, string Markdown);
