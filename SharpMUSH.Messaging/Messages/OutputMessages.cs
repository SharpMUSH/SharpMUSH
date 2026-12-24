using System.Text.Json.Serialization;

namespace SharpMUSH.Messaging.Messages;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to output text to a specific connection
/// </summary>
public record TelnetOutputMessage(long Handle, byte[] Data) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to output a prompt to a specific connection
/// </summary>
public record TelnetPromptMessage(long Handle, byte[] Data) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to broadcast to all connections
/// </summary>
public record BroadcastMessage(byte[] Data);

/// <summary>
/// Message sent from MainProcess to ConnectionServer to disconnect a connection
/// </summary>
public record DisconnectConnectionMessage(long Handle, string? Reason) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to output text to a WebSocket connection
/// </summary>
public record WebSocketOutputMessage(long Handle, string Data) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to output a prompt to a WebSocket connection
/// </summary>
public record WebSocketPromptMessage(long Handle, string Data) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer carrying serialized markup (an MString as JSON)
/// for a specific connection. The ConnectionServer owns the wire format: it renders the markup to
/// ANSI/Pueblo/MXP for terminal connections, or forwards it as a markup envelope for WebSocket
/// (portal) connections so the browser can render it natively. <see cref="Markup"/> is the output of
/// <c>MarkupTextSerializer.Serialize</c>.
/// </summary>
public record MarkupOutputMessage(long Handle, string Markup) : IHandleMessage
{
	/// <summary>When present, delivery requires this exact transport incarnation.</summary>
	public string? SessionId { get; init; }

	/// <summary>
	/// Written to the connection's prompt channel (no trailing newline). Carrying prompts on this
	/// subject keeps them in order with ordinary output; the engine sends them this way only to a
	/// socket owner that advertised <see cref="ConnectionEstablishedMessage.OrderedPrompts"/>.
	/// </summary>
	public bool Prompt { get; init; }

	/// <summary>
	/// The <c>@input</c> session a <see cref="Prompt"/> belongs to, or that a <see cref="ClearPrompt"/>
	/// ends; null for a one-off prompt. A WebSocket client keeps a prompt until a clear naming its
	/// session arrives, and ignores a clear naming another.
	/// </summary>
	public string? InputSession { get; init; }

	/// <summary>
	/// Takes down the prompt a WebSocket client is showing: its <c>@input</c> session ended. Carries no
	/// markup, so a terminal connection, whose prompt is only its last line, is sent nothing.
	/// </summary>
	public bool ClearPrompt { get; init; }

	/// <summary>
	/// The line is a channel line or a page, so a WebSocket client that shows
	/// those in a view of their own can keep it out of the main output. <see cref="CommOutput.None"/> for any other line.
	/// </summary>
	public CommOutput Comm { get; init; }

	/// <summary>
	/// A GMCP package to send the connection just before the line, with <see cref="LineGmcpJson"/> as its body, so a
	/// client reads it as being about this line (BeipMU's <c>Beip.Line.Id</c>, the speaker for an avatar). Null for
	/// none; a connection that does not speak GMCP is sent only the line.
	/// </summary>
	public string? LineGmcpPackage { get; init; }

	/// <summary>The body of <see cref="LineGmcpPackage"/>, as JSON.</summary>
	public string? LineGmcpJson { get; init; }
}

/// <summary>What kind of conversation a line of output belongs to, for a client that files them apart.</summary>
public enum CommOutput
{
	None,
	Channel,
	Page
}

/// <summary>
/// Like <see cref="MarkupOutputMessage"/> but for prompt output (no trailing newline). Consumed
/// on its own subject, so it has no order relative to ordinary output; kept for socket owners that
/// do not advertise <see cref="ConnectionEstablishedMessage.OrderedPrompts"/>.
/// </summary>
public record MarkupPromptMessage(long Handle, string Markup) : IHandleMessage
{
	/// <summary>When present, delivery requires this exact transport incarnation.</summary>
	public string? SessionId { get; init; }
}

