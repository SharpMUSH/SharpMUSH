using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Models.Wiki.Semantics;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Wiki.Semantics;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Library.Logging;
using SharpMUSH.Server.RateLimiting;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// What every <c>/api/wiki</c> controller needs to answer a request: who the caller is, what they
/// may see, how a page reference parses, and how a page becomes a DTO in the reader's locale.
/// </summary>
/// <remarks>
/// The visibility rules are the reason this is a base class and not a helper bag. <c>CanSeeAsync</c>,
/// <c>FilterVisibleAsync</c>, <c>VisibilityAsync</c> and <c>RefusalAsync</c> read the request principal and ask
/// <see cref="IWikiAccessService"/>; they are the page-level gates, and a listing endpoint that forgot one of them would leak unpublished pages while
/// every other assertion about it stayed green. One declaration, inherited, cannot be forgotten.
/// The same goes for the <see cref="WikiReadRateLimit"/> policy every wiki controller is under.
/// </remarks>
[EnableRateLimiting(WikiReadRateLimit.PolicyName)]
[UnescapeSlashes]
public abstract class WikiControllerBase(
	IWikiService wikiService,
	IWikiLocalizationService localization,
	IWikiAccessService access,
	IWikiNameResolver names,
	ILogger logger) : ControllerBase
{
	private WikiReader? _reader;

	/// <summary>Installs the server-resolved reader for this action's inherited visibility and DTO gates.</summary>
	protected void UseReader(WikiReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);
		_reader = reader;
	}

	/// <summary>Who may read, edit and delete which page; every gate in these controllers asks it.</summary>
	protected IWikiAccessService Access { get; } = access;

	/// <summary>Resolves the author and editor dbrefs the store keeps to player names for the DTOs.</summary>
	protected IWikiNameResolver Names { get; } = names;

	/// <summary>Page storage. A property rather than a captured parameter so derived controllers,
	/// which pass the same instance down, do not each capture a second copy of it.</summary>
	protected IWikiService Wiki { get; } = wikiService;

	/// <summary>Locale resolution and translation visibility.</summary>
	protected IWikiLocalizationService Localization { get; } = localization;

	/// <summary>The derived controller's own category, so a log line names the endpoint it came from.</summary>
	protected ILogger Logger { get; } = logger;

	protected static WikiNamespace ParseNamespace(string? ns) =>
		Enum.TryParse<WikiNamespace>(ns, ignoreCase: true, out var result) ? result : WikiNamespace.Main;

	protected static WikiNamespace? ParseOptionalNamespace(string? ns) =>
		string.IsNullOrWhiteSpace(ns) ? null
		: Enum.TryParse<WikiNamespace>(ns, ignoreCase: true, out var result) ? result : WikiNamespace.Main;

	/// <summary>
	/// Parses a wiki page reference into its (namespace, slug) identity. Accepts "ns/slug" (canonical) or
	/// "slug" (main namespace).
	/// </summary>
	protected static (WikiNamespace Ns, string Slug) ParseRef(string reference)
	{
		var parts = reference.Split('/', 2);
		return parts.Length == 2
			? (ParseNamespace(parts[0]), parts[1])
			: (WikiNamespace.Main, reference);
	}

	/// <summary>
	/// The action's installed reader, or its legacy permission-claim reader when no reader was installed.
	/// An anonymous caller holds what the <c>everyone</c> role grants. Read once per request.
	/// </summary>
	protected async Task<WikiReader> ReaderAsync()
		=> _reader ??= User.Identity?.IsAuthenticated == true
			? WikiReader.From(User.FindAll(PortalPermission.ClaimType).Select(claim => claim.Value), CallerDbref)
			: await Access.AnonymousAsync(HttpContext.RequestAborted);

	/// <summary>
	/// True when the caller may see unpublished <em>translations</em>: they hold <c>wiki.drafts</c>, as for
	/// draft pages. Holding <c>wiki.edit</c> is not enough, or every player would read every draft translation.
	/// </summary>
	protected async Task<bool> IncludeDraftsAsync() => (await ReaderAsync()).Has(PortalPermission.WikiDrafts);

	/// <summary>
	/// The caller's character dbref (the acting/primary character, from the <c>character_dbref</c>
	/// claim). Never defaults to a privileged dbref: a missing claim means we cannot attribute the
	/// action, so callers must reject the request rather than silently acting as God (#1).
	/// </summary>
	protected string? CallerDbref => User.GetActingCharacter()?.ToString();

	/// <summary>
	/// The pages the caller may view: published ones, every draft with wiki.drafts, the drafts the caller
	/// authored, less what the namespace, category and page read requirements keep from them. Listings hand
	/// it to the store, which applies it before paging, so a page of a listing is a page of rows this caller
	/// may see.
	/// </summary>
	protected async Task<WikiVisibility> VisibilityAsync() => await Access.VisibilityAsync(await ReaderAsync());

	/// <summary>True when the caller may view <paramref name="page"/>.</summary>
	protected async Task<bool> CanSeeAsync(WikiPage page) => await Access.CanSeeAsync(await ReaderAsync(), page);

	/// <summary>
	/// The answer to a reader who opened <paramref name="page"/> and may not read it: 403 with <c>restricted</c> for a
	/// published page its rules or members keep from them, so the portal says the page is restricted rather than
	/// offering to create it; 404 for a draft they may not see, or for a reader who may not read the wiki at all.
	/// Lists and search still leave such a page out.
	/// </summary>
	/// <remarks>A locked page (a listed private page, <see cref="WikiVisibility.Locks(WikiPage)"/>) also names its title.</remarks>
	protected async Task<IActionResult> UnreadableAsync(WikiPage page)
	{
		if (!page.Published || !(await ReaderAsync()).Has(PortalPermission.WikiRead)) return NotFound();
		var listed = (await VisibilityAsync()).WithListedTitles();
		return StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden,
			listed.Admits(page) && listed.Locks(page)
				? new WikiRestrictedDto(true, page.Title)
				: new WikiRestrictedDto(true, null));
	}

	/// <summary>
	/// Null when the caller may take <paramref name="action"/> on <paramref name="page"/>; otherwise the
	/// answer to give: 404 when they may not see it at all (so a refusal does not disclose the page), else 403.
	/// </summary>
	protected async Task<IActionResult?> RefusalAsync(WikiPage page, WikiAction action)
	{
		var reader = await ReaderAsync();
		if (!await Access.CanSeeAsync(reader, page)) return NotFound();
		return (await Access.DecideAsync(reader, page, action)).Allowed ? null : Forbid();
	}

	/// <summary>
	/// Gives the categories the caller just filed a page in a category page titled as they typed them
	/// (<see cref="IWikiService.NameCategoriesAsync"/>), when the caller may create pages in the category
	/// namespace. Otherwise the categories still hold the page and show the name their key spells.
	/// </summary>
	protected async Task NameCategoriesAsync(IEnumerable<string> names, IEnumerable<string> alreadyFiled, string? authorDbref)
	{
		var typed = names.ToList();
		// A page needs an author; a session acting as no character files the page but names nothing.
		if (typed.Count == 0 || string.IsNullOrEmpty(authorDbref)
				|| !(await Access.DecideCreateAsync(await ReaderAsync(), WikiHelpers.NamespaceName(WikiNamespace.Category), [])).Allowed)
			return;
		await Wiki.NameCategoriesAsync(typed, alreadyFiled, authorDbref, Localization.DefaultLocale);
	}

	/// <summary>Filters out the pages the caller may not see.</summary>
	protected async Task<List<WikiPage>> FilterVisibleAsync(IEnumerable<WikiPage> pages)
	{
		var visibility = await VisibilityAsync();
		return pages.Where(visibility.Admits).ToList();
	}

	protected static WikiPageDto ToDto(WikiPage p, bool restricted) => new(
		p.Id, p.Slug, p.Title, p.Namespace, p.MarkdownSource, p.RenderedHtml, p.PlainText,
		p.CreatedAt, p.UpdatedAt, restricted, p.RevisionNumber,
		p.Categories, p.Published);

	protected static WikiPageDto ToDto(LocalizedWikiPage p, IReadOnlyList<string> availableLocales, bool restricted) => new(
		p.Page.Id, p.Page.Slug, p.Title, p.Page.Namespace, p.MarkdownSource, p.RenderedHtml, p.PlainText,
		p.Page.CreatedAt, p.UpdatedAt, restricted, p.RevisionNumber,
		p.Page.Categories, p.Published)
	{
		Locale = p.Locale,
		RequestedLocale = p.RequestedLocale,
		IsFallback = p.IsFallback,
		AvailableLocales = availableLocales,
	};

	protected static WikiRevisionDto ToDto(WikiRevision r) => new(
		r.RevisionNumber, r.EditorDbref, r.Timestamp, r.EditSummary, r.MarkdownSource);

	/// <summary>
	/// The page DTO with the facts the D1 banner needs (the last editor's name and the first image) and
	/// what the caller may do with the page.
	/// </summary>
	protected async Task<WikiPageDto> ToDtoAsync(WikiPage p) => await PlacedAsync(ToDto(p, await IsRestrictedAsync(p)) with
	{
		RenderedHtml = await AnsweredHtmlAsync(p, p.MarkdownSource, p.RenderedHtml, null),
		LastEditedBy = await Names.NameOfAsync(p.LastEditorDbref, HttpContext.RequestAborted),
		Image = WikiImages.FirstImageUrl(p.RenderedHtml),
		Access = await AccessDtoAsync(p),
		Facts = await FactDtosAsync(p),
		NamedBy = await NamedByDtosAsync(p),
	}, p, null);

	protected async Task<WikiPageDto> ToDtoAsync(LocalizedWikiPage p, IReadOnlyList<string> availableLocales)
		=> await PlacedAsync(ToDto(p, availableLocales, await IsRestrictedAsync(p.Page)) with
		{
			RenderedHtml = await AnsweredHtmlAsync(p.Page, p.MarkdownSource, p.RenderedHtml, p.RequestedLocale),
			LastEditedBy = await Names.NameOfAsync(p.LastEditorDbref, HttpContext.RequestAborted),
			Image = WikiImages.FirstImageUrl(p.RenderedHtml),
			Access = await AccessDtoAsync(p.Page),
			Facts = await FactDtosAsync(p.Page),
			NamedBy = await NamedByDtosAsync(p.Page),
		}, p.Page, p.RequestedLocale);

	/// <summary>The most subpages sent with a page; past it, the page says how many more there are.</summary>
	private const int MaxSubpages = 200;

	/// <summary><paramref name="dto"/> with the pages above it and its subpages, only those this reader may read.</summary>
	private async Task<WikiPageDto> PlacedAsync(WikiPageDto dto, WikiPage page, string? lang)
	{
		var ns = ParseNamespace(page.Namespace);
		var visibility = await VisibilityAsync();
		var above = await Wiki.GetPagesAboveAsync(ns, page.Slug, visibility);
		var below = await Wiki.GetSubpagesAsync(ns, page.Slug, MaxSubpages, visibility);
		if (above.Count == 0 && below.Total == 0) return dto;

		var titles = (await Localization.LocalizeAllAsync([.. above, .. below.Pages], lang, await IncludeDraftsAsync()))
			.ToDictionary(row => row.Page.Id, row => row.Title, StringComparer.Ordinal);
		return dto with
		{
			Above = [.. above.Select((row, index) => Link(row, index == 0 ? null : above[index - 1].Slug))],
			Subpages = [.. below.Pages.Select(row => Link(row, page.Slug))],
			SubpageTotal = below.Total,
		};

		WikiPageLinkDto Link(WikiPage row, string? parent) =>
			new(WikiSubpages.Label(titles.GetValueOrDefault(row.Id, row.Title), row.Slug, parent), row.Slug, row.Namespace);
	}

	/// <summary>
	/// The page's facts this reader may see, only <paramref name="properties"/>' when named; a value naming a page carries
	/// the page, to show and link.
	/// </summary>
	protected async Task<IReadOnlyList<WikiFactDto>> FactDtosAsync(WikiPage page, IReadOnlyCollection<string>? properties = null)
	{
		if (page.Facts.Count == 0) return [];
		var schema = await Wiki.GetFactSchemaAsync();
		var visibility = await VisibilityAsync();
		var facts = new List<WikiFactDto>(page.Facts.Count);
		foreach (var fact in page.Facts.Where(f => properties is null || properties.Contains(f.Property)))
		{
			var label = WikiFactEntry.Label(schema, fact.Property);
			if (!WikiFactEntry.NamesPage(schema, fact))
				facts.Add(new(fact.Property, fact.Value) { Label = label });
			else if (await Wiki.GetByIdAsync(fact.Value) is WikiPage target && visibility.Admits(target))
				facts.Add(new(fact.Property, fact.Value)
				{
					Label = label, PageTitle = target.Title, PageSlug = target.Slug, PageNamespace = target.Namespace
				});
		}
		return facts;
	}

	/// <summary>The most pages listed for each property naming a page; past it, the client links the query listing all.</summary>
	private const int MaxNamers = 20;

	/// <summary>For each page property, the pages this reader may see whose facts name <paramref name="page"/>.</summary>
	private async Task<IReadOnlyList<WikiFactNamedByDto>> NamedByDtosAsync(WikiPage page)
	{
		var schema = await Wiki.GetFactSchemaAsync();
		var named = await WikiFactEntry.NamedByAsync(Wiki, schema, page, await VisibilityAsync(), MaxNamers);
		return [.. named.Select(n => new WikiFactNamedByDto(n.Property, WikiFactEntry.Label(schema, n.Property),
			[.. n.Pages.Select(p => new WikiPageLinkDto(p.Title, p.Slug, p.Namespace))], n.More))];
	}

	/// <summary>
	/// True when any requirement applies to the page, its own or one it inherits, or it sits in a private area such as
	/// a private page, so the page never claims anyone may edit it while its namespace or a category says otherwise.
	/// </summary>
	protected async Task<bool> IsRestrictedAsync(WikiPage page)
	{
		var requirements = await Access.RequirementsAsync();
		return requirements.HasPageRules(page.Id) || requirements.Required(page, WikiAction.Delete).Count > 0
			|| requirements.PrivateSets(page.Namespace, page.Categories, page.Id).Count > 0;
	}

	private async Task<WikiAccessDto> AccessDtoAsync(WikiPage page)
	{
		var access = await Access.ForPageAsync(await ReaderAsync(), page);
		return new WikiAccessDto(access.Read, access.Edit, access.Delete, access.Manage);
	}

	protected async Task<WikiRevisionDto> ToDtoAsync(WikiRevision r) => ToDto(r) with
	{
		EditorName = await Names.NameOfAsync(r.EditorDbref, HttpContext.RequestAborted),
	};

	protected async Task<List<WikiRevisionDto>> ToDtosAsync(IEnumerable<WikiRevision> revisions)
	{
		var list = new List<WikiRevisionDto>();
		foreach (var revision in revisions)
		{
			list.Add(await ToDtoAsync(revision));
		}

		return list;
	}

	protected static WikiFactPropertyDto ToDto(PropertyDefinition p) => new(p.Id, WikiFactProperties.TypeName(p.Type),
		p.Cardinality == Cardinality.Multiple, [.. (p.AllowedKeywords.IsDefault ? [] : p.AllowedKeywords).Select(k => k.Value)],
		p.Label, p.Description);

	protected static WikiTranslationSummaryDto ToDto(WikiTranslationSummary t) =>
		new(t.Locale, t.Title, t.Published, t.UpdatedAt, t.RevisionNumber);

	/// <summary>
	/// The page's HTML for this reader: <paramref name="stored"/> as it is when the text holds no embed, else the text
	/// rendered again with each embed answered for the caller (<see cref="IWikiEmbedService"/>), sent so that no browser
	/// or proxy keeps one reader's view for another.
	/// </summary>
	protected async Task<string> AnsweredHtmlAsync(WikiPage host, string markdown, string stored, string? locale)
	{
		if (!WikiEmbeds.MayHoldEmbed(markdown)) return stored;
		var services = HttpContext.RequestServices;
		var pipeline = services.GetRequiredService<WikiMarkdigPipeline>();
		var document = pipeline.Parse(markdown);
		if (WikiEmbeds.Blocks(document).Count == 0) return stored;

		await services.GetRequiredService<IWikiEmbedService>().AnswerAsync(document,
			new WikiEmbedReading(await ReaderAsync(), host, locale, pipeline.Parse), HttpContext.RequestAborted);
		Response.Headers.CacheControl = "private, no-store";
		return pipeline.Render(document);
	}

	/// <summary>
	/// Resolves a page into the reader's locale and packages it with the locales that reader may see.
	/// A requested tag that does not resolve is logged at Debug — it is a client-side hint, not an error.
	/// </summary>
	protected async Task<WikiPageDto> LocalizedDtoAsync(WikiPage page, string? lang)
	{
		var includeDrafts = await IncludeDraftsAsync();
		var localized = await Localization.LocalizeAsync(page, lang, includeDrafts);
		var available = await Localization.GetVisibleLocalesAsync(page, includeDrafts);

		// Read path: a bad tag is a client-side hint, never a 400. NormalizeLocaleOrEmpty is the permissive
		// form for exactly this reason — the Result-returning NormalizeLocale belongs at write boundaries.
		if (!string.IsNullOrWhiteSpace(lang) && WikiHelpers.NormalizeLocaleOrEmpty(lang).Length == 0)
			Logger.LogDebug("Unrecognised wiki lang tag ignored: {Lang}", LogSanitizer.Sanitize(lang));

		return await ToDtoAsync(localized, available);
	}

	/// <summary>The most rows one listing request returns, whatever <c>take</c> or <c>count</c> asks for.</summary>
	protected const int MaxListTake = 500;

	/// <summary>Clamps a listing's paging arguments: no negative skip, and at most <see cref="MaxListTake"/> rows.</summary>
	protected static (int Skip, int Take) ClampPage(int skip, int take) =>
		(Math.Max(0, skip), Math.Clamp(take, 0, MaxListTake));

	/// <summary>
	/// Localizes a listing into the reader's locale, one body-less summary per page. Locales a page is
	/// available in are not loaded: a listing does not drive language chips or hreflang, and loading every
	/// page's translation set to fill it would be N extra queries for data nothing reads.
	/// </summary>
	/// <remarks>
	/// <see cref="FilterVisibleAsync"/> runs first and is not optional — the page-level gate is a
	/// different rule from translation visibility, and a localized listing that dropped it would leak
	/// unpublished or restricted pages while every locale assertion stayed green.
	/// </remarks>
	protected async Task<IEnumerable<WikiPageSummaryDto>> LocalizedListAsync(IEnumerable<WikiPage> pages, string? lang)
	{
		var visible = await FilterVisibleAsync(pages);
		return await SummariesAsync(await Localization.LocalizeAllAsync(visible, lang, await IncludeDraftsAsync()));
	}

	/// <summary>
	/// <see cref="LocalizedListAsync(IEnumerable{WikiPage}, string?)"/> for rows drawn with <paramref name="visibility"/>,
	/// such as <see cref="WikiVisibility.WithListedTitles"/>: the rows it admits, and a locked one as its title alone.
	/// </summary>
	protected async Task<IEnumerable<WikiPageSummaryDto>> LocalizedListAsync(IEnumerable<WikiPage> pages, string? lang,
		WikiVisibility visibility, bool summaries = false)
	{
		var visible = pages.Where(visibility.Admits).ToList();
		// A locked page is named by a published translation only: a draft one's title is not the reader's to see.
		var open = await Localization.LocalizeAllAsync(visible.Where(page => !visibility.Locks(page)).ToList(), lang,
			await IncludeDraftsAsync());
		var locked = await Localization.LocalizeAllAsync(visible.Where(visibility.Locks).ToList(), lang, includeDrafts: false);
		var byId = open.Concat(locked).ToDictionary(page => page.Page.Id, StringComparer.Ordinal);
		return await SummariesAsync(visible.Where(page => byId.ContainsKey(page.Id)).Select(page => byId[page.Id]), visibility, summaries);
	}

	/// <summary>
	/// One body-less summary per page already localized and admitted. A page <paramref name="visibility"/> locks is its
	/// title and categories, marked <see cref="WikiPageSummaryDto.Locked"/>, with no picture, editor or revision.
	/// <paramref name="summaries"/> adds each page's opening line.
	/// </summary>
	protected async Task<IEnumerable<WikiPageSummaryDto>> SummariesAsync(IEnumerable<LocalizedWikiPage> localized,
		WikiVisibility? visibility = null, bool summaries = false)
	{
		var requirements = await Access.RequirementsAsync();
		var dtos = new List<WikiPageSummaryDto>();
		foreach (var page in localized)
		{
			if (visibility?.Locks(page.Page) == true)
			{
				// The title and where it is filed, nothing more: no date and no word of which translations exist.
				dtos.Add(new WikiPageSummaryDto(page.Page.Id, page.Page.Slug, page.Title, page.Page.Namespace, DateTimeOffset.UnixEpoch,
					true, 0, page.Page.Categories, page.Page.Published, null, false, null, null)
				{ Locked = true });
				continue;
			}

			dtos.Add(new WikiPageSummaryDto(
				page.Page.Id, page.Page.Slug, page.Title, page.Page.Namespace, page.UpdatedAt, requirements.HasPageRules(page.Page.Id),
				page.RevisionNumber, page.Page.Categories, page.Published, page.Locale, page.IsFallback,
				WikiImages.FirstImageUrl(page.RenderedHtml),
				await Names.NameOfAsync(page.LastEditorDbref, HttpContext.RequestAborted))
			{ Summary = summaries ? WikiSummaries.Of(page.RenderedHtml) : null });
		}

		return dtos;
	}

	/// <summary>
	/// Resolves which revision stream a <c>lang</c> query names: <see cref="string.Empty"/> for the source
	/// page's own stream, or the translation's locale tag.
	/// </summary>
	/// <remarks>
	/// Shared by <see cref="GetRevisions"/> and <see cref="GetRevision"/> so the list and the per-revision
	/// fetch can never disagree about which stream a request is in — that disagreement is precisely how a
	/// history list of French revisions ends up diffing English bodies.
	/// <para>
	/// Resolution goes through <c>LocalizeAsync</c>, so a draft translation the caller may not see falls
	/// back to the source stream rather than leaking its prose through the diff view, and
	/// <c>SourceLocaleOf</c> rather than a local re-derivation keeps the controller from disagreeing with
	/// the resolver about what language a page was authored in.
	/// </para>
	/// </remarks>
	protected async Task<string> ResolveRevisionStreamAsync(WikiPage page, string? lang)
	{
		var localized = await Localization.LocalizeAsync(page, lang, await IncludeDraftsAsync());

		return string.Equals(
			localized.Locale, Localization.SourceLocaleOf(page), StringComparison.OrdinalIgnoreCase)
			? string.Empty
			: localized.Locale;
	}
}
