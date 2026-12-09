using SharpMUSH.Documentation.MarkdownToAsciiRenderer;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Implementation.Commands.WikiCommand;

/// <summary>
/// The renderer <c>@wiki</c> displays a page body with: identical to the shared
/// <see cref="RecursiveMarkdownRenderer"/> in every respect except that a <c>[[Page Name]]</c> wiki
/// link becomes a clickable command link running <c>@wiki &lt;page&gt;</c>.
/// </summary>
/// <remarks>
/// The base renderer drops a wiki link's target because a help file or a <c>rendermarkdown()</c>
/// call has nowhere to send the reader. Under <c>@wiki</c> it has: <c>@wiki &lt;page&gt;</c> is
/// exactly how a terminal session navigates the wiki, so the link is followable there — and only
/// there.
/// <para>
/// A subclass rather than an option on the base type, for the same reason
/// <see cref="SharpMUSH.Implementation.Functions.CustomizableMarkdownRenderer"/> is one: the
/// rendering policy belongs to the surface that displays the page, not to the shared renderer.
/// <c>wiki()</c>, <c>rendermarkdown()</c> and <c>rendermarkdowncustom()</c> hand their output to
/// softcode that may present it however it likes, so their wiki links keep the neutral styling a
/// game can override for itself.
/// </para>
/// </remarks>
public sealed class WikiCommandRenderer(int maxWidth = 78, IMUSHCodeParser? mushParser = null)
	: RecursiveMarkdownRenderer(maxWidth, mushParser)
{
	/// <summary>
	/// The page being shown, as <c>@wiki</c> takes it (<c>main:harbour_lore</c>), so a closed spoiler's line runs
	/// <c>@wiki/spoiler &lt;page&gt;=&lt;n&gt;</c>. Empty, a spoiler has no link.
	/// </summary>
	public string PageReference { get; init; } = string.Empty;

	/// <summary>The modifiers a spoiler's link carries, as <c>/source/draft</c>, so it opens what this view showed.</summary>
	public string SpoilerSwitches { get; init; } = string.Empty;

	/// <inheritdoc/>
	protected override string SpoilerCommand(int number)
		=> PageReference.Length == 0 || number < 1
			? string.Empty
			: $"@wiki/spoiler{SpoilerSwitches} {PageReference}={number}";

	/// <inheritdoc/>
	protected override MString RenderWikiLink(WikiLinkInline wikiLink)
	{
		var text = wikiLink.DisplayText ?? wikiLink.Title;
		if (string.IsNullOrWhiteSpace(text)) return MarkupText.Empty;

		// A link to a heading of this page ([[#habitat]]) names this page, as the view was asked for it.
		var reference = wikiLink is { Slug.Length: 0, Heading: { } heading } && PageReference.Length > 0
			? $"{WikiHelpers.SplitHeading(PageReference).Page}#{WikiSections.Anchor(heading)}"
			: WikiCommandHelper.ReferenceForWikiLink(wikiLink);
		// No usable target: fall back to the base renderer's styled prose rather than emitting a
		// command link that would run "@wiki" with nothing after it.
		if (reference.Length == 0) return base.RenderWikiLink(wikiLink);

		// Underlined for exactly the reason the base renderer underlines. ApplyDetails ignores a
		// command link — OSC 8 can only navigate — so a plain telnet client's bytes are unchanged,
		// and only Pueblo (XCH_CMD), MXP (SEND) and the web terminal (xch_cmd) gain the click.
		var command = $"@wiki {reference}";
		return MarkupText.Wrap(Ansi.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: command, underlined: true), text);
	}

	/// <inheritdoc/>
	/// <remarks>The line runs <c>@wiki</c> of the page or heading the embed shows.</remarks>
	protected override MString EmbedSource(WikiEmbedAnswer.Shown shown)
	{
		var command = $"@wiki {shown.Page}";
		return MarkupText.Wrap(Ansi.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: command, faint: true),
			EmbedSourceText(shown));
	}
}
