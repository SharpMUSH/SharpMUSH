using DotNext.Threading;
using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using System.Globalization;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>
/// The one way a message reaches a mailbox. <c>@mail</c>, <c>mailsend()</c> and <c>@mail/fwd</c> all end
/// here, as every PennMUSH sender ends in <c>send_mail</c> (<c>extmail.c:1472</c>), which delivers
/// through <c>real_send_mail</c> (<c>extmail.c:1557</c>). Every refusal is decided before the store is
/// written, so a message is either delivered with its notices or not delivered at all.
/// </summary>
public static partial class MailDelivery
{
	public sealed record Services(
		IPermissionService Permissions,
		IMediator Mediator,
		INotifyService Notify,
		IDidItService DidIt,
		IAttributeService Attributes,
		IExpandedObjectDataService ObjectData,
		IOptionsWrapper<SharpMUSHOptions> Configuration,
		IConnectionService Connections,
		IEventService Events);

	/// <summary>A message on its way to one or more mailboxes.</summary>
	/// <param name="Body">The text as the sender wrote it, which is what the <c>clear</c> check reads.</param>
	/// <param name="Signed">Whether the sender's <c>MAILSIGNATURE</c> is appended to <paramref name="Body"/>
	/// when stored: not for <c>/nosig</c>, and never for a forward.</param>
	/// <param name="Send">What ties the copies of this send together and to the conversation it belongs to.</param>
	public sealed record Letter(MString Subject, MString Body, bool Signed, bool Urgent, bool Forwarded, Threading Send);

	/// <summary>
	/// One send's place in a conversation: its own id, which every copy it delivers carries, the conversation's
	/// thread, the message it replies to, and who its sender addressed (<c>#&lt;dbref&gt;</c> or <c>+&lt;alias&gt;</c>).
	/// </summary>
	public sealed record Threading(Guid Message, Guid Thread, Guid? ReplyTo, IReadOnlyList<string> Addressed)
	{
		/// <summary>A send that starts a conversation of its own.</summary>
		public static Threading NewConversation(IReadOnlyList<string> addressed)
		{
			var message = Guid.CreateVersion7();
			return new Threading(message, message, null, addressed);
		}

		/// <summary>A send that answers <paramref name="original"/>, in <paramref name="original"/>'s conversation.</summary>
		public static Threading Answering(SharpMail original, IReadOnlyList<string> addressed)
			=> original.Message is { } replyTo
				? new Threading(Guid.CreateVersion7(), original.Thread ?? replyTo, replyTo, addressed)
				: NewConversation(addressed);
	}

	private const string Inbox = "INBOX";

	private enum FilterOutcome
	{
		Unfiltered,
		Filed,
		NoSuchFolder
	}

	/// <summary><c>is_objid</c> (<c>src/parse.c:351</c>): what a forward list may name.</summary>
	[GeneratedRegex(@"^#-?\d+(?::\d+)?$")]
	private static partial Regex ObjidPattern();

	/// <summary><c>extmail.c:333</c> — a folder name is alphanumeric.</summary>
	[GeneratedRegex(@"^[A-Za-z0-9]+$")]
	private static partial Regex FolderNamePattern();

	/// <summary>
	/// Set while a MAILFILTER is being evaluated. Mail that filter sends is delivered without running
	/// filters, so a filter that mails its owner cannot recurse — PennMUSH does not bound this and the
	/// captured run crashed the server.
	/// </summary>
	private static readonly AsyncLocal<bool> Filtering = new();

