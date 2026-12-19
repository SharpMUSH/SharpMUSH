using System.Net.WebSockets;
using System.Text;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The text socket a <see cref="WebSocketClientService"/> talks to the connection server over: a socket of the
/// tab's own (<see cref="OwnTerminalSocket"/>), or one this browser's tabs share (<see cref="SharedTerminalSocket"/>).
/// </summary>
public interface ITerminalSocket : IDisposable
{
	/// <summary>The socket's state, as <see cref="ClientWebSocket.State"/> reads it.</summary>
	WebSocketState State { get; }

	/// <summary>
	/// Whether this socket joined a session another tab already holds open: its first frame has gone, so this tab
	/// sends none, and it is logged in or about to be by the tab that opened it. The frames that session has sent
	/// come first in <see cref="ReceiveAsync"/>.
	/// </summary>
	bool Joined => false;

	/// <summary>The resume token of the session joined, when <see cref="Joined"/> and the session has one yet.</summary>
	string? JoinedToken => null;

	/// <summary>Whether another tab of this browser holds the same session open now.</summary>
	bool SharedWithOtherTabs => false;

	/// <summary>
	/// Whether another tab holding the same session sounds, notifies and keeps the saved log for the frame
	/// <see cref="ReceiveAsync"/> returned last, so tabs showing one character do each once. This tab still shows it.
	/// </summary>
	bool HeardElsewhere => false;

	Task ConnectAsync(Uri uri, CancellationToken cancellationToken);

	/// <summary>Sends one text frame.</summary>
	Task SendAsync(string text, CancellationToken cancellationToken);

	/// <summary>The next whole text frame, or null once the socket has closed.</summary>
	Task<string?> ReceiveAsync(CancellationToken cancellationToken);

	/// <summary>Closes the socket, or this tab's hold on a shared one.</summary>
	Task CloseAsync(CancellationToken cancellationToken);

	/// <summary>Drops the socket, or this tab's hold on a shared one, at once.</summary>
	void Abort();
}

/// <summary>Builds the socket for a connection: shared between tabs under <c>key</c>, or the tab's own when it is null.</summary>
public interface ITerminalSocketFactory
{
	ITerminalSocket Create(string? key);
}

/// <summary>Every socket is the tab's own: the factory outside a browser, and for tests.</summary>
public sealed class OwnTerminalSocketFactory : ITerminalSocketFactory
{
	public ITerminalSocket Create(string? key) => new OwnTerminalSocket();
}

/// <summary>A socket of the tab's own, over <see cref="ClientWebSocket"/>.</summary>
public sealed class OwnTerminalSocket : ITerminalSocket
{
	private readonly ClientWebSocket _socket = new();
	private readonly byte[] _buffer = new byte[1024 * 4];

	public OwnTerminalSocket()
	{
		// KeepAliveInterval is not supported in the browser (Blazor WASM).
		if (!OperatingSystem.IsBrowser())
			_socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
	}

	public WebSocketState State => _socket.State;

	public Task ConnectAsync(Uri uri, CancellationToken cancellationToken) => _socket.ConnectAsync(uri, cancellationToken);

	public Task SendAsync(string text, CancellationToken cancellationToken) =>
		_socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, cancellationToken);

	public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
	{
		// A single server message (a serialized markup envelope, say) can be larger than the buffer and arrive in
		// fragments. They are gathered to the end of the message and decoded once, so a reader never gets a partial
		// frame or a character split across two reads.
		using var message = new MemoryStream();
		while (true)
		{
			var result = await _socket.ReceiveAsync(new ArraySegment<byte>(_buffer), cancellationToken);
			if (result.MessageType == WebSocketMessageType.Close) return null;
			message.Write(_buffer, 0, result.Count);
			if (!result.EndOfMessage) continue;
			if (result.MessageType != WebSocketMessageType.Text || message.Length == 0)
			{
				message.SetLength(0);
				continue;
			}
			return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
		}
	}

	public Task CloseAsync(CancellationToken cancellationToken) =>
		_socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client disconnecting", cancellationToken);

	public void Abort() => _socket.Abort();

	public void Dispose() => _socket.Dispose();
}
