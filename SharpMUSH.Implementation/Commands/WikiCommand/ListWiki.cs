using System.Text.RegularExpressions;
using Mediator;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;

namespace SharpMUSH.Implementation.Commands.WikiCommand;

/// <summary>
/// @wiki/list [&lt;namespace&gt;], @wiki/category &lt;name&gt;, @wiki/search &lt;text&gt;,
/// @wiki/recent [&lt;count&gt;] — page discovery subcommands.
/// </summary>
public static class ListWiki
{
	private const int MaxListed = 100;
	private const int SearchScanPageSize = 200;
	private const int MaxSearchResults = 25;

	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource">
	/// <c>/SOURCE</c>: list source-locale titles, skipping localization entirely.
	/// </param>
	public static async ValueTask<MString> List(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString? nsArg,
		string? locale = null,
		bool forceSource = false)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);

		WikiNamespace? ns = null;
		var nsText = nsArg?.ToPlainText().Trim();
		if (!string.IsNullOrEmpty(nsText))
		{
			if (!Enum.TryParse<WikiNamespace>(nsText, ignoreCase: true, out var parsed))
			{
				await notifyService.Notify(executor,
					$"WIKI: Unknown namespace '{nsText}'. Valid: {string.Join(", ", Enum.GetValues<WikiNamespace>().Select(WikiHelpers.NamespaceName))}.", executor);
				return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
			}
			ns = parsed;
		}

		// The rows and the total are drawn from one visibility, so the header cannot disclose what the rows hide.
		var visibility = (await WikiCommandHelper.VisibilityAsync(parser, executor)).WithListedTitles();
		var pages = await wikiService.GetAllPagesAsync(0, MaxListed, ns, visibility);
		var total = await wikiService.CountPagesAsync(ns, visibility);

		// Both terms are drawn from the same population — the pages this reader may see — so the remainder
		// is "visible pages past the window", and neither the title nor this line reveals a draft.
		var output = WikiCommandHelper.PageListing(parser.HouseLook(),
			$"{total} page(s){(ns is null ? "" : $" in namespace '{nsText!.ToLowerInvariant()}'")}",
			await PageRowsAsync(localization, pages, locale, forceSource, visibility),
			after: total > pages.Count ? $"… and {total - pages.Count} more. See the web portal for the full index." : null);
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>
	/// <c>@wiki/category &lt;name&gt;</c>: the pages a category holds — every page whose category list
	/// names it — with its subcategories listed first, as MediaWiki's category page does.
	/// </summary>
	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource"><c>/SOURCE</c>: list source-locale titles, skipping localization entirely.</param>
	public static async ValueTask<MString> Category(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString categoryArg,
		string? locale = null,
		bool forceSource = false)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var name = categoryArg.ToPlainText().Trim();
		if (name.StartsWith("category:", StringComparison.OrdinalIgnoreCase)) name = name["category:".Length..];
		var key = WikiHelpers.CategoryKey(name);
		if (key.Length == 0)
		{
			await notifyService.Notify(executor, "WIKI: Which category?", executor);
			return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
		}

		var output = await CategoryListingAsync(parser, executor, wikiService, localization, key, locale, forceSource);
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>
	/// The category <paramref name="key"/>'s subcategories and pages as <paramref name="executor"/> may see them, as
	/// <c>@wiki/category</c> lists them and a category's own page shows them under its text.
	/// </summary>
	public static async ValueTask<MString> CategoryListingAsync(
		IMUSHCodeParser parser,
		AnySharpObject executor,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		string key,
		string? locale,
		bool forceSource)
	{
		var visibility = (await WikiCommandHelper.VisibilityAsync(parser, executor)).WithListedTitles();
		var members = await wikiService.GetByCategoryAsync(key, 0, MaxListed, visibility);
		var subcategories = members.Where(p => p.Namespace == WikiHelpers.NamespaceName(WikiNamespace.Category)).ToList();
		var pages = members.Except(subcategories).ToList();

		var names = forceSource
			? null
			: await localization.GetCategoryNamesAsync(locale, await WikiCommandHelper.VisibilityAsync(parser, executor));
		// A locked subcategory is named by its title in the reader's locale, as a locked page row is.
		var locked = subcategories.Where(visibility.Locks).ToList();
		var lockedTitles = forceSource
			? locked.ToDictionary(p => p.Id, p => p.Title)
			: (await localization.LocalizeAllAsync(locked, locale, includeDrafts: false)).ToDictionary(p => p.Page.Id, p => p.Title);
		return WikiCommandHelper.PageListing(parser.HouseLook(),
			$"Category '{WikiHelpers.CategoryLabel(key, names)}' — {pages.Count} page(s), {subcategories.Count} subcategory(ies)",
			await PageRowsAsync(localization, pages, locale, forceSource, visibility),
			before: subcategories.Count == 0
				? null
				: ServerLayout.KeyValues([("Subcategories", MarkupText.Plain(string.Join(", ",
					subcategories.Select(p => lockedTitles.TryGetValue(p.Id, out var lockedTitle)
						? $"Category:{lockedTitle} (locked)"
						: $"Category:{WikiHelpers.CategoryLabel(p.Slug, names)}"))))]));
	}

	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource"><c>/SOURCE</c>: match source bodies only, ignoring every translation.</param>
	public static async ValueTask<MString> Search(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString needleArg,
		string? locale = null,
		bool forceSource = false)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var needle = needleArg.ToPlainText().Trim();

		if (needle.Length == 0)
		{
			await notifyService.Notify(executor, "WIKI: What do you want to search for?", executor);
			return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
		}

		var visibility = (await WikiCommandHelper.VisibilityAsync(parser, executor)).WithListedTitles();
		var matches = await SearchPagesAsync(wikiService, localization, needle, MaxSearchResults, visibility, locale, forceSource);

		// The locale marker mirrors @wiki/view's: shown only when the hit is somewhere the reader is not
		// already looking. Without it, a page whose English title and body contain the needle nowhere looks
		// like a false positive.
		var rows = matches.Select(m => WikiCommandHelper.PageRow(m.Page) switch
		{
			_ when visibility.Locks(m.Page) => WikiCommandHelper.LockedRow(m.Page, m.Page.Title),
			var row when m.Locale.Equals(localization.SourceLocaleOf(m.Page), StringComparison.OrdinalIgnoreCase) => row,
			var row => [row[0], $"{row[1]} [{m.Locale}]", .. row[2..]],
		}).ToList();
		var output = WikiCommandHelper.PageListing(parser.HouseLook(), $"{matches.Count} page(s) matching '{needle}'", rows);
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource">
	/// <c>/SOURCE</c>: list source-locale titles, skipping localization entirely.
	/// </param>
	public static async ValueTask<MString> Recent(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString? countArg,
		string? locale = null,
		bool forceSource = false)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);

		var count = 10;
		var countText = countArg?.ToPlainText().Trim();
		if (!string.IsNullOrEmpty(countText) && (!int.TryParse(countText, out count) || count < 1 || count > 50))
		{
			await notifyService.Notify(executor, "WIKI: Count must be a number between 1 and 50.", executor);
			return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
		}

		// The store filters before counting, so a burst of draft edits neither shows nor shortens the answer.
		// No total is rendered beside these rows, and none should be: it would be the same disclosure
		// @wiki/list's header was.
		var pages = await wikiService.GetRecentChangesAsync(
			count, await WikiCommandHelper.VisibilityAsync(parser, executor));

		var output = WikiCommandHelper.PageListing(parser.HouseLook(), "Recently edited pages",
			await PageRowsAsync(localization, pages, locale, forceSource));
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>
	/// A listing's rows, each title resolved into the reader's locale unless <paramref name="forceSource"/>.
	/// </summary>
	/// <remarks>
	/// <c>includeDrafts: false</c> even for a wizard: a listing is a discovery surface, and an unpublished
	/// translation's title appearing in it is exactly the leak the visibility filter exists to prevent. A
	/// staffer who wants to see a draft translation opens the page.
	/// </remarks>
	/// <param name="visibility">
	/// What the pages were drawn with: a page it <see cref="WikiVisibility.Locks(WikiPage)"/> is a title marked
	/// <c>(locked)</c>, with no revision or date.
	/// </param>
	internal static async ValueTask<IReadOnlyCollection<string[]>> PageRowsAsync(
		IWikiLocalizationService localization,
		IReadOnlyList<WikiPage> pages,
		string? locale,
		bool forceSource,
		WikiVisibility? visibility = null)
	{
		if (forceSource)
			return pages.Select(page => visibility?.Locks(page) == true
				? WikiCommandHelper.LockedRow(page, page.Title)
				: WikiCommandHelper.PageRow(page)).ToList();

		var localized = await localization.LocalizeAllAsync(pages, locale, includeDrafts: false);
		return localized.Select(page => visibility?.Locks(page.Page) == true
			? WikiCommandHelper.LockedRow(page.Page, page.Title)
			: WikiCommandHelper.PageRow(page)).ToList();
	}

	/// <summary>
	/// Case-insensitive title/plaintext substring scan over both content streams — every page's source
	/// body and every translation's — paged through each in turn. Adequate for in-game scale; a full-text
	/// index (area 14) can replace it.
	/// </summary>
	/// <remarks>
	/// Entirely in-process, which is why adding locales needed no query-language work in any backend: the
	/// translation stream is fetched in bulk exactly as the page stream is. The cost is that the scan
	/// reads roughly twice the rows. At in-game wiki sizes (hundreds of pages, capped at 100 results) that
	/// is not worth an index.
	/// </remarks>
	/// <param name="visibility">
	/// The pages this caller may see (<see cref="WikiCommandHelper.VisibilityAsync"/>); its
	/// <see cref="WikiVisibility.IncludeDrafts"/> also decides unpublished translations. There is no default:
	/// both bulk accessors return everything, so every call site has to decide, and a safe-looking default is
	/// how the filter went missing here in the first place.
	/// </param>
	/// <param name="requestedLocale">
	/// The reader's locale, used only to break ties: a page matching in several locales is reported under
	/// the reader's own if that is one of them. Never affects <em>which</em> pages match — a reader should
	/// find a page whatever language the word they remember was written in.
	/// </param>
	/// <param name="forceSource">Match source bodies only, skipping the translation stream entirely.</param>
	internal static async Task<List<WikiSearchMatch>> SearchPagesAsync(
		IWikiService wikiService,
		IWikiLocalizationService localization,
		string needle,
		int maxResults,
		WikiVisibility visibility,
		string? requestedLocale,
		bool forceSource = false)
	{
		var reader = WikiHelpers.NormalizeLocaleOrEmpty(requestedLocale ?? string.Empty);
		var byPage = new Dictionary<string, WikiSearchMatch>(StringComparer.Ordinal);
		var order = new List<string>();

		// A needle with a * or ? is a wildcard pattern found anywhere in the text, as +help/search reads
		// one: "home*" finds what "home" does, and "h?me" finds "home" and "hame".
		var glob = needle.AsSpan().IndexOfAny('*', '?') >= 0
			? SoftcodeRegex.Wildcard($"*{needle}*", RegexOptions.CultureInvariant)
			: null;

		// A locked page (a listed private page the reader is not in) is found by its title only: its text is its members'.
		bool HitPage(WikiPage page, string title, string plainText)
			=> Hit(title, visibility.Locks(page) ? string.Empty : plainText);

		bool Hit(string title, string plainText) => glob is not null
			? SoftcodeRegex.IsMatch(glob, title) || SoftcodeRegex.IsMatch(glob, plainText)
			: title.Contains(needle, StringComparison.OrdinalIgnoreCase)
				|| plainText.Contains(needle, StringComparison.OrdinalIgnoreCase);

		void Record(WikiPage page, string locale)
		{
			if (byPage.TryGetValue(page.Id, out var existing))
			{
				// One page is one result however many of its locales matched. Which locale gets reported
				// only matters when several did: prefer the reader's own, so a French reader who found a
				// page by a French word is told [fr] rather than being pointed at the English it also hit.
				if (reader.Length > 0
					&& !existing.Locale.Equals(reader, StringComparison.OrdinalIgnoreCase)
					&& locale.Equals(reader, StringComparison.OrdinalIgnoreCase))
					byPage[page.Id] = existing with { Locale = locale };
				return;
			}

			byPage.Add(page.Id, new WikiSearchMatch(page, locale));
			order.Add(page.Id);
		}

		var skip = 0;
		while (order.Count < maxResults)
		{
			var batch = await wikiService.GetAllPagesAsync(skip, SearchScanPageSize);
			if (batch.Count == 0) break;

			foreach (var page in batch.Where(page => visibility.Admits(page) && HitPage(page, page.Title, page.PlainText)))
			{
				Record(page, localization.SourceLocaleOf(page));
			}

			if (batch.Count < SearchScanPageSize) break;
			skip += SearchScanPageSize;
		}

		if (forceSource) return Ordered();

		// Pages reached from a translation are loaded one by one and memoised. Bounded by maxResults, and
		// only paid for by a hit — the alternative, holding the whole page stream in memory to join
		// against, costs the same reads plus the pages that matched nothing.
		var pages = new Dictionary<string, WikiPage?>(StringComparer.Ordinal);
		skip = 0;
		while (order.Count < maxResults)
		{
			var batch = await wikiService.GetAllTranslationsAsync(skip, SearchScanPageSize);
			if (batch.Count == 0) break;

			var hits = batch.Where(translation => (visibility.IncludeDrafts || translation.Published)
				&& Hit(translation.Title, translation.PlainText));
			foreach (var translation in hits)
			{
				if (byPage.TryGetValue(translation.PageId, out var already))
				{
					if ((translation.Published || !visibility.Locks(already.Page))
						&& HitPage(already.Page, translation.Title, translation.PlainText)) Record(already.Page, translation.Locale);
					continue;
				}

				if (!pages.TryGetValue(translation.PageId, out var page))
				{
					page = await wikiService.GetByIdAsync(translation.PageId) is WikiPage found ? found : null;
					pages[translation.PageId] = page;
				}

				// A page deleted between the two scans, or a page this reader may not see: a published
				// translation does not make a draft or restricted page discoverable.
				// A locked page is found by a published translation only: a draft one's title is not the reader's to see.
				if (page is null || !visibility.Admits(page) || (!translation.Published && visibility.Locks(page))
					|| !HitPage(page, translation.Title, translation.PlainText)) continue;

				Record(page, translation.Locale);
			}

			if (batch.Count < SearchScanPageSize) break;
			skip += SearchScanPageSize;
		}

		return Ordered();

		List<WikiSearchMatch> Ordered() => order.Take(maxResults).Select(id => byPage[id]).ToList();
	}
}
