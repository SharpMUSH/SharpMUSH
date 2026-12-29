using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands.WikiCommand;

/// <summary>
/// <c>@wiki/require &lt;target&gt;=&lt;action&gt; &lt;permission or lock&gt;…[, …]</c> and <c>@wiki/access &lt;target&gt;[=&lt;player&gt;]</c>:
/// what a namespace, category or page requires, and what a player may do with a page
/// (<see cref="IWikiAccessService"/>).
/// </summary>
public static class AccessWiki
{
	/// <summary>A namespace, a category, or a page that exists.</summary>
	private abstract record Target(WikiRuleTarget Rule, string Label);

	private sealed record AreaTarget(WikiRuleTarget Rule, string Label) : Target(Rule, Label);

	private sealed record PageTarget(WikiRuleTarget Rule, string Label, WikiPage Page) : Target(Rule, Label);

	/// <summary><c>@wiki/require &lt;target&gt;=&lt;action&gt; [&lt;permission&gt; … or &lt;lock&gt;][, …]</c>.</summary>
	public static async ValueTask<MString> Require(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		INotifyService notifyService,
		MString targetArg,
		MString? valueArg)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var reader = await WikiCommandHelper.ReaderAsync(parser, executor);
		if (!reader.Has(PortalPermission.WikiAdmin))
		{
			await notifyService.Notify(executor, "WIKI: Permission denied. Setting requirements needs the wiki.admin permission.", executor);
			return MarkupText.Plain(ErrorMessages.Returns.PermissionDenied);
		}

