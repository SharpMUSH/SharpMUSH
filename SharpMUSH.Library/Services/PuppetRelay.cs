using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using static SharpMUSH.Library.Services.Interfaces.INotifyService;

namespace SharpMUSH.Library.Services;

/// <summary>
/// PennMUSH's puppet branch of <c>notify_internal</c> (<c>notify.c:1405-1440</c>): a thing set PUPPET relays
/// what it is told to its owner, prefixed with its name, unless the two share a room and the message is
/// neither private nor one that must reach a puppet (<c>NA_MUST_PUPPET</c>) and the puppet is not VERBOSE.
/// </summary>
public class PuppetRelay(
	IMediator mediator,
	IPermissionService permissionService,
	IConnectionService connectionService,
	IMessageBus publishEndpoint,
	IRealityPolicy reality,
	IOptionsWrapper<SharpMUSHOptions>? configuration,
	ILocalizationService? localizationService) : IPuppetRelay
{
	public PuppetRelay(IMediator mediator, IPermissionService permissionService, IConnectionService connectionService,
		IMessageBus publishEndpoint, IRealityPolicy reality, IOptionsWrapper<SharpMUSHOptions>? configuration = null)
		: this(mediator, permissionService, connectionService, publishEndpoint, reality, configuration, null) { }

	public async ValueTask RelayAsync(NotificationContext context, SharpMessage message, AnySharpObject? sender,
		NotificationType type, HandlePublicationLane lane)
	{
		// PUPPET_FLAGS adds NA_NORELAY to the relay, so a relayed or forwarded copy goes no further unless it
		// was marked NA_PUPPET_OK (notify.c:1408).
		if (context.Relay == NotificationRelay.NoRelay && !context.PuppetOk && !IsPrivate(type))
			return;

		if (context.Exclusions.Contains(context.Target))
			return;

		// Players are never puppets, and a connected one is the commonest addressee by far.
		if (await connectionService.Get(context.Target).AnyAsync(ExecutionBudget.CurrentToken))
			return;

		if (await mediator.Send(new GetObjectNodeQuery(context.Target), ExecutionBudget.CurrentToken) is not AnySharpObject puppet
				|| puppet.IsPlayer)
			return;
		var flags = await puppet.ReadFlagsAsync();
		var trace = await TraceShowingAsync(puppet);
		if (!flags.Has("PUPPET") && trace is null)
			return;

		// Speech reaches an object only past its interact locks (NA_INTER_HEAR); what the server tells it
		// (notify()) carries no such check.
		if (sender is not null && !IsAnnouncement(type) && !context.HearingChecked
				&& !await permissionService.CanInteract(sender, puppet, IPermissionService.InteractType.Hear))
			return;

		var heard = MString.Concat(context.Prefix, message switch
		{
			MString markupString => markupString,
			string str => MarkupText.Plain(str)
		});
		var owner = await puppet.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
		if (flags.Has("PUPPET"))
			await PublishAsync(puppet, flags, heard, sender ?? puppet, type, context.MustPuppet, lane);
		// A PUPPET the watcher owns has just relayed it to them.
		if (trace is not null && !(flags.Has("PUPPET") && owner is not null && trace.IsWatcher(owner)))
			await PublishTracedAsync(trace, puppet, heard, lane);
	}

	/// <summary>The <c>dbg/puppet</c> trace that shows what <paramref name="obj"/> is told, or null.</summary>
	private async ValueTask<DebugTrace?> TraceShowingAsync(AnySharpObject obj)
		=> DebugTrace.Current is { Puppet: true, Active: true } trace && !trace.IsWatcher(obj)
			&& await trace.ShowsAsync(permissionService, obj)
				? trace
				: null;

	/// <summary>
	/// <c>dbg/puppet</c>: what an object the watcher controls is told while the traced work runs goes to the watcher, as
	/// "Name> " and the line, on the connection that started the trace, as a puppet's relay goes to its owner.
	/// </summary>
	private async ValueTask PublishTracedAsync(DebugTrace trace, AnySharpObject obj, MString heard, HandlePublicationLane lane)
	{
		var body = WebSocketData.ForTerminal(heard);
		if (body.Length == 0) return;
		var watcher = trace.Watcher.Object().DBRef;
		var bindings = await connectionService.Get(watcher)
			.Where(connection => trace.Handle is not { } handle || connection.Handle == handle)
			.Select(connection => (connection.Handle, Session: connection.Metadata.GetValueOrDefault("SessionId")))
			.ToArrayAsync(ExecutionBudget.CurrentToken);
		var serialized = MarkupTextSerializer.Serialize(MarkupText.Concat([MarkupText.Plain($"{obj.Object().Name}> "), body]));
		foreach (var binding in bindings)
		{
			var output = new MarkupOutputMessage(binding.Handle, serialized) { SessionId = binding.Session };
			await lane.PublishAsync(binding.Handle, binding.Session, token => publishEndpoint.PublishLineAsync(output, token, TooLargeNotice(binding.Handle)),
				ExecutionBudget.CurrentToken);
		}
	}

	private async ValueTask PublishAsync(AnySharpObject puppet, ObjectFlagSet flags, MString heard,
		AnySharpObject speaker, NotificationType type, bool mustPuppet, HandlePublicationLane lane)
	{
		var owner = await puppet.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
		if (owner is null) return;
		if (!await reality.CanPerceiveAsync(owner.Object.DBRef, speaker.Object().DBRef, ExecutionBudget.CurrentToken)
			|| !await reality.CanPerceiveAsync(owner.Object.DBRef, puppet.Object().DBRef, ExecutionBudget.CurrentToken)) return;

		// Snapshot immutable binding values before the remaining awaited relay reads. Metadata is
		// mutable, so retaining ConnectionData itself would not retain its original session.
		var bindings = await connectionService.Get(owner.Object.DBRef)
			.Select(connection => (connection.Handle, connection.Ref,
				Session: connection.Metadata.GetValueOrDefault("SessionId")))
			.ToArrayAsync(ExecutionBudget.CurrentToken);
		if (bindings.Length == 0) return;

		if (!flags.Has("VERBOSE") && !IsPrivate(type) && !mustPuppet)
		{
			var puppetLocation = await LocateService.FriendlyWhereIs(puppet, ExecutionBudget.CurrentToken);
			var ownerLocation = await owner.Location.WithCancellation(ExecutionBudget.CurrentToken);

			if (puppetLocation.Object().DBRef == ownerLocation.Object().DBRef)
				return;
		}

		// Always "Name> " (notify.c:1405-1420). @prefix belongs to AUDIBLE propagation only
		// (make_prefix_str, notify.c:604-625), never to a puppet's relay.
		var prefix = $"{puppet.Object().Name}> ";

		// The relay stays an MString all the way to the ConnectionServer, which owns the wire format: on
		// a Pueblo or MXP connection the relayed text is entity-encoded and line-mode prefixed there, so
		// a '<' or '&' in what the puppet heard never reaches the client's parser raw.
		// A puppet hears what a listener hears: wsjson()'s <default>, never its JSON. A line that was only
		// JSON is nothing to relay.
		var body = WebSocketData.ForTerminal(heard);
		if (body.Length == 0 && heard.Length > 0) return;
		var header = body.Length == 0 ? MarkupText.Empty : await NameFormatter.HeaderAsync(owner, speaker, type,
			configuration?.CurrentValue.Command.FullInvisibility ?? false, puppet);
		var relayed = MarkupText.Concat([MarkupText.Plain(prefix), header, body]);

		var serialized = MarkupTextSerializer.Serialize(relayed);
		foreach (var binding in bindings)
		{
			var current = connectionService.Get(binding.Handle);
			if (current is null || current.State != IConnectionService.ConnectionState.LoggedIn
				|| !Nullable.Equals(binding.Ref, owner.Object.DBRef)
				|| !Nullable.Equals(current.Ref, binding.Ref)
				|| !string.Equals(binding.Session, current.Metadata.GetValueOrDefault("SessionId"), StringComparison.Ordinal))
				continue;
			var output = new MarkupOutputMessage(binding.Handle, serialized) { SessionId = binding.Session };
			// Relayed text takes its place among the notifier's other output to this handle.
			await lane.PublishAsync(binding.Handle, binding.Session, token => publishEndpoint.PublishLineAsync(output, token, TooLargeNotice(binding.Handle)),
				ExecutionBudget.CurrentToken);
		}
	}

	private string? TooLargeNotice(long handle) => localizationService?.TooLargeNotice(connectionService.Get(handle));

	private static bool IsAnnouncement(NotificationType type) => type is NotificationType.Announce or NotificationType.NSAnnounce;

	private static bool IsPrivate(NotificationType type) => type is NotificationType.PrivateEmit or NotificationType.NSPrivateEmit;
}
