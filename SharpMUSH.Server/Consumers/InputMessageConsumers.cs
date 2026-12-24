using SharpMUSH.Configuration.Options;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;
using System.Globalization;

namespace SharpMUSH.Server.Consumers;

/// <summary>
/// Consumes telnet input messages from NATS JetStream and processes them
/// </summary>
public class TelnetInputConsumer(ILogger<TelnetInputConsumer> logger, ITaskScheduler scheduler, IConnectionService? connectionService = null, IInputSessionService? inputSessions = null,
	IEventService? eventService = null, ConnectionThrottle? throttle = null)
	: IMessageConsumer<TelnetInputMessage>
{
	public async Task HandleAsync(TelnetInputMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] TelnetInputMessage received - Handle: {Handle}, InputLength: {InputLength}",
			message.Handle, message.Input?.Length ?? 0);

		try
		{
			if (!await ConnectionIncarnation.WaitForRegistrationAsync(connectionService, message.Handle, message.SessionId, cancellationToken)) return;
			if (throttle is not null && !await throttle.AdmitAsync(message.Handle, message.Input?.Length ?? 0, cancellationToken)) return;

			// Mudlet's editor types *s, *q and the answer after *q; they are its own, not commands.
			var connection = connectionService?.Get(message.Handle);
			var editor = MudletComposer.Read(connection, message.Input);
			if (editor is MudletComposer.Line.Saved or MudletComposer.Line.Cancelled && eventService is not null)
				await eventService.TriggerEventAsync(SharpEvents.SocketEditor, connection?.Ref,
					message.Handle.ToString(CultureInfo.InvariantCulture),
					editor == MudletComposer.Line.Saved ? "saved" : "cancelled",
					connection?.Ref is { } dbref ? $"#{dbref.Number}" : string.Empty);
			if (editor != MudletComposer.Line.Command) return;

			if (string.IsNullOrWhiteSpace(message.Input) && inputSessions is null)
			{
				logger.LogDebug("[NATS-RECV] TelnetInputMessage ignored - empty input for Handle: {Handle}", message.Handle);
				return;
			}

			await scheduler.AdmitUserCommand(
				handle: message.Handle,
				command: MarkupText.Plain(message.Input ?? ""),
				state: ParserState.Empty with { Handle = message.Handle, ConnectionSessionId = message.SessionId });
		}
		catch (Exception ex)
		{
			logger.LogCritical(ex, "Error processing telnet input from handle {Handle}", message.Handle);
		}
	}
}

/// <summary>
/// Consumes WebSocket input messages from NATS JetStream and processes them.
/// WebSocket connections publish <see cref="WebSocketInputMessage"/> rather than
/// <see cref="TelnetInputMessage"/>; both are processed identically by the MUSH engine.
/// </summary>
public class WebSocketInputConsumer(ILogger<WebSocketInputConsumer> logger, ITaskScheduler scheduler, IConnectionService? connectionService = null, IInputSessionService? inputSessions = null,
	ConnectionThrottle? throttle = null)
	: IMessageConsumer<WebSocketInputMessage>
{
	public async Task HandleAsync(WebSocketInputMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] WebSocketInputMessage received - Handle: {Handle}, InputLength: {InputLength}",
			message.Handle, message.Input?.Length ?? 0);

		try
		{
			if (!await ConnectionIncarnation.WaitForRegistrationAsync(connectionService, message.Handle, message.SessionId, cancellationToken)) return;
			if (throttle is not null && !await throttle.AdmitAsync(message.Handle, message.Input?.Length ?? 0, cancellationToken)) return;

			if (string.IsNullOrWhiteSpace(message.Input) && inputSessions is null)
			{
				logger.LogDebug("[NATS-RECV] WebSocketInputMessage ignored - empty input for Handle: {Handle}", message.Handle);
				return;
			}

			await scheduler.AdmitUserCommand(
				handle: message.Handle,
				command: MarkupText.Plain(message.Input ?? ""),
				state: ParserState.Empty with { Handle = message.Handle, ConnectionSessionId = message.SessionId });
		}
		catch (Exception ex)
		{
			logger.LogCritical(ex, "Error processing WebSocket input from handle {Handle}", message.Handle);
		}
	}
}