		if (await ResolveAsync(wikiService, targetArg.ToPlainText()) is not Target target)
		{
			await notifyService.Notify(executor, $"WIKI: No such page, namespace or category: {targetArg.ToPlainText().Trim()}", executor);
			return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiPage);
		}

		if (ParseChanges(valueArg?.ToPlainText() ?? string.Empty) is not { } changes)
		{
			await notifyService.Notify(executor,
				"WIKI: Say what each action requires: @wiki/require <target>=<action> <permission> ... or <lock>[, <action> ...]. "
				+ "Actions are read, create, edit and delete; an action with nothing after it requires nothing.", executor);
			return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
		}

		var result = await WikiCommandHelper.Access(parser).SetRequirementsAsync(reader,
			WikiCommandHelper.EditorDbref(executor), target.Rule, changes);
		switch (result)
		{
			case WikiRequirements requirements:
				if (!WikiCommandHelper.Quiet(parser))
				{
					var output = ServerLayout.Build(
						ServerLayout.Section(MarkupText.Plain($"{target.Label} now requires"), await DescribeAsync(parser, executor, requirements.For(target.Rule))), 78, parser.HouseLook());
					await notifyService.Notify(executor, output, executor);
				}

				return MarkupText.Plain(target.Rule.ToString());
			case Error<string> error:
				await notifyService.Notify(executor, $"WIKI: {error.Value}", executor);
				return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
			default:
				await notifyService.Notify(executor, $"WIKI: No such page: {targetArg.ToPlainText().Trim()}", executor);
				return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiPage);
		}
	}

	/// <summary>
	/// <c>@wiki/access &lt;target&gt;</c> lists what a namespace, category or page requires; for a page, also what
	/// it inherits. <c>@wiki/access &lt;page&gt;=&lt;player&gt;</c> says, action by action, whether that player may
	/// act on the page and why; another player's needs wiki.admin.
	/// </summary>
	public static async ValueTask<MString> Show(
		IMUSHCodeParser parser,
		IMediator mediator,
		IWikiService wikiService,
		INotifyService notifyService,
		MString targetArg,
		MString? playerArg)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var access = WikiCommandHelper.Access(parser);
		var me = await WikiCommandHelper.ReaderAsync(parser, executor);
		var targetText = targetArg.ToPlainText().Trim();

		var target = await ResolveAsync(wikiService, targetText);
		// A draft the reader may not see answers as a missing page, as everywhere else.
		if (target is PageTarget hidden && !await access.CanSeeAsync(me, hidden.Page))
			target = null;
		if (target is null)
		{
			await notifyService.Notify(executor, $"WIKI: No such page, namespace or category: {targetText}", executor);
			return MarkupText.Plain(ErrorMessages.Returns.NoSuchWikiPage);
		}

		var requirements = await access.RequirementsAsync();
		var playerText = playerArg?.ToPlainText().Trim() ?? string.Empty;
		Block shown;

		if (playerText.Length == 0)
		{
			List<Block> parts = [await DescribeAsync(parser, executor, requirements.For(target.Rule))];
			if (target is PageTarget page)
			{
				var inherited = new[] { WikiRuleTarget.ForNamespace(page.Page.Namespace) }
					.Concat(page.Page.Categories.Select(WikiRuleTarget.ForCategory))
					.Select(requirements.For)
					.OfType<WikiRequirementSet>();
				foreach (var set in inherited)
				{
					parts.Add(new Rule(MarkupText.Plain($"From {set.Target}")) { TitleAlignment = Alignment.Left });
					parts.Add(await DescribeAsync(parser, executor, set));
				}
			}

			shown = ServerLayout.Section(MarkupText.Plain($"{target.Label} requires"), [.. parts]);
		}
		else
		{
			if (target is not PageTarget page)
			{
				await notifyService.Notify(executor, "WIKI: Checking a player's access needs a page, not a namespace or category.", executor);
				return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToWikiCommand);
			}

			var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
			if (await locate.LocatePlayerAndNotifyIfInvalid(parser, executor, executor, playerText.TrimStart('*'))
				is not (AnySharpObject who and SharpPlayer player))
				return MarkupText.Plain(ErrorMessages.Returns.NoSuchObject);

			if (player.Object.Key != executor.Object().Key && !me.Has(PortalPermission.WikiAdmin))
			{
				await notifyService.Notify(executor, "WIKI: Permission denied. Checking another player's access needs the wiki.admin permission.", executor);
				return MarkupText.Plain(ErrorMessages.Returns.PermissionDenied);
			}

			var reader = await access.ForObjectAsync(who);
			var decisions = new List<(string Label, MString Value)>();
			foreach (var action in Enum.GetValues<WikiAction>().Where(a => a != WikiAction.Create))
			{
				var decision = await access.DecideAsync(reader, page.Page, action);
				var why = decision.MissingScope is { } missing
					? decision with { MissingScope = await ShownAsync(parser, executor, missing) }
					: decision;
				decisions.Add((action.ToString(), MarkupText.Plain(why.Describe())));
			}

			List<Block> parts = [ServerLayout.KeyValues(decisions)];
			if (!access.MaySeeDraft(reader, page.Page))
				parts.Add(new TextBlock(MarkupText.Plain("The page is a draft, which needs wiki.drafts to read.")));
			shown = ServerLayout.Section(MarkupText.Plain($"What {player.Object.Name} may do with {target.Label}"), [.. parts]);
		}

		var output = ServerLayout.Build(shown, 78, parser.HouseLook());
		await notifyService.Notify(executor, output, executor);
		return output;
	}

	/// <summary>
	/// <c>namespace &lt;name&gt;</c>, <c>category &lt;name&gt;</c>, or a page title as <c>@wiki</c> takes it; null when
	/// it names nothing. A <c>Category:Lore</c> title is the category's own page, not the category.
	/// </summary>
	private static async ValueTask<Target?> ResolveAsync(IWikiService wikiService, string text)
	{
		var trimmed = text.Trim();
		var space = trimmed.IndexOf(' ');
		var head = space > 0 ? trimmed[..space] : trimmed;
		var rest = space > 0 ? trimmed[(space + 1)..].Trim() : string.Empty;

		if (head.Equals("namespace", StringComparison.OrdinalIgnoreCase) && rest.Length > 0)
		{
			return WikiHelpers.ParseNamespace(rest) is { } ns
				? new AreaTarget(WikiRuleTarget.ForNamespace(ns), $"Namespace {WikiHelpers.NamespaceName(ns)}")
				: null;
		}

		if (head.Equals("category", StringComparison.OrdinalIgnoreCase) && rest.Length > 0)
		{
			var key = WikiHelpers.CategoryKey(rest);
			return key.Length > 0 ? new AreaTarget(WikiRuleTarget.ForCategory(key), $"Category {key}") : null;
		}

		var (pageNs, slug) = WikiHelpers.ResolveTitle(trimmed);
		return await wikiService.GetBySlugAsync(slug, pageNs) is WikiPage page
			? new PageTarget(WikiRuleTarget.ForPage(page.Id), $"'{page.Title}'", page)
			: null;
	}

	/// <summary>
	/// <c>edit lore.edit wiki.edit, read</c> → edit needs both, read needs nothing; null when it does not start with an
	/// action. A lock, which may have spaces and commas in it, runs to the next comma with an action after it, or to the end.
	/// </summary>
	private static Dictionary<WikiAction, IReadOnlyList<string>>? ParseChanges(string text)
	{
		var changes = new Dictionary<WikiAction, IReadOnlyList<string>>();
		WikiAction? last = null;
		foreach (var clause in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
		{
			var trimmed = clause.Trim();
			if (trimmed.Length == 0) continue;
			var space = trimmed.IndexOf(' ');
			var head = space > 0 ? trimmed[..space] : trimmed;
			var rest = space > 0 ? trimmed[(space + 1)..].Trim() : string.Empty;
			if (Enum.TryParse<WikiAction>(head, ignoreCase: true, out var action) && !int.TryParse(head, out _))
			{
				changes[action] = WikiRequirementEntry.IsLock(rest) ? [rest] : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
				last = action;
			}
			else if (last is { } before && changes[before] is [var key] && WikiRequirementEntry.IsLock(key))
			{
				changes[before] = [$"{key},{clause}"];
			}
			else
			{
				return null;
			}
		}

		return changes.Count > 0 ? changes : null;
	}

	/// <summary>An entry as <paramref name="viewer"/> is shown it: a permission's name, or a lock with its objects by name.</summary>
	private static async ValueTask<string> ShownAsync(IMUSHCodeParser parser, AnySharpObject viewer, string entry)
		=> WikiRequirementEntry.IsLock(entry)
			? await parser.ServiceProvider.GetRequiredService<IWikiReaderLocks>().DescribeAsync(entry, viewer.Object().DBRef.ToString())
			: entry;

	/// <summary>Each action a set requires something for, with what it requires.</summary>
	private static async ValueTask<Block> DescribeAsync(IMUSHCodeParser parser, AnySharpObject viewer, WikiRequirementSet? set)
	{
		var required = new List<(string Label, MString Value)>();
		foreach (var action in Enum.GetValues<WikiAction>().Where(action => set?.For(action).Count > 0))
		{
			var shown = new List<string>();
			foreach (var entry in set!.For(action)) shown.Add(await ShownAsync(parser, viewer, entry));
			// A lock may have spaces in it, so one is set apart from the entries beside it.
			required.Add((action.ToString(), MarkupText.Plain(string.Join(set.For(action).Any(WikiRequirementEntry.IsLock) ? ", " : " ", shown))));
		}

		// A private page says so; who is in it is @wiki/member's to show, to its members.
		if (set is { IsPrivate: true })
			required.Add(("members", MarkupText.Plain(set.IsListed
				? "private, members only; listed, so its title shows to every reader (see @wiki/member)"
				: "private, members only (see @wiki/member)")));
		return required.Count > 0
			? ServerLayout.KeyValues(required)
			: new TextBlock(MarkupText.Plain("Nothing beyond the wiki.* permissions."));
	}
}