	/// <summary>
	/// PennMUSH <c>send_mail</c>. Returns the mailboxes the message landed in, which is empty when it was
	/// refused. <paramref name="silent"/> suppresses the sender's confirmation and refusals, never the
	/// recipient's notice.
	/// </summary>
	/// <remarks>
	/// A <c>MAILFORWARDLIST</c> on <paramref name="target"/> replaces delivery to it (<c>extmail.c:1483</c>):
	/// each listed player that passes <see cref="MayForwardTo"/> gets the message silently, and the list's
	/// owner hears about each one that does not. The targets' own lists are not read — "don't check
	/// mailforward further" (<c>extmail.c:1479</c>) — which is what keeps two lists naming each other from
	/// bouncing a message.
	/// </remarks>
	public static async ValueTask<SharpPlayer[]> SendAsync(IMUSHCodeParser parser, Services services,
		AnySharpObject sender, SharpPlayer target, Letter letter, bool silent)
	{
		if (await ForwardListAsync(services, target) is not { } forwardList)
		{
			return await DeliverAsync(parser, services, sender, target, letter, silent) ? [target] : [];
		}

		var delivered = new List<SharpPlayer>();
		var forwards = forwardList.Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Where(entry => ObjidPattern().IsMatch(entry));
		foreach (var entry in forwards)
		{
			switch (await ForwardTargetAsync(services, entry))
			{
				case AnySharpObject and SharpPlayer forward when await MayForwardTo(services, target, forward):
					if (await DeliverAsync(parser, services, sender, forward, letter, silent: true))
					{
						delivered.Add(forward);
					}

					break;
				case AnySharpObject other:
					await services.Notify.Notify(target, $"Failed attempt to forward @mail to #{other.Object().DBRef.Number}");
					break;
				default:
					await services.Notify.Notify(target, "Failed attempt to forward @mail to #-1");
					break;
			}
		}

		if (!silent)
		{
			await services.Notify.Notify(sender, delivered.Count > 0
				? MailNotice.Of($"You sent your message to {target.Object.Name}.", NoticeKind.Ok)
				: MailNotice.Of($"Your message was not sent to {target.Object.Name} due to a mail forwarding problem.", NoticeKind.Error), sender);
		}

		return [.. delivered];
	}

	/// <summary>
	/// <c>atr_get_noparent(target, "MAILFORWARDLIST")</c>: a parent's list does not forward. An empty list is
	/// no list. Penn treats one as a list naming nobody and drops every message to its owner, which
	/// <c>empty_attrs</c> makes one <c>&amp;MAILFORWARDLIST me=</c> away.
	/// </summary>
	private static async ValueTask<string?> ForwardListAsync(Services services, SharpPlayer target)
	{
		var owner = new AnySharpObject(target);
		return await services.Attributes.GetAttributeAsync(owner, owner, "MAILFORWARDLIST",
				IAttributeService.AttributeMode.Read, parent: false) is SharpAttribute[] chain
			&& chain.Last().Value.ToPlainText() is { } list
			&& !string.IsNullOrWhiteSpace(list)
				? list
				: null;
	}

	/// <summary><c>parse_objid</c>: an objid whose creation time does not match names nothing.</summary>
	private static async ValueTask<AnyOptionalSharpObject> ForwardTargetAsync(Services services, string entry)
	{
		if (!DBRef.TryParse(entry, out var dbref) || dbref is not { } reference)
		{
			return new None();
		}

		return await services.Mediator.Send(new GetObjectNodeQuery(reference)) switch
		{
			AnySharpObject found when found.Object().DBRef.SameObjectAs(reference) => found,
			_ => new None()
		};
	}

	/// <summary>
	/// <c>Can_MailForward</c> (<c>hdrs/mushdb.h:130</c>): the list's owner controls the target, or the
	/// target has <em>set</em> a mailforward lock the owner passes. An unset lock evaluates true, so its
	/// verdict alone would let anyone fill another player's mailbox.
	/// </summary>
	private static async ValueTask<bool> MayForwardTo(Services services, SharpPlayer owner, SharpPlayer forward)
	{
		var from = new AnySharpObject(owner);
		var to = new AnySharpObject(forward);

		return await services.Permissions.Controls(from, to)
					 || await services.Permissions.PassesSetLock(from, to, LockType.MailForward);
	}