/// <summary>
/// Hears of a line the connection server refused for its length, and counts it as one the player sent.
/// </summary>
public class InputRefusedConsumer(ILogger<InputRefusedConsumer> logger, IConnectionService connectionService, ConnectionThrottle throttle)
	: IMessageConsumer<InputRefusedMessage>
{
	public async Task HandleAsync(InputRefusedMessage message, CancellationToken cancellationToken = default)
	{
		try
		{
			if (!await ConnectionIncarnation.WaitForRegistrationAsync(connectionService, message.Handle, message.SessionId, cancellationToken)) return;
			await throttle.RefusedAsync(message.Handle, message.Length, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogError(ex, "Error handling refused input from handle {Handle}", message.Handle);
		}
	}
}

/// <summary>
/// Consumes the GMCP packages a client sends: marks the connection as speaking GMCP, records who the
/// client says it is (<c>Core.Hello</c>), and hands every package to softcode as SOCKET`GMCP. A WebSocket
/// (portal) connection's <c>oob</c> frames arrive here too; it is not marked as speaking GMCP, since what it is
/// sent goes in the WebSocket envelope instead.
/// </summary>
public class GMCPSignalConsumer(ILogger<GMCPSignalConsumer> logger, IConnectionService connectionService, IEventService eventService)
	: IMessageConsumer<GMCPSignalMessage>
{
	/// <summary>The connection server answers these itself, and a client may send them every few seconds.</summary>
	private static readonly HashSet<string> AnsweredByConnectionServer = new(StringComparer.Ordinal) { "Core.Ping", "Core.KeepAlive" };

	public async Task HandleAsync(GMCPSignalMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] GMCPSignalMessage received - Handle: {Handle}, Package: {Package}",
			message.Handle, message.Package);

		// A client that sends GMCP speaks it, whether over telnet or the portal's WebSocket.
		var connection = connectionService.Get(message.Handle);
		connectionService.Update(message.Handle, "GMCP", "1");

		if (message.Package == "Core.Hello")
		{
			ConnectionClient.RecordGmcpHello(connectionService, message.Handle, message.Info);
		}

		if (AnsweredByConnectionServer.Contains(message.Package))
		{
			return;
		}

		var player = connection?.Ref;
		await eventService.TriggerEventAsync(SharpEvents.SocketGmcp, player,
			message.Handle.ToString(CultureInfo.InvariantCulture),
			message.Package,
			message.Info,
			player is { } dbref ? $"#{dbref.Number}" : string.Empty);
	}
}

/// <summary>
/// Consumes the name and version a client gave through MNES.
/// </summary>
public class ClientIdentityConsumer(ILogger<ClientIdentityConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<ClientIdentityMessage>
{
	public async Task HandleAsync(ClientIdentityMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] ClientIdentityMessage - Handle: {Handle}", message.Handle);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping client identity for unregistered handle {Handle}", message.Handle);
			return;
		}

		ConnectionClient.Record(connectionService, message.Handle, message.Name, message.Version);
	}
}

/// <summary>
/// Consumes the time zone a client reported (NEW-ENVIRON <c>TZ</c>, or the web portal's browser zone): recorded on the
/// connection for <c>clientzone()</c> when it names a zone, and handed to softcode as SOCKET`TIMEZONE. A zone the
/// connection already reported is not raised again.
/// </summary>
public class ClientTimeZoneConsumer(ILogger<ClientTimeZoneConsumer> logger, IConnectionService connectionService, IEventService eventService)
	: IMessageConsumer<ClientTimeZoneMessage>
{
	public async Task HandleAsync(ClientTimeZoneMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] ClientTimeZoneMessage - Handle: {Handle}", message.Handle);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping time zone for unregistered handle {Handle}", message.Handle);
			return;
		}

		if (ConnectionTimeZone.Parse(message.Zone) is not string zone)
		{
			logger.LogDebug("Ignoring time zone the server does not know from handle {Handle}", message.Handle);
			return;
		}

		var connection = connectionService.Get(message.Handle);
		if (connection is null || connection.Metadata.GetValueOrDefault(ConnectionTimeZone.Key) == zone) return;

		connectionService.Update(message.Handle, ConnectionTimeZone.Key, zone);

		var player = connection.Ref;
		await eventService.TriggerEventAsync(SharpEvents.SocketTimeZone, player,
			message.Handle.ToString(CultureInfo.InvariantCulture),
			zone,
			player is { } dbref ? $"#{dbref.Number}" : string.Empty);
	}
}

