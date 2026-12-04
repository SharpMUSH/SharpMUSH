namespace SharpMUSH.Client.Services;

/// <summary>Where a terminal's connection to the game stands, as the page tells the player.</summary>
public enum ConnectionPhase
{
	/// <summary>Not connected, and not trying to be: never connected, disconnected by the player, or ended by the game.</summary>
	Disconnected,

	/// <summary>Opening the connection the player asked for.</summary>
	Connecting,

	/// <summary>Connected, and the socket answered when last asked.</summary>
	Connected,

	/// <summary>
	/// Connected as far as the browser knows, but nothing has come back for a while (the page slept, the network
	/// changed): the server is being asked whether the socket still works. What the player types waits for the answer.
	/// </summary>
	Checking,

	/// <summary>The connection was lost and is being opened again; what the player types waits for it.</summary>
	Reconnecting,

	/// <summary>The connection was lost and the browser has no network; it is opened again once the network is back.</summary>
	Offline,
}

/// <summary>
/// A terminal's connection as the page shows it: the phase, and while reconnecting, which try it is on and when the
/// next starts. <see cref="Queued"/> counts the lines typed that wait to be sent.
/// </summary>
public sealed record ConnectionStatus(ConnectionPhase Phase, int Attempt, DateTimeOffset? NextAttempt, int Queued)
{
	public static readonly ConnectionStatus Disconnected = new(ConnectionPhase.Disconnected, 0, null, 0);

	public static ConnectionStatus Settled(ConnectionPhase phase, int queued) => new(phase, 0, null, queued);

	public static ConnectionStatus Retrying(ConnectionPhase phase, int attempt, DateTimeOffset? nextAttempt, int queued) =>
		new(phase, attempt, nextAttempt, queued);

	/// <summary>
	/// Whether a line typed now reaches the game: at once, or once the connection is back. False only while there is
	/// no connection and none is being made.
	/// </summary>
	public bool TakesInput => Phase is ConnectionPhase.Connected or ConnectionPhase.Checking
		or ConnectionPhase.Reconnecting or ConnectionPhase.Offline;

	/// <summary>Whether the connection is lost and being made again (or waiting for the network to do so).</summary>
	public bool Recovering => Phase is ConnectionPhase.Reconnecting or ConnectionPhase.Offline;
}
