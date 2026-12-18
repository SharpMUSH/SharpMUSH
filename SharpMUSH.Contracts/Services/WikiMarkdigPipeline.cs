using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Factory and rendering utilities for the SharpMUSH wiki Markdig pipeline.
/// </summary>
/// <remarks>
/// Thread-safe: the pipeline and the pipeline instance are immutable after creation.
/// Create a single instance and reuse it for the lifetime of the application.
/// </remarks>
public sealed class WikiMarkdigPipeline
{
	private readonly MarkdownPipeline _pipeline;

	/// <summary>
	/// Initialises the pipeline with all wiki-required extensions enabled.
	/// </summary>
	public WikiMarkdigPipeline()
	{
		_pipeline = CreatePipeline();
	}

	/// <summary>
	/// Builds a <see cref="MarkdownPipeline"/> with the extensions required for
	/// wiki rendering:
	/// <list type="bullet">
	///   <item>Advanced extensions (tables, task lists, auto-links, pipe tables, emphasis extras)</item>
	///   <item><see cref="WikiLinkExtension"/> for <c>[[page]]</c> links</item>
	///   <item><see cref="WikiImageExtension"/> for lazy-loading, lightbox-ready images</item>
	///   <item><see cref="WikiTableExtension"/> for keyboard-scrollable wide tables</item>
	///   <item><see cref="WikiDirectiveExtension"/> for dynamic-listing directives
	///     (<c>::: category …</c>, <c>::: pagelist …</c>, <c>::: recent N</c>)</item>
	///   <item><see cref="MarkdownFlexExtension"/> for <c>flex</c> / <c>item</c> layouts</item>
	///   <item>DisableHtml — raw HTML in wiki source is blocked for security</item>
	///   <item><see cref="WikiSafetyExtension"/> — attribute blocks and link URLs cannot carry script either</item>
	/// </list>
	/// </summary>
	public static MarkdownPipeline CreatePipeline() =>
		new MarkdownPipelineBuilder()
			.UseAdvancedExtensions()
			.Use<WikiLinkExtension>()
			.Use<WikiArgumentExtension>()
			.Use<WikiImageExtension>()
			.Use<WikiTableExtension>()
			.Use<WikiDirectiveExtension>()
			.UseFlexLayout()
			.DisableHtml()
			.Use<WikiSafetyExtension>()
			.Build();