/// <summary>
/// Consumes GMCP agreement: GMCP metadata follows the negotiation, so <c>oob()</c> reaches a client
/// that agreed to GMCP before it has sent a package of its own, and stops when it withdraws.
/// </summary>
public class GMCPNegotiatedConsumer(ILogger<GMCPNegotiatedConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<GMCPNegotiatedMessage>
{
	public async Task HandleAsync(GMCPNegotiatedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] GMCPNegotiatedMessage - Handle: {Handle}, Agreed: {Agreed}",
			message.Handle, message.Agreed);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping GMCP negotiation for unregistered handle {Handle}", message.Handle);
			return;
		}

		connectionService.Update(message.Handle, "GMCP", message.Agreed ? "1" : "0");
	}
}

/// <summary>
/// Consumes the client's GMCP <c>Core.Supports</c> list: kept as <c>GMCP_SUPPORTS</c>, space-separated
/// <c>Module version</c> pairs, which <c>gmcpsupports()</c> and <c>oob(..., supported)</c> read.
/// </summary>
public class GMCPSupportsConsumer(ILogger<GMCPSupportsConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<GMCPSupportsMessage>
{
	public async Task HandleAsync(GMCPSupportsMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] GMCPSupportsMessage - Handle: {Handle}, Modules: {@Modules}",
			message.Handle, message.Modules);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping GMCP Core.Supports for unregistered handle {Handle}", message.Handle);
			return;
		}

		connectionService.Update(message.Handle, GmcpSupports.MetadataKey, GmcpSupports.Format(message.Modules));
	}
}

/// <summary>
/// Consumes MSDP update messages from NATS JetStream
/// </summary>
public class MSDPUpdateConsumer(ILogger<MSDPUpdateConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<MSDPUpdateMessage>
{
	public Task HandleAsync(MSDPUpdateMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] MSDPUpdateMessage received - Handle: {Handle}, Variables: {@Variables}",
			message.Handle, message.Variables);

		foreach (var variable in message.Variables)
		{
			connectionService.Update(message.Handle, $"MSDP_{variable.Key}", variable.Value);
		}

		HandleMSDPVariables(message.Handle, message.Variables);

		return Task.CompletedTask;
	}

	private void HandleMSDPVariables(long handle, Dictionary<string, string> variables)
	{
		foreach (var variable in variables)
		{
			switch (variable.Key)
			{
				case "CLIENT_NAME":
					logger.LogInformation("Client {Handle} name: {ClientName}", handle, variable.Value);
					ConnectionClient.Record(connectionService, handle, variable.Value, null);
					break;

				case "CLIENT_VERSION":
					logger.LogInformation("Client {Handle} version: {ClientVersion}", handle, variable.Value);
					ConnectionClient.Record(connectionService, handle, null, variable.Value);
					break;

				case "REPORTABLE_VARIABLES":
					logger.LogDebug("Client {Handle} reportable variables: {Variables}", handle, variable.Value);
					break;

				case "TERMINAL_TYPE":
					logger.LogInformation("Client {Handle} terminal type: {TerminalType}", handle, variable.Value);
					connectionService.Update(handle, "TerminalType", variable.Value);
					break;

				default:
					logger.LogDebug("MSDP variable {Key}={Value} from handle {Handle}", variable.Key, variable.Value, handle);
					break;
			}
		}
	}
}

