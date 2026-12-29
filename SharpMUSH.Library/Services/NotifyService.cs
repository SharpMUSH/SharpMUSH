using Mediator;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Notifies objects and sends telnet data.
/// </summary>
public class NotifyService(
	IMessageBus publishEndpoint,
	IConnectionService connections,
	ILocalizationService localizationService,
	IRealityPolicy reality,
	IListenerRoutingService? listenerRoutingService = null,
	IMediator? mediator = null,
	IHttpOutputCapture? httpOutputCapture = null,
	IOptionsWrapper<SharpMUSHOptions>? configuration = null,
	ICommandOutputCapture? commandOutputCapture = null,
	IPipeOutputCapture? pipeOutputCapture = null,
	IPuppetRelay? puppetRelay = null,
	IHearFormatService? hearFormat = null) : INotifyService, IContextualNotifyService, IOrderedHandlePublisher
{
	public NotifyService(IMessageBus publishEndpoint, IConnectionService connections, ILocalizationService localizationService,
		IRealityPolicy reality, IListenerRoutingService? listenerRoutingService, IMediator? mediator,
		IHttpOutputCapture? httpOutputCapture, IOptionsWrapper<SharpMUSHOptions>? configuration,
		ICommandOutputCapture? commandOutputCapture, IPipeOutputCapture? pipeOutputCapture, IPuppetRelay? puppetRelay)
		: this(publishEndpoint, connections, localizationService, reality, listenerRoutingService, mediator, httpOutputCapture,
			configuration, commandOutputCapture, pipeOutputCapture, puppetRelay, null)
	{ }

	public NotifyService(IMessageBus publishEndpoint, IConnectionService connections, ILocalizationService localizationService,
		IRealityPolicy reality, IListenerRoutingService? listenerRoutingService, IMediator? mediator,
		IHttpOutputCapture? httpOutputCapture, IOptionsWrapper<SharpMUSHOptions>? configuration,
		ICommandOutputCapture? commandOutputCapture, IPipeOutputCapture? pipeOutputCapture)
		: this(publishEndpoint, connections, localizationService, reality, listenerRoutingService, mediator, httpOutputCapture,
			configuration, commandOutputCapture, pipeOutputCapture, null, null)
	{ }

	/// <summary>Connection metadata naming a socket owner that takes prompts in order with output ("1").</summary>
	public const string OrderedPromptsMetadata = ConnectionEstablishedMessage.OrderedPromptsMetadata;

	/// <summary>
	/// Connection metadata naming the GMCP package a line spoken by someone is preceded by, its body the speaker's
	/// objid as a JSON string (<c>Beip.Line.Id "#12:1761800000"</c>, for an avatar beside the line). Set with
	/// <c>@sockset &lt;descriptor&gt;=speakergmcp,&lt;package&gt;</c>; unset sends nothing.
	/// </summary>
	public const string SpeakerGmcpMetadata = "SpeakerGmcp";

	/// <summary>Every markup publication to a handle, in the order it was reserved.</summary>
	public HandlePublicationLane Lane { get; } = new();

	public NotifyService(IMessageBus publishEndpoint, IConnectionService connections, ILocalizationService localizationService,
		IRealityPolicy reality, IListenerRoutingService? listenerRoutingService, IMediator? mediator, IHttpOutputCapture? httpOutputCapture)
		: this(publishEndpoint, connections, localizationService, reality, listenerRoutingService, mediator, httpOutputCapture, null) { }

	// A notification caches only perception results, never a connection binding.
	private async ValueTask<bool> CanReceiveBound(long handle, DBRef intended, AnySharpObject? sender, Dictionary<DBRef, bool> perceptions)
	{
		if (connections.Get(handle)?.Ref is not { } current || !current.Equals(intended)) return false;
		if (!perceptions.TryGetValue(current, out var allowed))
			perceptions[current] = allowed = await CanReceive(current, sender);
		return allowed && connections.Get(handle)?.Ref is { } latest && latest.Equals(intended);
	}

	private async ValueTask<bool> CanReceiveHandle(long handle, AnySharpObject? sender)
	{
		var initial = connections.Get(handle);
		var reference = initial?.Ref;
		var session = initial?.Metadata.GetValueOrDefault("SessionId");
		if (!await CanReceive(reference, sender)) return false;
		var latest = connections.Get(handle);
		return Nullable.Equals(reference, latest?.Ref)
			&& string.Equals(session, latest?.Metadata.GetValueOrDefault("SessionId"), StringComparison.Ordinal);
	}

	private async ValueTask<bool> CanReceive(DBRef? receiver, AnySharpObject? sender)
	{
		if (sender is null) return true;
		if (receiver is null) return !await reality.IsEnabledAsync(ExecutionBudget.CurrentToken);
		return await reality.CanPerceiveAsync(receiver.Value, sender.Object().DBRef, ExecutionBudget.CurrentToken);
	}

	/// <summary>
	/// One message on its way out. The serialized form is computed once and shared by every
	/// recipient whose connection wraps nothing around it, so a message to a player with several
	/// connections, or to a whole room, is serialized once rather than once per handle.
	/// </summary>
	private sealed class Outgoing(MString text, IReadOnlyList<string>? json = null)
	{
		private string? _serialized;
		private bool? _carriesWebSocketData;
		private Outgoing? _webSocket;
		private Outgoing? _terminal;

		public MString Text => text;

		public string Serialized => _serialized ??= MarkupTextSerializer.Serialize(text);

		/// <summary>The <c>wsjson()</c> objects a WebSocket connection is sent with this text, in order.</summary>
		public IReadOnlyList<string> Json => json ?? [];

		/// <summary>The split took every character there was: the message was only data for some other reader.</summary>
		public bool Emptied { get; private init; }

		/// <summary>
		/// The message as one kind of connection reads it (<see cref="WebSocketData"/>): a WebSocket connection gets
		/// the JSON <c>wsjson()</c> wrote and none of its <c>&lt;default&gt;</c>, every other one the reverse. Text
		/// carrying neither layer is the same for both, and is returned as it is.
		/// </summary>
		public Outgoing For(bool webSocket)
		{
			if (json is not null || !(_carriesWebSocketData ??= WebSocketData.Has(text))) return this;
			return webSocket
				? _webSocket ??= Split(WebSocketData.ForWebSocket(text))
				: _terminal ??= Split((WebSocketData.ForTerminal(text), []));
		}

		private static Outgoing Split((MString Text, IReadOnlyList<string> Json) reading)
			=> new(reading.Text, reading.Json) { Emptied = reading.Text.Length == 0 };
	}

	private Outgoing ForConnection(long handle, Outgoing outgoing)
		=> outgoing.For(IsWebSocket(connections.Get(handle)));

	private static bool IsWebSocket(IConnectionService.ConnectionData? connection)
		=> connection?.Metadata.GetValueOrDefault(nameof(IConnectionService.ConnectionData.ConnectionType)) == "websocket";

	/// <summary>
	/// Sends each <c>wsjson()</c> object in <paramref name="outgoing"/> to <paramref name="handle"/> on the path
	/// <c>oob()</c> uses, as a frame of its own JSON type (<see cref="WebSocketOobEnvelope.BuildJson"/>), after the line
	/// it came in.
	/// </summary>
	private async ValueTask PublishJson(long handle, Outgoing outgoing, string? sessionId)
	{
		foreach (var json in outgoing.Json)
			await Publish(handle, new WebSocketOutputMessage(handle, WebSocketOobEnvelope.BuildJson(json)), sessionId);
	}

	private static Outgoing Prepare(SharpMessage what)
		=> new(what switch
		{
			MString markup => markup,
			string str => MarkupText.Plain(str)
		});

	private async ValueTask<Outgoing> PrepareRecipient(Outgoing outgoing, DBRef? recipient, AnySharpObject? sender, INotifyService.NotificationType type)
	{
		if (outgoing.Text.Length == 0 || sender is null || recipient is null || mediator is null
			|| type is INotifyService.NotificationType.Announce or INotifyService.NotificationType.NSAnnounce
				or INotifyService.NotificationType.NSEmit or INotifyService.NotificationType.NSPrivateEmit) return outgoing;
		if (await mediator.Send(new GetObjectNodeQuery(recipient.Value), ExecutionBudget.CurrentToken) is not AnySharpObject obj) return outgoing;
		var header = await NameFormatter.HeaderAsync(obj, sender, type, configuration?.CurrentValue.Command.FullInvisibility ?? false);
		return header.Length == 0 ? outgoing : new Outgoing(MString.Concat(header, outgoing.Text));
	}

	private async ValueTask PublishToHandle(long handle, Outgoing raw, AnySharpObject? sender, INotifyService.NotificationType type, bool prompt,
		Dictionary<DBRef, Outgoing>? prepared = null)
	{
		var initial = connections.Get(handle);
		var reference = initial?.Ref;
		var session = initial?.Metadata.GetValueOrDefault("SessionId");
		Outgoing outgoing;
		if (reference is { } recipient && prepared is not null)
		{
			if (!prepared.TryGetValue(recipient, out var cached))
				prepared[recipient] = cached = await PrepareRecipient(raw, recipient, sender, type);
			outgoing = cached;
		}
		else outgoing = await PrepareRecipient(raw, reference, sender, type);
		if (!await CanReceiveHandle(handle, sender)) return;
		if (reference is { } reader && !await MaySendAsync(reader, raw.Text)) return;
		var speaker = prompt ? null : await SpeakerAsync(sender, type, CommOutput.None);
		var current = connections.Get(handle);
		if (!Nullable.Equals(reference, current?.Ref)
			|| !string.Equals(session, current?.Metadata.GetValueOrDefault("SessionId"), StringComparison.Ordinal)) return;
		if (prompt) await PublishMarkupPrompt(handle, outgoing, session);
		else await PublishMarkup(handle, outgoing, session, speaker: speaker);
	}

	private static bool IsEmpty(SharpMessage what)
		=> what switch
		{
			MString markup => markup.Length == 0,
			string str => str.Length == 0
		};

	/// <summary>
	/// Publishes output to a single connection as serialized markup. The ConnectionServer owns the
	/// wire format (ANSI/Pueblo/MXP for terminals, a markup envelope for portal/WebSocket clients),
	/// so the markup is kept as an <see cref="MString"/> here and only serialized for transport.
	/// </summary>
	private async ValueTask PublishMarkup(long handle, Outgoing outgoing, string? sessionId = null, CommOutput comm = CommOutput.None,
		DBRef? speaker = null)
	{
		outgoing = ForConnection(handle, outgoing);
		if (!outgoing.Emptied)
		{
			var package = speaker is null ? null : connections.Get(handle)?.Metadata.GetValueOrDefault(SpeakerGmcpMetadata);
			// The speaker's frame belongs to the line it was said in, so an OUTPUTPREFIX goes out on its own before it.
			// In one batch, the line takes its place behind the prefix without waiting for it.
			await using var batch = OutputBatch.Begin();
			if (package is not null && OutputPrefix(handle) is { } prefix)
				await Publish(handle, new MarkupOutputMessage(handle, MarkupTextSerializer.Serialize(MarkupText.Plain(prefix)))
				{
					SessionId = sessionId,
					Comm = comm
				}, sessionId);
			var wrapped = ApplyOutputPrefixSuffix(handle, outgoing.Text, withPrefix: package is null);
			var serialized = ReferenceEquals(wrapped, outgoing.Text)
				? outgoing.Serialized
				: MarkupTextSerializer.Serialize(wrapped);
			await Publish(handle, new MarkupOutputMessage(handle, serialized)
			{
				SessionId = sessionId,
				Comm = comm,
				LineGmcpPackage = package,
				LineGmcpJson = package is null ? null : $"\"{speaker}\""
			}, sessionId);
		}
		await PublishJson(handle, outgoing, sessionId);
	}

	/// <summary>
	/// Publishes prompt output to a single connection as serialized markup. Prompts are not wrapped
	/// with OUTPUTPREFIX/OUTPUTSUFFIX and carry no trailing newline. A socket owner that orders
	/// prompts gets them on the output subject; any other keeps the separate, unordered prompt subject.
	/// </summary>
	private async ValueTask PublishMarkupPrompt(long handle, Outgoing outgoing, string? sessionId = null, string? inputSession = null)
	{
		outgoing = ForConnection(handle, outgoing);
		if (!outgoing.Emptied)
			await (connections.Get(handle)?.Metadata.GetValueOrDefault(OrderedPromptsMetadata) == "1"
				? Publish(handle, new MarkupOutputMessage(handle, outgoing.Serialized) { SessionId = sessionId, Prompt = true, InputSession = inputSession }, sessionId)
				: Publish(handle, new MarkupPromptMessage(handle, outgoing.Serialized) { SessionId = sessionId }, sessionId));
		await PublishJson(handle, outgoing, sessionId);
	}

	/// <summary>
	/// Publishes in the order of the incarnation the message is for: its own <paramref name="sessionId"/>,
	/// or the connection's current one when it names none, so prompts and plain output share an order.
	/// </summary>
	private ValueTask Publish<T>(long handle, T message, string? sessionId) where T : IHandleMessage
		=> OutputBatch.Defer(Lane.PublishAsync(handle, sessionId ?? connections.Get(handle)?.Metadata.GetValueOrDefault("SessionId"),
			token => message switch
			{
				MarkupOutputMessage line => publishEndpoint.PublishLineAsync(line, token, TooLargeNotice(handle)),
				MarkupPromptMessage prompt => publishEndpoint.PublishLineAsync(prompt, token, TooLargeNotice(handle)),
				_ => publishEndpoint.HandlePublish(message, token)
			}, ExecutionBudget.CurrentToken));

	/// <summary>What a reader is told in place of a line too large to send, in their connection's language.</summary>
	private string TooLargeNotice(long handle)
		=> localizationService.Get(nameof(ErrorMessages.Notifications.OutputTooLarge), connections.Get(handle)?.Metadata.GetValueOrDefault("Locale"));

	/// <summary>
	/// Wraps markup with OUTPUTPREFIX / OUTPUTSUFFIX if set on the connection, keeping everything as
	/// an <see cref="MString"/>. Mirrors PennMUSH's per-command output wrapping (src/bsd.c): the
	/// prefix is emitted as a separate line before the output and the suffix as a separate line
	/// after. Line-ending normalization is the ConnectionServer's responsibility at render time.
	/// Returns <paramref name="text"/> itself when the connection wraps nothing.
	/// </summary>
	private MString ApplyOutputPrefixSuffix(long handle, MString text, bool withPrefix = true)
	{
		var conn = connections.Get(handle);
		if (conn is null)
		{
			return text;
		}

		var prefix = withPrefix ? OutputPrefix(handle) : null;
		var hasPrefix = prefix is not null;
		var hasSuffix = conn.Metadata.TryGetValue("OutputSuffix", out var suffix) && !string.IsNullOrEmpty(suffix);

		if (!hasPrefix && !hasSuffix)
		{
			return text;
		}

		var parts = new List<MString>(5);
		if (hasPrefix)
		{
			parts.Add(MarkupText.Plain(prefix!));
			parts.Add(MarkupText.Plain("\n"));
		}
		parts.Add(text);
		if (hasSuffix)
		{
			parts.Add(MarkupText.Plain("\n"));
			parts.Add(MarkupText.Plain(suffix!));
		}
		return MarkupText.Concat(parts);
	}

	/// <summary>The connection's OUTPUTPREFIX, or null when it has none.</summary>
	private string? OutputPrefix(long handle)
		=> connections.Get(handle)?.Metadata.TryGetValue("OutputPrefix", out var prefix) == true && !string.IsNullOrEmpty(prefix)
			? prefix
			: null;

	private async ValueTask<bool> PrepareObjectNotification(DBRef who, SharpMessage what, AnySharpObject? sender,
		INotifyService.NotificationType type, bool prompt, NotificationContext? context = null)
	{
		if (context?.Exclusions.Contains(who) == true) return false;
		if (!await CanReceive(who, sender)) return false;
		if (!prompt && IsEmpty(what) && (context is null
			|| context.Relay == NotificationRelay.Initial && context.Prefix.Length == 0))
		{
			return false;
		}

		// A piped command's output (`look ;| say %|`) goes to the next command, not to anyone's screen.
		// An @pipe/tee copy is taken and still delivered.
		if (!prompt && pipeOutputCapture?.Captures(who.Number) == true
			&& pipeOutputCapture.TryCapture(who.Number, context is not null ? MString.Concat(context.Prefix, AsMarkup(what)) : AsMarkup(what)))
		{
			return false;
		}

		// The text is built only when a capture frame is for this recipient; Offer and TryCapture do
		// nothing for anyone else.
		if (!prompt && (!IsEmpty(what) || context?.Prefix.Length > 0)
			&& (httpOutputCapture?.Captures(who.Number) == true || commandOutputCapture?.Captures(who.Number) == true))
		{
			var text = context is not null ? MString.Concat(context.Prefix, AsMarkup(what)).ToPlainText() : what switch
			{
				MString markupString => markupString.ToPlainText(),
				string str => str
			};

			// A portal command's answer is a copy: the character still hears it everywhere it is connected.
			// A page or channel line is not part of it: the portal files those in its comm feed, so the answer
			// to a page it sends is what else the page told the pager, such as why it reached nobody.
			if (context?.Comm is null or CommOutput.None) commandOutputCapture?.Offer(who.Number, text);

			// Inbound HTTP: while the http_handler's <METHOD> attribute runs, everything emitted to
			// the handler becomes the HTTP response body instead of going to a (nonexistent)
			// connection — PennMUSH's CONN_HTTP_BUFFER hijack (src/notify.c queue_newwrite).
			if (httpOutputCapture?.TryCapture(who.Number, text) == true) return false;
		}

		if (listenerRoutingService != null && mediator != null && sender != null)
		{
			try
			{
				var location = context?.Location ?? (sender switch
				{
					SharpPlayer player => (await player.Location.WithCancellation(ExecutionBudget.CurrentToken)).Object().DBRef,
					SharpRoom room => room.Object.DBRef,
					SharpExit exit => (await exit.Location.WithCancellation(ExecutionBudget.CurrentToken)).Object().DBRef,
					SharpThing thing => (await thing.Location.WithCancellation(ExecutionBudget.CurrentToken)).Object().DBRef
				});

				var notificationContext = context is not null ? context with { Location = location } : new NotificationContext(
					Target: who,
					Location: location,
					ExcludedObjects: []
				);

				await listenerRoutingService.ProcessNotificationAsync(notificationContext, what, sender, type);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// A listener that fails must not stop the message reaching the people it was sent to,
				// which is why this is swallowed at all. A cancellation is not that: it means the caller
				// is gone, and reading it as "routing failed, carry on delivering" hides a shutdown or an
				// abandoned request behind a message nobody is waiting for.
			}
		}

		if (puppetRelay is not null)
		{
			try
			{
				await puppetRelay.RelayAsync(context ?? new NotificationContext(who, null, []), what, sender, type, Lane);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// As for a listener: a relay that fails must not stop the message reaching its addressee.
			}
		}

		return true;
	}

	public async ValueTask Notify(DBRef who, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> await DeliverObjectAsync(who, AsMarkup(what), sender, type, false);

	private static MString AsMarkup(SharpMessage message) => message switch
	{
		MString markup => markup,
		string text => MString.Plain(text)
	};

	public ValueTask NotifyContextAsync(NotificationContext context, MString body, AnySharpObject? speaker,
		INotifyService.NotificationType type, bool prompt = false)
		=> DeliverObjectAsync(context.Target, body, speaker, type, prompt, context);

	private async ValueTask DeliverObjectAsync(DBRef who, MString body, AnySharpObject? sender,
		INotifyService.NotificationType type, bool prompt, NotificationContext? context = null)
	{
		// Before listeners and puppets hear it: what a throttled player may not send reaches nobody through them either.
		if (!await MaySendAsync(who, body)) return;
		if (!await PrepareObjectNotification(who, body, sender, type, prompt, context)) return;
		var delivered = context is null ? body : MString.Concat(context.Prefix, body);
		// Empty relays can reach nested listeners without producing framing or an empty transport message.
		if (!prompt && delivered.Length == 0) return;
		// Listener routing has already run above. With no connection to deliver to, the NOSPOOF/PARANOID
		// header would be built for nobody, so the recipient's connections are looked up first.
		await using var bound = ConnectionsOf(who).GetAsyncEnumerator(ExecutionBudget.CurrentToken);
		if (!await bound.MoveNextAsync()) return;
		var comm = context?.Comm ?? CommOutput.None;
		var speaker = prompt ? null : await SpeakerAsync(sender, type, comm);
		// Channels and pages have formats of their own, already applied.
		if (hearFormat is not null && !prompt && sender is not null && comm == CommOutput.None)
		{
			switch (await hearFormat.FormatAsync(who, delivered, speaker, type))
			{
				case Suppressed: return;
				case MString formatted: delivered = formatted; break;
			}
		}
		var outgoing = await PrepareRecipient(Prepare(delivered), who, sender, type);
		var perceptions = new Dictionary<DBRef, bool> { [who] = true };
		await using var batch = OutputBatch.Begin();
		do
		{
			var conn = bound.Current;
			if (!await CanReceiveBound(conn.Handle, who, sender, perceptions)) continue;
			if (prompt) await PublishMarkupPrompt(conn.Handle, outgoing);
			else await PublishMarkup(conn.Handle, outgoing, comm: comm, speaker: speaker);
		}
		while (await bound.MoveNextAsync());
	}

	/// <summary>
	/// Whether the player whose line set this off may still send <paramref name="text"/> to <paramref name="who"/>
	/// (<see cref="PlayerThrottle.TrySend"/>). Only a connected recipient counts: nobody reads the rest.
	/// </summary>
	private async ValueTask<bool> MaySendAsync(DBRef who, MString text)
		=> OutputCeiling.Current?.Throttle is not { Limits.OutputRate.Value: > 0 } throttle
			|| who == throttle.Player
			|| !await ConnectionsOf(who).AnyAsync(ExecutionBudget.CurrentToken)
			|| throttle.TrySend(who, text.Text);

	/// <summary>
	/// Who spoke a line, for <see cref="SpeakerGmcpMetadata"/>: the sender of something said, posed or emitted, or of a
	/// channel line or page. A command's own answers, announcements and private emits have no speaker, and neither has a
	/// line whose text hides its sender: a no-spoof line, or one from a dark speaker under <c>full_invis</c>.
	/// </summary>
	private async ValueTask<DBRef?> SpeakerAsync(AnySharpObject? sender, INotifyService.NotificationType type, CommOutput comm)
	{
		if (sender is null
			|| type is INotifyService.NotificationType.NSSay or INotifyService.NotificationType.NSPose
				or INotifyService.NotificationType.NSSemiPose or INotifyService.NotificationType.NSEmit
				or INotifyService.NotificationType.NSAnnounce or INotifyService.NotificationType.NSPrivateEmit
			|| comm == CommOutput.None && type is not (INotifyService.NotificationType.Say or INotifyService.NotificationType.Pose
				or INotifyService.NotificationType.SemiPose or INotifyService.NotificationType.Emit))
			return null;
		if (configuration?.CurrentValue.Command.FullInvisibility == true && await sender.IsDarkLegal(ExecutionBudget.CurrentToken))
			return null;
		return sender.Object().DBRef;
	}

	/// <summary>
	/// <paramref name="who"/>'s connections, less any a login in progress keeps its output from (<see cref="LoginOutput"/>).
	/// While a <c>dbg</c> trace runs, its watcher's output goes only to the connection that started it.
	/// </summary>
	private IAsyncEnumerable<IConnectionService.ConnectionData> ConnectionsOf(DBRef who)
	{
		var traced = DebugTrace.Current is { Active: true, Handle: { } handle } trace
			&& trace.Watcher.Object().DBRef.Number == who.Number
				? handle
				: (long?)null;
		return connections.Get(who).Where(conn => !LoginOutput.Skips(who, conn.Handle)
			&& (traced is null || conn.Handle == traced));
	}

	public ValueTask Notify(AnySharpObject who, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> Notify(who.Object().DBRef, what, sender, type);

	public async ValueTask Notify(long handle, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
	{
		if (IsEmpty(what))
		{
			return;
		}

		await PublishToHandle(handle, Prepare(what), sender, type, prompt: false);
	}

	public async ValueTask Notify(long[] handles, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
	{
		if (IsEmpty(what))
		{
			return;
		}

		var raw = Prepare(what);
		var prepared = new Dictionary<DBRef, Outgoing>();
		await using var batch = OutputBatch.Begin();
		foreach (var handle in handles)
		{
			await PublishToHandle(handle, raw, sender, type, prompt: false, prepared);
		}
	}

	public async ValueTask Prompt(DBRef who, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> await DeliverObjectAsync(who, AsMarkup(what), sender, type, true);

	public ValueTask Prompt(AnySharpObject who, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> Prompt(who.Object().DBRef, what, sender, type);

	public ValueTask NotifyToSession(long handle, string sessionId, SharpMessage what)
		=> connections.Get(handle) is { } binding ? NotifyToBinding(binding, sessionId, what) : ValueTask.CompletedTask;

	public ValueTask NotifyToBinding(IConnectionService.ConnectionData binding, string sessionId, SharpMessage what)
	{
		var outgoing = Prepare(what);
		return OutputBatch.Defer(Lane.PublishAsync(binding.Handle, sessionId, async token =>
		{
			// Wait for earlier output first, then fence the actual publication against logout/rebind.
			// A binding transition either retires this identity first or waits until this send completes.
			await binding.Binding.PublicationGate.WaitAsync(token);
			try
			{
				if (connections.Get(binding.Handle) is not { } current
					|| !ReferenceEquals(current.Binding, binding.Binding)
					|| current.Ref != binding.Ref || current.State != binding.State
					|| (current.Metadata.GetValueOrDefault("SessionId") ?? "") != sessionId) return;
				var reading = outgoing.For(IsWebSocket(current));
				if (!reading.Emptied)
				{
					var wrapped = ApplyOutputPrefixSuffix(binding.Handle, reading.Text);
					var serialized = ReferenceEquals(wrapped, reading.Text) ? reading.Serialized : MarkupTextSerializer.Serialize(wrapped);
					await publishEndpoint.PublishLineAsync(new MarkupOutputMessage(binding.Handle, serialized) { SessionId = sessionId }, token,
						TooLargeNotice(binding.Handle));
				}
				foreach (var json in reading.Json)
					await publishEndpoint.HandlePublish(new WebSocketOutputMessage(binding.Handle, WebSocketOobEnvelope.BuildJson(json)), token);
			}
			finally { binding.Binding.PublicationGate.Release(); }
		}, ExecutionBudget.CurrentToken));
	}

	public ValueTask PromptToSession(long handle, string sessionId, SharpMessage what, Guid? inputSession = null)
		=> PublishMarkupPrompt(handle, Prepare(what), sessionId, inputSession?.ToString("N"));

	/// <summary>
	/// Carried on the output subject, in order with the session's prompts, and only to a socket owner that
	/// orders prompts: one that does not would have no prompt of its own to take down.
	/// </summary>
	public ValueTask ClearPromptToSession(long handle, string sessionId, Guid? inputSession)
		=> connections.Get(handle)?.Metadata.GetValueOrDefault(OrderedPromptsMetadata) == "1"
			? Publish(handle, new MarkupOutputMessage(handle, string.Empty)
			{
				SessionId = sessionId, ClearPrompt = true, InputSession = inputSession?.ToString("N")
			}, sessionId)
			: ValueTask.CompletedTask;

	public async ValueTask Prompt(long handle, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
	{
		await PublishToHandle(handle, Prepare(what), sender, type, prompt: true);
	}


	public async ValueTask Prompt(long[] handles, SharpMessage what, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
	{
		var raw = Prepare(what);
		var prepared = new Dictionary<DBRef, Outgoing>();
		await using var batch = OutputBatch.Begin();
		foreach (var handle in handles)
		{
			await PublishToHandle(handle, raw, sender, type, prompt: true, prepared);
		}
	}

	public async ValueTask NotifyExcept(DBRef who, SharpMessage what, DBRef[] except, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
	{
		if (IsEmpty(what))
		{
			return;
		}

		if (!await CanReceive(who, sender) || !await MaySendAsync(who, AsMarkup(what))) return;
		var excludeHandles = await except.ToAsyncEnumerable()
			.SelectMany(dbRef => connections.Get(dbRef))
			.Select(conn => conn.Handle)
			.ToHashSetAsync();

		var outgoing = await PrepareRecipient(Prepare(what), who, sender, type);
		var perceptions = new Dictionary<DBRef, bool> { [who] = true };
		var speaker = await SpeakerAsync(sender, type, CommOutput.None);
		await using var batch = OutputBatch.Begin();
		await foreach (var conn in ConnectionsOf(who))
		{
			if (!excludeHandles.Contains(conn.Handle) && await CanReceiveBound(conn.Handle, who, sender, perceptions))
				await PublishMarkup(conn.Handle, outgoing, speaker: speaker);
		}
	}

	public ValueTask NotifyExcept(AnySharpObject who, SharpMessage what, DBRef[] except, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> NotifyExcept(who.Object().DBRef, what, except, sender, type);

	public ValueTask NotifyExcept(AnySharpObject who, SharpMessage what, AnySharpObject[] except, AnySharpObject? sender, INotifyService.NotificationType type = INotifyService.NotificationType.Announce)
		=> NotifyExcept(who.Object().DBRef, what, Array.ConvertAll(except, x => x.Object().DBRef), sender, type);

	/// <summary>
	/// Unified error handling: optionally notify user, then return error.
	/// The notify message and error return are SEPARATE and can be different strings.
	/// Callers choose which error and notification to use via ErrorMessages constants.
	/// </summary>
	/// <param name="target">Object to notify (DBRef)</param>
	/// <param name="errorReturn">Error string for return value (e.g., "#-1 PERMISSION DENIED")</param>
	/// <param name="notifyMessage">Message to show user (e.g., "You don't have permission to do that.")</param>
	/// <param name="shouldNotify">Whether to send notification to user (required parameter)</param>
	/// <returns>CallState with error return string</returns>
	public async ValueTask<CallState> NotifyAndReturn(
		DBRef target,
		string errorReturn,
		string notifyMessage,
		bool shouldNotify)
	{
		if (shouldNotify)
		{
			await Notify(target, notifyMessage, sender: null);
		}

		return new CallState(errorReturn);
	}

	/// <summary>
	/// HTTP output capture for localized notifications: these resolve per-connection (locale),
	/// so without this check a localized message to a connectionless http_handler would silently
	/// vanish instead of joining the response body (e.g. @include's "No such attribute: …").
	/// Captured text uses the neutral locale. A portal command's copy (<see cref="ICommandOutputCapture"/>)
	/// is taken here too, and never stops delivery. A piped command's output (<see cref="IPipeOutputCapture"/>)
	/// is taken first, and is delivered to no one.
	/// </summary>
	private bool TryCaptureLocalized(DBRef who, string key, object[] args)
	{
		if (httpOutputCapture is null && commandOutputCapture is null && pipeOutputCapture is null) return false;
		var neutral = localizationService.Format(key, null, args);
		if (pipeOutputCapture?.TryCapture(who.Number, MString.Plain(neutral)) == true) return true;
		commandOutputCapture?.Offer(who.Number, neutral);
		return httpOutputCapture?.TryCapture(who.Number, neutral) == true;
	}

	public async ValueTask NotifyLocalizedToSession(long handle, string sessionId, string key, params object[] args)
	{
		var connection = connections.Get(handle);
		if (connection is null || (connection.Metadata.GetValueOrDefault("SessionId") ?? "") != sessionId) return;
		var locale = connection.Metadata.GetValueOrDefault("Locale");
		var message = localizationService.Format(key, locale, args);
		await PublishMarkup(handle, Prepare(message), sessionId);
	}

	public async ValueTask NotifyLocalized(DBRef who, string key, AnySharpObject? sender, params object[] args)
	{
		if (!await CanReceive(who, sender)) return;
		if (TryCaptureLocalized(who, key, args))
		{
			return;
		}

		var perceptions = new Dictionary<DBRef, bool> { [who] = true };
		await foreach (var conn in ConnectionsOf(who))
		{
			if (!await CanReceiveBound(conn.Handle, who, sender, perceptions)) continue;
			conn.Metadata.TryGetValue("Locale", out var locale);
			var message = localizationService.Format(key, locale, args);
			if (message.Length > 0) await PublishMarkup(conn.Handle, Prepare(message));
		}
	}

	public async ValueTask NotifyLocalized(long handle, string key, AnySharpObject? sender, params object[] args)
	{
		var conn = connections.Get(handle);
		var locale = conn is not null && conn.Metadata.TryGetValue("Locale", out var l) ? l : null;
		var message = localizationService.Format(key, locale, args);
		await Notify(handle, message, sender: sender);
	}

	public async ValueTask NotifyLocalizedMarkup(DBRef who, string key, AnySharpObject? sender, params MString[] args)
	{
		if (!await CanReceive(who, sender)) return;
		if (pipeOutputCapture?.Captures(who.Number) == true
			&& pipeOutputCapture.TryCapture(who.Number, MarkupTemplateFormatter.Format(localizationService.Get(key, null), args)))
		{
			return;
		}

		if (httpOutputCapture is not null || commandOutputCapture is not null)
		{
			var neutral = MarkupTemplateFormatter.Format(localizationService.Get(key, null), args).ToPlainText();
			commandOutputCapture?.Offer(who.Number, neutral);
			if (httpOutputCapture?.TryCapture(who.Number, neutral) == true)
			{
				return;
			}
		}

		var perceptions = new Dictionary<DBRef, bool> { [who] = true };
		await foreach (var conn in ConnectionsOf(who))
		{
			if (!await CanReceiveBound(conn.Handle, who, sender, perceptions)) continue;
			conn.Metadata.TryGetValue("Locale", out var locale);
			var template = localizationService.Get(key, locale);
			var message = MarkupTemplateFormatter.Format(template, args);
			if (message.Length > 0) await PublishMarkup(conn.Handle, Prepare(message));
		}
	}

	public async ValueTask NotifyLocalizedMarkup(long handle, string key, AnySharpObject? sender, params MString[] args)
	{
		var conn = connections.Get(handle);
		var locale = conn is not null && conn.Metadata.TryGetValue("Locale", out var l) ? l : null;
		var template = localizationService.Get(key, locale);
		var message = MarkupTemplateFormatter.Format(template, args);
		await Notify(handle, message, sender);
	}
}
