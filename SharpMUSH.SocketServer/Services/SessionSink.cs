using SharpMUSH.SocketServer.ProtocolHandlers;
using TelnetNegotiationCore.Gmcp;

namespace SharpMUSH.SocketServer.Services;

/// <summary>
/// Per-handle holder of the currently-attached transport. The registered output delegate routes
/// through this, so a session's output can be rebound to a new socket on reconnect, or buffered
/// (replay only) while detached.
/// </summary>
public sealed class SessionSink
{
	private readonly object _lifetimeGate = new();
	private volatile IDuplexTransport? _current;
	private volatile bool _ended;
	public bool Ended => _ended;
	public string SessionId { get; set; } = "";
	public DateTimeOffset TokenIssuedAt { get; set; }

	/// <summary>
	/// Set when the session is ending because its hold ran out: whom it played, so its output is kept for the tab that
	/// held it to recall (<see cref="IResumeTokenStore.SealAsync"/>) instead of purged. Any other ending leaves it unset.
	/// </summary>
	public SealedSession? SealOnEnd { get; set; }
	public SemaphoreSlim OutputGate { get; } = new(1, 1);
	public SemaphoreSlim ResumeGate { get; } = new(1, 1);

	/// <summary>
	/// The connection's GMCP Core session, made when the browser sends its first <c>oob</c> frame: it keeps the
	/// modules the browser lists in <c>Core.Supports</c> and answers <c>Core.Ping</c>, as a telnet connection's does. It
	/// lives as long as the session, so a resumed socket keeps the list.
	/// </summary>
	public GmcpServerSession? Gmcp { get; set; }

	public IDuplexTransport? Current => _current;

	public void Attach(IDuplexTransport transport)
	{
		if (!TryAttach(transport)) throw new InvalidOperationException("The session has ended.");
	}

	public bool TryAttach(IDuplexTransport transport)
	{
		lock (_lifetimeGate)
		{
			if (_ended) return false;
			_current = transport;
			return true;
		}
	}

	public IDuplexTransport? End()
	{
		lock (_lifetimeGate)
		{
			_ended = true;
			return Interlocked.Exchange(ref _current, null);
		}
	}

	public void Detach() => _current = null;

	public bool Detach(IDuplexTransport expected) =>
		ReferenceEquals(Interlocked.CompareExchange(ref _current, null, expected), expected);
}
