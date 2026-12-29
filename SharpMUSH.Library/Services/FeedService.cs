using System.Collections.Concurrent;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Softcode;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Library.Services;

/// <inheritdoc />
public class FeedService(
	IMediator mediator,
	IAttributeService attributeService,
	IPermissionService permissionService,
	ILockService lockService,
	INotifyService notifyService,
	IChannelMessageIdSource ids,
	Lazy<ITaskScheduler> scheduler,
	IEnumerable<IFeedLineListener> listeners,
	ILogger<FeedService> logger) : IFeedService
{
	public async ValueTask<Result<SharpFeedKind>> GetKindAsync(string kind)
		=> await mediator.Send(new GetFeedKindQuery(kind), ExecutionBudget.CurrentToken) switch
		{
			SharpFeedKind found => found,
			_ => new Error<string>($"No feed kind named '{kind}'. See @feed/list.")
		};

	public async ValueTask<bool> CanRunAsync(AnySharpObject executor, SharpFeedKind kind)
		=> await executor.Can(PortalPermission.FeedAdmin)
			|| (await OwnerAsync(kind) is AnySharpObject owner && await permissionService.Controls(executor, owner));

	public async ValueTask<bool> PassesAsync(SharpFeedKind kind, SharpFeed feed, string lockName, AnySharpObject unlocker)
	{
		var (kindLock, feedLock) = (kind.Lock(lockName), feed.Lock(lockName));
		if (kindLock.Length == 0 && feedLock.Length == 0) return true;

		// A lock is evaluated as if it were on the kind's owner; with no owner left, nothing passes it.
		if (await OwnerAsync(kind) is not AnySharpObject owner) return false;
		using var arguments = LockEvaluationArguments.Enter(new Dictionary<string, MString>
		{
			["0"] = MarkupText.Plain(feed.Key),
			["1"] = MarkupText.Plain(kind.Name)
		});
		return (kindLock.Length == 0 || await lockService.Evaluate(kindLock, owner, unlocker))
			&& (feedLock.Length == 0 || await lockService.Evaluate(feedLock, owner, unlocker));
	}

	public async ValueTask<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
	{
		var purged = 0;
		foreach (var kind in await mediator.Send(new GetFeedKindsQuery(), cancellationToken))
		{
			var aging = (await mediator.Send(new GetFeedsQuery(kind.Name), cancellationToken))
				.Where(feed => feed.Messages > 0)
				.Select(feed => (feed.Key, Age: feed.Settings.Over(kind.Effective).MaxAge ?? TimeSpan.Zero))
				.Where(feed => feed.Age > TimeSpan.Zero);
			foreach (var (key, age) in aging)
			{
				purged += await mediator.Send(new PurgeFeedCommand(kind.Name, key, now - age), cancellationToken);
			}
		}

		return purged;
	}

	public ValueTask<Result<FeedDelivery>> SendAsync(IMUSHCodeParser parser, FeedSend send) => SendCoreAsync(parser, send, null);

	public ValueTask<Result<FeedDelivery>> SendExternalAsync(IMUSHCodeParser parser, ExternalFeedSend send)
	{
		if (send.Kind.Lock(FeedLocks.Send).Length != 0 || send.Feed.Lock(FeedLocks.Send).Length != 0)
			return ValueTask.FromResult<Result<FeedDelivery>>(new Error<string>("External Discord members cannot pass a configured feed send lock."));
		if (send.Identity.Provider != "discord" || !ulong.TryParse(send.Identity.Subject, out _) || string.IsNullOrWhiteSpace(send.Identity.Name)
			|| send.Identity.Name.Length > 80 || send.Identity.Name.Any(char.IsControl))
			return ValueTask.FromResult<Result<FeedDelivery>>(new Error<string>("Invalid external feed identity."));
		return SendCoreAsync(parser.FromState(parser.CurrentState with { Enactor = new DBRef(-1) }),
			new(send.Kind, send.Feed, send.Executor, send.Executor, send.Style, send.Text, [], Origin: send.Origin), send.Identity);
	}

	private async ValueTask<Result<FeedDelivery>> SendCoreAsync(IMUSHCodeParser parser, FeedSend send, ExternalFeedIdentity? external)
	{
		var ct = ExecutionBudget.CurrentToken;
		var (kind, feed, speaker, executor, style, text, to, displayName, origin) = send;
		var settings = feed.Settings.Over(kind.Effective);
		if (settings.MaxLength is > 0 and var maxLength && text.ToPlainText().Length > maxLength)
			return new Error<string>($"That is longer than {feed.Name} takes ({maxLength} characters).");
		if (await OwnerAsync(kind) is not AnySharpObject owner)
			return new Error<string>($"The owner of feed kind '{kind.Name}' is gone. See @feed/define.");

		var id = await ids.NextAsync(ct);
		var speakerObject = speaker.Object();
		var executorObject = executor.Object();
		var location = external is null ? (await speaker.Where()).Object() : null;
		var message = new SharpFeedMessage(id, kind.Name, feed.Key, DateTimeOffset.UtcNow, external is null ? speakerObject.DBRef : new DBRef(-1),
			external?.DisplayName ?? speakerObject.Name, executorObject.DBRef, executorObject.Name, location?.DBRef, location?.Name ?? "", style, text,
			external?.DisplayName ?? displayName, ExternalIdentity: external, Picture: external is null ? send.Picture : "");

		// Stored first, so feedmsg() answers for it inside ROUTE, DELIVER, FORMAT and the taps.
		var stored = settings.Logged == true;
		if (stored) await mediator.Send(new AppendFeedMessageCommand(message, settings), ct);

		var members = await mediator.Send(new GetFeedMembersQuery(kind.Name, feed.Key), ct);
		var audience = members.Where(member => !member.Gag).Select(member => member.Member).ToList();
		var recipients = await RouteAsync(parser, owner, message, audience, to);
		var delivered = await DeliverAsync(parser, owner, speaker, message, recipients);
		await TapAsync(message, delivered, origin);
		await HandOnAsync(new FeedLine(message, delivered, stored, origin, to));
		return new FeedDelivery(id, delivered, stored);
	}

	/// <summary>Every <see cref="IFeedLineListener"/>, in turn; one that throws is logged and skipped.</summary>
	private async ValueTask HandOnAsync(FeedLine line)
	{
		foreach (var listener in listeners)
		{
			try
			{
				await listener.LineSentAsync(line, ExecutionBudget.CurrentToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Feed line listener {Listener} failed on {Feed}", listener.GetType().Name, line.Message.Feed);
			}
		}
	}

	private ValueTask<AnyOptionalSharpObject> OwnerAsync(SharpFeedKind kind)
		=> mediator.Send(new GetObjectNodeQuery(kind.Owner), ExecutionBudget.CurrentToken);

	private async ValueTask<SharpAttribute[]?> TieInAsync(AnySharpObject owner, string kind, string part)
		=> await attributeService.GetAttributeAsync(owner, owner, IFeedService.TieIn(kind, part),
			IAttributeService.AttributeMode.Execute) is SharpAttribute[] chain
			? chain
			: null;

	/// <summary>The members who are not gagged, or what the kind's <c>ROUTE</c> returns in their place.</summary>
	private async ValueTask<List<AnySharpObject>> RouteAsync(IMUSHCodeParser parser, AnySharpObject owner,
		SharpFeedMessage message, IReadOnlyList<DBRef> audience, IReadOnlyList<DBRef> to)
	{
		IEnumerable<DBRef> routed = audience;
		if (await TieInAsync(owner, message.Kind, "ROUTE") is not null)
		{
			var result = await attributeService.EvaluateAttributeFunctionAsync(parser, owner, owner,
				IFeedService.TieIn(message.Kind, "ROUTE"), Arguments(
					("id", message.Id), ("key", message.Key), ("speaker", message.Speaker), ("style", message.Style),
					("text", message.Text), ("audience", Objids(audience)), ("to", Objids(to)), ("name", message.DisplayName)));
			routed = result.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries)
				.Select(word => DBRef.TryParse(word, out var dbref) ? dbref : null)
				.OfType<DBRef>();
		}

		var recipients = new List<AnySharpObject>();
		foreach (var dbref in routed.DistinctBy(dbref => dbref.Number))
		{
			if (await mediator.Send(new GetObjectNodeQuery(dbref), ExecutionBudget.CurrentToken) is AnySharpObject recipient)
				recipients.Add(recipient);
		}

		return recipients;
	}

	/// <summary>
	/// <c>DELIVER</c> runs once, in place, as the owner with the speaker as enactor. Without it, each recipient
	/// who can hear the speaker gets <c>FORMAT</c>'s line (none when it comes out empty) or the default line.
	/// </summary>
	private async ValueTask<IReadOnlyList<DBRef>> DeliverAsync(IMUSHCodeParser parser, AnySharpObject owner,
		AnySharpObject speaker, SharpFeedMessage message, List<AnySharpObject> recipients)
	{
		var ownerRef = owner.Object().DBRef;
		if (await TieInAsync(owner, message.Kind, "DELIVER") is [.., var deliver])
		{
			var arguments = Arguments(("id", message.Id), ("key", message.Key),
				("recipients", Objids(recipients.Select(r => r.Object().DBRef))), ("speaker", message.Speaker),
				("style", message.Style), ("text", message.Text), ("name", message.DisplayName));
			var registers = new ConcurrentStack<Dictionary<string, MString>>();
			registers.Push([]);
			await parser.With(state => state.ForAttributeArguments(ArgumentList.From(arguments)) with
			{
				Actors = state.Actors with { Executor = ownerRef, Enactor = message.Speaker, Caller = state.Executor },
				Registers = registers,
				CurrentEvaluation = new DBAttribute(ownerRef, deliver.LongName.ToUpperInvariant()) { Dialect = SoftcodeDialects.Of(deliver) }
			}, p => p.WithAttributeDebug(deliver, async debug => await debug.CommandListParseVisitor(deliver.Value)()));
			return recipients.Select(r => r.Object().DBRef).ToList();
		}

		var format = await TieInAsync(owner, message.Kind, "FORMAT") is not null;
		// A kind whose lines the portal files in a view of their own marks them as a channel's are marked.
		var comm = await TieInAsync(owner, message.Kind, FeedPortalTieIns.Message) is not null ? CommOutput.Channel : CommOutput.None;
		var type = message.Style switch
		{
			FeedStyles.Pose => INotifyService.NotificationType.Pose,
			FeedStyles.SemiPose => INotifyService.NotificationType.SemiPose,
			FeedStyles.Emit => INotifyService.NotificationType.Emit,
			FeedStyles.Announce => INotifyService.NotificationType.Announce,
			_ => INotifyService.NotificationType.Say
		};
		var defaultLine = format ? null : DefaultLine(message);
		var delivered = new List<DBRef>();
		foreach (var recipient in recipients)
		{
			if (message.ExternalIdentity is null)
			{
				if (!await permissionService.CanInteract(speaker, recipient, IPermissionService.InteractType.Hear)) continue;
			}
			else if (await lockService.LookupAsync(recipient, nameof(LockType.Interact), ExecutionBudget.CurrentToken) is ResolvedLock) continue;

			var line = defaultLine ?? await attributeService.EvaluateAttributeFunctionAsync(parser, owner, owner,
				IFeedService.TieIn(message.Kind, "FORMAT"), Arguments(("text", message.Text),
					("recipient", recipient.Object().DBRef), ("speaker", message.Speaker), ("style", message.Style),
					("key", message.Key), ("name", message.DisplayName), ("id", message.Id)));
			if (line.Length == 0) continue;

			// Every listener hears the speaker from where the line was sent, found once in SendAsync, and has
			// just passed the hearing check, which the listener pass would otherwise make again.
			var context = new NotificationContext(recipient.Object().DBRef, message.Location, []) { HearingChecked = true, Comm = comm };
			await notifyService.NotifyWithContextAsync(context, line, message.ExternalIdentity is null ? speaker : null, type, target: recipient);
			delivered.Add(recipient.Object().DBRef);
		}

		return delivered;
	}

	/// <summary><c>&lt;radio/101.5&gt; Ann says, "Coming in."</c>, and the same shapes as say, pose and @emit for the other styles.</summary>
	public static MString DefaultLine(SharpFeedMessage message)
	{
		var prefix = $"<{message.Feed}> ";
		var name = message.DisplayName.Length > 0 ? message.DisplayName : message.SpeakerName;
		return message.Style switch
		{
			FeedStyles.Pose => MarkupText.Concat(MarkupText.Plain($"{prefix}{name} "), message.Text),
			FeedStyles.SemiPose => MarkupText.Concat(MarkupText.Plain($"{prefix}{name}"), message.Text),
			FeedStyles.Emit or FeedStyles.Announce => MarkupText.Concat(MarkupText.Plain(prefix), message.Text),
			_ => MarkupText.Concat([MarkupText.Plain($"{prefix}{name} says, \""), message.Text, MarkupText.Plain("\"")])
		};
	}

	/// <summary>
	/// Every tap on the kind and on <c>*</c>, queued as the tap's object with the speaker as enactor, so a slow
	/// tap never holds the line up. A tap whose object or attribute is gone is skipped.
	/// </summary>
	private async ValueTask TapAsync(SharpFeedMessage message, IReadOnlyList<DBRef> recipients, string origin)
	{
		var ct = ExecutionBudget.CurrentToken;
		var taps = (await mediator.Send(new GetFeedTapsQuery(message.Kind), ct))
			.Concat(await mediator.Send(new GetFeedTapsQuery(FeedNames.Every), ct));
		foreach (var tap in taps)
		{
			if (await mediator.Send(new GetObjectNodeQuery(tap.Object), ct) is not AnySharpObject tapObject
				|| await attributeService.GetAttributeAsync(tapObject, tapObject, tap.Attribute,
					IAttributeService.AttributeMode.Execute) is not SharpAttribute[] chain)
			{
				continue;
			}

			var arguments = Arguments(("id", message.Id), ("feed", message.Feed), ("recipients", Objids(recipients)),
				("speaker", message.Speaker), ("style", message.Style), ("text", message.Text), ("name", message.DisplayName), ("origin", origin),
				("picture", message.ExternalIdentity?.Picture ?? message.Picture), ("executor", message.Executor));
			var state = ParserState.RootFor(tapObject.Object().DBRef).ForAttributeArguments(ArgumentList.From(arguments)) with
			{
				Enactor = message.Speaker,
				CurrentEvaluation = new DBAttribute(tapObject.Object().DBRef, tap.Attribute) { Dialect = SoftcodeDialects.Of(chain.Last()) }
			};
			var admission = await QueueHold.AdmitAsync(scheduler.Value, MarkupText.Plain(chain.Last().Value.ToPlainText()), state);
			if (!admission.Accepted)
				logger.LogWarning("Feed tap {Object}/{Attribute} was not queued for {Feed}: {Reason}", tap.Object,
					tap.Attribute, message.Feed, admission.Reason);
		}
	}

	private static string Objids(IEnumerable<DBRef> dbrefs) => string.Join(' ', dbrefs);

	/// <summary>
	/// A tie-in's or tap's arguments, each by position as %0-%9 and by its name as %&lt;name&gt;. A name means
	/// the same value in every tie-in, wherever its position.
	/// </summary>
	private static Dictionary<string, CallState> Arguments(params (string Name, object Value)[] values)
	{
		var arguments = new Dictionary<string, CallState>(StringComparer.OrdinalIgnoreCase);
		foreach (var (position, (name, value)) in values.Index())
		{
			var argument = value switch
			{
				MString text => new CallState(text),
				var other => new CallState(other.ToString()!)
			};
			arguments[position.ToString()] = argument;
			arguments[name] = argument;
		}

		return arguments;
	}
}
