using SharpMUSH.Implementation.Commands.MailCommand;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using System.Collections.Immutable;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using System.Buffers;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "@MAIL",
		Switches =
		[
			"NOEVAL", "NOSIG", "STATS", "CSTATS", "DSTATS", "FSTATS", "DEBUG", "NUKE", "FOLDERS", "FOLDER", "UNFOLDER",
			"LIST", "READ", "UNREAD", "CLEAR", "UNCLEAR", "STATUS", "PURGE", "FILE", "TAG", "UNTAG", "FWD", "FORWARD",
			"SEND", "SILENT", "URGENT", "REVIEW", "RETRACT", "QUICK", "REPLY", "REPLYALL", "QUOTE", "THREAD"
		], Behavior = CB.Default | CB.EqSplit | CB.NoParse, MinArgs = 0, MaxArgs = 2, ParameterNames = ["player", "subject"])]
	public async ValueTask<Option<CallState>> Mail(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		parser.CurrentState.ArgumentList.TryGet(0, out var arg0CallState);
		parser.CurrentState.ArgumentList.TryGet(1, out var arg1CallState);
		MString? arg0, arg1;
		var switches = parser.CurrentState.Switches.ToArray();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var caller = await parser.CurrentState.KnownCallerObject(Mediator);
		string[] sendSwitches = ["SEND", "URGENT", "NOSIG", "SILENT", "NOEVAL", "QUICK"];
		// TinyMUX's /reply and /replyall take the send switches but /quick and /send, and /quote of their own.
		string[] replySwitches = ["URGENT", "NOSIG", "SILENT", "NOEVAL", "QUOTE"];
		var replying = switches.Count(name => name is "REPLY" or "REPLYALL") == 1;

		if (replying
				? switches.Except([.. replySwitches, "REPLY", "REPLYALL"]).Any()
				: switches.Except(sendSwitches).Any() && switches.Length > 1)
		{
			await NotifyService.NotifyLocalizedNotice(executor, nameof(ErrorMessages.Notifications.MailTooManySwitches), executor, "MAIL",
				NoticeKind.Error);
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

		MString? quickSubject = null;
		if (switches.Contains("QUICK"))
		{
			switches = [.. switches.Where(name => name != "QUICK")];
			(arg0, quickSubject) = QuickMailArguments(arg0);
		}

		var response = switches.AsSpan() switch
		{
			_ when replying && executor.IsPlayer && (arg0?.Length ?? 0) != 0 && (arg1?.Length ?? 0) != 0
				=> await ReplyMail.Handle(parser, Mediator, NotifyService, MailDeliveryServices, arg0!, arg1!, switches),
			// A reply that can't be sent never falls through to the send its other switches name.
			_ when replying => await NotifyAndReturnBadMailArguments(executor),
			[.., "THREAD"] when executor.IsPlayer && (arg1?.Length ?? 0) == 0
				=> await ThreadMail.Handle(parser, ObjectDataService, Mediator, NotifyService, arg0),
			// PennMUSH declares FOLDERS (src/command.c:206-207) and no FOLDER; the singular is kept as an
			// intentional alias. Switch validation is exact-match, so both must be declared.
			[.., "FOLDERS"] or [.., "FOLDER"] when executor.IsPlayer => await FolderMail.Handle(parser, ObjectDataService,
				Mediator, NotifyService, arg0, arg1, switches),
			[.., "UNFOLDER"] when executor.IsPlayer => await FolderMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, switches),
			[.., "FILE"] when executor.IsPlayer => await FolderMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, switches),
			[.., "CLEAR"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "CLEAR"),
			[.., "PURGE"] when executor.IsPlayer => await PurgeMail.Handle(parser, Mediator, NotifyService),
			[.., "UNCLEAR"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "UNCLEAR"),
			[.., "TAG"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "TAG"),
			[.., "UNTAG"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "UNTAG"),
			[.., "UNREAD"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "UNREAD"),
			[.., "STATUS"] when executor.IsPlayer => await StatusMail.Handle(parser, ObjectDataService, Mediator,
				NotifyService, arg0, arg1, "STATUS"),
			[.., "CSTATS"] when executor.IsPlayer => await StatsMail.Handle(parser, ObjectDataService, LocateService,
				Mediator, NotifyService, arg0, switches),
			[.., "STATS"] when executor.IsPlayer => await StatsMail.Handle(parser, ObjectDataService, LocateService,
				Mediator, NotifyService, arg0, switches),
			[.., "DSTATS"] when executor.IsPlayer => await StatsMail.Handle(parser, ObjectDataService, LocateService,
				Mediator, NotifyService, arg0, switches),
			[.., "FSTATS"] when executor.IsPlayer => await StatsMail.Handle(parser, ObjectDataService, LocateService,
				Mediator, NotifyService, arg0, switches),
			[.., "DEBUG"] => await AdminMail.Handle(parser, Mediator, NotifyService, LocateService, arg0, arg1, switches),
			[.., "NUKE"] => await AdminMail.Handle(parser, Mediator, NotifyService, LocateService, arg0, arg1, switches),
			[.., "REVIEW"] => await ReviewMail.Handle(parser, LocateService, Mediator, NotifyService, arg0, arg1, switches),
			[.., "RETRACT"] when (arg0?.Length ?? 0) != 0 && (arg1?.Length ?? 0) != 0
				=> await RetractMail.Handle(parser, LocateService, Mediator, NotifyService,
					arg0!.ToPlainText(), arg1!.ToPlainText()),
			// cmds.c:1041 — FWD and FORWARD are the same switch, and take a message list (extmail.c:1235).
			[.., "FWD"] or [.., "FORWARD"] when executor.IsPlayer
				=> await ForwardMail.Handle(parser, ObjectDataService, LocateService, Mediator, NotifyService, MailDeliveryServices,
					arg0, arg1?.ToPlainText()),
			[.., "SEND"] or [.., "URGENT"] or [.., "SILENT"] or [.., "NOSIG"] or []
				when (arg0?.Length ?? 0) != 0 && (arg1?.Length ?? 0) != 0
				=> await SendMail.Handle(parser, LocateService, Mediator, NotifyService, MailDeliveryServices, arg0!, arg1!,
					switches, quickSubject),
			[.., "READ"] when executor.IsPlayer && (arg1?.Length ?? 0) == 0
				=> await ReadMail.Handle(parser, ObjectDataService, Mediator, NotifyService, arg0, switches),
			[] when executor.IsPlayer && (arg1?.Length ?? 0) == 0 && ReadsMessages(arg0)
				=> await ReadMail.Handle(parser, ObjectDataService, Mediator, NotifyService, arg0!, switches),
			[.., "LIST"] or [] when executor.IsPlayer && (arg1?.Length ?? 0) == 0
				=> await ListMail.Handle(parser, ObjectDataService, Mediator, NotifyService, arg0, arg1, switches),
			_ => await NotifyAndReturnBadMailArguments(executor)
		};

		return new CallState(response);
	}

	/// <summary>
	/// <c>do_mail</c> (<c>extmail.c:2028</c>): a bare <c>@mail &lt;list&gt;</c> reads when the list starts with a digit
	/// and names no range, so <c>@mail 3</c> and <c>@mail 1:3</c> read while <c>@mail 1:</c> and <c>@mail 1-3</c> list. A
	/// message id names one message, so it reads too.
	/// </summary>
	private static bool ReadsMessages(MString? arg0)
		=> arg0?.ToPlainText() is { } list
			&& ((list is [>= '0' and <= '9', ..] && !list.Contains('-') && !list.EndsWith(':')) || Guid.TryParse(list.Trim(), out _));

	/// <summary>
	/// TinyMUX's <c>@mail/quick &lt;players&gt;/&lt;subject&gt;=&lt;message&gt;</c>: the players, and the subject
	/// after the first slash (empty without one). The subject goes to delivery apart from the message.
	/// </summary>
	private static (MString? Recipients, MString Subject) QuickMailArguments(MString? recipientsAndSubject)
	{
		var text = recipientsAndSubject?.ToPlainText() ?? string.Empty;
		var slash = text.IndexOf('/');
		return recipientsAndSubject is null || slash < 0
			? (recipientsAndSubject, MarkupText.Empty)
			: (recipientsAndSubject.Substring(0, slash), recipientsAndSubject.Substring(slash + 1, text.Length - slash - 1));
	}

	private MailDelivery.Services MailDeliveryServices
		=> new(PermissionService, Mediator, NotifyService, DidItService, AttributeService, ObjectDataService,
			Configuration, ConnectionService, EventService);

	private async ValueTask<MString> NotifyAndReturnBadMailArguments(AnySharpObject executor)
	{
		await NotifyService.NotifyLocalizedNotice(executor, nameof(ErrorMessages.Notifications.MailBadArguments), executor, "MAIL", NoticeKind.Warn);
		return MarkupText.Plain(ErrorMessages.Returns.BadArgumentsToMailCommand);
	}

	[SharpCommand(Name = "@MALIAS",
		Switches =
		[
			"SET", "CREATE", "DESTROY", "DESCRIBE", "RENAME", "STATS", "CHOWN", "NUKE", "ADD", "REMOVE", "LIST", "ALL", "WHO",
			"MEMBERS", "USEFLAG", "SEEFLAG", "DESC", "STAT", "USE", "SEE"
		], Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 0, MaxArgs = 2, ParameterNames = ["alias", "list"])]
	public async ValueTask<Option<CallState>> MailAlias(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var left = args.TryGetValue("0", out var leftArg) ? leftArg.Message.ToPlainText() : string.Empty;
		var right = args.TryGetValue("1", out var rightArg) ? rightArg.Message.ToPlainText() : string.Empty;

		await MailAliases.Handle(MailAliasServices, executor, [.. parser.CurrentState.Switches], left.Trim(), right.Trim());
		return CallState.Empty;
	}

	private MailAliases.Services MailAliasServices => new(Mediator, NotifyService, PermissionService, ConnectionService, HouseLook);
}