/// <summary>
/// Consumes NAWS update messages from NATS JetStream
/// </summary>
public class NAWSUpdateConsumer(ILogger<NAWSUpdateConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<NAWSUpdateMessage>
{
	public Task HandleAsync(NAWSUpdateMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] NAWSUpdateMessage received - Handle: {Handle}, Width: {Width}, Height: {Height}",
			message.Handle, message.Width, message.Height);

		connectionService.Update(message.Handle, "HEIGHT", message.Height.ToString(CultureInfo.InvariantCulture));
		connectionService.Update(message.Handle, "WIDTH", message.Width.ToString(CultureInfo.InvariantCulture));

		return Task.CompletedTask;
	}
}

/// <summary>
/// Consumes connection established messages from NATS JetStream
/// </summary>
/// <remarks>
/// The connection's host is looked up (<see cref="IHostNameLookup"/>) beside the connection rather than ahead of
/// it, so a slow resolver holds up nobody's connect screen; a login waits for the lookup.
/// </remarks>
public class ConnectionEstablishedConsumer(
	ILogger<ConnectionEstablishedConsumer> logger,
	IConnectionService connectionService,
	IMessageBus bus,
	IConnectionStateStore? stateStore = null,
	IHostNameLookup? hostNames = null,
	IOptionsWrapper<SharpMUSHOptions>? options = null)
	: IMessageConsumer<ConnectionEstablishedMessage>
{
	public async Task HandleAsync(ConnectionEstablishedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] ConnectionEstablishedMessage received - Handle: {Handle}, IP: {IpAddress}, Hostname: {Hostname}, Type: {ConnectionType}, Timestamp: {Timestamp}",
			message.Handle, message.IpAddress, message.Hostname, message.ConnectionType, message.Timestamp);

		logger.LogInformation("Connection established: Handle {Handle}, IP {IpAddress}, Type {ConnectionType}",
			message.Handle, message.IpAddress, message.ConnectionType);

		if (!string.IsNullOrEmpty(message.SessionId) && stateStore is not null)
		{
			var persisted = await stateStore.GetConnectionAsync(message.Handle, cancellationToken);
			if (persisted?.Metadata.GetValueOrDefault("SessionId") != message.SessionId) return;
		}

		await connectionService.Register(message.Handle,
			message.IpAddress,
			message.Hostname,
			message.ConnectionType,
			async x => await bus.Publish(new TelnetOutputMessage(message.Handle, x)),
			async x => await bus.Publish(new TelnetPromptMessage(message.Handle, x)),
			() => System.Text.Encoding.UTF8,
			new System.Collections.Concurrent.ConcurrentDictionary<string, string>(new Dictionary<string, string>
			{
				{ "ConnectionStartTime", message.Timestamp.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) },
				{ "ConnectionIncarnationTime", (message.Timestamp.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks).ToString(CultureInfo.InvariantCulture) },
				{ "LastConnectionSignal", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString() },
				{ "InternetProtocolAddress", message.IpAddress },
				{ "HostName", message.Hostname },
				{ "ConnectionType", message.ConnectionType },
				{ "PresenceClass", message.PresenceClass },
				{ "SessionId", message.SessionId ?? "" },
				// PennMUSH's CONN_SSL: what ssl() answers and terminfo()'s "ssl" token. Established at
				// accept time from the transport, so it is known before the connection can ask.
				{ "SSL", message.IsSecure ? "1" : "0" },
				{ ConnectionEstablishedMessage.OrderedPromptsMetadata, message.OrderedPrompts ? "1" : "0" },
				{ ConnectionEstablishedMessage.SignInMetadata, message.SignIn ? "1" : "0" },
				{ TerminalFeatureReader.GraphicsKey, message.InitialGraphics ?? TerminalGraphics.Off }
			}.Concat(message.Pueblo
				// What PuebloNegotiatedConsumer writes, here before the connect screen is evaluated.
				? [new KeyValuePair<string, string>("PUEBLO", "1"), new KeyValuePair<string, string>("OUTPUT_FORMAT", "pueblo")]
				: [])
			// What TerminalTypeNegotiatedConsumer writes, here before the connection's first line runs.
			.Concat(TerminalTypeNegotiatedConsumer.Metadata(message.TerminalTypes ?? []))));

		if (hostNames is not null)
		{
			_ = Task.Run(() => LookUpHostAsync(hostNames, message.Handle), CancellationToken.None);
		}
	}

	/// <summary>
	/// Looks the connection's host up, then drops it when it already logged in from a site whose
	/// <c>!connect</c> rule names the host it turned out to have: the login's own sitelock check could only
	/// see the address.
	/// </summary>
	private async Task LookUpHostAsync(IHostNameLookup hostNames, long handle)
	{
		await hostNames.LookUpAsync(handle);
		if (options is null
				|| connectionService.Get(handle) is not { Ref: not null } connection
				|| connection.HostName == connection.InternetProtocolAddress
				|| !SitelockMatcher.IsBlocked(options.CurrentValue.SitelockRules.Rules, connection.InternetProtocolAddress,
					connection.HostName, SitelockMatcher.ConnectFlag))
		{
			return;
		}

		await bus.Publish(new DisconnectConnectionMessage(handle, "Access from your location is restricted."));
	}
}

