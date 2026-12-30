using SharpMUSH.Library.Models.Wiki.Semantics;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;

namespace SharpMUSH.Library;

/// <summary>
/// A page's Markdown together with what <c>WikiMarkdigPipeline</c> made of it, rendered once by
/// <see cref="Services.WikiStoreService"/> before it reaches a store.
/// </summary>
public readonly record struct WikiBody(string Markdown, string Html, string PlainText);

/// <summary>
/// Wiki pages, their revision streams and their translations: the storage half of
/// <see cref="Services.Interfaces.IWikiService"/>.
/// </summary>
/// <remarks>
/// Every argument arrives normalised by <see cref="Services.WikiStoreService"/>, which owns each rule that
/// is not about storage: a slug is already slugified, a namespace lower-cased, a category or locale
/// already canonical, and Markdown already rendered. What stays here is what needs the store's own
/// atomicity — the <c>(namespace, slug)</c> uniqueness check, revision numbering, and the
/// translation compare-and-swap — plus the page-id format, which is the store's to choose.
/// <para>
/// A locale of <see cref="string.Empty"/> names the page's source-locale revision stream.
/// </para>
/// </remarks>
public interface IWikiStore
{
	Task<Found<WikiPage>> GetPageBySlugAsync(string ns, string slug);

	Task<Found<WikiPage>> GetPageByIdAsync(string id);

	/// <summary>Pages by <c>UpdatedAt</c> descending, newest-created first within one timestamp.</summary>
	/// <remarks><paramref name="visibility"/> is applied before <c>count</c>.</remarks>
	Task<IReadOnlyList<WikiPage>> GetRecentPagesAsync(int count, WikiVisibility visibility);

	/// <summary>Pages ordered by namespace then slug, ordinally; <paramref name="ns"/> null for every namespace.</summary>
	/// <remarks><paramref name="visibility"/> is applied before <c>skip</c>/<c>take</c>.</remarks>
	Task<IReadOnlyList<WikiPage>> GetPagesAsync(string? ns, int skip, int take, WikiVisibility visibility);

	/// <summary>
	/// The pages <paramref name="visibility"/> admits directly below <paramref name="slug"/>
	/// (<see cref="WikiSubpages.DirectlyBelow"/>), in name order: the first <paramref name="take"/> and how many there are.
	/// </summary>
	/// <remarks>The default reads the namespace's listing; indexed stores override it.</remarks>
	async Task<WikiSubpageList> GetSubpagesAsync(string ns, string slug, int take, WikiVisibility visibility)
		=> WikiSubpageList.From(slug, take, (await GetPagesAsync(ns, 0, int.MaxValue, visibility))
			.Where(page => page.Slug.StartsWith($"{slug}/", StringComparison.Ordinal)));

	/// <summary>Scans admitted pages in namespace/slug order without retaining a transaction between batches.</summary>
	/// <remarks>Legacy implementations use their existing offset listing. Tokens are operation-local positions only.</remarks>
	Task<WikiPageScanBatch> ScanPagesAsync(WikiVisibility visibility, WikiPageScanPosition position, int take)
		=> WikiPageScan.FallbackAsync(position, take, (skip, count) => GetPagesAsync(null, skip, count, visibility));

	/// <summary>The pages <paramref name="visibility"/> admits. A page whose stored published flag is absent counts as published.</summary>
	Task<int> CountPagesAsync(string? ns, WikiVisibility visibility);

	/// <summary>The pages <paramref name="visibility"/> admits, across namespaces, counted by state.</summary>
	Task<WikiPageCounts> CountPagesByStateAsync(WikiVisibility visibility);

	/// <summary>
	/// How many pages <paramref name="visibility"/> admits in each category, keyed by category key. A category
	/// no admitted page names is absent.
	/// </summary>
	Task<IReadOnlyDictionary<string, int>> CountPagesByCategoryAsync(WikiVisibility visibility);

	/// <summary>How many pages <paramref name="visibility"/> admits in one category, across namespaces.</summary>
	/// <remarks>The default preserves existing implementers; indexed stores override this dictionary fallback.</remarks>
	async Task<int> CountPagesInCategoryAsync(string category, WikiVisibility visibility)
		=> (await CountPagesByCategoryAsync(visibility)).GetValueOrDefault(SharpMUSH.Library.Services.WikiHelpers.CategoryKey(category));

	/// <summary>Pages in <paramref name="category"/>, case-insensitively, ordered by title.</summary>
	/// <remarks><paramref name="visibility"/> is applied before <c>skip</c>/<c>take</c>.</remarks>
	Task<IReadOnlyList<WikiPage>> GetPagesByCategoryAsync(string category, int skip, int take, WikiVisibility visibility);

