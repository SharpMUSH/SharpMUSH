using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Renderers;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Markdig extension that turns custom-container blocks (<c>::: name arg</c>)
/// with a recognised directive name into client-side placeholder divs that the
/// portal hydrates with live data at display time:
/// <list type="bullet">
///   <item><c>::: category lore</c> — pages in a category</item>
///   <item><c>::: pagelist help</c> — pages in a namespace</item>
///   <item><c>::: recent 10</c> — recently updated pages (count clamped 1–50)</item>
///   <item><c>::: facts pf2e:tradition=arcane, show=pf2e:level</c> — the pages a fact query finds, as
///   <c>wikiquery()</c> takes its conditions; a query, never softcode</item>
/// </list>
/// Each directive renders as
/// <c>&lt;div class="wiki-directive" data-directive="…" data-arg="…"&gt;&lt;/div&gt;</c>.
/// Arguments are validated against a strict whitelist; invalid directives render
/// nothing. A callout (<c>:::warning[Bridge out]</c>, <see cref="WikiCallouts"/>) renders as a titled box, and
/// <c>:::spoiler[Title]</c> as a <c>details</c> element the reader opens. Containers with any other info string
/// keep the default Markdig custom-container rendering.
/// </summary>
public sealed class WikiDirectiveExtension : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline)
	{
		// No parser changes required — UseAdvancedExtensions already registers the
		// custom-container (:::) block parser. Only rendering is customised.
	}

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
	{
		if (renderer is not HtmlRenderer htmlRenderer)
			return;

		// Find and replace the default custom-container renderer with our subclass.
		var existing = htmlRenderer.ObjectRenderers.FindExact<HtmlCustomContainerRenderer>();
		if (existing is not null)
			htmlRenderer.ObjectRenderers.Remove(existing);

		htmlRenderer.ObjectRenderers.Insert(0, new WikiDirectiveContainerRenderer());
	}
}

/// <summary>
/// The live listing directives a wiki page's text may hold, and the arguments each accepts. The portal and the
/// game read the same rules, so a block one of them shows is a block the other shows.
/// </summary>
public static partial class WikiDirectives
{
	/// <summary>Maximum page count accepted by the <c>recent</c> directive.</summary>
	public const int MaxRecentCount = 50;

	/// <summary>Directive arguments: letters, digits, spaces, underscores, hyphens; max 64 chars.</summary>
	[GeneratedRegex(@"^[a-zA-Z0-9 _-]{0,64}$")]
	private static partial Regex ArgPattern();

	/// <summary>The <c>recent</c> argument: digits only.</summary>
	[GeneratedRegex(@"^\d{1,9}$")]
	private static partial Regex RecentArgPattern();

	/// <summary>The longest <c>facts</c> argument: four conditions and the settings a query takes fit well within it.</summary>
	private const int MaxFactsLength = 1024;

	/// <summary>Whether <paramref name="directive"/> names a live listing.</summary>
	public static bool IsDirective(string directive)
		=> directive.ToLowerInvariant() is "category" or "pagelist" or "recent" or "facts";

	/// <summary>
	/// <paramref name="arg"/> as <paramref name="directive"/> takes it (a <c>recent</c> count clamped to 1–50), or
	/// null when it is not one the directive accepts.
	/// </summary>
	public static string? Argument(string directive, string arg)
	{
		if (directive.Equals("recent", StringComparison.OrdinalIgnoreCase))
		{
			if (!RecentArgPattern().IsMatch(arg) || !int.TryParse(arg, out var count))
				return null;
			return Math.Clamp(count, 1, MaxRecentCount).ToString();
		}

		// A fact query is checked when it is answered, where its reason can be shown; here it only has to be one line.
		if (directive.Equals("facts", StringComparison.OrdinalIgnoreCase))
			return arg.Length is > 0 and <= MaxFactsLength && !arg.Any(char.IsControl) ? arg : null;

		return ArgPattern().IsMatch(arg) ? arg : null;
	}
}

/// <summary>
/// Replaces the default <see cref="HtmlCustomContainerRenderer"/> so that
/// containers whose info string is a known wiki directive emit a placeholder
/// <c>div.wiki-directive</c> instead of the default container markup.
/// All other custom containers delegate to the base (default) rendering.
/// </summary>
internal sealed class WikiDirectiveContainerRenderer : HtmlCustomContainerRenderer
{
	/// <summary>
	/// The wiki pipeline a title is rendered with: a title is one line of Markdown (<c>**bold**</c>, <c>`code`</c>,
	/// <c>[[links]]</c>). Built on first use, since this renderer is part of that pipeline.
	/// </summary>
	private static readonly Lazy<MarkdownPipeline> TitlePipeline = new(WikiMarkdigPipeline.CreatePipeline);