/// <summary>
/// Message sent from MainProcess to ConnectionServer to send GMCP data to a connection
/// </summary>
public record GMCPOutputMessage(long Handle, string Module, string Message) : IHandleMessage;

/// <summary>
/// Message sent from MainProcess to ConnectionServer to send MSDP variable updates to a connection
/// </summary>
public record MSDPOutputMessage(long Handle, Dictionary<string, string> Variables) : IHandleMessage;

/// <summary>One MSSP variable and every value it carries, the default last.</summary>
public record MSSPVariable(string Name, string[] Values);

/// <summary>
/// Message sent from MainProcess to ConnectionServer with the MSSP report, which the connection server
/// answers <c>IAC DO MSSP</c> with. Published when the report changes, and when a connection server asks
/// (<see cref="MSSPReportRequestMessage"/>), because the telnet option has to be answered at once and
/// the connection server cannot build the report itself.
/// </summary>
public record MSSPReportMessage(MSSPVariable[] Variables);

/// <summary>
/// Message sent from MainProcess to ConnectionServer with the game settings that shape each connection's output:
/// the <c>ascii_translations</c> table, the stand-in a client without Unicode is sent for each character,
/// <c>media_base_url</c>, sent to a GMCP client as <c>Client.Media.Default</c>, and <c>pueblo</c>. Published with the MSSP report, when
/// it changes and when a connection server asks.
/// </summary>
/// <param name="MediaBaseUrl">Where a GMCP client fetches the game's sounds; null when unset, or from an older server.</param>
/// <param name="KeepAliveSeconds">
/// <c>keepalive_timeout</c>: how long a KEEPALIVE player's telnet connection stays silent before it is sent
/// <c>IAC NOP</c>; zero from an older server.
/// </param>
/// <param name="Pueblo">
/// <c>pueblo</c>: whether a new telnet connection is sent the Pueblo hello, which is how a Pueblo client learns it may
/// turn HTML mode on.
/// </param>
/// <param name="NegotiationWaitMilliseconds">The game's <c>negotiation_wait_ms</c> setting for new telnet connections.</param>
[method: JsonConstructor]
public record OutputSettingsMessage(IReadOnlyDictionary<string, string> AsciiTranslations, string? MediaBaseUrl = null,
	uint KeepAliveSeconds = 0, bool Pueblo = false, uint NegotiationWaitMilliseconds = 400,
	int MaxPictureColumns = 200, int MaxPictureRows = 100)
{
	/// <summary>The most characters one line may have on a connection nobody is logged in on; 0 is no limit.</summary>
	public int GuestInputLimit { get; init; }

	/// <summary>The constructor published with plugin contract 3.0.0.</summary>
	public OutputSettingsMessage(IReadOnlyDictionary<string, string> AsciiTranslations, string? MediaBaseUrl,
		uint KeepAliveSeconds, bool Pueblo)
		: this(AsciiTranslations, MediaBaseUrl, KeepAliveSeconds, Pueblo, 400, 200, 100)
	{
	}

	/// <summary>The deconstruction published with plugin contract 3.0.0.</summary>
	public void Deconstruct(out IReadOnlyDictionary<string, string> asciiTranslations, out string? mediaBaseUrl,
		out uint keepAliveSeconds, out bool pueblo)
	{
		asciiTranslations = AsciiTranslations;
		mediaBaseUrl = MediaBaseUrl;
		keepAliveSeconds = KeepAliveSeconds;
		pueblo = Pueblo;
	}
}

/// <summary>
/// Message sent from MainProcess to ConnectionServer to update player output preferences for a connection
/// </summary>
public record UpdatePlayerPreferencesMessage(
	long Handle,
	bool AnsiEnabled,
	bool ColorEnabled,
	bool Xterm256Enabled,
	bool TruecolorEnabled = false,
	bool ShowSeparators = false,
	bool NoAccents = false,
	bool KeepAlive = false
) : IHandleMessage;

