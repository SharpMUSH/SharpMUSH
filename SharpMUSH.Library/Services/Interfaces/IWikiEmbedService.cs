using Markdig.Syntax;
using SharpMUSH.Library.Models.Wiki;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// How one surface reads a page for one reader, for <see cref="IWikiEmbedService"/>.
/// </summary>
/// <param name="Reader">Whoever is looking now; the page's author has no part in it.</param>
/// <param name="Host">The page being read; null for text that is no page's (an editor's preview of a new page).</param>
/// <param name="Locale">The reader's language, or null for the game's default.</param>
/// <param name="Parse">How this surface parses Markdown: the portal's pipeline or the game's.</param>
/// <param name="ForceSource">Every embedded page is read in its source language (<c>@wiki/source</c>).</param>
/// <param name="IncludeDrafts">
/// An unpublished page shows to a reader the draft rule admits; false, to no one, as softcode reads the wiki.
/// </param>
public sealed record WikiEmbedReading(WikiReader Reader, WikiPage? Host, string? Locale, Func<string, MarkdownDocument> Parse,
	bool ForceSource = false, bool IncludeDrafts = true);

/// <summary>
/// Answers a page's <c>::: embed</c> blocks for the reader looking at it: each shows the embedded page or section when
/// the reader may see that page, and otherwise the notice, the author's own text or nothing. Every surface that shows a
/// page to a person asks here; nothing that stores or reuses a page's text does.
/// </summary>
public interface IWikiEmbedService
{
	/// <summary>
	/// Answers every embed in <paramref name="document"/>, parsed with <see cref="WikiEmbedReading.Parse"/>, for
	/// <see cref="WikiEmbedReading.Reader"/>, embeds inside embedded text included, within
	/// <see cref="WikiEmbeds.MaxDepth"/>, <see cref="WikiEmbeds.MaxEmbeds"/> and <see cref="WikiEmbeds.MaxCharacters"/>.
	/// </summary>
	Task AnswerAsync(MarkdownDocument document, WikiEmbedReading reading, CancellationToken ct = default);
}