	/// <summary>PennMUSH <c>real_send_mail</c>: one message into one mailbox, or a refusal.</summary>
	private static async ValueTask<bool> DeliverAsync(IMUSHCodeParser parser, Services services,
		AnySharpObject sender, SharpPlayer target, Letter letter, bool silent)
	{
		var recipient = new AnySharpObject(target);

		// extmail.c:1570 — unconditional, silent or not.
		if (letter.Body.ToPlainText().Equals("clear", StringComparison.OrdinalIgnoreCase))
		{
			await services.Notify.Notify(sender, MailNotice.Of("You probably don't wanna send mail saying 'clear'.", NoticeKind.Warn), sender);
			return false;
		}

		// extmail.c:1578 — fail_lock shows the lock's own FAILURE attribute, silent or not; only the
		// default wording is withheld from a silent send.
		if (!await sender.IsPriv() && !await services.Permissions.PassesLock(sender, recipient, LockType.Mail))
		{
			await services.DidIt.FailLock(parser, sender, recipient, LockType.Mail,
				silent ? null : MailNotice.Of($"{target.Object.Name} is not accepting mail from you right now.", NoticeKind.Error));
			return false;
		}

		// extmail.c:1592 — only the inbox counts, and no sender, however privileged, passes a full one. The
		// store counts and writes in one step, so the number it answers is the one the message has.
		var mail = new SharpMail
		{
			DateSent = DateTimeOffset.UtcNow,
			Fresh = true,
			Read = false,
			Tagged = false,
			Urgent = letter.Urgent,
			Cleared = false,
			Forwarded = letter.Forwarded,
			Folder = Inbox,
			Content = letter.Signed
				? MarkupText.Concat([letter.Body, await SignatureAsync(parser, services, sender)])
				: letter.Body,
			Subject = letter.Subject,
			Message = letter.Send.Message,
			Thread = letter.Send.Thread,
			ReplyTo = letter.Send.ReplyTo,
			Addressed = letter.Send.Addressed,
			From = new AsyncLazy<AnyOptionalSharpObject>(_ => Task.FromResult(sender.WithNoneOption())),
		};

		if (await services.Mediator.Send(new SendMailCommand(sender.Object(), target, mail,
					await MailLimitAsync(services.Attributes, services.Configuration, target))) is not AdmittedMail admission)
		{
			if (!silent)
			{
				await services.Notify.Notify(sender, MailNotice.Of($"{target.Object.Name}'s mailbox is full. Can't send.", NoticeKind.Error), sender);
			}

			return false;
		}

		if (!silent)
		{
			// extmail.c:1680 — can_mail_to(target, player): would a reply get back?
			var canReply = await recipient.IsPriv() || await services.Permissions.PassesLock(recipient, sender, LockType.Mail);
			await services.Notify.Notify(sender, canReply
				? MailNotice.Of($"You sent your message to {target.Object.Name}.", NoticeKind.Ok)
				: MailNotice.Of($"You sent your message to {target.Object.Name}, but they can't mail you!", NoticeKind.Warn), sender);
		}

		await services.Notify.Notify(target,
			NoticeMarkup.Message("MAIL", MarkupText.Concat([
				MarkupText.Plain("You have a "),
				ServerLayout.CommandLink($"new message ({admission.Number})", $"@mail {letter.Send.Message}"),
				MarkupText.Plain($" from {sender.Object().Name}.")])), sender);

		// SharpMUSH's own: who received what, so the handler can tell the player elsewhere (push, Discord).
		await services.Events.TriggerEventAsync(SharpEvents.MailReceived, sender.Object().DBRef,
			[
				MarkupText.Plain(target.Object.DBRef.ToString()),
				MarkupText.Plain(sender.Object().DBRef.ToString()),
				MarkupText.Plain(admission.Number.ToString()),
				letter.Subject,
				MarkupText.Plain(letter.Urgent ? "1" : "0"),
				MarkupText.Plain(letter.Send.Thread.ToString())
			]);

		// extmail.c:1695 — filter_mail runs on the stored message, so a refused one never filters, and files
		// it by id rather than by the number, which the filter's own side effects may have moved.
		// filter_mail files with do_mail_file(player, "0:<number>", folder), so it says what do_mail_file says.
		var (folderSpec, filtered) = await FolderForAsync(parser, services, sender, target, letter);
		switch (filtered)
		{
			case FilterOutcome.Filed
				when await MailFolders.FileIntoAsync(services.ObjectData, target, folderSpec, async filed =>
				{
					if (filed.Number != 0)
					{
						mail.Id = admission.Id;
						await services.Mediator.Send(new MoveMailFolderCommand(mail, filed.Name));
					}
				}) is MailFolder folder:
				await services.Notify.Notify(target,
					NoticeMarkup.Message("MAIL", MarkupText.Concat([
						MarkupText.Plain($"Msg 0:{admission.Number} filed in "),
						ServerLayout.CommandLink($"folder {folder.Number} [{folder.DisplayName}]", MailLinks.List(folder.Number))]), NoticeKind.Ok));
				break;
			case FilterOutcome.Filed or FilterOutcome.NoSuchFolder:
				await services.Notify.Notify(target, MailNotice.Of("Invalid folder specification", NoticeKind.Warn));
				break;
		}

		// extmail.c:1700 — a privileged recipient's own AMAIL (atr_get_noparent: a parent's does not count),
		// never for mail to oneself, queued by did_it.
		if (services.Configuration.CurrentValue.Attribute.AMail
				&& await services.Mediator.CreateStream(new GetAttributeQuery(target.Object.DBRef, ["AMAIL"]))
					.FirstOrDefaultAsync() is not null
				&& sender.Object().DBRef != target.Object.DBRef
				&& await recipient.IsPriv())
		{
			await services.DidIt.DidIt(parser, new DidItRequest(sender, recipient, AWhat: "AMAIL"));
		}

		return true;
	}