/// <summary>
/// Clears character-specific output preferences when a socket returns to an unauthenticated state.
/// Terminal negotiation remains attached to the connection and becomes authoritative again.
/// </summary>
public record ClearPlayerOutputPreferencesMessage(long Handle) : IHandleMessage;

/// <summary>
/// Carries the most characters one line may have from the player on a connection, so a longer one is refused where it
/// arrives; null when nobody is logged in on it, which leaves <see cref="OutputSettingsMessage.GuestInputLimit"/>.
/// </summary>
public record UpdateInputLimitMessage(long Handle, int? Limit) : IHandleMessage;

/// <summary>
/// Carries a <c>SOCKSET colorstyle</c> pin to the socket owner, which is where output is actually
/// rendered. Player flags and terminal negotiation can only ever <i>add</i> depth, so this is the
/// one setting that renders below what they claim — including refusing colour outright.
/// <paramref name="Style"/> is one of the <see cref="SharpMUSH.Library.Utilities.ColorStyles"/>
/// values, or null for "auto", which hands the decision back to the flags and the terminal.
/// </summary>
public record UpdateColorStyleMessage(long Handle, string? Style) : IHandleMessage;

/// <summary>
/// Carries a player's <c>@theme</c> to the socket owner, whose renderer lays layouts out again under it.
/// <paramref name="Theme"/> is a theme as the <c>"theme"</c> layout option takes it, or null for none,
/// which leaves the game's own look.
/// </summary>
public record UpdateThemeMessage(long Handle, string? Theme) : IHandleMessage;

/// <summary>
/// Carries a player's time zone (their <c>TZ</c>, else their account's) to the socket owner, which writes every
/// <c>when()</c> moment in it; null for none, which leaves each moment in the zone its author gave.
/// </summary>
public record UpdateTimeZoneMessage(long Handle, string? Zone) : IHandleMessage;

/// <summary>
/// Carries the <c>SOCKSET hyperlinks</c>, <c>commandlinks</c>, <c>graphics</c>, <c>animation</c>,
/// <c>terminal</c> and <c>screenreader</c> settings to the socket owner.
/// </summary>
public record UpdateTerminalFeaturesMessage(long Handle, SharpMUSH.Library.Utilities.TerminalPins Pins)
	: IHandleMessage;

/// <summary>
/// Asks the socket owner to ask the connection's terminal what it can draw (<c>SOCKSET graphics=detect</c>).
/// The answers come back as a <see cref="TerminalReportMessage"/>.
/// </summary>
public record ProbeTerminalMessage(long Handle) : IHandleMessage;

/// <summary>
/// Asks the connection server for every connection's byte counts (<c>SESSION</c>). It answers with a
/// <see cref="ConnectionTrafficReportMessage"/> carrying the same <paramref name="RequestId"/>.
/// </summary>
public record ConnectionTrafficRequestMessage(Guid RequestId);

/// <summary>
/// Carries <c>SOCKSET pueblo</c> to the socket owner. Turned on, a connection not already writing a markup dialect is
/// sent the Pueblo start sequence and rendered as Pueblo from then on, as PennMUSH's <c>sockset()</c> does; turned
/// off, a Pueblo connection goes back to ANSI. An MXP connection keeps MXP either way, the rule
/// <c>OutputFormatNegotiation.Negotiate</c> applies to the handshake.
/// </summary>
public record UpdatePuebloModeMessage(long Handle, bool Enabled) : IHandleMessage;

/// <summary>
/// Carries <c>SOCKSET telnet</c> to the socket owner. Turned off, a prompt ends as a line does instead of with
/// <c>IAC GA</c> or <c>IAC EOR</c>, which is how PennMUSH writes to a connection without <c>CONN_TELNET</c>.
/// </summary>
public record UpdateTelnetModeMessage(long Handle, bool Enabled) : IHandleMessage;
