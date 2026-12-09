using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Commands.WikiCommand;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>
	/// @WIKI — the in-game face of the shared wiki. Pages live in the same store
	/// the web portal serves, so edits made here appear on the website immediately
	/// (and vice versa). Page targets accept a namespace prefix: "Help:Markdown Guide".
	/// </summary>
	[SharpCommand(Name = "@WIKI",
		Switches =
		[
			"VIEW", "LIST", "SEARCH", "RECENT", "HISTORY", "CREATE", "EDIT", "APPEND", "ROLLBACK",
			"TRANSLATE", "DELETE", "PROTECT", "UNPROTECT", "CATEGORY", "PUBLISH", "UNPUBLISH", "PIN", "UNPIN", "REQUIRE",
			"ACCESS", "FACT", "QUERY", "PROPERTY", "FACETS", "MEMBER", "PUBLIC", "LISTED", "INSERT", "SPOILER",
			"NOEVAL", "SOURCE", "DRAFT", "MD", "INDEX", "PRIVATE", "QUIET"
		],
		Behavior = CB.Default | CB.EqSplit | CB.NoParse, MinArgs = 0, MaxArgs = 2,
		ParameterNames = ["page", "content"])]
	public async ValueTask<Option<CallState>> Wiki(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		parser.CurrentState.ArgumentList.TryGet(0, out var arg0CallState);
		parser.CurrentState.ArgumentList.TryGet(1, out var arg1CallState);
		MString? arg0, arg1;
		var switches = parser.CurrentState.Switches;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		// NOEVAL, SOURCE, DRAFT, MD, INDEX, PRIVATE and QUIET are modifiers, not actions: leaving any of them in this set would
		// make "@wiki/view/source foo" look like two actions and trip TooManySwitches.
		var actions = switches.Where(s => s is not ("NOEVAL" or "SOURCE" or "DRAFT" or "MD" or "INDEX" or "PRIVATE" or "QUIET")).ToArray();
		var forceSource = switches.Contains("SOURCE");
		// /MD shows the stored markdown instead of the rendered body. Orthogonal to the other two:
		// /SOURCE picks the locale, /DRAFT gates unpublished content, /MD picks raw over rendered.
		// Meaningless on the listings and on /history, where it is ignored rather than refused — the
		// same treatment /DRAFT gets on /search.
		var showRaw = switches.Contains("MD");
		// /DRAFT is an opt-in to render unpublished content, never a grant: ViewWiki still checks
		// wiki.drafts (or authorship), so a mortal passing it gets exactly what they get without it.
		var showDraft = switches.Contains("DRAFT");
		if (actions.Length > 1)
		{
			await NotifyService.Notify(executor, "WIKI: Too many switches passed to @wiki.");
			return new CallState(ErrorMessages.Returns.TooManySwitches);
		}

		if (!switches.Contains("NOEVAL"))
		{
			arg0 = await (arg0CallState?.ParsedMessage() ?? ValueTask.FromResult<MString?>(null));
			arg1 = await (arg1CallState?.ParsedMessage() ?? ValueTask.FromResult<MString?>(null));
		}
		else
		{
			arg0 = arg0CallState?.Message;
			arg1 = arg1CallState?.Message;
		}

		var wikiService = parser.ServiceProvider.GetRequiredService<IWikiService>();
		var localization = parser.ServiceProvider.GetRequiredService<IWikiLocalizationService>();

		// The executor's LOCALE decides which translation a read serves, exactly as ?lang= does on the web.
		// /SOURCE is a separate flag rather than a null locale: null means "configured default", which is
		// the source locale on an en game but emphatically not on a fr-default one.
		var locale = forceSource
			? null
			: await WikiCommandHelper.ResolveExecutorLocaleAsync(parser, executor);

		var hasArg0 = (arg0?.Length ?? 0) != 0;
		var hasArg1 = (arg1?.Length ?? 0) != 0;
		var action = actions.Length == 1 ? actions[0] : (hasArg0 ? "VIEW" : "RECENT");

		var response = action switch
		{
			"LIST" when !hasArg1
				=> await ListWiki.List(parser, Mediator, wikiService, localization, NotifyService, arg0, locale, forceSource),
			"SEARCH" when hasArg0 && !hasArg1
				=> await ListWiki.Search(parser, Mediator, wikiService, localization, NotifyService, arg0!, locale, forceSource),
			"RECENT" when !hasArg1
				=> await ListWiki.Recent(parser, Mediator, wikiService, localization, NotifyService, arg0, locale, forceSource),
			"HISTORY" when hasArg0 && !hasArg1
				=> await ViewWiki.History(parser, Mediator, wikiService, localization, NotifyService, arg0!, locale, forceSource, showDraft),
			"CREATE" when hasArg0 && hasArg1
				=> await EditWiki.Create(parser, Mediator, wikiService, NotifyService, arg0!, arg1!, switches.Contains("PRIVATE")),
			"EDIT" when hasArg0 && hasArg1
				=> await EditWiki.Edit(parser, Mediator, wikiService, NotifyService, arg0!, arg1!, append: false),
			"APPEND" when hasArg0 && hasArg1
				=> await EditWiki.Edit(parser, Mediator, wikiService, NotifyService, arg0!, arg1!, append: true),
			"ROLLBACK" when hasArg0 && hasArg1
				=> await EditWiki.Rollback(parser, Mediator, wikiService, NotifyService, arg0!, arg1!),
			// The one write that takes a locale, and it takes it from arg0 ("<page>/<lang>") rather than
			// from `locale` above. That variable is the reader's LOCALE: guessing with it here would file
			// a translator's prose under whatever language they happen to read the game in.
			"TRANSLATE" when hasArg0 && hasArg1
				=> await EditWiki.Translate(parser, Mediator, wikiService, localization, NotifyService, arg0!, arg1!),
			"DELETE" when hasArg0 && !hasArg1
				=> await ManageWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, ManageWiki.Operation.Delete),
			"PROTECT" when hasArg0 && !hasArg1
				=> await ManageWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, ManageWiki.Operation.Protect),
			"UNPROTECT" when hasArg0 && !hasArg1
				=> await ManageWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, ManageWiki.Operation.Unprotect),
			"PUBLISH" when hasArg0 && !hasArg1
				=> await ManageWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, ManageWiki.Operation.Publish),
			"UNPUBLISH" when hasArg0 && !hasArg1
				=> await ManageWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, ManageWiki.Operation.Unpublish),
			"PIN" when !hasArg1
				=> await ManageWiki.Pin(parser, Mediator, wikiService, localization, NotifyService, arg0, pin: true),
			"UNPIN" when hasArg0 && !hasArg1
				=> await ManageWiki.Pin(parser, Mediator, wikiService, localization, NotifyService, arg0, pin: false),
			"REQUIRE" when hasArg0 && hasArg1
				=> await AccessWiki.Require(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			// "page" shows who is in a private page; "page=who/level" lets them in or changes their level, "page=who" takes them out.
			"MEMBER" when hasArg0
				=> await MemberWiki.Handle(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			// "page" makes a private page public again: every member out at once.
			"PUBLIC" when hasArg0 && !hasArg1
				=> await MemberWiki.MakePublic(parser, Mediator, wikiService, NotifyService, arg0!),
			// "page=on" shows a private page's title to readers who are not in it; "page=off" hides it again.
			"LISTED" when hasArg0
				=> await MemberWiki.SetListed(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			"INSERT" when hasArg0 && hasArg1
				=> await MemberWiki.Insert(parser, Mediator, wikiService, NotifyService, arg0!, arg1!),
			"ACCESS" when hasArg0
				=> await AccessWiki.Show(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			// /fact/index is the fact index itself, not a page's facts.
			"FACT" when switches.Contains("INDEX") && !hasArg1
				=> await FactWiki.Index(parser, Mediator, NotifyService, arg0),
			// "page/property=values" sets one property's values ("page/property=" clears it); a bare page shows its facts.
			"FACT" when hasArg0 && arg1CallState is not null
				=> await FactWiki.Set(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			"FACT" when hasArg0
				=> await FactWiki.Show(parser, Mediator, wikiService, NotifyService, arg0!),
			// "property=type" defines it, "property=" removes it, "property/field=value" sets one field; alone, it shows.
			"PROPERTY" when hasArg0 && arg1CallState is not null
				=> await PropertyWiki.Set(parser, Mediator, wikiService, NotifyService, arg0!, arg1),
			"PROPERTY" when hasArg0
				=> await PropertyWiki.Show(parser, Mediator, wikiService, NotifyService, arg0!),
			"PROPERTY" when arg1CallState is null
				=> await PropertyWiki.List(parser, Mediator, wikiService, NotifyService),
			// The conditions are one list; "=" splits the first of them, so it is put back.
			"QUERY" when hasArg0
				=> await QueryWiki.Handle(parser, Mediator, wikiService, localization, NotifyService,
					arg1CallState is null ? arg0!.ToPlainText() : $"{arg0!.ToPlainText()}={arg1?.ToPlainText()}", locale, forceSource),
			// "category=conditions" narrows the facets to the pages meeting the conditions.
			"FACETS" when hasArg0
				=> await FacetsWiki.Handle(parser, Mediator, wikiService, localization, NotifyService, arg0!, arg1, locale),
			// "page=list" sets a page's categories ("page=" clears them); a bare name lists a category.
			"CATEGORY" when hasArg0 && arg1CallState is not null
				=> await EditWiki.SetCategories(parser, Mediator, wikiService, localization, NotifyService, arg0!, arg1),
			"CATEGORY" when hasArg0
				=> await ListWiki.Category(parser, Mediator, wikiService, localization, NotifyService, arg0!, locale, forceSource),
			// "page=n" opens the page's nth spoiler.
			"SPOILER" when hasArg0 && int.TryParse(arg1?.ToPlainText().Trim(), out var spoiler)
				=> await ViewWiki.Handle(parser, Mediator, wikiService, localization, NotifyService, arg0!, locale, forceSource, showDraft, spoiler: spoiler),
			"SPOILER" => await SpoilerUsage(executor),
			"VIEW" when hasArg0 && !hasArg1
				=> await ViewWiki.Handle(parser, Mediator, wikiService, localization, NotifyService, arg0!, locale, forceSource, showDraft, showRaw),
			_ => MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand),
		};

		return new CallState(response);
	}

	/// <summary>@wiki/spoiler without a page, or with something other than a number after the <c>=</c>.</summary>
	private async ValueTask<MString> SpoilerUsage(AnySharpObject executor)
	{
		await NotifyService.Notify(executor, "WIKI: Give the page and the spoiler's number: @wiki/spoiler <page>=<n>.", executor);
		return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
	}
}
