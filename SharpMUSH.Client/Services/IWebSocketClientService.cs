using System.Net.WebSockets;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Interface for managing WebSocket connections to SharpMUSH ConnectionServer
/// </summary>
public interface IWebSocketClientService : IAsyncDisposable
{
	/// <summary>
	/// Event raised when a message is received from the server
	/// </summary>
	event EventHandler<string>? MessageReceived;

	/// <summary>
	/// Event raised when the connection state changes
	/// </summary>
	event EventHandler<WebSocketState>? ConnectionStateChanged;

	/// <summary>
	/// Raised when the server confirms a reconnect rebound to the existing (still-logged-in) session,
	/// so consumers can skip any re-authentication and keep their session state.
	/// </summary>
	event EventHandler? Reattached;

	/// <summary>
	/// Raised when the server refused a reload's resume and started a fresh session: the slot still holds
	/// the screen the reloaded page left (<see cref="TerminalResumeSlot.TakeScrollback"/>), for the
	/// terminal to show above the new session's first lines.
	/// </summary>
	event EventHandler? ResumeRefused;

	/// <summary>
	/// Raised when the server could not resume the session because it ended while the tab was away (its hold ran out),
	/// and starts sending the frames this tab missed. <see cref="Recalling"/> is true until <see cref="Recalled"/>; the
	/// frames come through <see cref="MessageReceived"/> meanwhile, as frames of no number. <see cref="ResumeRefused"/>
	/// has been raised just before.
	/// </summary>
	event EventHandler<RecallStartFrame>? RecallStarted;

	/// <summary>Raised once the recalled frames are all shown, before the fresh session's first.</summary>
	event EventHandler<RecallStartFrame>? Recalled;

	/// <summary>
	/// The session resumed, but some of the lines it sent while this tab was away are no longer kept: the lines before
	/// this point and the ones after it do not join up.
	/// </summary>
	event EventHandler? LinesLost;

	/// <summary>True while the frames of a recall are arriving (<see cref="RecallStarted"/>).</summary>
	bool Recalling => false;

	/// <summary>
	/// Raised when the server ended the session for good (its <c>{"type":"bye"}</c>: QUIT, a ban, <c>@boot</c>).
	/// No reconnect follows, and nothing the session showed, such as its prompt, applies any more.
	/// </summary>
	event EventHandler? Terminated;

	/// <summary>
	/// Logs a reconnect the server could not resume back in. It then landed in a fresh session at the login
	/// screen; this runs before the commands buffered while disconnected are sent, and is handed the only way
	/// to write to the socket until it returns (<see cref="SendAsync"/> buffers meanwhile). It returns false
	/// when it could not log in; then, as with none, the buffered commands and any typed before the socket was
	/// ready are dropped. Its token is cancelled when that socket closes: the next reconnect logs in instead,
	/// and nothing buffered is dropped.
	/// </summary>
	Func<Func<string, Task>, CancellationToken, Task<bool>>? Relogin { get; set; }

	/// <summary>
	/// Gets whether the WebSocket is currently connected
	/// </summary>
	bool IsConnected { get; }

	/// <summary>
	/// Where the connection stands, as the page shows it: connected, checking a quiet socket, reconnecting (which try,
	/// and when the next), waiting for the network, or not connected; and how many typed lines wait to be sent.
	/// </summary>
	ConnectionStatus Status => IsConnected
		? ConnectionStatus.Settled(ConnectionPhase.Connected, 0)
		: ConnectionStatus.Disconnected;

	/// <summary>Fires whenever <see cref="Status"/> changes.</summary>
	event Action? StatusChanged
	{
		add { }
		remove { }
	}

	/// <summary>
	/// The player asked to reconnect now: a reconnect waiting out its delay tries at once, and a connection that reads
	/// as open is asked whether it still works.
	/// </summary>
	Task RetryNowAsync() => Task.CompletedTask;

	/// <summary>
	/// Whether another tab of this browser holds this connection's session open too (the tabs share one socket per
	/// character). Ending the session from here would end it there, so a tab leaving it only lets go of its hold.
	/// </summary>
	bool SharedWithOtherTabs => false;

