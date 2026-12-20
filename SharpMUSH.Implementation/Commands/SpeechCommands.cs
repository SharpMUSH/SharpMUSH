using SharpMUSH.Library.Authorization;
using System.Globalization;
using SharpMUSH.Implementation.Commands.PageCommand;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Messages;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using System.Collections.Immutable;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	private static readonly string[] IncomingPageContextFlags = ["wizard", "locked", "no_clone", "prefixmatch"];
	// What a page writes: the flags a reply trusts, plus internal so the engine-owned context is no attribute
	// anyone sees. PennMUSH has no LASTPAGER, and examine lists what Penn's would.
	private static readonly string[] WrittenPageContextFlags = [.. IncomingPageContextFlags, "internal"];

	/// <summary>On a page's recipient: its sender and everyone it reached, for <c>mrpage</c>.</summary>
	private const string IncomingPageGroupAttribute = "LASTPAGEGROUP";

	/// <summary>
	/// The text of the executor's own <paramref name="attribute"/>, one of the incoming page context
	/// attributes the engine writes, or null when there is none or it cannot be trusted. Read without
	/// inheritance; legacy INTERNAL and MORTAL_DARK flags stay, and public attribute permissions must not hide
	/// engine state. Nothing from the value is used until its metadata, owner and protection are trusted.
	/// </summary>
	private async ValueTask<string?> IncomingPageContextAsync(AnySharpObject executor, string attribute)
	{
		var found = await Mediator.CreateStream(new GetAttributeQuery(executor.Object().DBRef, [attribute]))
			.SingleOrDefaultAsync();
		if (found is null || found.IsUnreadable || found.IsMetadataUnreadable) return null;

		var owner = await found.Owner.WithCancellation(ExecutionBudget.CurrentToken);
		var flags = found.Flags.Select(flag => flag.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		// A legacy custom attribute may predate the protected definition. Never trust its old text.
		if (owner?.Object.Key != 1 || !flags.IsSupersetOf(IncomingPageContextFlags)) return null;

		var context = found.Value.ToPlainText();
		return string.IsNullOrWhiteSpace(context) ? null : context;
	}

	[SharpCommand(Name = "@@", Output = CommandOutput.Passthrough, Switches = [], Behavior = CB.Default | CB.NoParse, MinArgs = 0, MaxArgs = 0, ParameterNames = ["comment"])]
	public ValueTask<Option<CallState>> At(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> ValueTask.FromResult(new Option<CallState>(CallState.Empty));

	// PennMUSH src/command.c: {"THINK", "NOEVAL", cmd_think, CMD_T_ANY | CMD_T_NOGAGGED, 0, 0}.
	[SharpCommand(Name = "THINK", Output = CommandOutput.Value, Switches = ["NOEVAL"], Behavior = CB.Default | CB.NoGagged, MinArgs = 0, MaxArgs = 1,
		ParameterNames = ["expression"])]
	public async ValueTask<Option<CallState>> Think(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		// PennMUSH cmd_think (cmds.c:1769) is an unconditional notify, so a bare `think` prints a
		// blank line rather than nothing at all. A bare `think` has no "0" argument at all, so the
		// return has to come off the same check as the notify.
		if (!parser.CurrentState.ArgumentList.TryGet(0, out var thought))
		{
			await NotifyService.Notify(executor, string.Empty, executor);
			return CallState.Empty;
		}

		// The MString, NOT ToString(): rendering it here bakes the colour into the text as ANSI escape
		// characters and hands a plain string onward, so the markup is gone before the transport sees
		// it. A browser has no ANSI decoder and printed the escapes as literal text.
		await NotifyService.Notify(executor, thought.Message, executor);
		return thought;
	}

	[SharpCommand(Name = "SAY", Switches = ["NOEVAL"], Behavior = CB.Default | CB.NoGagged | CB.Pose, MinArgs = 0, MaxArgs = 0, ParameterNames = ["message"])]
	public async ValueTask<Option<CallState>> Say(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var message = parser.CurrentState.Switches.Contains("NOEVAL")
			? ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 0, MarkupText.Empty);
		return await CommunicationService.SpeechAsync(parser, message, "\"");
	}

	[SharpCommand(Name = "POSE", Switches = ["NOEVAL", "NOSPACE"], Behavior = CB.Default | CB.NoGagged | CB.Pose, MinArgs = 0,
		MaxArgs = 1, ParameterNames = ["message"])]
	public async ValueTask<Option<CallState>> Pose(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var message = parser.CurrentState.Switches.Contains("NOEVAL")
			? ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 0, MarkupText.Empty);
		return await CommunicationService.SpeechAsync(parser, message, parser.CurrentState.Switches.Contains("NOSPACE") ? ";" : ":");
	}

	[SharpCommand(Name = "SEMIPOSE", Switches = ["NOEVAL"], Behavior = CB.Default | CB.NoGagged | CB.Pose, MinArgs = 0,
		MaxArgs = 0, ParameterNames = ["message"])]
	public async ValueTask<Option<CallState>> SemiPose(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var message = parser.CurrentState.Switches.Contains("NOEVAL")
			? ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 0, MarkupText.Empty);
		return await CommunicationService.SpeechAsync(parser, message, ";");
	}

	// RECALL, CONVERSATIONS and TIMESTAMPS read the page log, a SharpMUSH extension; see PageRecall.
	[SharpCommand(Name = "PAGE", Switches = ["LIST", "NOEVAL", "PORT", "OVERRIDE", "RECALL", "CONVERSATIONS", "TIMESTAMPS", "REPLY", "BLIND"],
		SingleArgumentSwitches = ["REPLY"],
		Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 0, MaxArgs = 0, ParameterNames = ["player-list", "message"])]
	public ValueTask<Option<CallState>> Page(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> PageAsync(parser, parser.CurrentState.Switches.Contains("REPLY") ? PageSource.Reply : PageSource.Typed);

	/// <summary>
	/// RhostMUSH's <c>lpage &lt;message&gt;</c>: pages the message to whoever the executor last paged. The whole
	/// argument is the message, <c>=</c> and all. <c>/noansi</c> is accepted and changes nothing.
	/// </summary>
	[SharpCommand(Name = "LPAGE", Switches = ["NOANSI"], Behavior = CB.Default | CB.NoGagged, MinArgs = 0, MaxArgs = 1,
		ParameterNames = ["message"])]
	public ValueTask<Option<CallState>> LastPage(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> PageAsync(parser, PageSource.Last);

	/// <summary>
	/// RhostMUSH's <c>mrpage &lt;message&gt;</c>: replies to everyone in the last page the executor received,
	/// the sender and its other recipients. The whole argument is the message. <c>/noansi</c> is accepted
	/// and changes nothing.
	/// </summary>
	[SharpCommand(Name = "MRPAGE", Switches = ["NOANSI"], Behavior = CB.Default | CB.NoGagged, MinArgs = 0, MaxArgs = 1,
		ParameterNames = ["message"])]
	public ValueTask<Option<CallState>> ReplyAllPage(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> PageAsync(parser, PageSource.ReplyAll);

	/// <summary>Where a page's recipients come from.</summary>
	private enum PageSource
	{
		/// <summary>Named before <c>=</c>, or the last ones paged when there is no <c>=</c>.</summary>
		Typed,

		/// <summary><c>page/reply</c>: whoever last paged the executor.</summary>
		Reply,

		/// <summary><c>lpage</c>: whoever the executor last paged.</summary>
		Last,

		/// <summary><c>mrpage</c>: the last page's sender and everyone else it reached.</summary>
		ReplyAll
	}

	private async ValueTask<Option<CallState>> PageAsync(IMUSHCodeParser parser, PageSource source)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var isNoEval = switches.Contains("NOEVAL");

		async ValueTask<MString> Arg(int index) => isNoEval
			? ArgHelpers.NoParseDefaultNoParseArgument(args, index, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, index, MarkupText.Empty);

		async ValueTask<Option<CallState>> NotifyAndStop(string message)
		{
			await NotifyService.Notify(executor, message, executor);
			return CallState.Empty;
		}

		if (source == PageSource.Reply && switches.Any(value => value is "LIST" or "RECALL" or "CONVERSATIONS" or "TIMESTAMPS" or "PORT"))
		{
			return await NotifyAndStop("The /reply switch cannot be combined with /list, /recall, /conversations, /timestamps, or /port.");
		}

		if (switches.Contains("CONVERSATIONS"))
		{
			return await ListPageConversations(executor);
		}

		if (switches.Contains("RECALL"))
		{
			return await RecallPages(executor, await Arg(0), await Arg(1), switches.Contains("TIMESTAMPS"));
		}

		if (switches.Contains("TIMESTAMPS"))
		{
			return await NotifyAndStop(ErrorMessages.Notifications.PageTimestampsNeedsRecall);
		}

		if (switches.Contains("LIST"))
		{
			return await NotifyAndStop(await LastPagedListAsync(executor));
		}

		var first = await Arg(0);
		var hasEquals = source == PageSource.Typed && args.Count > 1;
		var messageArg = hasEquals ? await Arg(1) : first;

		if (string.IsNullOrWhiteSpace(messageArg.ToPlainText()))
		{
			return await NotifyAndStop("What do you want to page?");
		}

		var typed = hasEquals && !string.IsNullOrWhiteSpace(first.ToPlainText()) ? first.ToPlainText() : null;
		return await PageTargetsAsync(executor, source, typed) switch
		{
			string recipients => await SendPageAsync(parser, executor, switches, recipients, messageArg),
			Error<string> error => await NotifyAndStop(error.Value)
		};
	}

	/// <summary>Who <c>page/list</c> says the executor last paged.</summary>
	private async ValueTask<string> LastPagedListAsync(AnySharpObject executor)
	{
		var lastPaged = await LastPagedAsync(executor);
		if (string.IsNullOrWhiteSpace(lastPaged))
		{
			return "You haven't paged anyone since connecting.";
		}

		var names = new List<string>();
		foreach (var recipientRef in lastPaged.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (DBRef.TryParse(recipientRef, out var dbref)
					&& await Mediator.Send(new GetObjectNodeQuery(dbref!.Value)) is AnySharpObject recipient)
			{
				names.Add(recipient.Object().Name);
			}
		}

		return names.Count == 0
			? "I can't find who you last paged."
			: $"You last paged {MessageFormatting.FormatWithOxfordComma(names)}.";
	}

	private async ValueTask<string> LastPagedAsync(AnySharpObject executor)
		=> await AttributeService.GetAttributeAsync(executor, executor, "LASTPAGED", IAttributeService.AttributeMode.Read, false)
			is SharpAttribute[] attributes
			? attributes.Last().Value.ToPlainText()
			: string.Empty;

	/// <summary>
	/// The names or dbrefs a page goes to: the last page's company for <c>mrpage</c>, its sender for
	/// <c>page/reply</c>, else the <paramref name="typed"/> list, else whoever the executor last paged.
	/// </summary>
	private async ValueTask<Result<string>> PageTargetsAsync(AnySharpObject executor, PageSource source, string? typed)
	{
		if (source == PageSource.ReplyAll)
		{
			// Everyone the last incoming page named, as dbrefs of the incarnation that was paged, less the
			// executor. Trusted only when the engine wrote it, as LASTPAGER is below.
			var others = (await IncomingPageContextAsync(executor, IncomingPageGroupAttribute) ?? string.Empty)
				.Split(' ', StringSplitOptions.RemoveEmptyEntries)
				.Select(text => DBRef.TryParse(text, out var parsed) ? parsed : null)
				.OfType<DBRef>()
				.Where(dbref => dbref.CreationMilliseconds is not null && dbref.Number != executor.Object().DBRef.Number)
				.Select(dbref => dbref.ToString())
				.ToArray();
			return others.Length == 0
				? new Error<string>("No one has paged you yet.")
				: string.Join(' ', others);
		}

		if (source == PageSource.Reply)
		{
			if (await IncomingPageContextAsync(executor, "LASTPAGER") is not { } context)
			{
				return new Error<string>("No one has paged you yet.");
			}

			// Exactly one incarnation-qualified sender, never a recipient list or a recycled bare dbref.
			return DBRef.TryParse(context, out var parsed) && parsed is DBRef { CreationMilliseconds: not null } target
				? target.ToString()
				: new Error<string>("I can't find who last paged you.");
		}

		if (typed is not null)
		{
			return typed;
		}

		var lastPaged = await LastPagedAsync(executor);
		return string.IsNullOrWhiteSpace(lastPaged)
			? new Error<string>("You haven't paged anyone since connecting.")
			: lastPaged;
	}

	private async ValueTask<Option<CallState>> SendPageAsync(IMUSHCodeParser parser, AnySharpObject executor,
		IEnumerable<string> switches, string recipientsText, MString messageArg)
	{
		var isOverride = switches.Contains("OVERRIDE");

		// PennMUSH do_page falls back to ordinary delivery when /override lacks Pemit_All authority.
		if (isOverride && !await executor.IsWizard() && !await executor.HasPower("Pemit_All"))
		{
			await NotifyService.Notify(executor, "Try again after you get the pemit_all power.", executor);
			isOverride = false;
		}

		var pageType = messageArg.ToPlainText()[0] switch
		{
			':' => PageMessageType.Pose,
			';' => PageMessageType.SemiPose,
			_ => PageMessageType.Speech
		};
		var message = pageType == PageMessageType.Speech
			? messageArg
			: messageArg.Substring(1);

		var successfulRecipients = new List<AnySharpObject>();

		// speech.c:905-957 walks the list with next_in_list and resolves each name with lookup_player
		// and then short_page. Neither is a room-local match, so a page reaches a connected player
		// wherever they stand — and never reaches anything that is not a player.
		var unable = new List<string>();

		foreach (var recipientName in PageRecipients.NextInList(recipientsText))
		{
			var resolved = await PageRecipients.ResolveAsync(Mediator, ConnectionService, recipientName);
			if (resolved is not AnySharpObject recipient)
			{
				// speech.c:911-921 — both misses name the string the pager typed, not an object, and both
				// add it to the trailing `Unable to page:` line.
				await NotifyService.Notify(executor, resolved is AmbiguousName
					? string.Format(ErrorMessages.Notifications.NotSureWhoToPage, recipientName)
					: string.Format(ErrorMessages.Notifications.CannotFindWhoToPage, recipientName), executor);
				unable.Add(SafeStringWithSpace(recipientName));
			}
			else if (await PageReachesAsync(parser, executor, recipient, isOverride))
			{
				successfulRecipients.Add(recipient);
			}
			else
			{
				unable.Add(SafeStringWithSpace(recipient.Object().Name));
			}
		}

		// speech.c:978-981 holds this back to the end of the scan: one line naming everything the page
		// could not reach, after each one's own notice.
		if (unable.Count > 0)
		{
			await NotifyService.Notify(executor,
				string.Format(ErrorMessages.Notifications.UnableToPage, string.Join(' ', unable)), executor);
		}

		if (successfulRecipients.Count == 0)
		{
			return CallState.Empty;
		}

		var recipientNames = successfulRecipients.Select(r => r.Object().Name).ToArray();
		var recipientRefs = string.Join(" ",
			successfulRecipients.Select(r => $"#{r.Object().DBRef.Number}"));
		var pageAlias = executor is SharpPlayer executorPlayer
			? executorPlayer.Aliases?.FirstOrDefault() ?? string.Empty
			: string.Empty;
		var senderName = Configuration.CurrentValue.Cosmetic.PageAliases && !string.IsNullOrEmpty(pageAlias)
			? $"{executor.Object().Name} ({pageAlias})"
			: executor.Object().Name;

		// The page's id comes first, before anyone is told: taking one can write (the id source reserves
		// a block), and a failure must not leave a page shown in a terminal that PAGE`MESSAGE never
		// carries. The id goes out with PAGE`MESSAGE and is the one the page log keeps the page under, so
		// the portal knows a pushed page and its logged copy for one. Then delivery, then the event, and
		// the log write last.
		// /blind (TinyMUX) pages each recipient as if they were the only one: each is told, logged and
		// announced as a page of its own, and none learns who else was paged. The pager is told once.
		IReadOnlyList<AnySharpObject>[] companies = switches.Contains("BLIND")
			? [.. successfulRecipients.Select(recipient => (IReadOnlyList<AnySharpObject>)[recipient])]
			: [successfulRecipients];
		var style = pageType switch
		{
			PageMessageType.Pose => "pose",
			PageMessageType.SemiPose => "semipose",
			_ => "say"
		};
		var deliveries = new List<(IReadOnlyList<AnySharpObject> Company, SharpPage Delivered)>();
		foreach (var company in companies)
		{
			deliveries.Add((company,
				await PageLog.PageAsync(executor, senderName, company, style, message.ToPlainText())));
		}

		// The same lines page/recall shows a logged page as.
		var outgoingDefault = PageText.Outgoing(executor.Object().Name, recipientNames, style, message);
		var pageTypeToken = pageType switch
		{
			PageMessageType.Pose => ":",
			PageMessageType.SemiPose => ";",
			_ => "\""
		};
		var contextOwner = await HelperFunctions.GetGod(Mediator) switch
		{
			SharpPlayer god => god,
			_ => throw new InvalidOperationException("God (#1) must be a player.")
		};
		var contextFlags = await Mediator.CreateStream(new GetAttributeFlagsQuery())
			.Where(flag => WrittenPageContextFlags.Contains(flag.Name, StringComparer.OrdinalIgnoreCase))
			.ToArrayAsync();
		if (contextFlags.Select(flag => flag.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != WrittenPageContextFlags.Length)
		{
			await NotifyService.Notify(executor, "Unable to establish protected incoming page context.", executor);
			return CallState.Empty;
		}
		var lastPagedText = string.Join(" ", successfulRecipients.Select(r => r.Object().DBRef));
		var lastPagedResult = await AttributeService.SetAttributeAsync(
			contextOwner, executor, "LASTPAGED", MarkupText.Plain(lastPagedText));
		if (lastPagedResult is Error<string> error)
		{
			await NotifyService.Notify(executor, error.Value, executor);
			return CallState.Empty;
		}

		var outPageFormatArgs = PageFormatArguments(
			message, pageTypeToken, pageAlias, recipientRefs, outgoingDefault);
		var outgoing = await parser.With(
			state => state with
			{
				Actors = state.Actors with { Executor = executor.Object().DBRef, Caller = executor.Object().DBRef, Enactor = executor.Object().DBRef }
			},
			pageParser => AttributeHelpers.EvaluateFormatAttribute(
				AttributeService, pageParser, executor, executor, "OUTPAGEFORMAT",
				outPageFormatArgs, outgoingDefault));
		// The pager's copy and each recipient's are marked as a page, for a client that files pages apart
		// (the comm feed pushes the page to both).
		await NotifyService.NotifyWithContextAsync(PageContext(executor), outgoing, executor,
			INotifyService.NotificationType.Announce, target: executor);

		foreach (var (company, delivered) in deliveries)
		{
			await DeliverPageAsync(parser, executor, company, delivered, senderName, message, pageTypeToken,
				pageAlias, contextOwner, contextFlags);
		}

		return CallState.Empty;
	}

	/// <summary>
	/// Whether a page gets through to <paramref name="recipient"/>. Each refusal tells the pager why (and runs
	/// the Page lock's failure attributes where Penn does); the caller adds the name to <c>Unable to page:</c>.
	/// </summary>
	private async ValueTask<bool> PageReachesAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject recipient, bool isOverride)
	{
		// player.page, against the recipient's owner, so a reach can let someone page players and not staff.
		var targetName = recipient.Object().Name;
		if (!await executor.CanOver(PortalPermission.PlayerPage, recipient))
		{
			await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerPage));
			return false;
		}

		// speech.c:922-924 computes both gates before reporting either, because the "not connected"
		// branch below is the one a DARK target's HAVEN or failed lock is reported as.
		var isHaven = !isOverride && await recipient.HasFlag("HAVEN");
		var failsLock = !isOverride && !await LockService.Evaluate(LockType.Page, recipient, executor);

		if (!await ConnectionService.IsConnected(recipient)
				|| (await recipient.IsDark() && (isHaven || failsLock)))
		{
			// speech.c:927-935: a DARK player who would have refused the page is indistinguishable
			// from one who is not logged in, which is the point of hiding behind DARK.
			await PageReturn(parser, executor, recipient, "Away", "AWAY",
				string.Format(ErrorMessages.Notifications.NotConnected, targetName));
			if (failsLock)
			{
				await DidItService.FailLock(parser, executor, recipient, LockType.Page);
			}

			return false;
		}

		if (isHaven)
		{
			await PageReturn(parser, executor, recipient, "Haven", "HAVEN",
				string.Format(ErrorMessages.Notifications.NotAcceptingAnyPages, targetName));
			return false;
		}

		// The interaction filter is its own gate and carries no failure triad: `fails_lock` at
		// speech.c:924-925 is `eval_lock_with(executor, target, Page_Lock, pe_info)` alone, and
		// only it reaches the fail_lock at :948.
		if (!isOverride && !await PermissionService.CanInteract(executor, recipient, IPermissionService.InteractType.Page))
		{
			await NotifyService.Notify(executor,
				string.Format(ErrorMessages.Notifications.NotAcceptingYourPages, targetName), executor);
			return false;
		}

		if (failsLock)
		{
			// speech.c:944-948: the pager is told, and then
			// fail_lock(executor, target, Page_Lock, NULL, NOTHING). The Page lock is not in
			// lock_msgs, so its failure attributes are the derived PAGE_LOCK`FAILURE /
			// `OFAILURE / `AFAILURE (lock.c:861-870) that LockMessages.FailureAttributes
			// builds, and FailLock evaluates them as the recipient. No default: Penn passes
			// NULL.
			await PageReturn(parser, executor, recipient, "Haven", "HAVEN",
				string.Format(ErrorMessages.Notifications.NotAcceptingYourPages, targetName));
			await DidItService.FailLock(parser, executor, recipient, LockType.Page);
			return false;
		}

		return true;
	}

	private static NotificationContext PageContext(AnySharpObject target) =>
		new(target.Object().DBRef, null, []) { Comm = CommOutput.Page };

	/// <summary>
	/// One page's delivery to the <paramref name="company"/> it names: each recipient's line (through their
	/// <c>PAGEFORMAT</c>), <c>PAGE`MESSAGE</c>, and the log entry.
	/// </summary>
	private async ValueTask DeliverPageAsync(IMUSHCodeParser parser, AnySharpObject executor,
		IReadOnlyList<AnySharpObject> company, SharpPage delivered, string senderName, MString message,
		string pageTypeToken, string pageAlias, SharpPlayer contextOwner, SharpAttributeFlag[] contextFlags)
	{
		var recipientNames = company.Select(r => r.Object().Name).ToArray();
		var recipientRefs = string.Join(" ", company.Select(r => $"#{r.Object().DBRef.Number}"));
		var incomingDefault = PageText.Incoming(senderName, recipientNames, delivered.Style, message);
		var pageGroup = string.Join(' ',
			new[] { executor.Object().DBRef.ToString() }.Concat(company.Select(r => r.Object().DBRef.ToString())));
		foreach (var recipient in company)
		{
			var pageFormatArgs = PageFormatArguments(
				message, pageTypeToken, pageAlias, recipientRefs, incomingDefault);
			var incoming = await parser.With(
				state => state with
				{
					Actors = state.Actors with { Executor = recipient.Object().DBRef, Caller = recipient.Object().DBRef, Enactor = executor.Object().DBRef }
				},
				pageParser => AttributeHelpers.EvaluateFormatAttribute(
					AttributeService, pageParser, recipient, recipient, "PAGEFORMAT",
					pageFormatArgs, incomingDefault));
			await NotifyService.NotifyWithContextAsync(PageContext(recipient), incoming, executor,
				INotifyService.NotificationType.Say, target: recipient);
			await PageReturn(parser, executor, recipient, "Idle", "IDLE", null);
			// Replace legacy text and establish its protection/owner in the same transaction. This internal
			// context deliberately uses the batch's watch bypass: arbitrary legacy custom watches are not
			// part of paging. Outgoing LASTPAGED and PAGE`MESSAGE keep their existing paths.
			// The page's whole company, the sender first, is what mrpage replies to.
			if (!await Mediator.Send(new SetAttributesCommand(recipient.Object().DBRef,
				[
					new AttributeWrite(["LASTPAGER"], MarkupText.Plain(executor.Object().DBRef.ToString()), contextOwner, contextFlags),
					new AttributeWrite([IncomingPageGroupAttribute], MarkupText.Plain(pageGroup), contextOwner, contextFlags)
				])))
				await NotifyService.Notify(executor, "Unable to remember the incoming page sender.", executor);
		}

		// PAGE`MESSAGE names only the recipients the page reached, so a handler passing it on (the
		// comm-feed package's comm.message) cannot reach anyone the terminal did not.
		// The message keeps its markup (help event page); the log keeps the plain text.
		await EventService.TriggerEventAsync(SharpEvents.PageMessage,
			executor.Object().DBRef,
			[
				MarkupText.Plain(executor.Object().DBRef.ToString()),
				MarkupText.Plain(string.Join(' ', company.Select(r => r.Object().DBRef.ToString()))),
				MarkupText.Plain(delivered.Style),
				MarkupText.Plain(senderName),
				message,
				MarkupText.Plain(delivered.Timestamp.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)),
				MarkupText.Plain(delivered.Id.ToString(CultureInfo.InvariantCulture))
			]);

		// Logged last, while page_log is on: for the pager and the recipients it reached, never one who
		// refused it. The page is already delivered and pushed, so a slow or failed write holds up and
		// loses nothing but its history; RecordAsync logs a failure rather than throwing it.
		await PageLog.RecordAsync(delivered, [executor, .. company]);
	}

	/// <summary>
	/// predicat.c page_return: the target's <paramref name="attribute"/> (AWAY, HAVEN or IDLE), evaluated
	/// by the target with the pager as enactor. A non-empty result goes to the pager as
	/// "&lt;type&gt; message from &lt;target&gt;: ...", and a target that is not HAVEN hears that it was
	/// sent. Without the attribute the pager is told <paramref name="fallback"/>, when there is one.
	/// </summary>
	private async ValueTask PageReturn(IMUSHCodeParser parser, AnySharpObject pager, AnySharpObject target,
		string type, string attribute, string? fallback)
	{
		if (await AttributeService.GetAttributeAsync(target, target, attribute,
					IAttributeService.AttributeMode.SystemSet, true) is not SharpAttribute[])
		{
			if (fallback is not null)
			{
				await NotifyService.Notify(pager, fallback, pager);
			}

			return;
		}

		var returned = await parser.With(
			state => state with
			{
				Actors = state.Actors with { Executor = target.Object().DBRef, Caller = target.Object().DBRef, Enactor = pager.Object().DBRef }
			},
			returnParser => AttributeHelpers.EvaluateFormatAttribute(
				AttributeService, returnParser, target, target, attribute, [], MarkupText.Empty));
		if (returned.Length == 0)
		{
			return;
		}

		await NotifyService.Notify(pager, MarkupText.Concat(
			MarkupText.Plain(string.Format(ErrorMessages.Notifications.PageReturnMessage, type, target.Object().Name, string.Empty)),
			returned), pager);
		if (!await target.HasFlag("HAVEN"))
		{
			var now = DateTime.Now;
			await NotifyService.Notify(target, string.Format(ErrorMessages.Notifications.PageReturnSent,
				now.Hour, now.Minute, type, pager.Object().Name), pager);
		}
	}

	/// <summary>
	/// <c>page/recall [&lt;players&gt;][=&lt;lines&gt;]</c>: the executor's own logged pages with exactly
	/// those players, or the latest across all their conversations, oldest first, as they read when
	/// delivered. A SharpMUSH extension; see <see cref="PageRecall"/>.
	/// </summary>
	private async ValueTask<CallState> RecallPages(AnySharpObject executor, MString players, MString count,
		bool timestamps)
	{
		if (!PageLog.Enabled)
		{
			return await Told(executor, ErrorMessages.Notifications.NoPageLog);
		}

		// Counted before the players are matched, as @channel/recall counts before it finds the channel.
		if (!PageRecall.TryParseLines(count.ToPlainText(), out var lines))
		{
			return await Told(executor, ErrorMessages.Notifications.ChatHowManyLinesToRecall);
		}

		return await PageRecall.MatchAsync(Mediator, ConnectionService, executor.Object().DBRef, players.ToPlainText()) switch
		{
			MatchedPartners matched => await ShowRecalledPages(executor, matched.Partners, lines, timestamps),
			UnmatchedPartner { Ambiguous: true } unmatched => await Told(executor,
				string.Format(ErrorMessages.Notifications.NotSureWhoYouPaged, unmatched.Name)),
			UnmatchedPartner unmatched => await Told(executor,
				string.Format(ErrorMessages.Notifications.CannotFindWhoYouPaged, unmatched.Name))
		};
	}

	private async ValueTask<CallState> ShowRecalledPages(AnySharpObject executor, PagePartner[] partners, int lines,
		bool timestamps)
	{
		var viewer = executor.Object().DBRef;
		var pages = await PageRecall.ReadAsync(Mediator, viewer, partners, lines);

		var others = partners.Where(partner => partner.Objid != viewer)
			.Select(partner => partner.Name)
			.ToArray();
		var with = PageRecall.Describe(others, toSelf: others.Length == 0);

		if (pages.Count == 0)
		{
			return await Told(executor, partners.Length == 0
				? ErrorMessages.Notifications.NoLoggedPages
				: string.Format(ErrorMessages.Notifications.NoLoggedPagesWith, with));
		}

		MString[] framed =
		[
			MarkupText.Plain(partners.Length == 0
				? ErrorMessages.Notifications.PageRecallLatest
				: string.Format(ErrorMessages.Notifications.PageRecallWith, with)),
			.. pages.Select(page => timestamps ? PageRecall.Stamped(page, viewer) : PageRecall.Line(page, viewer)),
			MarkupText.Plain(ErrorMessages.Notifications.PageRecallEnd)
		];

		var message = MarkupText.Join(MarkupText.NewLine, framed);
		await NotifyService.Notify(executor, message, executor);
		return new CallState(message);
	}

	/// <summary>
	/// <c>page/conversations</c>: the executor's own logged page conversations, the latest first, each with
	/// who it is with, how many pages it holds and when the last was sent. A SharpMUSH extension.
	/// </summary>
	private async ValueTask<CallState> ListPageConversations(AnySharpObject executor)
	{
		if (!PageLog.Enabled)
		{
			return await Told(executor, ErrorMessages.Notifications.NoPageLog);
		}

		var viewer = executor.Object().DBRef;
		var conversations = await Mediator.Send(new GetPageConversationsQuery(viewer, PageRecall.MaxConversations));
		if (conversations.Count == 0)
		{
			return await Told(executor, ErrorMessages.Notifications.NoLoggedPageConversations);
		}

		MString[] framed =
		[
			MarkupText.Plain(ErrorMessages.Notifications.PageConversationsHeader),
			.. conversations.Select(conversation => MarkupText.Concat([
				ServerLayout.CommandLink(
					PageRecall.Describe(conversation.Names, toSelf: conversation.With is [var only] && only == viewer),
					RecallCommand(conversation.Names)),
				MarkupText.Plain($": {conversation.Pages} page{(conversation.Pages == 1 ? string.Empty : "s")}, "
					+ $"last {TimeFormatting.ShowTime(conversation.LastAt)}")])),
			MarkupText.Plain(ErrorMessages.Notifications.PageConversationsEnd)
		];

		var message = MarkupText.Join(MarkupText.NewLine, framed);
		await NotifyService.Notify(executor, message, executor);
		return new CallState(message);
	}

	/// <summary>
	/// <c>page/recall</c> of one conversation, its partners by the names the log gave them, quoted when they hold a
	/// space and escaped, because <c>page</c> evaluates its argument.
	/// </summary>
	private static string RecallCommand(IReadOnlyList<string> names)
		=> $"page/recall {string.Join(" ", names.Select(name =>
			SafeStringWithSpace(SoftcodeDecomposer.SoftcodeSpecial().Replace(name, @"\$0"))))}";

	/// <summary>Tells the executor <paramref name="message"/>, and answers with it.</summary>
	private async ValueTask<CallState> Told(AnySharpObject executor, string message)
	{
		await NotifyService.Notify(executor, message, executor);
		return new CallState(message);
	}

	/// <summary>
	/// strutil.c <c>safe_str_space</c>: a name holding a space goes back into the <c>Unable to page:</c>
	/// list quoted, which is how the pager can tell one name from two.
	/// </summary>
	private static string SafeStringWithSpace(string name)
		=> name.Contains(' ') ? $"\"{name}\"" : name;

	/// <summary>
	/// <c>@pageformat</c>'s and <c>@outpageformat</c>'s arguments, by position as PennMUSH passes them and by name.
	/// </summary>
	private static Dictionary<string, CallState> PageFormatArguments(
		MString message, string pageType, string alias, string recipientRefs, MString defaultMessage)
		=> CallbackArguments.Of(
			("message", message),
			("type", pageType),
			("alias", alias),
			("recipients", recipientRefs),
			("default", defaultMessage));

	private enum PageMessageType
	{
		Speech,
		Pose,
		SemiPose
	}

	[SharpCommand(Name = "WHISPER", Switches = ["LIST", "NOISY", "SILENT", "NOEVAL"],
		Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 0, MaxArgs = 0, ParameterNames = ["player", "message"])]
	public async ValueTask<Option<CallState>> Whisper(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentsOrdered;
		var switches = parser.CurrentState.Switches;

		var executorLocation = await executor.Where();

		if (switches.Contains("LIST"))
		{
			var perceive = await ObserveRealityAsync(parser, executor);
			var players = await executorLocation.Content(Mediator)
				.Where(obj => obj.IsPlayer && !obj.Object().DBRef.Equals(executor.Object().DBRef))
				.Where((item, ct) => perceive(item.Object().DBRef, ct))
				.Select(obj => obj.Object().Name)
				.ToListAsync(ExecutionBudget.CurrentToken);

			if (players.Count == 0)
			{
				await NotifyService.Notify(executor, "There is no one here to whisper to.", executor);
			}
			else
			{
				await NotifyService.Notify(executor, $"You can whisper to: {string.Join(", ", players)}", executor);
			}

			return CallState.Empty;
		}

		var isNoEval = switches.Contains("NOEVAL");
		var targetArg = isNoEval
			? ArgHelpers.NoParseDefaultNoParseArgument(args, 0, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 0, MarkupText.Empty);
		var messageArg = isNoEval
			? ArgHelpers.NoParseDefaultNoParseArgument(args, 1, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 1, MarkupText.Empty);

		if (string.IsNullOrWhiteSpace(targetArg.ToPlainText()))
		{
			await NotifyService.Notify(executor, "Whisper to whom?", executor);
			return CallState.Empty;
		}

		if (string.IsNullOrWhiteSpace(messageArg.ToPlainText()))
		{
			await NotifyService.Notify(executor, "Whisper what?", executor);
			return CallState.Empty;
		}

		var successfulTargets = new List<AnySharpObject>();
		var unable = new List<string>();

		// speech.c do_whisper: next_in_list takes a "quoted name" whole, and each name is matched with
		// match_result(player, name, TYPE_PLAYER, MAT_NEAR_THINGS | MAT_CONTAINER). The type is a
		// preference, so any nearby object is a recipient, the whisperer included. A name that matches
		// nothing, or an object that cannot hear the whisperer, lands in one `Unable to whisper to:`
		// line — the deaf one also gets its own `can't hear you` — and the hundredth good target ends
		// the scan.
		foreach (var targetName in PageRecipients.NextInList(targetArg.ToPlainText()))
		{
			var found = await LocateService.Locate(parser, executor, executor, targetName, WhisperTargetFlags);
			if (found is not AnySharpObject target
					|| !await PermissionService.CanInteract(executor, target, IPermissionService.InteractType.Hear))
			{
				unable.Add(SafeStringWithSpace(targetName));
				if (found is AnySharpObject deaf)
				{
					await NotifyService.Notify(executor, $"{deaf.Object().Name} can't hear you.", executor);
				}

				continue;
			}

			successfulTargets.Add(target);
			if (successfulTargets.Count >= MaxWhisperTargets)
			{
				await NotifyService.Notify(executor, "Too many people to whisper to.", executor);
				break;
			}
		}

		if (unable.Count > 0)
		{
			await NotifyService.Notify(executor, $"Unable to whisper to: {string.Join(' ', unable)}", executor);
		}

		if (successfulTargets.Count == 0)
		{
			return CallState.Empty;
		}

		// PennMUSH cmd_whisper (src/cmds.c): `noisy = SW_ISSET(NOISY) || (!SW_ISSET(SILENT) &&
		// NOISY_WHISPER)`, and `noisy` governs ONLY whether the room may overhear. The whisperer's own
		// echo is unconditional — `whisper/silent X=hi` still says "You whisper, ..." to the whisperer.
		var isNoisy = switches.Contains("NOISY")
									|| (!switches.Contains("SILENT") && Configuration.CurrentValue.Command.NoisyWhisper);

		// "Drunk wizards...": a DARK whisperer is never overheard. Otherwise each recipient rolls
		// get_random_u32(0, 100) against whisper_loudness, and one roll under it is enough — unless some
		// recipient is not standing in the whisperer's location, which keeps the whole whisper private.
		var loudness = Configuration.CurrentValue.Limit.WhisperLoudness;
		var overheard = isNoisy
										&& !await executor.IsDark()
										&& successfulTargets.Any(_ => Random.Shared.Next(0, 101) < loudness)
										&& await successfulTargets.ToAsyncEnumerable().AllAsync(async (target, _)
											=> await LocatedIn(target, executorLocation.Object().DBRef));
		var messageText = messageArg.ToPlainText();

		// PennMUSH do_whisper (src/speech.c) reads the message type off the first character exactly as
		// do_pose does: ';' is a pose with no gap, ':' a pose with one, anything else plain speech.
		// The two kinds have completely different wording — the pose kind is "senses", not "whispers".
		var gap = messageText.StartsWith(';') ? string.Empty : " ";
		var isPose = messageText.StartsWith(':') || messageText.StartsWith(';');
		var body = isPose ? messageText[1..] : messageText;

		var targetList = MessageFormatting.FormatWithOxfordComma(
			[.. successfulTargets.Select(t => t.Object().Name)]);

		if (isPose)
		{
			var sensed = $"{executor.Object().Name}{gap}{body}";
			foreach (var target in successfulTargets)
			{
				await NotifyService.NotifyWithContextAsync(new NotificationContext(target.Object().DBRef, null, []) { MustPuppet = true },
					MString.Plain($"You sense: {sensed}"), executor, INotifyService.NotificationType.Say, target: target);
			}

			var verb = successfulTargets.Count > 1 ? "sense" : "senses";
			await NotifyService.Notify(executor, $"{targetList} {verb}: {sensed}", executor);
		}
		else
		{
			var heading = successfulTargets.Count > 1
				? $"{executor.Object().Name} whispers to {targetList}"
				: $"{executor.Object().Name} whispers";
			foreach (var target in successfulTargets)
			{
				await NotifyService.NotifyWithContextAsync(new NotificationContext(target.Object().DBRef, null, []) { MustPuppet = true },
					MString.Plain($"{heading}: {body}"), executor, INotifyService.NotificationType.Say, target: target);
			}

			await NotifyService.Notify(executor, $"You whisper, \"{body}\" to {targetList}.", executor);
		}

		if (overheard)
		{
			var bystanders = executorLocation.Content(Mediator)
				.Where(obj => !obj.Object().DBRef.Equals(executor.Object().DBRef)
					&& !successfulTargets.Any(t => t.Object().DBRef.Equals(obj.Object().DBRef)));
			await foreach (var obj in bystanders)
			{
				await NotifyService.Notify(obj.WithRoomOption(),
					$"{executor.Object().Name} whispers to {targetList}.", executor);
			}
		}

		return new CallState(messageArg);
	}

	/// <summary>
	/// <c>MAT_NEAR_THINGS | MAT_CONTAINER</c> with a <c>TYPE_PLAYER</c> preference: <c>MAT_ME</c>,
	/// <c>MAT_ABSOLUTE</c>, <c>MAT_PLAYER</c>, <c>MAT_NEIGHBOR</c>, <c>MAT_POSSESSION</c> and the
	/// looker's location by name, every match required to be nearby.
	/// </summary>
	private const LocateFlags WhisperTargetFlags =
		LocateFlags.MatchMeForLooker | LocateFlags.AbsoluteMatch | LocateFlags.MatchWildCardForPlayerName |
		LocateFlags.MatchObjectsInLookerLocation | LocateFlags.MatchObjectsInLookerInventory |
		LocateFlags.MatchAgainstLookerLocationName | LocateFlags.OnlyMatchObjectsInLookerLocation |
		LocateFlags.PlayersPreference;

	/// <summary>speech.c: <c>dbref good[100]</c>.</summary>
	private const int MaxWhisperTargets = 100;

	/// <summary>
	/// PennMUSH's <c>Location()</c>, which reads the raw location field: a room's is its drop-to and an
	/// exit's its destination, where <see cref="AnySharpObject.Where"/> would answer with the room itself
	/// or the exit's source.
	/// </summary>
	private static async ValueTask<bool> LocatedIn(AnySharpObject target, DBRef location) => target switch
	{
		SharpRoom room => await room.Location.WithCancellation(CancellationToken.None) is AnySharpContainer dropTo
											&& dropTo.Object().DBRef.Equals(location),
		SharpExit exit => await exit.Home.WithCancellation(CancellationToken.None) is AnySharpContainer destination
											&& destination.Object().DBRef.Equals(location),
		SharpPlayer or SharpThing => (await target.Where()).Object().DBRef.Equals(location)
	};

	/// <summary>
	/// Who a wall broadcast reaches. PennMUSH's do_wall() (src/speech.c) picks a flag mask per
	/// command and hands it to flag_broadcast() (src/notify.c), which delivers only to connected
	/// players whose flags satisfy the mask.
	/// </summary>
	private enum WallAudience
	{
		/// <summary>No mask: every connected player. @wall.</summary>
		Everyone,

		/// <summary>Mask "WIZARD ROYALTY", which flaglist_check_long() reads as any-of. @rwall.</summary>
		RoyaltyAndWizards,

		/// <summary>Mask "WIZARD". @wizwall.</summary>
		Wizards
	}

	/// <summary>
	/// The one body behind @wall, @rwall and @wizwall — PennMUSH's do_wall(), which the three
	/// commands differ from each other only in the prefix and the flag mask they pass it.
	/// </summary>
	private async ValueTask<Option<CallState>> WallCore(IMUSHCodeParser parser, SharpCommandAttribute attribute,
		WallAudience audience, string prefix)
	{
		if (await RejectIfTooFewArguments(parser, attribute) is { } tooFewArguments) return tooFewArguments;

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var shout = switches.Contains("NOEVAL")
			? ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty)
			: await ArgHelpers.NoParseDefaultEvaluatedArgument(parser, 0, MarkupText.Empty);

		// TinyMUX's and RhostMUSH's /pose puts the speaker's name first.
		if (switches.Contains("POSE"))
		{
			shout = MarkupText.Concat(MarkupText.Plain(executor.Object().Name + " "), shout);
		}

		if (!switches.Contains("EMIT"))
		{
			shout = MarkupText.Concat([ConfigMarkup.Read(prefix), MarkupText.Plain(" "), shout]);
		}

		await foreach (var connection in ConnectionService.GetAll())
		{
			// PennMUSH iterates DESC_ITER_CONN, so a socket sitting at the connect screen hears nothing.
			if (connection.State is not IConnectionService.ConnectionState.LoggedIn || connection.Ref is null)
			{
				continue;
			}

			if (!await WallAudienceIncludes(audience, connection.Ref.Value))
			{
				continue;
			}

			await NotifyService.Notify(connection.Handle, shout, executor);
		}

		return new CallState(shout);
	}

	/// <summary>PennMUSH flag_broadcast()'s per-listener mask test.</summary>
	private async ValueTask<bool> WallAudienceIncludes(WallAudience audience, DBRef listener)
	{
		if (audience is WallAudience.Everyone)
		{
			return true;
		}

		if (await Mediator.Send(new GetObjectNodeQuery(listener)) is not AnySharpObject known)
		{
			return false;
		}

		return audience switch
		{
			WallAudience.Wizards => await known.IsWizard(),
			WallAudience.RoyaltyAndWizards => await known.IsWizard() || await known.IsRoyalty(),
			_ => true
		};
	}

	[SharpCommand(Name = "@WALL", Switches = ["NOEVAL", "EMIT", "ADMIN", "WIZARD", "POSE"], Behavior = CB.Default | CB.NoParse,
		CommandLock = "PERM^chat.admin|FLAG^ROYALTY|POWER^ANNOUNCE", MinArgs = 1, ParameterNames = ["message"])]
	public ValueTask<Option<CallState>> Wall(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		// TinyMUX's /wizard and /admin narrow the audience as @wizwall and @rwall do, behind their locks.
		var switches = parser.CurrentState.Switches;
		var cosmetic = Configuration.CurrentValue.Cosmetic;
		return switches.Contains("WIZARD") ? NarrowedWall(parser, _2, WizardWallLock, WallAudience.Wizards, cosmetic.WizardWallPrefix)
			: switches.Contains("ADMIN") ? NarrowedWall(parser, _2, RoyaltyWallLock, WallAudience.RoyaltyAndWizards, cosmetic.RoyaltyWallPrefix)
			: WallCore(parser, _2, WallAudience.Everyone, cosmetic.WallPrefix);
	}

	private const string RoyaltyWallLock = "PERM^chat.admin|FLAG^ROYALTY";
	private const string WizardWallLock = "PERM^chat.admin";

	private async ValueTask<Option<CallState>> NarrowedWall(IMUSHCodeParser parser, SharpCommandAttribute attribute,
		string commandLock, WallAudience audience, string prefix)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await LockService.Evaluate(commandLock, executor, executor))
			return await WallCore(parser, attribute, audience, prefix);

		return await NotifyService.PermissionDeniedNeeds(executor, Library.Services.CommandRestrictions.PermissionsOf(commandLock));
	}

	[SharpCommand(Name = "@RWALL", Switches = ["NOEVAL", "EMIT"], Behavior = CB.Default | CB.NoParse,
		CommandLock = RoyaltyWallLock, MinArgs = 1, ParameterNames = ["message"])]
	public ValueTask<Option<CallState>> RoyaltyWall(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> WallCore(parser, _2, WallAudience.RoyaltyAndWizards, Configuration.CurrentValue.Cosmetic.RoyaltyWallPrefix);

	[SharpCommand(Name = "@WIZWALL", Switches = ["NOEVAL", "EMIT"], Behavior = CB.Default | CB.NoParse,
		CommandLock = WizardWallLock, MinArgs = 1, MaxArgs = 1, ParameterNames = ["message"])]
	public ValueTask<Option<CallState>> WizardWall(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> WallCore(parser, _2, WallAudience.Wizards, Configuration.CurrentValue.Cosmetic.WizardWallPrefix);
}
