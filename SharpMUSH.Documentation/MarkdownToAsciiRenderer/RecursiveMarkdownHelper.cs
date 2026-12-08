using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

/// <summary>
/// Helper class to use RecursiveMarkdownRenderer with Markdig pipeline
/// </summary>
public static class RecursiveMarkdownHelper
{
	/// <summary>
	/// Builds the standard Markdig pipeline used for all SharpMUSH help-file rendering.
	/// Extensions enabled:
	/// <list type="bullet">
	/// <item><see cref="MarkdownExtensions.UsePipeTables"/></item>
	/// <item><see cref="MarkdownExtensions.UseEmphasisExtras"/> — <c>~~strikethrough~~</c> only.</item>
	/// <item><see cref="MarkdownExtensions.EnableTrackTrivia"/></item>
	/// <item><see cref="HelpTopicLinkExtensions.UseHelpTopicLinks"/> — converts
	///   bare <c>[topic]</c> shortcut references into ANSI OSC 8 hyperlinks with
	///   URL <c>help &lt;topic&gt;</c>.</item>
	/// <item><see cref="MarkdownExtensions.UseGenericAttributes"/> — parses the wiki's
	///   image-sizing attribute blocks (<c>{width=200}</c>) so they attach to the AST
	///   instead of leaking into terminal output as literal text. This renderer ignores
	///   the attached attributes (terminals have no image sizing).</item>
	/// <item><see cref="MarkdownExtensions.UseCustomContainers"/> — parses the wiki's
	///   <c>::: category x</c> directive blocks so the fences don't leak as text;
	///   known directives render as a dimmed placeholder.</item>
	/// <item><see cref="MarkdownExtensions.UseTaskLists"/> — renders <c>- [x]</c>
	///   task list markers.</item>
	/// <item><see cref="HelpSeeAlsoExtension"/> — turns a <c>**See Also:**</c> label and the list of
	///   topics under it into a <see cref="SeeAlsoBlock"/>, printed as one comma-separated line.</item>
	/// <item><see cref="WikiLinkExtension"/> — parses <c>[[Page Name]]</c> wiki links;
	///   rendered as underlined display text in-game, or as a clickable <c>@wiki &lt;page&gt;</c>
	///   command link when the caller supplies <c>WikiCommandRenderer</c>.</item>
	/// </list>
	/// </summary>
	private static MarkdownPipeline BuildPipeline() =>
		ConfigureHelpSyntax(new MarkdownPipelineBuilder())
			.EnableTrackTrivia() // Track HTML
			.Build();

	/// <summary>
	/// Applies the syntax extensions that define what SharpMUSH help-file markdown <em>means</em>.
	/// Shared with <see cref="HelpHtmlRenderer"/> so the portal and the terminal cannot disagree
	/// about which brackets are a topic link — add an extension here, not in one renderer.
	/// </summary>
	public static MarkdownPipelineBuilder ConfigureHelpSyntax(MarkdownPipelineBuilder builder) =>
		builder
			.UsePipeTables()
			.UseTableCodePipes() // `a\|b` in a table cell is a|b, as on GitHub and the Docs site
			.UseEmphasisExtras(EmphasisExtraOptions.Strikethrough) // ~~struck~~, as the portal's editor writes it
			.UseHelpTopicLinks() // [topic] → help <topic> hyperlinks
			.UseCustomContainers()
			.UseTaskLists()
			.Use<WikiLinkExtension>() // parser only; its HTML renderer hook is a no-op for ASCII
			.UseHelpSeeAlso() // **See Also:** + a list of topics → SeeAlsoBlock
			.UseFlexLayout() // ::: flex / ::: item → FlexBlock columns
			.UseGenericAttributes(); // last, as Markdig requires, so a ::: fence's {…} block is read as attributes

	/// <summary>
	/// Renders markdown text to MString using the recursive renderer
	/// </summary>
	/// <param name="markdown">The markdown text to render</param>
	/// <param name="maxWidth">Maximum width for rendered output. Tables will fit to this width with nice column spacing. Default is 78.</param>
	/// <param name="mushParser">
	/// Optional MUSH code parser used to apply syntax highlighting to
	/// <c>sharp</c> fenced code blocks.
	/// </param>
	public static MString RenderMarkdown(string markdown, int maxWidth = 78, IMUSHCodeParser? mushParser = null, string corpus = "help")
	{
		var pipeline = BuildPipeline();
		var document = Markdown.Parse(markdown, pipeline);
		foreach (var link in document.Descendants<LinkInline>().Where(link =>
			link.GetData(HelpTopicInlineParser.CommandDataKey) is true && link.Url?.StartsWith("help ", StringComparison.Ordinal) == true))
		{
			link.Url = corpus + link.Url![4..];
		}
		var renderer = new RecursiveMarkdownRenderer(maxWidth, mushParser);
		return renderer.Render(document);
	}

	/// <summary>Parses markdown as <see cref="RenderMarkdown(string, RecursiveMarkdownRenderer)"/> does, for a caller that reads the document before rendering it.</summary>
	public static MarkdownDocument Parse(string markdown) => Markdown.Parse(markdown, BuildPipeline());

	private static readonly Lazy<MarkdownPipeline> WikiPipeline = new(() =>
		ConfigureHelpSyntax(new MarkdownPipelineBuilder().Use<WikiArgumentExtension>()).EnableTrackTrivia().Build());

	/// <summary>
	/// A wiki page's text parsed for the game: <see cref="Parse"/>'s syntax and the page's <c>{{name}}</c> marks, which
	/// an embed of the page fills (<see cref="WikiArguments"/>). Help files have no such marks.
	/// </summary>
	public static MarkdownDocument ParseWiki(string markdown) => Markdown.Parse(markdown, WikiPipeline.Value);

	/// <summary>
	/// Renders markdown text to MString using a custom renderer
	/// </summary>
	/// <param name="markdown">The markdown text to render</param>
	/// <param name="renderer">Custom renderer instance to use</param>
	public static MString RenderMarkdown(string markdown, RecursiveMarkdownRenderer renderer)
		=> renderer.Render(Parse(markdown));

	/// <summary>
	/// Renders a parsed MarkdownDocument to MString using the recursive renderer
	/// </summary>
	/// <param name="document">The parsed markdown document</param>
	/// <param name="maxWidth">Maximum width for rendered output. Tables will fit to this width with nice column spacing. Default is 78.</param>
	/// <param name="mushParser">
	/// Optional MUSH code parser used to apply syntax highlighting to
	/// <c>sharp</c> fenced code blocks.
	/// </param>
	public static MString RenderDocument(MarkdownDocument document, int maxWidth = 78, IMUSHCodeParser? mushParser = null)
	{
		var renderer = new RecursiveMarkdownRenderer(maxWidth, mushParser);
		return renderer.Render(document);
	}
}
