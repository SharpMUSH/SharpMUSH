using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Builds the sockets this browser's tabs share: a character's session runs over one socket, held by a shared worker
/// (<c>js/terminal-share-worker.js</c>), however many tabs show it. A connection with no key (a guest, a typed login)
/// keeps a socket of its own, held by the page script all the same, so one given up while opening is closed.
/// </summary>
public sealed class SharedTerminalSocketFactory(IJSRuntime js) : ITerminalSocketFactory
{
	public ITerminalSocket Create(string? key) => new SharedTerminalSocket(js, key);
}

/// <summary>
/// This tab's hold on a socket the browser's tabs share through <c>js/terminal-share.js</c>. The first tab to connect
/// a character opens the socket and greets the server as a tab of its own would; a tab connecting while it is open
/// joins it (<see cref="Joined"/>), reading the frames the session has sent from where the worker's backlog starts.
/// Closing lets go of the hold; the worker closes the socket once no tab holds it.
/// </summary>
/// <remarks>
/// With no key, or where the browser has no shared worker, the page script holds a socket of the tab's own. Where the
/// page script is missing, the socket is a <see cref="OwnTerminalSocket"/>.
/// </remarks>
public sealed class SharedTerminalSocket(IJSRuntime js, string? key) : ITerminalSocket
{
	/// <summary>Names this socket's attach to the page script, so giving it up gives up this one only.</summary>
	private readonly string _ticket = Guid.NewGuid().ToString("N");

	/// <summary>A frame, and whether another tab holding the socket alerts for it and logs it; a null text once closed.</summary>
	private readonly record struct Received(string? Text, bool Heard);

	private readonly Channel<Received> _inbox = Channel.CreateUnbounded<Received>(new UnboundedChannelOptions { SingleReader = true });
	private DotNetObjectReference<SharedTerminalSocket>? _self;
	private OwnTerminalSocket? _own;
	private int _id;
	private int _holders;
	private WebSocketState _state = WebSocketState.None;

	/// <summary>What the page script answers an attach with; null without the page script's sockets.</summary>
	/// <param name="Heard">For each frame of <paramref name="Backlog"/>, whether a tab has heard it already.</param>
	public sealed record Attachment(int Id, bool Opened, bool Joined, string? Token, int Holders, string[]? Backlog, bool[]? Heard = null);

	public WebSocketState State => _own?.State ?? _state;

	public bool Joined { get; private set; }

	public string? JoinedToken { get; private set; }

	public bool SharedWithOtherTabs => _own is null && _state == WebSocketState.Open && _holders > 1;

	public bool HeardElsewhere { get; private set; }

	public async Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
	{
		_self ??= DotNetObjectReference.Create(this);
		_state = WebSocketState.Connecting;
		Attachment? attached;
		try
		{
			attached = await js.InvokeAsync<Attachment?>("SharpMUSH.SharedTerminal.attach", cancellationToken, key, uri.ToString(), _self, _ticket);
		}
		catch (JSException)
		{
			attached = null;
		}
		catch (OperationCanceledException)
		{
			// The script's attach goes on without us: it is told to give up, or the next attach would join the socket
			// it is still opening and wait on it too.
			_ = AbandonAsync();
			throw;
		}

		if (attached is null)
		{
			_own = new OwnTerminalSocket();
			await _own.ConnectAsync(uri, cancellationToken);
			return;
		}

		_id = attached.Id;
		if (!attached.Opened)
		{
			_state = WebSocketState.Closed;
			throw new WebSocketException("The connection server could not be reached.");
		}

		Joined = attached.Joined;
		JoinedToken = attached.Token;
		_holders = attached.Holders;
		var backlog = attached.Backlog ?? [];
		for (var i = 0; i < backlog.Length; i++)
			_inbox.Writer.TryWrite(new Received(backlog[i], attached.Heard is { } heard && i < heard.Length && heard[i]));
		_state = WebSocketState.Open;
		// Live frames wait in the page script until the backlog is queued ahead of them.
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.SharedTerminal.start", cancellationToken, _id);
		}
		catch (JSException ex)
		{
			_state = WebSocketState.Closed;
			throw new WebSocketException("The shared connection could not start.", ex);
		}
	}

	private async Task AbandonAsync()
	{
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.SharedTerminal.abandon", _ticket);
		}
		catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException)
		{
			// The page is going; so are its attaches.
		}
	}

	/// <summary>A frame from the server, from the worker.</summary>
	/// <param name="heard">Another tab holding the socket alerts for this frame and keeps it in the saved log.</param>
	[JSInvokable]
	public void Message(string text, bool heard) => _inbox.Writer.TryWrite(new Received(text, heard));

	/// <summary>The socket closed: the server went, or the worker closed it.</summary>
	[JSInvokable]
	public void Closed()
	{
		_state = WebSocketState.Closed;
		_inbox.Writer.TryWrite(new Received(null, false));
	}

	/// <summary>How many tabs hold the socket now, this one included.</summary>
	[JSInvokable]
	public void Holders(int count) => _holders = count;

	public async Task SendAsync(string text, CancellationToken cancellationToken)
	{
		if (_own is { } own)
		{
			await own.SendAsync(text, cancellationToken);
			return;
		}
		if (_state != WebSocketState.Open) throw new WebSocketException("The shared connection is not open.");
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.SharedTerminal.send", cancellationToken, _id, text);
		}
		catch (JSException ex)
		{
			// As a socket that failed a send: the caller keeps the line for the next connection.
			throw new WebSocketException("The shared connection did not take the frame.", ex);
		}
	}

	public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
	{
		if (_own is { } own) return await own.ReceiveAsync(cancellationToken);
		var received = await _inbox.Reader.ReadAsync(cancellationToken);
		HeardElsewhere = received.Heard;
		return received.Text;
	}

	public async Task CloseAsync(CancellationToken cancellationToken)
	{
		if (_own is { } own)
		{
			await own.CloseAsync(cancellationToken);
			return;
		}
		await LetGoAsync();
	}

	/// <summary>
	/// The socket stopped answering: dropped at once for every tab that holds it, so none of them goes on talking to
	/// it and the next to connect opens a new one rather than joining the dead one.
	/// </summary>
	public void Abort()
	{
		if (_own is { } own)
		{
			own.Abort();
			return;
		}
		_ = LetGoAsync(drop: true);
	}

	/// <summary>Lets go of this tab's hold at once; the worker closes the socket when no tab holds it any more.</summary>
	private async Task LetGoAsync(bool drop = false)
	{
		if (_state is WebSocketState.Closed or WebSocketState.None) return;
		var id = _id;
		Closed();
		try
		{
			if (drop) await js.InvokeVoidAsync("SharpMUSH.SharedTerminal.drop", id);
			else await js.InvokeVoidAsync("SharpMUSH.SharedTerminal.detach", id, false);
		}
		catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
		{
			// The page is going: the worker lets go of its holds when it stops hearing from it.
		}
	}

	public void Dispose()
	{
		if (_own is { } own) own.Dispose();
		else _ = LetGoAsync();
		_self?.Dispose();
	}
}