	/// <summary>
	/// True when the last connect resumed the session this client (or, after a reload, this tab) held:
	/// the server rebound the socket to it, still logged in. False for a fresh session.
	/// </summary>
	bool Resumed { get; }

	/// <summary>
	/// True when the last connect could not reach the server and left it to the reconnect, which keeps trying (shown in
	/// <c>Status</c>) and logs the session in through <c>Relogin</c> once it does: the caller sends no login of its own.
	/// </summary>
	bool Deferred => false;

	/// <summary>
	/// True while a resumed session's missed frames are arriving: from the server's <c>reattached</c> answer
	/// until it sends the session's resume token.
	/// </summary>
	bool Replaying { get; }

	/// <summary>
	/// Where this connection keeps its resume point and screen, or null when it keeps none (no
	/// identity). The terminal keeps its lines here and restores the stored screen on a resume.
	/// </summary>
	TerminalResumeSlot? ResumeSlot { get; }

	/// <summary>
	/// While <see cref="MessageReceived"/> runs, the number of the frame it hands over; 0 for a message that
	/// came in no numbered frame.
	/// </summary>
	long FrameSeq => 0;

	/// <summary>
	/// While <see cref="MessageReceived"/> runs, whether another tab holding the same session sounds, notifies and keeps
	/// the saved log for the frame it hands over (<see cref="ITerminalSocket.HeardElsewhere"/>).
	/// </summary>
	bool FrameHeardElsewhere => false;

	/// <summary>
	/// Whether the socket server acts on a control frame of this <c>type</c>: one its resume token frame lists, or,
	/// from a socket server that lists none, one every released socket server reads
	/// (<see cref="ControlFrames.ReadByEveryRelease"/>). A frame it does not read is never sent, since an older socket
	/// server runs it as a command.
	/// </summary>
	bool ReadsControl(string type) => ControlFrames.ReadByEveryRelease.Contains(type);

	/// <summary>
	/// Connect to the WebSocket server. With an <paramref name="identity"/>, the session's resume point is
	/// kept in sessionStorage under it, and a reloaded page connecting as the same identity resumes the
	/// session; the call then returns once the server has answered the resume (see <see cref="Resumed"/>).
	/// A socket that goes before the answer is not an answer: the resume is tried again with the same
	/// token, and if it never is answered the call throws, so a caller never logs in over the session.
	/// A server that cannot be reached is not an error: the connect is left to the reconnect (see <see cref="Deferred"/>).
	/// </summary>
	/// <param name="serverUri">WebSocket server URI (e.g., ws://localhost:4202/ws)</param>
	/// <param name="identity">Who the connection logs in as, or null to keep nothing (a guest).</param>
	Task ConnectAsync(string serverUri, TerminalIdentity? identity = null, bool signIn = false);

	/// <summary>
	/// Send a line the player typed, buffering it while disconnected. It goes as a <c>line</c> frame to a socket
	/// server that reads one (<see cref="ReadsControl"/>), else as bare text.
	/// </summary>
	/// <param name="message">Message to send</param>
	Task SendAsync(string message);

	/// <summary>
	/// Send a control frame, <c>{"type":"&lt;kind&gt;",...}</c>, as it is: only to a socket server that reads its type
	/// (<see cref="ReadsControl"/>), and only while connected, since one that does not would run it as a command.
	/// </summary>
	/// <returns>Whether it went out or waits to: false when it was dropped (not a control frame, a type the socket
	/// server does not read, or a full send buffer).</returns>
	async Task<bool> SendControlAsync(string frame)
	{
		await SendAsync(frame);
		return true;
	}

	/// <summary>
	/// Disconnect from the server
	/// </summary>
	Task DisconnectAsync();

	/// <summary>
	/// Discard any messages queued in the send buffer.
	/// Call before an OTT login to prevent stale commands from being flushed pre-authentication.
	/// </summary>
	void ClearSendBuffer();
}
