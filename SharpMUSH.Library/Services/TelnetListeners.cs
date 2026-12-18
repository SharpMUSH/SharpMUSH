using SharpMUSH.Configuration.Options;

namespace SharpMUSH.Library.Services;

/// <summary>The telnet ports the game tells MUD crawlers and directories about.</summary>
/// <param name="Telnet">The plain telnet port.</param>
/// <param name="Tls">The TLS telnet port, or null while the connection server has no TLS listener.</param>
public sealed record AdvertisedTelnetPorts(uint Telnet, uint? Tls);

/// <summary>
/// The telnet ports the connection server listens on, as it last reported them, and the ports the game
/// advertises from them. The connection server is the one source of truth for what is open: the game's
/// <c>port</c> and <c>ssl_port</c> options follow it while they are 0, and otherwise name the port players
/// reach it on from outside, where a port mapping in front of it differs (a Docker publish, a TCP proxy).
/// No TLS port is advertised while the connection server has no TLS listener, whatever <c>ssl_port</c> says.
/// </summary>
public sealed class TelnetListeners
{
	/// <summary>
	/// The connection server's own default telnet port, advertised for a <c>port</c> of 0 until a connection
	/// server has reported where it listens.
	/// </summary>
	public const uint DefaultTelnetPort = 4201;

	private sealed record Reported(uint Telnet, uint Tls);

	private volatile Reported? _reported;

	/// <summary>
	/// What a connection server last reported, or null before one has: its telnet port and its TLS telnet
	/// port, 0 when it has no TLS listener.
	/// </summary>
	public (uint Telnet, uint Tls)? Listening => _reported is { } reported ? (reported.Telnet, reported.Tls) : null;

	/// <summary>Records where a connection server listens. Returns true when that changed what is recorded.</summary>
	public bool Record(uint telnet, uint tls)
	{
		var next = new Reported(telnet, tls);
		var previous = Interlocked.Exchange(ref _reported, next);
		return previous != next;
	}

	/// <summary>The ports to advertise under the game's <c>port</c> and <c>ssl_port</c> options.</summary>
	public AdvertisedTelnetPorts Advertised(NetOptions net)
	{
		var reported = _reported;
		var telnet = net.Port != 0 ? net.Port : reported?.Telnet ?? DefaultTelnetPort;
		uint? tls = reported is { Tls: not 0 } open
			? net.SslPort != 0 ? net.SslPort : open.Tls
			: null;

		return new AdvertisedTelnetPorts(telnet, tls);
	}
}
