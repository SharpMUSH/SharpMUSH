namespace SharpMUSH.Messaging.Messages;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a player submits input
/// </summary>
public record TelnetInputMessage(long Handle, string Input, string? SessionId = null) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess in place of a line, or a client's data, longer than the connection's
/// input limit (<see cref="UpdateInputLimitMessage"/>): <paramref name="Length"/> characters, which are not sent on.
/// </summary>
public record InputRefusedMessage(long Handle, int Length, string? SessionId = null) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess for GMCP signals
/// </summary>
public record GMCPSignalMessage(long Handle, string Package, string Info) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a client agrees to GMCP, or withdraws it.
/// The main process sets GMCP metadata from it, which is what <c>oob()</c> and <c>terminfo()</c> read:
/// a client that agreed may be sent GMCP before it has sent any itself.
/// </summary>
public record GMCPNegotiatedMessage(long Handle, bool Agreed) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess whenever a client's GMCP <c>Core.Supports</c> list
/// changes (<c>Set</c>, <c>Add</c> or <c>Remove</c>), and with an empty list when it withdraws GMCP.
/// <paramref name="Modules"/> is the whole list after the change, each entry a module and its version
/// as the client sent them (<c>"Room 1"</c>). The main process keeps it as the connection's
/// <c>GMCP_SUPPORTS</c> metadata, which <c>gmcpsupports()</c> and <c>oob(..., supported)</c> read.
/// </summary>
public record GMCPSupportsMessage(long Handle, IReadOnlyList<string> Modules) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a client names itself through MNES
/// (NEW-ENVIRON <c>CLIENT_NAME</c>/<c>CLIENT_VERSION</c>). Either may be missing.
/// </summary>
public record ClientIdentityMessage(long Handle, string? Name, string? Version) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a client reports its time zone: NEW-ENVIRON <c>TZ</c> from a
/// telnet client, or the browser's zone from the web portal. The text is the client's own; the main process checks it
/// names a zone before recording it.
/// </summary>
public record ClientTimeZoneMessage(long Handle, string Zone) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when the web portal sends a filled-in <c>form()</c>: the form's id
/// and one answer per field in order (<see langword="null"/> for one left out), from the browser tab
/// <paramref name="SessionId"/> names. The main process checks the answers before the form's command runs.
/// </summary>
public record FormSentMessage(long Handle, string Id, IReadOnlyList<string?> Answers, string? SessionId = null) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a client sets an MSDP configurable variable
/// (<c>CLIENT_NAME</c>, <c>CLIENT_VERSION</c>, <c>PLUGIN_ID</c>).
/// </summary>
public record MSDPUpdateMessage(long Handle, Dictionary<string, string> Variables) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when it starts, asking for the current
/// <see cref="MSSPReportMessage"/>.
/// </summary>
public record MSSPReportRequestMessage(DateTimeOffset Timestamp);

/// <summary>
/// Message sent from ConnectionServer to MainProcess with the telnet ports players reach it on, which the game stores
/// as its read-only <c>port</c> and <c>ssl_port</c> options. Sent when it starts, with each
/// <see cref="MSSPReportRequestMessage"/>, and again when the main process starts (<see cref="MainProcessReadyMessage"/>).
/// </summary>
/// <param name="TelnetPort">ConnectionServer:TelnetPublicPort, else ConnectionServer:TelnetPort.</param>
/// <param name="TelnetSslPort">
/// ConnectionServer:TelnetSslPublicPort, else ConnectionServer:TelnetSslPort; 0 when it opens no TLS listener.
/// </param>
public record TelnetListenersMessage(int TelnetPort, int TelnetSslPort);

