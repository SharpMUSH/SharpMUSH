using SharpMUSH.Implementation.Common;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Commands.WikiCommand;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Wiki.Semantics;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	/// <summary>
	/// wiki(&lt;page&gt;[, &lt;field&gt;[, &lt;locale&gt;]])
	/// Returns information about a wiki page. The page target accepts a namespace
	/// prefix ("Help:Markdown Guide"). Fields: text (default), markdown, title,
	/// locale, categories, namespace, revision, updated, author, lock, above, subpages.
	/// The optional third argument names a locale; it defaults to the executor's LOCALE.
	/// Unpublished pages and unpublished translations are never reachable.
	/// </summary>
	[SharpFunction(Name = "wiki", MinArgs = 1, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["page", "field", "locale"])]
	public async ValueTask<CallState> wiki(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var target = args["0"].Message.ToPlainText();
		var field = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, "text").ToPlainText().Trim().ToLowerInvariant();

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		// "page#heading" answers the page's fields with its body cut to that heading's section.
		var (pageTarget, heading) = WikiHelpers.SplitHeading(target);
		var (ns, slug) = WikiHelpers.ResolveTitle(pageTarget);
		// A page whose own title holds a # is that page before it is a section of another.
		if (heading is not null && WikiHelpers.ResolveTitle(target.Trim()) is var (wholeNs, wholeSlug)
			&& await wikiService.GetBySlugAsync(wholeSlug, wholeNs) is WikiPage)
		{
			(ns, slug, heading) = (wholeNs, wholeSlug, null);
		}
		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page)
		{
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);
		}

		// An unpublished page is not reachable from softcode at all, which is the same rule wikilist(),
		// wikisearch() and wikirecent() apply. includeDrafts below only filters unpublished *translations*;
		// on its own it left every draft page's body, title and metadata one wiki() call away from anybody
		// who could guess a slug. A page whose read requirements the executor does not meet is just as
		// absent. The answer is the one an absent page gives, because "this page exists but you may not
		// read it" is itself the disclosure.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var visibility = await WikiCommandHelper.SoftcodeVisibilityAsync(parser, executor);
		if (!visibility.Admits(page))
		{
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);
		}

		var localization = parser.ServiceProvider.GetRequiredService<IWikiLocalizationService>();

		// Third argument wins; otherwise the executor's LOCALE, exactly as @wiki does. An unparseable tag is
		// treated as absent by the localization service — a bad locale must not turn a read into #-1.
		var explicitLocale = args.TryGetValue("2", out var localeArg)
			? localeArg.Message.ToPlainText().Trim()
			: null;
		var locale = string.IsNullOrWhiteSpace(explicitLocale)
			? await WikiCommandHelper.ResolveExecutorLocaleAsync(parser, executor)
			: explicitLocale;

		// Softcode is unauthenticated with respect to translation drafts too: there is no per-locale
		// permission to check against, so an unpublished translation is never reachable from a function.
		var localized = await localization.LocalizeAsync(page, locale, includeDrafts: false);
		var markdown = localized.MarkdownSource;
		var text = localized.PlainText;
		var sectionTitle = "";
		if (heading is not null)
		{
			// A translation without the heading answers the source language's section, as @wiki shows it, and
			// every field then describes the source: its title, locale, revision and time.
			if (WikiSections.Cut(markdown, heading) is null && WikiSections.Cut(page.MarkdownSource, heading) is not null)
			{
				localized = await localization.LocalizeAsync(page, localization.SourceLocaleOf(page), includeDrafts: false);
			}

			if (WikiSections.Cut(localized.MarkdownSource, heading) is not { } section)
			{
				return new CallState(ErrorMessages.Returns.NoSuchWikiSection);
			}

			markdown = section.Markdown;
			text = parser.ServiceProvider.GetRequiredService<WikiMarkdigPipeline>().ExtractPlainText(markdown);
			sectionTitle = section.Title;
		}

		return field switch
		{
			"text" => new CallState(text),
			"markdown" => new CallState(markdown),
			"title" => new CallState(localized.Title),
			"section" => new CallState(sectionTitle),
			"locale" => new CallState(localized.Locale),
			"categories" => new CallState(string.Join(" ", localized.Page.Categories)),
			"namespace" => new CallState(localized.Page.Namespace),
			"revision" => new CallState(localized.RevisionNumber.ToString()),
			"updated" => new CallState(localized.UpdatedAt.ToUnixTimeSeconds().ToString()),
			"author" => new CallState(localized.Page.AuthorDbref),
			"lock" => new CallState(await BooleanExpressionParser.ReadbackAsync(
				WikiRequirementEntry.ToLock((await wikiService.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id))?.For(WikiAction.Read) ?? []),
				executor)),
			"above" => new CallState(References(await wikiService.GetPagesAboveAsync(ns, page.Slug, visibility))),
			"subpages" => new CallState(References((await wikiService.GetSubpagesAsync(ns, page.Slug, 1000, visibility)).Pages)),
			_ => new CallState(ErrorMessages.Returns.UnknownWikiField),
		};

		static string References(IEnumerable<WikiPage> pages) => string.Join(" ", pages.Select(WikiCommandHelper.DisplayReference));
	}

	/// <summary>
	/// wikilist([&lt;namespace&gt;])
	/// Returns a space-separated list of page references ("slug" for the main
	/// namespace, "ns:slug" otherwise), optionally restricted to one namespace.
	/// </summary>
	[SharpFunction(Name = "wikilist", MinArgs = 0, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["namespace"])]
	public async ValueTask<CallState> wikilist(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		WikiNamespace? ns = null;
		if (args.TryGetValue("0", out var nsArg))
		{
			var nsText = nsArg.Message.ToPlainText().Trim();
			if (nsText.Length > 0)
			{
				if (!Enum.TryParse<WikiNamespace>(nsText, ignoreCase: true, out var parsed))
				{
					return new CallState(ErrorMessages.Returns.NoSuchWikiNamespace);
				}
				ns = parsed;
			}
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		// As in wiki() and wikisearch(), a draft is never discoverable from a function, nor a page the
		// executor may not read.
		// A listed private page is a title anyone may see, so it is listed too; wikiaccess() still says it is not readable.
		var visibility = (await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator)))
			.WithListedTitles();
		var pages = await wikiService.GetAllPagesAsync(0, 1000, ns, visibility);

		return new CallState(string.Join(" ", pages.Select(WikiCommandHelper.DisplayReference)));
	}

	/// <summary>
	/// wikicategory(&lt;category&gt;)
	/// Returns a space-separated list of the references of the pages in a category, subcategories
	/// (pages in the category namespace) included. The name is matched by key, so <c>Places of Note</c>
	/// and <c>places_of_note</c> are one category. Categories belong to the page, so the answer is the
	/// same in every locale.
	/// </summary>
	[SharpFunction(Name = "wikicategory", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["category"])]
	public async ValueTask<CallState> wikicategory(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var name = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var key = WikiHelpers.CategoryKey(name.StartsWith("category:", StringComparison.OrdinalIgnoreCase) ? name["category:".Length..] : name);
		if (key.Length == 0)
		{
			return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "WIKICATEGORY"));
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		// Same rule as wikilist(): no drafts, and nothing the executor may not read.
		var visibility = (await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator)))
			.WithListedTitles();
		var pages = await wikiService.GetByCategoryAsync(key, 0, 1000, visibility);

		return new CallState(string.Join(" ", pages.Select(WikiCommandHelper.DisplayReference)));
	}

	/// <summary>
	/// wikisearch(&lt;text&gt;)
	/// Returns a space-separated list of page references whose title or body
	/// contains the given text (case-insensitive), in any locale the page has been
	/// translated into.
	/// </summary>
	[SharpFunction(Name = "wikisearch", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["text"])]
	public async ValueTask<CallState> wikisearch(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var needle = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		if (needle.Length == 0)
		{
			return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "WIKISEARCH"));
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var localization = parser.ServiceProvider.GetRequiredService<IWikiLocalizationService>();

		// Neither an unpublished page nor an unpublished translation is ever discoverable from a function,
		// nor a page the executor may not read. requestedLocale is null because the matched locale only breaks
		// display ties and this function returns references, which have no locale dimension; reading the
		// executor's LOCALE to compute a value that is then discarded would be a query for nothing.
		var matches = await ListWiki.SearchPagesAsync(
			wikiService, localization, needle, 100,
			(await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator)))
				.WithListedTitles(),
			requestedLocale: null);

		return new CallState(string.Join(" ", matches.Select(m => WikiCommandHelper.DisplayReference(m.Page))));
	}

	/// <summary>
	/// wikirecent([&lt;count&gt;])
	/// Returns a space-separated list of the most recently edited page references.
	/// Count defaults to 10, clamped to 1–50.
	/// </summary>
	[SharpFunction(Name = "wikirecent", MinArgs = 0, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["count"])]
	public async ValueTask<CallState> wikirecent(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var count = 10;
		if (parser.CurrentState.ArgumentList.TryGet(0, out var countArg))
		{
			var countText = countArg.Message.ToPlainText().Trim();
			if (countText.Length > 0 && (!int.TryParse(countText, out count) || count < 1 || count > 50))
			{
				return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "WIKIRECENT"));
			}
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		// Same rule as wikilist(): no drafts, nothing the executor may not read. The store filters before
		// counting, so a run of recent hidden edits neither shows nor shortens the answer.
		var visibility = await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator));
		var pages = await wikiService.GetRecentChangesAsync(count, visibility);

		return new CallState(string.Join(" ", pages.Select(WikiCommandHelper.DisplayReference)));
	}

	/// <summary>
	/// wikifact(&lt;page&gt;[, &lt;property&gt;[, &lt;delimiter&gt;]])
	/// The properties a page states facts for, or one property's values. A value naming a page is that page's
	/// reference, and a page the executor may not read is left out, as wikilist() leaves it out.
	/// </summary>
	[SharpFunction(Name = "wikifact", MinArgs = 1, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["page", "property", "delimiter"])]
	public async ValueTask<CallState> wikifact(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var visibility = await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator));
		var (ns, slug) = WikiHelpers.ResolveTitle(args["0"].Message.ToPlainText());
		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page || !visibility.Admits(page))
		{
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);
		}

		var property = args.TryGetValue("1", out var propertyArg) ? propertyArg.Message.ToPlainText().Trim() : string.Empty;
		var delimiter = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 2, " ").ToPlainText();
		var schema = await wikiService.GetFactSchemaAsync();
		var stated = property.Length == 0 ? page.Facts : page.Facts.Where(f => f.Property == property);
		var shown = await WikiFactEntry.ShownAsync(wikiService, schema, stated, visibility, WikiCommandHelper.DisplayReference);
		return new CallState(property.Length == 0
			? string.Join(delimiter, shown.Select(f => f.Property).Distinct())
			: string.Join(delimiter, shown.Select(f => f.Value)));
	}

	/// <summary>
	/// wikiquery(&lt;condition&gt;[, &lt;condition&gt;...])
	/// The pages whose facts meet every condition, as wikilist() lists them: up to four facts, a category, a namespace,
	/// a sort and its order (<see cref="WikiFactQueryText"/>). A page the executor may not read is left out. It returns
	/// pages only, so <c>show=</c> is refused; <c>wikifact()</c> reads a page's values.
	/// </summary>
	[SharpFunction(Name = "wikiquery", MinArgs = 1, MaxArgs = 8,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["condition..."])]
	public async ValueTask<CallState> wikiquery(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var visibility = await WikiCommandHelper.SoftcodeVisibilityAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator));
		var conditions = parser.CurrentState.ArgumentsOrdered.Values.Select(arg => arg.Message?.ToPlainText() ?? string.Empty);
		return new CallState(await QueryWiki.RunAsync(wikiService, conditions, visibility, QueryWiki.MaxReturned) switch
		{
			WikiFactQueryListing { Show.Count: > 0 } => ErrorMessages.Returns.InvalidWikiQuery,
			WikiFactQueryListing found => string.Join(" ", found.Pages.Select(WikiCommandHelper.DisplayReference)),
			WikiFactIndexBuilding => ErrorMessages.Returns.WikiIndexBuilding,
			Error<string> => ErrorMessages.Returns.InvalidWikiQuery
		});
	}

	/// <summary>
	/// wikiaccess(&lt;page&gt;, &lt;action&gt;[, &lt;player&gt;])
	/// 1 when the executor (or the player named) may read, edit or delete the page, by its wiki permissions
	/// and what the page's namespace, categories and the page itself require; 0 when not. Asking about
	/// another player needs the wiki.admin permission; #-1 for the player asks about a visitor to the web wiki who
	/// isn't signed in, and needs none. A page the executor may not read is no page, unless it is a
	/// listed private page, whose title anyone may see: that answers 0 to read.
	/// </summary>
	[SharpFunction(Name = "wikiaccess", MinArgs = 2, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["page", "action", "player"])]
	public async ValueTask<CallState> wikiaccess(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!Enum.TryParse<WikiAction>(args["1"].Message.ToPlainText().Trim(), ignoreCase: true, out var action)
			|| action == WikiAction.Create
			|| int.TryParse(args["1"].Message.ToPlainText().Trim(), out _))
		{
			return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "WIKIACCESS"));
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var access = WikiCommandHelper.Access(parser);
		var (ns, slug) = WikiHelpers.ResolveTitle(args["0"].Message.ToPlainText());
		// A listed private page's title is no secret, so it is a page here, and one the executor may not read: 0.
		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page
			|| !(await WikiCommandHelper.SoftcodeVisibilityAsync(parser, executor)).WithListedTitles().Admits(page))
		{
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);
		}

		var reader = await access.ForObjectAsync(executor);
		if (args.TryGetValue("2", out var playerArg) && playerArg.Message.ToPlainText().Trim() is { Length: > 0 } name)
		{
			// Nobody: a visitor to the web wiki who isn't signed in.
			if (name == "#-1") return await AnswerAsync(await access.AnonymousAsync());
			if (await LocateService.LocatePlayerAndNotifyIfInvalid(parser, executor, executor, name.TrimStart('*'))
				is not AnySharpObject who)
				return new CallState(ErrorMessages.Returns.NoSuchObject);
			if (who.Object().Key != executor.Object().Key
				&& !(await WikiCommandHelper.ReaderAsync(parser, executor)).Has(Library.Authorization.PortalPermission.WikiAdmin))
				return PermissionRefusal.Needs(Library.Authorization.PortalPermission.WikiAdmin).Return;
			reader = await access.ForObjectAsync(who);
		}

		return await AnswerAsync(reader);

		async ValueTask<CallState> AnswerAsync(WikiReader asker)
			=> new((action != WikiAction.Read || access.MaySeeDraft(asker, page))
				&& (await access.DecideAsync(asker, page, action)).Allowed ? "1" : "0");
	}
	/// <summary>
	/// wikimembers(&lt;page&gt;)
	/// The members of a private page, each <c>&lt;member&gt;/&lt;level&gt;</c>: an objid or <c>role:&lt;slug&gt;</c>, then
	/// reader, contributor or lead, leads first. Empty for a page without members. Only a member, or a wiki.admin
	/// holder, sees a private page at all.
	/// </summary>
	[SharpFunction(Name = "wikimembers", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["page"])]
	public async ValueTask<CallState> wikimembers(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var (ns, slug) = WikiHelpers.ResolveTitle(parser.CurrentState.ArgumentList["0"].Message.ToPlainText());
		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page
			|| !(await WikiCommandHelper.SoftcodeVisibilityAsync(parser, executor)).Admits(page))
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);

		var reader = await WikiCommandHelper.ReaderAsync(parser, executor);
		return await parser.ServiceProvider.GetRequiredService<IWikiMembersService>().GetAsync(reader, page) is WikiPageMembers found
			? new CallState(string.Join(" ", found.Members.Select(member => $"{member.Principal}/{member.Level.ToString().ToLowerInvariant()}")))
			: new CallState(string.Empty);
	}

	/// <summary>
	/// wikimember(&lt;page&gt;[, &lt;player&gt;])
	/// The executor's level in a private page (or the player's, which needs wiki.admin to ask about someone else):
	/// reader, contributor or lead, lead for a wiki.admin holder; empty for someone who is not a member, or a page
	/// without members.
	/// </summary>
	[SharpFunction(Name = "wikimember", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["page", "player"])]
	public async ValueTask<CallState> wikimember(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var (ns, slug) = WikiHelpers.ResolveTitle(args["0"].Message.ToPlainText());
		if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage page
			|| !(await WikiCommandHelper.SoftcodeVisibilityAsync(parser, executor)).Admits(page))
			return new CallState(ErrorMessages.Returns.NoSuchWikiPage);

		var subject = executor;
		if (args.TryGetValue("1", out var playerArg) && playerArg.Message.ToPlainText().Trim() is { Length: > 0 } name)
		{
			if (await LocateService.LocatePlayerAndNotifyIfInvalid(parser, executor, executor, name.TrimStart('*'))
				is not AnySharpObject who)
				return new CallState(ErrorMessages.Returns.NoSuchObject);
			if (who.Object().Key != executor.Object().Key
				&& !(await WikiCommandHelper.ReaderAsync(parser, executor)).Has(Library.Authorization.PortalPermission.WikiAdmin))
				return PermissionRefusal.Needs(Library.Authorization.PortalPermission.WikiAdmin).Return;
			subject = who;
		}

		var reader = await WikiCommandHelper.ReaderAsync(parser, subject);
		return await parser.ServiceProvider.GetRequiredService<IWikiMembersService>().GetAsync(reader, page) is WikiPageMembers found
			? new CallState(found.Level.ToString().ToLowerInvariant())
			: new CallState(string.Empty);
	}
}