	/// <summary>Set on a container of a package README, whose title keeps only the links a README may.</summary>
	internal static readonly object ReadmeTitleKey = new();

	protected override void Write(HtmlRenderer renderer, CustomContainer container)
	{
		var fence = WikiFence.Of(container);
		if (WikiCallouts.Kind(fence.Name) is { } kind)
		{
			WriteCallout(renderer, container, kind, fence.Title);
			return;
		}

		if (WikiCallouts.IsSpoiler(fence.Name))
		{
			WriteSpoiler(renderer, container, fence.Title);
			return;
		}

		if (string.Equals(fence.Name, WikiEmbeds.Name, StringComparison.OrdinalIgnoreCase))
		{
			WriteEmbed(renderer, container);
			return;
		}

		var directive = container.Info?.Trim().ToLowerInvariant();

		if (directive is null || !WikiDirectives.IsDirective(directive))
		{
			// Unknown info string — keep the default custom-container rendering.
			base.Write(renderer, container);
			return;
		}

		var arg = WikiDirectives.Argument(directive, container.Arguments?.Trim() ?? string.Empty);
		if (arg is null)
			return; // Invalid argument — render nothing for this container.

		renderer.EnsureLine();
		if (renderer.EnableHtmlForBlock)
		{
			renderer.Write("<div class=\"wiki-directive\" data-directive=\"");
			renderer.Write(directive);
			renderer.Write("\" data-arg=\"");
			renderer.WriteEscape(arg);
			renderer.Write("\"></div>");
		}
		renderer.EnsureLine();
	}

	/// <summary>
	/// An embed as its answer says: the embedded text in a <c>section.wiki-embed</c> under a faint line linking the page
	/// it is from, the notice (or the author's own text) in a <c>div.wiki-embed</c>, or nothing. An embed answered for
	/// no reader, as a page is stored, is only its empty <see cref="WikiEmbeds.SlotClass"/> element.
	/// </summary>
	private static void WriteEmbed(HtmlRenderer renderer, CustomContainer container)
	{
		var answer = WikiEmbeds.AnswerOf(container);
		if (answer is WikiEmbedAnswer.Quiet || !renderer.EnableHtmlForBlock)
		{
			if (answer is WikiEmbedAnswer.Shown or WikiEmbedAnswer.Hidden) renderer.WriteChildren(container);
			return;
		}

		renderer.EnsureLine();
		switch (answer)
		{
			case WikiEmbedAnswer.Shown shown:
				renderer.Write("<section class=\"").Write(WikiEmbeds.BlockClass).Write("\">");
				renderer.WriteLine();
				if (shown.ShowSource)
				{
					renderer.Write("<p class=\"wiki-embed-source\"><a href=\"");
					renderer.WriteEscapeUrl(shown.Href);
					renderer.Write("\">From ");
					renderer.WriteEscape(shown.Title);
					if (shown.Section is { Length: > 0 } section)
					{
						renderer.Write(" \u203A ");
						renderer.WriteEscape(section);
					}

					renderer.Write("</a></p>");
					renderer.WriteLine();
				}

				renderer.WriteChildren(container);
				renderer.EnsureLine();
				renderer.Write("</section>");
				break;
			case WikiEmbedAnswer.Hidden:
				renderer.Write("<div class=\"").Write(WikiEmbeds.BlockClass).Write(" wiki-embed-hidden\" role=\"note\">");
				renderer.WriteLine();
				renderer.WriteChildren(container);
				renderer.EnsureLine();
				renderer.Write("</div>");
				break;
			default:
				renderer.Write("<div class=\"").Write(WikiEmbeds.SlotClass).Write("\"></div>");
				break;
		}

		renderer.EnsureLine();
	}

