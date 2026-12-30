using System.Globalization;
using SharpMUSH.Library.Authorization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using Mediator;
using SharpMUSH.Documentation.MarkdownToAsciiRenderer;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Wiki.Semantics;

namespace SharpMUSH.Implementation.Commands.WikiCommand;

/// <summary>
/// @wiki &lt;page&gt; / @wiki/view &lt;page&gt; — display a wiki page rendered for the
/// terminal, and @wiki/history &lt;page&gt; — show the revision log.
/// </summary>
/// <remarks>
/// Both surfaces render unpublished content only under <c>/DRAFT</c> and only for a reader who passes
/// <c>wiki.drafts</c>. The header still names the page and marks it
/// <c>(draft)</c>, so a draft reads as withheld rather than as missing.
/// </remarks>
public static class ViewWiki
{
	private const int RenderWidth = 78;

	/// <summary>
	/// The stand-in for an unpublished body or revision log. Deliberately not "no such page": the page
	/// exists, the header above this line already says so, and answering with a lie would make a draft
	/// indistinguishable from a typo for the staff who have to work with both.
	/// </summary>
	/// <param name="what">The withheld part, named in the reader's terms: "body" or "revision history".</param>
	/// <param name="maySeeDrafts">
	/// Adds the <c>/DRAFT</c> hint. Keyed on permission and never on the switch, so a reader who may not
	/// see drafts gets byte-identical output with and without it — the switch can never be used to probe
	/// for a draft's existence.
	/// </param>
	private static MString DraftWithheld(string what, bool maySeeDrafts) =>
		MarkupText.Plain($"WIKI: This is a draft; its {what} is not shown."
			+ (maySeeDrafts ? " Add /DRAFT to read it." : string.Empty));