/// <summary>
/// Consumes Pueblo negotiated messages: PUEBLO=1, which is what <c>pueblo()</c> and <c>terminfo()</c>
/// report, and OUTPUT_FORMAT=pueblo unless the client already negotiated MXP. A client that speaks
/// both keeps MXP, the same rule the socket server applies to the format it renders in.
/// <para>
/// The connect screen is not shown again. The start sequence ends with <c>&lt;xch_page clear=text&gt;</c>, and
/// PennMUSH shows the screen again after it (<c>src/bsd.c</c>), but MUSHclient, BeipMU and SharpMUTerm ignore the
/// clear, so a client that answered after it was shown the screen would see it twice.
/// </para>
/// </summary>
public class PuebloNegotiatedConsumer(
	ILogger<PuebloNegotiatedConsumer> logger,
	IConnectionService connectionService)
	: IMessageConsumer<PuebloNegotiatedMessage>
{
	internal static async Task<bool> WaitForConnectionRegistration(
		IConnectionService connectionService,
		long handle,
		CancellationToken cancellationToken)
	{
		for (var attempt = 0; attempt < ConnectionRetryPolicy.MaxAttempts; attempt++)
		{
			if (connectionService.Get(handle) is not null)
			{
				return true;
			}

			try
			{
				await Task.Delay(ConnectionRetryPolicy.Delay, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				return false;
			}
		}

		return connectionService.Get(handle) is not null;
	}

	public async Task HandleAsync(PuebloNegotiatedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] PuebloNegotiatedMessage - Handle: {Handle}, Client: {Client}",
			message.Handle, message.ClientResponse);

		if (!await WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping Pueblo negotiation for unregistered handle {Handle}", message.Handle);
			return;
		}

		// One atomic step, not a read and a write: the MXP consumer writes the same key, and the two run
		// concurrently, so a client answering both could otherwise have its MXP overwritten here.
		connectionService.Update(message.Handle, "OUTPUT_FORMAT",
			current => current == "mxp" ? "mxp" : "pueblo");

		connectionService.Update(message.Handle, "PUEBLO", "1");
	}
}

/// <summary>
/// Consumes MXP negotiated messages — sets OUTPUT_FORMAT to "mxp" on the connection, over any prior
/// Pueblo negotiation. PUEBLO is left alone: MXP writes a command link as &lt;SEND&gt;, not Pueblo's
/// &lt;A XCH_CMD&gt;, so an MXP client is not a Pueblo client and <c>pueblo()</c> must not say it is.
/// </summary>
public class MxpNegotiatedConsumer(ILogger<MxpNegotiatedConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<MxpNegotiatedMessage>
{
	public async Task HandleAsync(MxpNegotiatedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] MxpNegotiatedMessage - Handle: {Handle}", message.Handle);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping MXP negotiation for unregistered handle {Handle}", message.Handle);
			return;
		}

		connectionService.Update(message.Handle, "OUTPUT_FORMAT", "mxp");
	}
}