	/// <summary>A titled box: the kind's class names its colour and icon, the title its first line.</summary>
	private static void WriteCallout(HtmlRenderer renderer, CustomContainer container, WikiCalloutKind kind, string? title)
	{
		renderer.EnsureLine();
		if (renderer.EnableHtmlForBlock)
		{
			var name = WikiCallouts.Name(kind);
			renderer.Write("<div class=\"wiki-callout wiki-callout-").Write(name).Write("\" role=\"note\">");
			renderer.WriteLine();
			renderer.Write("<p class=\"wiki-callout-title\">");
			WriteTitle(renderer, container, title, WikiCallouts.DefaultTitle(kind));
			renderer.Write("</p>");
			renderer.WriteLine();
		}

		renderer.WriteChildren(container);
		if (renderer.EnableHtmlForBlock)
		{
			renderer.EnsureLine();
			renderer.Write("</div>");
		}

		renderer.EnsureLine();
	}

	/// <summary>
	/// A spoiler: a <c>details</c> element, closed until the reader opens it, its title the summary. Its body sits in
	/// <c>div.wiki-spoiler-body</c> so a surface that must not show it (the page a crawler is sent) can find it.
	/// </summary>
	private static void WriteSpoiler(HtmlRenderer renderer, CustomContainer container, string? title)
	{
		renderer.EnsureLine();
		if (renderer.EnableHtmlForBlock)
		{
			renderer.Write("<details class=\"wiki-spoiler\">");
			renderer.WriteLine();
			renderer.Write("<summary>");
			WriteTitle(renderer, container, title, WikiCallouts.DefaultSpoilerTitle);
			renderer.Write("</summary>");
			renderer.WriteLine();
			renderer.Write(WikiSpoilerHtml.BodyOpen);
			renderer.WriteLine();
		}

		renderer.WriteChildren(container);
		if (renderer.EnableHtmlForBlock)
		{
			renderer.EnsureLine();
			renderer.Write("</div>");
			renderer.WriteLine();
			renderer.Write("</details>");
		}

		renderer.EnsureLine();
	}

	/// <summary>
	/// <paramref name="title"/> as one line of Markdown, or <paramref name="fallback"/> when the fence gives none. A
	/// title that Markdown reads as anything but a paragraph (<c>1. First</c>, <c># x</c>) is written as its text.
	/// </summary>
	private static void WriteTitle(HtmlRenderer renderer, CustomContainer container, string? title, string fallback)
	{
		if (string.IsNullOrWhiteSpace(title))
		{
			renderer.WriteEscape(fallback);
			return;
		}

		var document = Markdown.Parse(title, TitlePipeline.Value);
		if (container.GetData(ReadmeTitleKey) is true) WikiMarkdigPipeline.UnlinkUnreachable(document);
		var html = document.ToHtml(TitlePipeline.Value).Trim();
		if (html.StartsWith("<p>", StringComparison.Ordinal) && html.EndsWith("</p>", StringComparison.Ordinal)
			&& html.IndexOf("<p>", 3, StringComparison.Ordinal) < 0)
		{
			renderer.Write(html[3..^4]);
			return;
		}

		renderer.WriteEscape(title);
	}
}

/// <summary>Where a spoiler's body sits in a page's rendered HTML, and that HTML with every spoiler's body taken out.</summary>
public static class WikiSpoilerHtml
{
	/// <summary>The tag that opens a spoiler's body. Wiki source cannot write it: raw HTML is off.</summary>
	public const string BodyOpen = "<div class=\"wiki-spoiler-body\">";

	/// <summary>
	/// <paramref name="html"/> with each spoiler's body removed, its summary kept: the page as a crawler or a link
	/// preview may see it.
	/// </summary>
	public static string WithoutBodies(string html)
	{
		var result = new System.Text.StringBuilder(html.Length);
		var position = 0;
		while (html.IndexOf(BodyOpen, position, StringComparison.Ordinal) is var start and >= 0)
		{
			result.Append(html, position, start - position);
			position = EndOfDiv(html, start + BodyOpen.Length);
		}

		return result.Append(html, position, html.Length - position).ToString();
	}

	/// <summary>The index just past the <c>&lt;/div&gt;</c> closing a <c>div</c> whose contents start at <paramref name="from"/>.</summary>
	private static int EndOfDiv(string html, int from)
	{
		var depth = 1;
		var at = from;
		while (depth > 0)
		{
			var open = html.IndexOf("<div", at, StringComparison.Ordinal);
			var close = html.IndexOf("</div>", at, StringComparison.Ordinal);
			if (close < 0) return html.Length;
			if (open >= 0 && open < close)
			{
				depth++;
				at = open + 4;
			}
			else
			{
				depth--;
				at = close + "</div>".Length;
			}
		}

		return at;
	}
}