	/// <summary>
	/// <c>call_attrib(player, "MAILSIGNATURE", buff, player, ...)</c> (<c>extmail.c:1644</c>): the sender's
	/// signature, inherited and evaluated with the sender as enactor, appended to the message as it stands -
	/// with no separator, so a signature that wants a line of its own starts with <c>%r</c>.
	/// </summary>
	private static ValueTask<MString> SignatureAsync(IMUSHCodeParser parser, Services services, AnySharpObject sender)
		=> parser.With(
			state => state with
			{
				Actors = state.Actors with { Executor = sender.Object().DBRef, Caller = sender.Object().DBRef, Enactor = sender.Object().DBRef }
			},
			signatureParser => AttributeHelpers.EvaluateFormatAttribute(services.Attributes, signatureParser, sender,
				sender, "MAILSIGNATURE", new(), MarkupText.Empty));

	/// <summary><c>extmail.c:1547</c> — the hard cap a MAILQUOTA cannot exceed.</summary>
	private const int QuotaCeiling = 50000;

	/// <summary>
	/// <c>mail_limit</c> (<c>extmail.c:1534</c>): the recipient's MAILQUOTA, parents included, when it is a
	/// positive integer, capped at <see cref="QuotaCeiling"/>; otherwise the configured <c>mail_limit</c>.
	/// </summary>
	public static async ValueTask<long> MailLimitAsync(IAttributeService attributes,
		IOptionsWrapper<SharpMUSHOptions> configuration, SharpPlayer target)
	{
		var configured = configuration.CurrentValue.Limit.MailLimit;
		var owner = new AnySharpObject(target);

		return await attributes.GetAttributeAsync(owner, owner, "MAILQUOTA",
				IAttributeService.AttributeMode.Read, parent: true) is SharpAttribute[] chain
			&& int.TryParse(chain.Last().Value.ToPlainText(), NumberStyles.Integer, CultureInfo.InvariantCulture,
				out var quota)
			&& quota > 0
				? Math.Min(quota, QuotaCeiling)
				: configured;
	}

	/// <summary>
	/// <c>filter_mail</c> (<c>extmail.c:3289</c>): the recipient's MAILFILTER, parents included, runs as the
	/// recipient with the sender as enactor, and a non-empty result names the folder the message is filed in.
	/// </summary>
	private static async ValueTask<(string Folder, FilterOutcome Outcome)> FolderForAsync(IMUSHCodeParser parser,
		Services services, AnySharpObject sender, SharpPlayer target, Letter letter)
	{
		if (Filtering.Value)
		{
			return (Inbox, FilterOutcome.Unfiltered);
		}

		Filtering.Value = true;
		try
		{
			var recipient = new AnySharpObject(target);
			var arguments = CallbackArguments.Of(
				("sender", MarkupText.Plain($"#{sender.Object().DBRef.Number}")),
				("subject", letter.Subject),
				("body", letter.Body),
				// filter_mail (extmail.c:3302): U urgent, F forwarded, R a reply.
				("flags", MarkupText.Plain((letter.Urgent ? "U" : string.Empty) + (letter.Forwarded ? "F" : string.Empty)
					+ (letter.Send.ReplyTo is null ? string.Empty : "R"))));

			var result = await parser.With(
				state => state with { Executor = target.Object.DBRef, Enactor = sender.Object().DBRef, Caller = target.Object.DBRef },
				filterParser => services.Attributes.EvaluateAttributeFunctionAsync(filterParser, recipient, recipient,
					"MAILFILTER", arguments, evalParent: true, ignorePermissions: true));

			var folder = result.ToPlainText().Trim();
			if (folder.Length == 0)
			{
				return (Inbox, FilterOutcome.Unfiltered);
			}

			if (!FolderNamePattern().IsMatch(folder))
			{
				return (Inbox, FilterOutcome.NoSuchFolder);
			}

			if (folder.Equals(Inbox, StringComparison.OrdinalIgnoreCase))
			{
				return (Inbox, FilterOutcome.Filed);
			}

			return (folder, FilterOutcome.Filed);
		}
		finally
		{
			Filtering.Value = false;
		}
	}
}