/// <summary>
/// Consumes the "this client speaks telnet" signal — PennMUSH's CONN_TELNET, reported by
/// <c>terminfo()</c> as the "telnet" token.
/// </summary>
public class TelnetNegotiatedConsumer(ILogger<TelnetNegotiatedConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<TelnetNegotiatedMessage>
{
	public async Task HandleAsync(TelnetNegotiatedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] TelnetNegotiatedMessage - Handle: {Handle}", message.Handle);

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping telnet negotiation for unregistered handle {Handle}", message.Handle);
			return;
		}

		connectionService.Update(message.Handle, "TELNET", "1");
	}
}

/// <summary>
/// Consumes RFC 1091 terminal type negotiation results — the client name <c>terminfo()</c> reports.
/// </summary>
public class TerminalTypeNegotiatedConsumer(
	ILogger<TerminalTypeNegotiatedConsumer> logger,
	IConnectionService connectionService)
	: IMessageConsumer<TerminalTypeNegotiatedMessage>
{
	public async Task HandleAsync(TerminalTypeNegotiatedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] TerminalTypeNegotiatedMessage - Handle: {Handle}, Types: {@TerminalTypes}",
			message.Handle, message.TerminalTypes);

		if (message.TerminalTypes.Count == 0)
		{
			return;
		}

		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping terminal type negotiation for unregistered handle {Handle}", message.Handle);
			return;
		}

		foreach (var (key, value) in Metadata(message.TerminalTypes))
			connectionService.Update(message.Handle, key, value);
	}

	/// <summary>The connection metadata a list of terminal types sets; none for an empty list.</summary>
	public static IEnumerable<KeyValuePair<string, string>> Metadata(IReadOnlyList<string> terminalTypes)
	{
		if (terminalTypes.Count == 0) yield break;

		// MTTS orders the responses client name, terminal type, then "MTTS <bitvector>", and RFC 1091
		// clients that know nothing of MTTS send a single terminal name. Either way the first entry is
		// what PennMUSH's terminfo() calls the client, so that is the one @sockset and terminfo() read.
		yield return new("TerminalType", terminalTypes[0]);

		// The whole list, for the capability claims rather than the name: TelnetNegotiationCore has
		// already expanded an MTTS bitvector into names by this point, so this is where "256 COLORS",
		// "TRUECOLOR" and "SCREEN_READER" arrive. Tab-separated because those names contain spaces.
		yield return new("TerminalTypes", string.Join("\t", terminalTypes));
	}
}

/// <summary>
/// Records what a terminal answered when asked what it can draw (<c>SOCKSET graphics=detect</c>), which
/// <c>terminfo()</c> and <c>SOCKSET</c> report.
/// </summary>
public class TerminalReportConsumer(
	ILogger<TerminalReportConsumer> logger,
	IConnectionService connectionService)
	: IMessageConsumer<TerminalReportMessage>
{
	public async Task HandleAsync(TerminalReportMessage message, CancellationToken cancellationToken = default)
	{
		if (!await PuebloNegotiatedConsumer.WaitForConnectionRegistration(connectionService, message.Handle, cancellationToken))
		{
			logger.LogDebug("Dropping terminal report for unregistered handle {Handle}", message.Handle);
			return;
		}

		// Every key is written, an unanswered question as empty, since a new report replaces the last one
		// whole: a key left from an earlier answer would keep a feature the terminal no longer has.
		var report = message.Report;
		connectionService.Update(message.Handle, TerminalFeatureReader.ProbeKittyKey,
			report.KittyGraphics switch { true => "1", false => "0", null => string.Empty });
		connectionService.Update(message.Handle, TerminalFeatureReader.ProbeSixelKey, report.SixelReply switch { true => "1", false => "0", null => string.Empty });
		connectionService.Update(message.Handle, TerminalFeatureReader.ProbeVersionKey, report.Version ?? string.Empty);
		connectionService.Update(message.Handle, TerminalFeatureReader.ProbeCellSizeKey,
			report is { CellWidth: > 0, CellHeight: > 0 } ? $"{report.CellWidth}x{report.CellHeight}" : string.Empty);
	}
}

