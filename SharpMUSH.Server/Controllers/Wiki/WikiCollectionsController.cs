using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Server.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>Collections use durable package ownership, without rewriting page keys or existing links.</summary>
[ApiController]
[Route("api/wiki")]
public sealed class WikiCollectionsController(IWikiService wiki, IWikiLocalizationService localization,
	IWikiAccessService access, IWikiNameResolver names, IPackageRegistryService packages,
	ILogger<WikiCollectionsController> logger) : WikiControllerBase(wiki, localization, access, names, logger)
{
	private readonly WikiLandingReaderResolver? _landingReaders;
	private readonly WikiLandingReadService? _landingRead;

	[ActivatorUtilitiesConstructor]
	public WikiCollectionsController(IWikiService wiki, IWikiLocalizationService localization,
		IWikiAccessService access, IWikiNameResolver names, IPackageRegistryService packages,
		ILogger<WikiCollectionsController> logger, WikiLandingReaderResolver landingReaders, WikiLandingReadService landingRead)
		: this(wiki, localization, access, names, packages, logger)
	{
		_landingReaders = landingReaders;
		_landingRead = landingRead;
	}

	private sealed record Membership(IReadOnlyDictionary<string, HashSet<string>> Packages, HashSet<string> All,
		IReadOnlyDictionary<string, string> Labels);

	private async Task<Membership> MembershipAsync()
	{
		var installed = await packages.GetInstalledPackagesAsync();
		// A wiki package's pages are the game's own wiki: they are in `game`, and the package has no collection.
		var gameWiki = installed.Where(package => package.Kind == PackageKind.Wiki).Select(package => package.Id)
			.ToHashSet(StringComparer.Ordinal);
		var records = (await packages.GetAllPackageWikiPagesAsync()).Where(record => !gameWiki.Contains(record.PackageId)).ToList();
		// Ownership is a stable page ID, never a title/slug heuristic. A recreated page has a different ID.
		var ambiguous = records.GroupBy(record => record.PageId, StringComparer.Ordinal)
			.Any(group => group.Select(record => record.PackageId).Distinct(StringComparer.Ordinal).Skip(1).Any());
		if (ambiguous) throw new InvalidDataException("A wiki page has conflicting package ownership.");
		// A package may list its pages in the collection of one it depends on, as the +help pages of every system are in one.
		var shared = installed.Where(package => package.WikiCollection is not null)
			.ToDictionary(package => package.Id, package => package.WikiCollection, StringComparer.Ordinal);
		var groups = records.GroupBy(record => "package:" + (shared.GetValueOrDefault(record.PackageId) ?? record.PackageId), StringComparer.Ordinal)
			.ToDictionary(group => group.Key, group => group.Select(record => record.PageId).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
		var labels = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var package in installed)
		{
			if (!string.IsNullOrWhiteSpace(package.WikiCollectionName))
				labels["package:" + package.Id] = package.WikiCollectionName.Trim();
		}
		return new Membership(groups, records.Select(record => record.PageId).ToHashSet(StringComparer.Ordinal), labels);
	}

	private static string CollectionLabel(Membership membership, string collection) =>
		membership.Labels.GetValueOrDefault(collection) ?? collection["package:".Length..].Replace('-', ' ');

	private static WikiVisibility Select(WikiVisibility visibility, Membership membership, string collection)
		=> collection switch
		{
			"all" => visibility,
			"game" => visibility with { ExcludedPageIds = membership.All },
			_ => visibility with { IncludedPageIds = membership.Packages.GetValueOrDefault(collection) ?? [] }
		};

	[HttpGet("navigation")]
	public async Task<IActionResult> Navigation([FromQuery] string? collection = null, [FromQuery] string? lang = null,
		[FromQuery] string? page = null)
	{
		Response.Headers.CacheControl = "private, no-store";
		if (_landingReaders is { } readers)
		{
			if (await readers.AuthenticateAsync(HttpContext) is not ClaimsPrincipal principal) return NotFound();
			HttpContext.User = principal;
			UseReader(await readers.ResolveAsync(User, HttpContext.RequestAborted));
		}
		else if (OAuthBearerAuthenticationHandler.AppToken(Request) is not null) return NotFound();
		var visibility = await VisibilityAsync();
		var membership = await MembershipAsync();
		if (collection is null && page is { Length: > 0 and <= 512 })
		{
			var (ns, slug) = ParseRef(page);
			if (await Wiki.GetBySlugAsync(slug, ns) is WikiPage current && visibility.Admits(current))
				collection = membership.Packages.FirstOrDefault(pair => pair.Value.Contains(current.Id)).Key;
		}
		collection ??= "game";
		var selected = Select(visibility, membership, collection);
		// Listed private pages are titles in the index, so they count; nothing else is read from them here.
		var titles = selected.WithListedTitles();
		var total = await Wiki.CountPagesAsync(null, titles);
		if (collection is not ("game" or "all") && total == 0) return NotFound();
		var collections = new List<WikiCollectionSummaryDto>();
		foreach (var key in membership.Packages.Keys.Order(StringComparer.Ordinal))
		{
			var count = await Wiki.CountPagesAsync(null, Select(visibility, membership, key).WithListedTitles());
			if (count > 0) collections.Add(new(key, CollectionLabel(membership, key), count));
		}
		var counts = await Wiki.CountPagesByCategoryAsync(titles);
		// A category of the game's own pages may have its page, and so its name, in a collection.
		var labels = await Localization.GetCategoryNamesAsync(lang, visibility);
		var categoryPages = await Wiki.GetByNamespaceAsync(WikiNamespace.Category, 0, int.MaxValue, selected);
		var titled = categoryPages.ToDictionary(row => WikiHelpers.CategoryKey(row.Slug), row => row.Title, StringComparer.Ordinal);
		var pinnedOrder = await Wiki.GetPinnedCategoriesAsync();
		var pinned = pinnedOrder.ToHashSet(StringComparer.Ordinal);
		// A pinned category's card shows its own page's image, in the reader's language when the page has a translation.
		var includeDrafts = await IncludeDraftsAsync();
		var ownImages = new Dictionary<string, string?>(StringComparer.Ordinal);
		foreach (var row in categoryPages.Where(row => pinned.Contains(WikiHelpers.CategoryKey(row.Slug))))
			ownImages[WikiHelpers.CategoryKey(row.Slug)] = WikiImages.FirstImageUrl((await Localization.LocalizeAsync(row, lang, includeDrafts)).RenderedHtml);
		var categories = new List<WikiCategorySummaryDto>();
		foreach (var key in counts.Keys.Union(titled.Keys).Order(StringComparer.Ordinal))
		{
			var preview = pinned.Contains(key) ? (await Wiki.GetByCategoryAsync(key, 0, 1, selected)).FirstOrDefault() : null;
			categories.Add(new(key, labels.GetValueOrDefault(key) ?? titled.GetValueOrDefault(key) ?? WikiHelpers.CategoryLabel(key),
				counts.GetValueOrDefault(key), titled.ContainsKey(key), pinned.Contains(key))
			{
				Image = preview is null ? null : WikiImages.FirstImageUrl(preview.RenderedHtml),
				CategoryImage = ownImages.GetValueOrDefault(key)
			});
		}
		WikiLandingPageDto? landing = null;
		if (_landingRead is { } read
			&& await read.LandingAsync(User, collection, lang, HttpContext.RequestAborted) is WikiLandingPageDto resolvedLanding)
			landing = resolvedLanding;
		return Ok(new WikiNavigationDto(collection, total, collections, categories.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToList())
		{ LandingPage = landing, PinnedOrder = pinnedOrder });
	}

	/// <summary>
	/// The pages a category's own page lists for <paramref name="collection"/>. When the collection brings that page, the
	/// game's own pages filed in the category are listed with the collection's; another collection's never are.
	/// </summary>
	private async Task<WikiVisibility> SelectCategoryAsync(WikiVisibility visibility, Membership membership, string collection, string category) =>
		membership.Packages.TryGetValue(collection, out var own)
			&& await Wiki.GetBySlugAsync(category, WikiNamespace.Category) is WikiPage page && own.Contains(page.Id)
			? visibility with { ExcludedPageIds = membership.All.Except(own).ToHashSet(StringComparer.Ordinal) }
			: Select(visibility, membership, collection);

	/// <summary>The pages of the categories filed in <paramref name="category"/>.</summary>
	private async Task<IReadOnlyList<WikiPage>> SubcategoriesAsync(string category, WikiVisibility visibility)
	{
		var key = WikiHelpers.CategoryKey(category);
		return [.. (await Wiki.GetByNamespaceAsync(WikiNamespace.Category, 0, int.MaxValue, visibility))
			.Where(page => page.Categories.Contains(key, StringComparer.Ordinal) && WikiHelpers.CategoryKey(page.Slug) != key)];
	}

	/// <summary>
	/// GET /api/wiki/collections/{collection}/subcategories?category=Spells: the categories filed in a category, by name,
	/// each with the opening of its page and how many pages the reader may see in it. One whose pages are all closed to the
	/// reader is left out.
	/// </summary>
	[HttpGet("collections/{collection}/subcategories")]
	public async Task<IActionResult> Subcategories(string collection, [FromQuery] string category, [FromQuery] string? lang = null)
	{
		if (_landingReaders is { } readers)
			UseReader(await readers.ResolveAsync(User, HttpContext.RequestAborted));
		var visibility = await SelectCategoryAsync(await VisibilityAsync(), await MembershipAsync(), collection, category);
		var pages = await Localization.LocalizeAllAsync(await SubcategoriesAsync(category, visibility), lang, await IncludeDraftsAsync());
		var rows = new List<WikiCategorySummaryDto>();
		foreach (var page in pages)
		{
			var key = WikiHelpers.CategoryKey(page.Page.Slug);
			var count = await Wiki.CountPagesInCategoryAsync(key, visibility.WithListedTitles());
			if (count == 0 && await Wiki.CountPagesInCategoryAsync(key, WikiVisibility.All with { ExcludedPageIds = visibility.ExcludedPageIds, IncludedPageIds = visibility.IncludedPageIds }) > 0) continue;
			rows.Add(new(key, page.Title, count, true)
			{
				Image = WikiImages.FirstImageUrl(page.RenderedHtml),
				Summary = WikiSummaries.Of(page.RenderedHtml),
			});
		}

		return Ok(rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToList());
	}

	private Task<Result<WikiPageWindow>> WindowAsync(string? category, WikiPageCursor cursor, int take, WikiVisibility visibility)
		=> string.IsNullOrWhiteSpace(category)
			? Wiki.GetAllPagesWindowAsync(cursor, take, visibility)
			: Wiki.GetByCategoryWindowAsync(category, cursor, take, visibility);

	/// <summary>
	/// <paramref name="visibility"/> narrowed to the pages whose title, as this reader is shown it or as written, or one of
	/// whose category names holds <paramref name="search"/>. The store finds the pages in those categories and the pages
	/// with a title in any language holding it, so only those are read and localized.
	/// </summary>
	private async Task<WikiVisibility> SearchAsync(WikiVisibility visibility, string? search, string? lang)
	{
		if (string.IsNullOrWhiteSpace(search)) return visibility;
		var term = search.Trim();
		var names = await Localization.GetCategoryNamesAsync(lang, visibility);
		var matching = new HashSet<string>(StringComparer.Ordinal);
		foreach (var category in (await Wiki.CountPagesByCategoryAsync(visibility)).Keys
			.Where(key => WikiHelpers.CategoryLabel(key, names).Contains(term, StringComparison.OrdinalIgnoreCase)))
			matching.UnionWith(await Wiki.GetPageIdsByCategoryAsync(category, visibility));

		var includeDrafts = await IncludeDraftsAsync();
		foreach (var id in await Wiki.FindPagesByTitleAsync(term, visibility))
		{
			HttpContext.RequestAborted.ThrowIfCancellationRequested();
			if (matching.Contains(id) || await Wiki.GetByIdAsync(id) is not WikiPage page) continue;
			if (page.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
				|| (await Localization.LocalizeAsync(page, lang, includeDrafts && !visibility.Locks(page))).Title.Contains(term, StringComparison.OrdinalIgnoreCase))
				matching.Add(id);
		}
		return visibility with { IncludedPageIds = matching };
	}

	/// <summary>
	/// GET /api/wiki/collections/{collection}/pages?skip=0&amp;take=50&amp;category=Spells&amp;after=…
	/// One page of a collection, or of one category in it, with the count in <c>X-Total-Count</c>. <c>X-Next-Page</c>
	/// and <c>X-Previous-Page</c> carry the tokens for the pages either side, sent back as <c>after</c> and
	/// <c>before</c>; a token reads from where the last page stopped, where <c>skip</c> reads every row before it.
	/// A token the wiki did not write is read as <c>skip</c>. With <c>direct=true</c> the list is the one on the category's
	/// own page: without its subcategories and the pages filed in one of them, and with each page's opening line.
	/// </summary>
	[HttpGet("collections/{collection}/pages")]
	public async Task<IActionResult> Pages(string collection, [FromQuery] int skip = 0, [FromQuery] int take = 50,
		[FromQuery] string? category = null, [FromQuery] string? search = null, [FromQuery] string? lang = null,
		[FromQuery] string? after = null, [FromQuery] string? before = null, [FromQuery] bool direct = false)
	{
		if (search?.Length > 200) return BadRequest("Search must be at most 200 characters.");
		// Use only the already-authenticated principal here. This endpoint does not opt into OAuth.
		if (_landingReaders is { } readers)
			UseReader(await readers.ResolveAsync(User, HttpContext.RequestAborted));
		var membership = await MembershipAsync();
		var visibility = Select((await VisibilityAsync()).WithListedTitles(), membership, collection);
		// Test collection visibility before search: zero search matches must be an empty page, not a missing collection.
		if (collection is not ("game" or "all") && await Wiki.CountPagesAsync(null, visibility) == 0) return NotFound();
		if (direct && !string.IsNullOrWhiteSpace(category))
		{
			// A subcategory the reader may not open stays in the list, by its title; the others head the page.
			var open = await SelectCategoryAsync(await VisibilityAsync(), membership, collection, category);
			visibility = open.WithListedTitles();
			var below = new HashSet<string>(visibility.ExcludedPageIds ?? new HashSet<string>(), StringComparer.Ordinal);
			foreach (var subcategory in await SubcategoriesAsync(category, open))
			{
				below.Add(subcategory.Id);
				below.UnionWith(await Wiki.GetPageIdsByCategoryAsync(subcategory.Slug, visibility));
			}

			visibility = visibility with { ExcludedPageIds = below };
		}

		visibility = await SearchAsync(visibility, search, lang);
		(skip, take) = ClampPage(skip, take);
		WikiPageCursor cursor = after is { Length: > 0 } ? new WikiPageAfter(after)
			: before is { Length: > 0 } ? new WikiPageBefore(before)
			: new WikiPageAt(skip);
		// A window holds at least one row; take=0 asks only for the count.
		Result<WikiPageWindow> read = take == 0 ? new WikiPageWindow([], null, null) : await WindowAsync(category, cursor, take, visibility);
		if (read is not WikiPageWindow) read = await WindowAsync(category, new WikiPageAt(skip), take, visibility);
		if (read is not WikiPageWindow window) return Problem("The wiki listing could not be read.");
		var rows = window.Pages;
		var total = string.IsNullOrWhiteSpace(category)
			? await Wiki.CountPagesAsync(null, visibility)
			: await Wiki.CountPagesInCategoryAsync(category, visibility);
		if (window.Next is { } next) Response.Headers["X-Next-Page"] = next;
		if (window.Previous is { } previous) Response.Headers["X-Previous-Page"] = previous;
		Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
		return Ok((await LocalizedListAsync(rows, lang, visibility, summaries: direct)).Select(row =>
		{
			var owner = membership.Packages.FirstOrDefault(pair => pair.Value.Contains(row.Id)).Key;
			return row with { CollectionId = owner ?? "game", CollectionName = owner is null ? null : CollectionLabel(membership, owner) };
		}).ToList());
	}
}