/// <summary>
/// Message sent from ConnectionServer to MainProcess for NAWS (window size) updates
/// </summary>
public record NAWSUpdateMessage(long Handle, int Height, int Width) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a connection is established
/// </summary>
/// <param name="IsSecure">
/// Whether the transport is TLS-encrypted — PennMUSH's CONN_SSL, what <c>ssl()</c> answers and the
/// "ssl" token in <c>terminfo()</c>. Determined at accept time from the transport itself (the TLS
/// handshake feature for telnet, the request scheme for WebSockets), never from anything the client
/// claims about itself.
/// </param>
public record ConnectionEstablishedMessage(
	long Handle,
	string IpAddress,
	string Hostname,
	string ConnectionType,
	DateTimeOffset Timestamp,
	string PresenceClass = "play",
	bool IsSecure = false,
	string? SessionId = null
) : IHandleMessage
{
	/// <summary>
	/// The socket owner accepts prompts as <see cref="MarkupOutputMessage.Prompt"/>, in order with
	/// ordinary output. Absent from older socket owners, which then keep receiving
	/// <see cref="MarkupPromptMessage"/>.
	/// </summary>
	public bool OrderedPrompts { get; init; }

	/// <summary>Initial graphics policy chosen by the socket owner before the welcome; null for legacy owners.</summary>
	public string? InitialGraphics { get; init; }

	/// <summary>Connection metadata key recording <see cref="OrderedPrompts"/> ("1" or "0").</summary>
	public const string OrderedPromptsMetadata = "OrderedPrompts";

	/// <summary>
	/// The client logs this connection in the moment it opens (the portal's terminal, with a login token or as a
	/// guest), so the connect screen for the login prompt is not drawn.
	/// </summary>
	public bool SignIn { get; init; }

	/// <summary>Connection metadata key recording <see cref="SignIn"/> ("1" or "0").</summary>
	public const string SignInMetadata = "SignIn";

	/// <summary>
	/// The client answered the Pueblo hello before the connection was registered, so it is a Pueblo connection
	/// from the start: <c>pueblo()</c> and <c>terminfo()</c> say so when the connect screen is evaluated, which
	/// is then written for Pueblo.
	/// </summary>
	public bool Pueblo { get; init; }

	/// <summary>
	/// The terminal types the client reported before the connection was registered (the portal's terminal says them
	/// on its first frame), recorded as <see cref="TerminalTypeNegotiatedMessage"/> records them, so <c>terminfo()</c>
	/// names the client when its first line and the connect hooks run. Null when the client reported none.
	/// </summary>
	public IReadOnlyList<string>? TerminalTypes { get; init; }
}

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a connection is closed
/// </summary>
public record ConnectionClosedMessage(long Handle, DateTimeOffset Timestamp, string? SessionId = null) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a WebSocket client submits input
/// </summary>
public record WebSocketInputMessage(long Handle, string Input, string? SessionId = null) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when Pueblo handshake is detected.
/// The main process should set PUEBLO metadata on the connection.
/// </summary>
public record PuebloNegotiatedMessage(long Handle, string ClientResponse) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when MXP (telnet option 91) is negotiated.
/// A client that negotiates both MXP and Pueblo renders as MXP.
/// </summary>
public record MxpNegotiatedMessage(long Handle) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a client answers RFC 1091 terminal type
/// negotiation. <paramref name="TerminalTypes"/> is the list as the client reported it, in order:
/// MTTS reads the first entry as the client's name, which is what <c>terminfo()</c> reports.
/// </summary>
public record TerminalTypeNegotiatedMessage(long Handle, IReadOnlyList<string> TerminalTypes) : IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess when a terminal answers the questions
/// <see cref="ProbeTerminalMessage"/> had it asked, which <c>terminfo()</c> and <c>SOCKSET</c> report.
/// </summary>
public record TerminalReportMessage(long Handle, SharpMUSH.Library.Utilities.TerminalProbeResult Report)
	: IHandleMessage;

/// <summary>
/// Message sent from ConnectionServer to MainProcess the first time a client genuinely answers a
/// telnet option — PennMUSH's CONN_TELNET, and the "telnet" token in <c>terminfo()</c>. Arriving on
/// the telnet port is not enough on its own: a raw socket never negotiates anything.
/// </summary>
public record TelnetNegotiatedMessage(long Handle) : IHandleMessage;

/// <summary>
/// The connection server's answer to a <see cref="ConnectionTrafficRequestMessage"/>: the bytes each of its
/// connections has moved.
/// </summary>
public record ConnectionTrafficReportMessage(Guid RequestId, ConnectionTraffic[] Connections);