	/// <summary>
	/// A page of <paramref name="category"/>'s members in <see cref="GetPagesByCategoryAsync"/>'s order, read from
	/// <paramref name="cursor"/> rather than from an offset. An error for a token this store did not write.
	/// </summary>
	Task<Result<WikiPageWindow>> GetPagesByCategoryWindowAsync(string category, WikiPageCursor cursor, int take,
		WikiVisibility visibility);

	/// <summary>A page of every namespace's pages in <see cref="GetPagesAsync"/>'s order, read from <paramref name="cursor"/>.</summary>
	Task<Result<WikiPageWindow>> GetPagesWindowAsync(WikiPageCursor cursor, int take, WikiVisibility visibility);

	/// <summary>The ids of the pages <paramref name="visibility"/> admits in <paramref name="category"/>, without their bodies.</summary>
	/// <remarks>The default reads the pages; indexed stores override it.</remarks>
	async Task<IReadOnlyList<string>> GetPageIdsByCategoryAsync(string category, WikiVisibility visibility)
		=> [.. (await GetPagesByCategoryAsync(category, 0, int.MaxValue, visibility)).Select(page => page.Id)];

	/// <summary>
	/// The ids of the pages <paramref name="visibility"/> admits whose own title, or the title of any of their
	/// translations, contains <paramref name="term"/> ignoring case. A reader sees one of those titles, so the caller
	/// checks the one it shows.
	/// </summary>
	/// <remarks>The default reads every admitted page; indexed stores override it.</remarks>
	async Task<IReadOnlyList<string>> FindPagesByTitleAsync(string term, WikiVisibility visibility)
	{
		var found = new List<string>();
		WikiPageScanPosition position = new WikiPageScanStart();
		while (true)
		{
			var batch = await ScanPagesAsync(visibility, position, 128);
			foreach (var page in batch.Pages)
				if (page.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
					|| (await GetTranslationSummariesAsync(page.Id)).Any(t => t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)))
					found.Add(page.Id);
			if (batch.Next is not WikiPageScanContinuation continuation) return found;
			position = continuation;
		}
	}

	/// <summary>
	/// Stores <paramref name="page"/> under a newly allocated id, ignoring the one it carries, with its
	/// body as source revision 1, summarised as <paramref name="editSummary"/>. <c>Error</c> when its
	/// <c>(namespace, slug)</c> is taken.
	/// </summary>
	Task<Result<WikiPage>> CreatePageAsync(WikiPage page, string? editSummary = null);

	/// <summary>Replaces the page's body and appends it as the next source revision.</summary>
	Task<Found<WikiPage>> UpdatePageBodyAsync(string id, WikiBody body, string editorDbref, string? editSummary,
		DateTimeOffset at);

	/// <summary>Removes the page, every revision stream and every translation of it, and its requirements.</summary>
	Task<Found<None>> DeletePageAsync(string id);

	/// <summary>Every stored requirement set.</summary>
	Task<IReadOnlyList<WikiRequirementSet>> GetRequirementsAsync();

	/// <summary>
	/// Stores <paramref name="set"/> in place of whatever its target held; an empty set removes it. A page
	/// target that names no page is <c>NotFound</c>.
	/// </summary>
	Task<Found<None>> SetRequirementsAsync(WikiRequirementSet set);

	/// <summary>Sets the page's title without a revision; its slug, and so its identity, stays.</summary>
	Task<Found<WikiPage>> SetPageTitleAsync(string id, string title);

	/// <summary>Sets the page's categories and published flag without a revision.</summary>
	Task<Found<WikiPage>> SetPageMetadataAsync(string id, IReadOnlyList<string> categories, bool published);

	/// <summary>
	/// Sets the page's facts (already <c>WikiPageFacts.Normalize</c>d) without a revision. A store with a fact schema
	/// types them against it in the same write; facts that do not fit it, or a page reference to a page that does
	/// not exist, are an error and change nothing. A property whose values the page already states is not checked
	/// again, so a page keeps a fact its property no longer takes until that property's values change.
	/// </summary>
	Task<FoundResult<WikiPage>> SetPageFactsAsync(string id, IReadOnlyList<WikiPageFact> facts);

	/// <summary>The properties a page's facts may state, with each one's type, cardinality and allowed keywords.</summary>
	Task<SemanticSchema> GetFactSchemaAsync();

	/// <summary>
	/// Defines <paramref name="property"/>, or replaces its definition, as <see cref="Wiki.Semantics.WikiFactProperties.Checked"/>
	/// writes it; an error for a definition it refuses. Pages that state the property keep their facts.
	/// </summary>
	Task<Result<PropertyDefinition>> SetFactPropertyAsync(PropertyDefinition property);

	/// <summary>Removes the property <paramref name="id"/>. Pages that state it keep their facts.</summary>
	Task<Found<None>> DeleteFactPropertyAsync(string id);

	/// <summary>The fact index's phase and how far it has come.</summary>
	Task<WikiFactIndexStatus> GetFactIndexStatusAsync();

	/// <summary>
	/// Moves a clearing or building fact index on by one write: at most <paramref name="batchSize"/> pages indexed, or
	/// entries cleared. Page writes keep the index in step meanwhile, so a build stopped at shutdown resumes where it was.
	/// </summary>
	Task<WikiFactIndexStatus> BuildFactIndexBatchAsync(int batchSize);

	/// <summary>Starts the fact index over: it clears, then builds again through <see cref="BuildFactIndexBatchAsync"/>.</summary>
	Task<WikiFactIndexStatus> RebuildFactIndexAsync();

	/// <summary>
	/// The pages <paramref name="visibility"/> admits that meet every condition of <paramref name="query"/>
	/// (<see cref="Wiki.Semantics.WikiFactQueries"/>), in the index's order of one condition's values and then the pages.
	/// <see cref="WikiFactIndexBuilding"/> until the index is ready; an error for a query the schema cannot answer or a
	/// continuation this store did not write.
	/// </summary>
	Task<WikiFactQueryResult> QueryFactsAsync(WikiFactQuery query, WikiVisibility visibility);

	/// <summary>
	/// The keys of the categories pinned to the wiki home, in the order the wiki home shows them: the order
	/// <see cref="SetPinnedCategoryOrderAsync"/> stored, a new pin last. Pins given no place come first, by key.
	/// </summary>
	Task<IReadOnlyList<string>> GetPinnedCategoriesAsync();

	/// <summary>Pins or unpins one category key; true when that changed what is stored. A new pin goes last.</summary>
	Task<bool> SetCategoryPinnedAsync(string category, bool pinned);

	/// <summary>
	/// Puts the pinned categories in the order of <paramref name="categories"/> (keys), as
	/// <see cref="Services.WikiPinOrder.Arrange"/> does; true when that changed the order. A store that keeps no
	/// order changes nothing.
	/// </summary>
	Task<bool> SetPinnedCategoryOrderAsync(IReadOnlyList<string> categories) => Task.FromResult(false);

	/// <summary>One locale's revisions, by revision number descending.</summary>
	Task<IReadOnlyList<WikiRevision>> GetRevisionsAsync(string pageId, string locale, int skip, int take);

	/// <summary>
	/// One locale's revisions numbered below <paramref name="beforeRevisionNumber"/>, by revision number
	/// descending, at most <paramref name="take"/>: the cursor form of <see cref="GetRevisionsAsync"/>, whose
	/// cost does not grow with how far into the history the page is.
	/// </summary>
	Task<IReadOnlyList<WikiRevision>> GetRevisionsBeforeAsync(string pageId, string locale, int beforeRevisionNumber, int take);

	Task<Found<WikiRevision>> GetRevisionAsync(string pageId, string locale, int revisionNumber);

	/// <summary>Every translation of one page as a bodyless summary, ordered by locale.</summary>
	Task<IReadOnlyList<WikiTranslationSummary>> GetTranslationSummariesAsync(string pageId);

	/// <summary>Every translation with its body, ordered by page then locale.</summary>
	Task<IReadOnlyList<WikiTranslation>> GetTranslationsAsync(int skip, int take);

	Task<Found<WikiTranslation>> GetTranslationAsync(string pageId, string locale);

	/// <summary>
	/// Creates (<paramref name="expectedRevisionNumber"/> null) or compare-and-swaps a translation, appending
	/// its revision in the same step. <c>Error</c> when the page does not exist; a
	/// <see cref="WikiWriteConflict"/> when another writer got there first.
	/// </summary>
	Task<TranslationWriteResult> WriteTranslationAsync(string pageId, string locale, string title, WikiBody body,
		string editorDbref, string? editSummary, bool published, int? expectedRevisionNumber, DateTimeOffset at);

	/// <summary>Removes the translation and its revision stream.</summary>
	Task<Found<None>> DeleteTranslationAsync(string pageId, string locale);
}