	/// <summary>
	/// Renders a Markdown string to HTML using the wiki pipeline.
	/// Raw HTML in the source is stripped (DisableHtml is active).
	/// </summary>
	public string RenderToHtml(string markdown)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		return Markdown.ToHtml(markdown, _pipeline);
	}

	/// <summary>The wiki pipeline, for a caller that parses a page and changes it before rendering (an embed's answer).</summary>
	public MarkdownPipeline Pipeline => _pipeline;

	/// <summary><paramref name="markdown"/> parsed with the wiki pipeline.</summary>
	public MarkdownDocument Parse(string markdown) => Markdown.Parse(markdown, _pipeline);

	/// <summary><paramref name="document"/>, parsed with <see cref="Parse"/>, as HTML.</summary>
	public string Render(MarkdownDocument document) => document.ToHtml(_pipeline);

	/// <summary>
	/// Renders a page as <see cref="RenderToHtml"/> does, giving each picture <paramref name="sizes"/> knows its
	/// shape, so the page holds its space while it loads. A picture the Markdown sizes itself (<c>{width=20%}</c>)
	/// keeps the author's size and takes only the shape.
	/// </summary>
	public async Task<string> RenderToHtmlAsync(string markdown, IWikiImageSizes sizes, CancellationToken ct = default)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		var document = Markdown.Parse(markdown, _pipeline);
		foreach (var image in document.Descendants<LinkInline>().Where(l => l.IsImage))
		{
			if (image.Url is { Length: > 0 } url && await sizes.FindAsync(url, ct) is ImageSize size)
			{
				image.SetData(WikiLinkInlineRenderer.IntrinsicSize, size);
			}
		}

		return document.ToHtml(_pipeline);
	}

	/// <summary>
	/// Renders a package's README. A README is written for the package's own folder, so a link or image whose
	/// URL is not absolute (<c>../profile-handler/</c>, <c>docs/setup.md</c>, <c>shot.png</c>) points at a file
	/// that is not served here: the link becomes its text and the image its description. Absolute
	/// <c>http</c>/<c>https</c>/<c>mailto</c> links, in-page <c>#</c> anchors and <c>[[wiki links]]</c> stay.
	/// </summary>
	public string RenderReadmeToHtml(string markdown) => RenderReadmeToHtml(markdown, _ => null);

	/// <summary>
	/// Renders a package's README as <see cref="RenderReadmeToHtml(string)"/> does, except that an image whose URL is a
	/// path in the package shows the picture at <paramref name="picture"/>'s answer for that URL as written. An image it
	/// has no answer for becomes its description.
	/// </summary>
	public string RenderReadmeToHtml(string markdown, Func<string, string?> picture)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		ArgumentNullException.ThrowIfNull(picture);
		var document = Markdown.Parse(markdown, _pipeline);
		foreach (var (image, address) in LocalImages(document).ToList()
			.Select(image => (image, address: picture(image.Url!)))
			.Where(found => found.address is { Length: > 0 }))
		{
			image.Url = address;
			image.SetData(PictureKey, true);
		}

		UnlinkUnreachable(document);
		// A callout's or spoiler's title is Markdown the container renderer reads on its own; it keeps the same rule.
		foreach (var container in document.Descendants<CustomContainer>())
		{
			container.SetData(WikiDirectiveContainerRenderer.ReadmeTitleKey, true);
		}

		return document.ToHtml(_pipeline);
	}

	/// <summary>
	/// The URLs, as written, of the images a package's README shows from the package's own files: every image whose URL
	/// is not an address, each once, in the order they appear.
	/// </summary>
	public IReadOnlyList<string> ReadmePictureUrls(string markdown)
	{
		ArgumentNullException.ThrowIfNull(markdown);
		return LocalImages(Markdown.Parse(markdown, _pipeline)).Select(image => image.Url!).Distinct(StringComparer.Ordinal).ToList();
	}

	/// <summary>Marks an image whose package path <see cref="RenderReadmeToHtml(string, Func{string, string?})"/> pointed at its picture.</summary>
	private static readonly object PictureKey = new();

	private static IEnumerable<LinkInline> LocalImages(MarkdownDocument document)
		=> document.Descendants<LinkInline>().Where(link => link.IsImage && link.Url is { Length: > 0 } && !Reachable(link.Url));

	/// <summary>Turns every link in <paramref name="block"/> whose URL a README cannot reach into its text.</summary>
	internal static void UnlinkUnreachable(ContainerBlock block)
	{
		foreach (var link in block.Descendants<LinkInline>().Where(l => l.GetData(PictureKey) is not true && !Reachable(l.Url)).ToList())
		{
			Unlink(link);
		}
	}

	private static bool Reachable(string? url) =>
		url is not null
		&& (url.StartsWith('#')
			|| (Uri.TryCreate(url, UriKind.Absolute, out var absolute)
				&& absolute.Scheme is "http" or "https" or "mailto"));

	/// <summary>Puts <paramref name="link"/>'s text where it stood, without the link.</summary>
	private static void Unlink(LinkInline link)
	{
		while (link.FirstChild is { } child)
		{
			child.Remove();
			link.InsertBefore(child);
		}

		link.Remove();
	}

	/// <summary>
	/// Extracts human-readable plain text from a Markdown string.
	/// All Markdown markup is stripped; wiki-link anchor text is preserved. A spoiler keeps its title and leaves
	/// out its body, so search results and link previews do not give it away.
	/// </summary>
	/// <remarks>
	/// Strategy: render to HTML first (so custom AST nodes such as
	/// <see cref="WikiLinkInline"/> are handled by their registered HTML renderer),
	/// then strip HTML tags and decode HTML entities to produce clean text.
	/// </remarks>
	public string ExtractPlainText(string markdown)
	{
		ArgumentNullException.ThrowIfNull(markdown);

		var document = Markdown.Parse(markdown, _pipeline);
		foreach (var spoiler in WikiCallouts.Spoilers(document))
		{
			spoiler.Clear();
		}

		// An embed's text is another page's, and the author's own text in its place is for readers who cannot see it.
		foreach (var embed in WikiEmbeds.Blocks(document))
		{
			embed.Clear();
		}

		return StripHtml(document.ToHtml(_pipeline));
	}

	/// <summary>
	/// Strips HTML tags and decodes entities to produce plain readable text.
	/// Block-level elements are replaced with newlines to preserve paragraph structure.
	/// </summary>
	private static string StripHtml(string html)
	{
		// Replace block-closing tags with newlines so paragraphs stay separated
		html = Regex.Replace(html, @"</(p|li|h[1-6]|blockquote|pre|tr|summary)>", "\n", RegexOptions.IgnoreCase);
		html = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
		html = Regex.Replace(html, @"<[^>]+>", string.Empty);
		html = WebUtility.HtmlDecode(html);
		html = Regex.Replace(html, @"\n{3,}", "\n\n");
		return html.Trim();
	}
}