	/// <summary>
	/// Whether the served content may be shown to a reader with no draft permission. Both flags have to
	/// agree, and the page's is the one that can veto.
	/// </summary>
	/// <remarks>
	/// A page and each of its translations carry independent <c>Published</c> flags, and it is the page's
	/// that decides whether the article exists publicly at all. Reading the served row's flag alone let a
	/// published translation speak for an unpublished page: a mortal whose locale matched was handed the
	/// draft in full, unmarked, without asking for <c>/DRAFT</c>. The body and the revision log both call
	/// this rather than deriving it separately — one rule, because two is how the discrepancy arose.
	/// </remarks>
	private static bool IsPublic(WikiPage page, LocalizedWikiPage? localized) =>
		page.Published && (localized?.Published ?? true);

	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource">
	/// <c>/SOURCE</c>: skip localization entirely and render the page as authored. Distinct from a null
	/// <paramref name="locale"/>, which still resolves through the configured default.
	/// </param>
	/// <param name="showDraft">
	/// <c>/DRAFT</c>: render an unpublished body rather than withholding it. Subject to
	/// <c>wiki.drafts</c> — on its own it grants nothing.
	/// </param>
	/// <param name="showRaw">
	/// <c>/MD</c>: show the stored markdown instead of the rendered body, so a builder can read the
	/// source of the page they are about to <c>@wiki/edit</c> without detouring through
	/// <c>wiki(&lt;page&gt;, markdown)</c>. Reveals nothing extra: it changes the presentation of a body
	/// the reader is already allowed to see, and is applied after the same draft gate.
	/// </param>
	/// <param name="spoiler">
	/// <c>@wiki/spoiler &lt;page&gt;=&lt;n&gt;</c>: show only the page's <paramref name="spoiler"/>th spoiler, opened,
	/// numbered from 1 as <see cref="WikiCallouts.Spoilers"/> orders them. Behind every gate the whole page is.
	/// </param>
	public static async ValueTask<MString> Handle(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString target,
		string? locale = null,
		bool forceSource = false,
		bool showDraft = false,
		bool showRaw = false,
		int? spoiler = null)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		// "page#heading" shows that heading's section of the page.
		var (pageTarget, heading) = WikiHelpers.SplitHeading(target.ToPlainText());
		var (ns, slug) = WikiHelpers.ResolveTitle(pageTarget);
		// A page whose own title holds a # is that page before it is a section of another.
		if (heading is not null && WikiHelpers.ResolveTitle(target.ToPlainText().Trim()) is var (wholeNs, wholeSlug)
			&& await wikiService.GetBySlugAsync(wholeSlug, wholeNs) is WikiPage)
		{
			(ns, slug, heading) = (wholeNs, wholeSlug, null);
		}

		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page)
		{
			await notifyService.Notify(executor, $"WIKI: No such page: {target.ToPlainText().Trim()}", executor);
			return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiPage);
		}

		// A page whose read requirements the reader does not meet is not there for them, header and all.
		// Drafts are another matter (#740): the header shows, and the body needs wiki.drafts or authorship.
		var access = WikiCommandHelper.Access(parser);
		var reader = await WikiCommandHelper.ReaderAsync(parser, executor);
		if (!(await access.DecideAsync(reader, page, WikiAction.Read)).Allowed)
			return await WikiCommandHelper.UnreadableAsync(parser, notifyService, executor, page, target);

		var maySeeDrafts = MaySeeDrafts(reader, page);
		var localized = forceSource
			? null
			: await localization.LocalizeAsync(page, locale, maySeeDrafts);
		// A body the reader may not read is not searched for a heading either: a section's title, or the
		// answer that there is none, would tell them what an unpublished draft says.
		bool BodyReadable(LocalizedWikiPage? candidate) => IsPublic(page, candidate) || (showDraft && maySeeDrafts);
		// A translation without the heading shows the source language's section, marked as a fallback page is.
		var sectionFallback = heading is not null && localized is not null && BodyReadable(localized) && BodyReadable(null)
			&& WikiSections.Cut(localized.MarkdownSource, heading) is null && WikiSections.Cut(page.MarkdownSource, heading) is not null;
		if (sectionFallback) localized = null;

		var title = localized?.Title ?? page.Title;
		var markdown = localized?.MarkdownSource ?? page.MarkdownSource;
		var revision = localized?.RevisionNumber ?? page.RevisionNumber;
		var published = IsPublic(page, localized);
		// Only shown when a different language was served than asked for — silently handing a reader
		// English is how a translation gap goes unnoticed in game exactly as it does on the web.
		var localeMarker = sectionFallback
			? $" [{localization.SourceLocaleOf(page)}]"
			: localized is { IsFallback: true } ? $" [{localized.Locale}]" : string.Empty;
		WikiSection? section = null;
		if (heading is not null && BodyReadable(localized))
		{
			if (WikiSections.Cut(markdown, heading) is not { } cut)
			{
				await notifyService.Notify(executor, $"WIKI: That page has no section {heading}.", executor);
				return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiSection);
			}

			section = cut;
			markdown = cut.Markdown;
		}

		var line = ServerLayout.Build(new Rule(), RenderWidth, parser.HouseLook());
		var restricted = (await access.RequirementsAsync()).HasPageRules(page.Id);
		var markers = $"{(published ? "" : " (draft)")}{(restricted ? " (restricted)" : "")}";
		// A category's name is its category page's title, in the reader's language where it is translated.
		var categoryNames = forceSource
			? null
			: await localization.GetCategoryNamesAsync(locale, await WikiCommandHelper.VisibilityAsync(parser, executor));
		var categories = page.Categories.Count > 0
			? string.Join(", ", page.Categories.Select(c => WikiHelpers.CategoryLabel(c, categoryNames)))
			: "-";

		// An unpublished body is opt-in even for a wizard: reading a draft is a deliberate act, not the
		// default a stray @wiki on a half-written page should perform. The gate is the same whether the
		// body is rendered or raw — /MD is a presentation choice made after permission, never before it.
		MString rendered;
		var bodyShown = BodyReadable(localized);
		if (!bodyShown)
		{
			rendered = DraftWithheld("body", maySeeDrafts);
		}
		else if (showRaw && spoiler is null)
		{
			// Byte-exact, deliberately: the point of /MD is source you can paste back into @wiki/edit,
			// so nothing here may wrap, re-indent or otherwise touch it. MarkupText.Plain also means the
			// markdown's own [ ] % $ reach the player as text rather than as anything to evaluate.
			rendered = MarkupText.Plain(markdown);
		}
		else
		{
			// WikiCommandRenderer rather than the shared default: a [[wiki link]] in the body is only
			// followable from a surface that can navigate the wiki, and this is that surface. A page's
			// pictures are the wiki's own, shown wherever image_hosts allows them, as the portal shows them.
			var document = RecursiveMarkdownHelper.ParseWiki(markdown);
			// Each embed is answered for this reader, as the portal answers it for its reader.
			if (WikiEmbeds.Blocks(document).Count > 0)
				await parser.ServiceProvider.GetRequiredService<IWikiEmbedService>().AnswerAsync(document,
					new WikiEmbedReading(reader, page, locale, RecursiveMarkdownHelper.ParseWiki, forceSource));
			var spoilers = WikiCallouts.Spoilers(document);
			if (spoiler is { } missing && (missing < 1 || missing > spoilers.Count))
			{
				await notifyService.Notify(executor, $"WIKI: That page has no spoiler {missing}.", executor);
				return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
			}

			var cosmetic = parser.ServiceProvider.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue.Cosmetic;
			var renderer = new WikiCommandRenderer(RenderWidth, parser)
			{
				PageReference = WikiCommandHelper.DisplayReference(page) + (section is null ? string.Empty : $"#{section.Id}"),
				// A spoiler opened from this view is read the way this view was: the source locale if this view showed it
				// (the reader's own LOCALE otherwise, which the link reads again), and the draft if asked.
				SpoilerSwitches = $"{(forceSource ? "/source" : "")}{(showDraft ? "/draft" : "")}",
				ImageAllowed = source => ImageHostPolicy.Allows(source, cosmetic.ImageHosts, cosmetic.ImageHostList),
				// An opened spoiler is all this view shows, so its own listings are the ones answered.
				LiveBlocks = await LiveBlocksWiki.AnswerAsync(parser.HouseLook(), wikiService, localization,
					spoiler is { } opened ? spoilers[opened - 1] : document,
					await WikiCommandHelper.VisibilityAsync(parser, executor), RenderWidth, locale, forceSource),
			};
			rendered = spoiler is { } number ? renderer.RenderOpenedSpoiler(spoilers[number - 1]) : renderer.Render(document);
		}

		// A draft's facts are withheld with its body; the pages naming it are other pages, shown either way.
		// A spoiler opened on its own is that spoiler alone.
		var facts = spoiler is null && section is null
			? await FactsAsync(parser.HouseLook(), wikiService, await WikiCommandHelper.VisibilityAsync(parser, executor), page, bodyShown)
			: null;
		// A category's page lists its members under its text, as the portal does; they are other pages, shown either way.
		var members = !showRaw && spoiler is null && section is null && page.Namespace == WikiHelpers.NamespaceName(WikiNamespace.Category)
			? await ListWiki.CategoryListingAsync(parser, executor, wikiService, localization, page.Slug, locale, forceSource)
			: null;
		var place = spoiler is null && section is null
			? await PlaceAsync(parser.HouseLook(), wikiService, localization, await WikiCommandHelper.VisibilityAsync(parser, executor),
				page, forceSource ? null : locale, forceSource, maySeeDrafts)
			: null;
		var output = MarkupText.Join(MarkupText.NewLine, [
			line,
			// A section's heading follows the title after a › (a > for a client without UTF-8).
			MarkupText.Concat([
				MarkupText.Plain($"Wiki: {title}"),
				.. section is null ? [] : new[] { MarkupText.Plain(" "), MarkupText.StandIn(MarkupText.Plain("›"), ">"), MarkupText.Plain($" {section.Title}") },
				MarkupText.Plain($" [{page.Namespace}]{markers}"),
			]),
			MarkupText.Plain($"Categories: {categories}   Rev {revision}{localeMarker} — {page.UpdatedAt:yyyy-MM-dd HH:mm}"),
			line,
			rendered,
			.. place is null ? [] : new[] { place },
			.. facts is null ? [] : new[] { facts },
			.. members is null ? [] : new[] { members },
			line,
		]);

		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>The most pages listed for each property under "Named by"; past it, a link runs the query listing all.</summary>
	public const int MaxNamers = 20;

	/// <summary>
	/// The page's facts under their properties' labels, a page value linking to <c>@wiki</c> of that page and any other
	/// value to <c>@wiki/query</c> for the pages sharing it; then, by property, the pages whose facts name this one.
	/// Null when there is neither.
	/// </summary>
	private static async Task<MString?> FactsAsync(LayoutTheme look, IWikiService wikiService, WikiVisibility visibility, WikiPage page, bool stated)
	{
		var schema = await wikiService.GetFactSchemaAsync();
		var shown = new List<(string Property, MString Value)>();
		foreach (var fact in stated ? page.Facts : [])
		{
			if (!WikiFactEntry.NamesPage(schema, fact))
				shown.Add((fact.Property, ServerLayout.CommandLink(fact.Value, QueryCommand(fact.Property, fact.Value))));
			else if (await wikiService.GetByIdAsync(fact.Value) is WikiPage target && visibility.Admits(target))
				shown.Add((fact.Property, PageLink(target)));
		}
		var namedBy = await WikiFactEntry.NamedByAsync(wikiService, schema, page, visibility, MaxNamers);
		if (shown.Count == 0 && namedBy.Count == 0) return null;

		var separator = MarkupText.Plain(" · ");
		List<Block> parts = [];
		if (shown.Count > 0)
			parts.AddRange(new Rule(MarkupText.Plain("Facts")), ServerLayout.KeyValues(shown.GroupBy(f => f.Property)
				.Select(g => (WikiFactEntry.Label(schema, g.Key), MarkupText.Join(separator, g.Select(f => f.Value))))));
		if (namedBy.Count > 0)
			parts.AddRange(new Rule(MarkupText.Plain("Named by")), ServerLayout.KeyValues(namedBy
				.Select(n => (WikiFactEntry.Label(schema, n.Property), MarkupText.Join(separator, [
					.. n.Pages.Select(PageLink),
					.. n.More ? [ServerLayout.CommandLink("more", QueryCommand(n.Property, WikiCommandHelper.DisplayReference(page)))] : Array.Empty<MString>(),
				])))));
		return ServerLayout.Build(new Stack([.. parts]), RenderWidth, look);
	}

	/// <summary>The most subpages <c>@wiki</c> lists; past it, the list says how many more there are.</summary>
	public const int MaxSubpages = 200;

	/// <summary>
	/// Where the page sits, as the portal shows it: the pages above it, outermost first, and the subpages directly below
	/// it, each a link to <c>@wiki</c> of that page. Only pages the reader may read. Null when there is neither.
	/// </summary>
	private static async Task<MString?> PlaceAsync(LayoutTheme look, IWikiService wikiService, IWikiLocalizationService localization,
		WikiVisibility visibility, WikiPage page, string? locale, bool forceSource, bool includeDrafts)
	{
		var ns = WikiHelpers.ParseNamespace(page.Namespace) ?? WikiNamespace.Main;
		var above = await wikiService.GetPagesAboveAsync(ns, page.Slug, visibility);
		var below = await wikiService.GetSubpagesAsync(ns, page.Slug, MaxSubpages, visibility);
		if (above.Count == 0 && below.Total == 0) return null;

		var titles = forceSource
			? []
			: (await localization.LocalizeAllAsync([.. above, .. below.Pages], locale, includeDrafts))
				.ToDictionary(row => row.Page.Id, row => row.Title, StringComparer.Ordinal);
		List<(MString Label, MString Value)> rows = [];
		if (above.Count > 0)
			rows.Add((MarkupText.Plain("Above"), MarkupText.Join(
				MarkupText.Concat([MarkupText.Plain(" "), MarkupText.StandIn(MarkupText.Plain("›"), ">"), MarkupText.Plain(" ")]),
				above.Select((row, index) => Link(row, index == 0 ? null : above[index - 1].Slug)))));
		if (below.Total > 0)
			rows.Add((MarkupText.Plain("Subpages"), MarkupText.Join(MarkupText.Plain(" · "), [
				.. below.Pages.Select(row => Link(row, page.Slug)),
				.. below.Total > below.Pages.Count ? [MarkupText.Plain($"and {below.Total - below.Pages.Count} more")] : Array.Empty<MString>(),
			])));
		return ServerLayout.Build(new Stack([new Rule(), ServerLayout.KeyValues(rows)]), RenderWidth, look);

		MString Link(WikiPage row, string? parent) => ServerLayout.CommandLink(
			WikiSubpages.Label(titles.GetValueOrDefault(row.Id, row.Title), row.Slug, parent), $"@wiki {WikiCommandHelper.DisplayReference(row)}");
	}

	/// <summary>The command listing the pages that state <paramref name="value"/> for <paramref name="property"/>, unevaluated.</summary>
	private static string QueryCommand(string property, string value) => $"@wiki/query/noeval {property}={value}";

	private static MString PageLink(WikiPage page) => ServerLayout.CommandLink(page.Title, $"@wiki {WikiCommandHelper.DisplayReference(page)}");

	/// <param name="locale">The reader's locale, or null for the configured default.</param>
	/// <param name="forceSource"><c>/SOURCE</c>: show the source locale's stream whatever the reader's is.</param>
	/// <param name="showDraft">
	/// <c>/DRAFT</c>: list an unpublished stream's revisions rather than withholding them. Edit summaries
	/// are author-written prose about unpublished content, so the log is gated exactly as the body is
	/// rather than acquiring a visibility rule of its own.
	/// </param>
	public static async ValueTask<MString> History(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		IWikiLocalizationService localization,
		INotifyService notifyService,
		MString target,
		string? locale = null,
		bool forceSource = false,
		bool showDraft = false)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var (ns, slug) = WikiHelpers.ResolveTitle(target.ToPlainText());

		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page)
		{
			await notifyService.Notify(executor, $"WIKI: No such page: {target.ToPlainText().Trim()}", executor);
			return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiPage);
		}

		// Revision numbering restarts at 1 per locale, so the stream has to be picked explicitly — the same
		// reason GET /revisions takes ?lang=. It must be picked from the locale actually *served*, not the
		// one asked for: resolving the requested locale directly would show a `de` reader an empty history
		// for a page they can read perfectly well in English, which is a read failing for locale reasons.
		// This mirrors WikiController.ResolveRevisionStreamAsync exactly.
		// Same gates as Handle.
		var reader = await WikiCommandHelper.ReaderAsync(parser, executor);
		if (!(await WikiCommandHelper.Access(parser).DecideAsync(reader, page, WikiAction.Read)).Allowed)
			return await WikiCommandHelper.UnreadableAsync(parser, notifyService, executor, page, target);

		var maySeeDrafts = MaySeeDrafts(reader, page);
		var localized = forceSource ? null : await localization.LocalizeAsync(page, locale, maySeeDrafts);
		var stream = localized is null
			|| string.Equals(localized.Locale, localization.SourceLocaleOf(page), StringComparison.OrdinalIgnoreCase)
			? string.Empty
			: localized.Locale;

		var streamMarker = stream.Length == 0 ? string.Empty : $" ({stream})";
		Block history;
		if (IsPublic(page, localized) || (showDraft && maySeeDrafts))
		{
			var revisions = stream.Length == 0
				? await wikiService.GetRevisionsAsync(page.Id)
				: await wikiService.GetRevisionsForLocaleAsync(page.Id, stream, 0, 20);

			var editors = new Dictionary<string, string>();
			foreach (var editor in revisions.Select(r => r.EditorDbref).Distinct())
			{
				editors[editor] = DBRef.TryParse(editor, out var parsed) && parsed is { } dbref
					&& await mediator.Send(new GetObjectNodeQuery(dbref)) is AnySharpObject who
						? who.Object().Name
						: editor;
			}

			history = ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Rev")) { Alignment = Alignment.Right, Wrap = false },
					new TableColumn(MarkupText.Plain("Edited")) { Wrap = false },
					new TableColumn(MarkupText.Plain("By")) { Wrap = false, Priority = 2 },
					new TableColumn(MarkupText.Plain("Summary")) { Min = 10 },
				],
				revisions.Select(r => (IEnumerable<string>)
					[$"r{r.RevisionNumber}", r.Timestamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), editors[r.EditorDbref], r.EditSummary ?? ""]));
		}
		else
		{
			history = new TextBlock(DraftWithheld("revision history", maySeeDrafts));
		}

		var output = ServerLayout.Build(ServerLayout.Panel(
			MarkupText.Plain($"Revision history for {localized?.Title ?? page.Title} [{page.Namespace}]{streamMarker}"), history), 78, parser.HouseLook());
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>
	/// Whether this reader may see the page's unpublished body, history and translations: it holds
	/// <c>wiki.drafts</c> or wrote the page.
	/// </summary>
	private static bool MaySeeDrafts(WikiReader reader, WikiPage page)
		=> reader.Has(PortalPermission.WikiDrafts)
			|| (reader.Dbref is { Length: > 0 } me && string.Equals(page.AuthorDbref, me, StringComparison.Ordinal));
}