/// <summary>
/// Consumes connection closed messages from NATS JetStream
/// </summary>
public class ConnectionClosedConsumer(ILogger<ConnectionClosedConsumer> logger, IConnectionService connectionService)
	: IMessageConsumer<ConnectionClosedMessage>
{
	public async Task HandleAsync(ConnectionClosedMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogDebug("[NATS-RECV] ConnectionClosedMessage received - Handle: {Handle}, Timestamp: {Timestamp}",
			message.Handle, message.Timestamp);

		logger.LogInformation("Connection closed: Handle {Handle}", message.Handle);

		if (!string.IsNullOrEmpty(message.SessionId) &&
			connectionService.Get(message.Handle)?.Metadata.GetValueOrDefault("SessionId") != message.SessionId) return;
		await connectionService.Disconnect(message.Handle, message.SessionId);
	}
}

internal static class ConnectionIncarnation
{
	public static async Task<bool> WaitForRegistrationAsync(IConnectionService? connections,
		long handle, string? session, CancellationToken ct)
	{
		if (string.IsNullOrEmpty(session)) return true;
		// Input and registration use separate subjects: a fast first command may arrive first.
		for (var attempt = 0; attempt < ConnectionRetryPolicy.MaxAttempts; attempt++)
		{
			if (connections?.Get(handle)?.Metadata.GetValueOrDefault("SessionId") == session) return true;
			await Task.Delay(ConnectionRetryPolicy.Delay, ct);
		}
		return connections?.Get(handle)?.Metadata.GetValueOrDefault("SessionId") == session;
	}
}

/// <summary>A connection server started and asked for the MSSP report.</summary>
public class MSSPReportRequestConsumer(Services.MsspReportPublisher publisher) : IMessageConsumer<MSSPReportRequestMessage>
{
	public Task HandleAsync(MSSPReportRequestMessage message, CancellationToken cancellationToken = default)
	{
		publisher.RequestSend();
		return Task.CompletedTask;
	}
}

/// <summary>
/// The telnet ports players reach a connection server on, stored as the game's read-only <c>port</c> and
/// <c>ssl_port</c>. A change to them sends the MSSP report again (its publisher follows the options) and tells the
/// Intermud-3 router the new port.
/// </summary>
public class TelnetListenersConsumer(IConfigOptionWriter config, Services.Listings.Intermud.IntermudService intermud)
	: IMessageConsumer<TelnetListenersMessage>
{
	public async Task HandleAsync(TelnetListenersMessage message, CancellationToken cancellationToken = default)
	{
		var port = (uint)Math.Clamp(message.TelnetPort, 1, 65535);
		var sslPort = (uint)Math.Clamp(message.TelnetSslPort, 0, 65535);
		var updated = await config.UpdateAsync(current =>
			current.Net.Port == port && current.Net.SslPort == sslPort
				? current
				: current with { Net = current.Net with { Port = port, SslPort = sslPort } }, cancellationToken);
		intermud.PortChanged(updated.Net.Port);
	}
}

/// <summary>The connection server's byte counts, for the <c>SESSION</c> waiting on them.</summary>
public class ConnectionTrafficReportConsumer(IConnectionTrafficService traffic) : IMessageConsumer<ConnectionTrafficReportMessage>
{
	public Task HandleAsync(ConnectionTrafficReportMessage message, CancellationToken cancellationToken = default)
	{
		traffic.Complete(message.RequestId, message.Connections);
		return Task.CompletedTask;
	}
}

/// <summary>
/// Consumes a form the web portal drew and the player filled in: checked against the form the game keeps, then sent
/// as <c>@fill</c> sends one.
/// </summary>
public class FormSentConsumer(ILogger<FormSentConsumer> logger, SharpMUSH.Implementation.Services.FormService forms)
	: IMessageConsumer<FormSentMessage>
{
	public async Task HandleAsync(FormSentMessage message, CancellationToken cancellationToken = default)
	{
		logger.LogTrace("[NATS-RECV] FormSentMessage - Handle: {Handle}", message.Handle);
		await forms.SendAsync(message.Handle, message.SessionId, message.Id, message.Answers);
	}
}
