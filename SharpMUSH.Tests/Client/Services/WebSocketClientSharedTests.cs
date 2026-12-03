using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// A tab joining a session another tab of the browser holds open on a shared socket (<see cref="ITerminalSocket.Joined"/>):
/// it sends no first frame and no login, reads the session's frames from the backlog, and lets go of the socket
/// rather than ending the session while another tab holds it.
/// </summary>
public class WebSocketClientSharedTests
{
	private static readonly TerminalIdentity Alice = new("alice", "#5:100");
	private static readonly string AliceKey = TerminalResumeStore.KeyFor("play", Alice);

	private static string Seq(long seq, string data) => JsonSerializer.Serialize(new { type = "seq", seq, data });
	private static string Token(string token) => JsonSerializer.Serialize(new { type = "resumeToken", token });

	/// <summary>A socket already open in another tab, with the frames that tab's session has had.</summary>
	private sealed class JoinedSocket(string? token, IEnumerable<string> backlog, int holders = 2) : ITerminalSocket
	{
		private readonly Channel<string?> _inbox = Channel.CreateUnbounded<string?>();
		private WebSocketState _state = WebSocketState.None;

		public List<string> Sent { get; } = [];
		public bool LetGo { get; private set; }
		public WebSocketState State => _state;
		public bool Joined => true;
		public string? JoinedToken => token;
		public bool SharedWithOtherTabs => _state == WebSocketState.Open && holders > 1;

		public Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
		{
			foreach (var frame in backlog) _inbox.Writer.TryWrite(frame);
			_state = WebSocketState.Open;
			return Task.CompletedTask;
		}

		public void Push(string frame) => _inbox.Writer.TryWrite(frame);

		public Task SendAsync(string text, CancellationToken cancellationToken)
		{
			lock (Sent) Sent.Add(text);
			return Task.CompletedTask;
		}

		public async Task<string?> ReceiveAsync(CancellationToken cancellationToken) => await _inbox.Reader.ReadAsync(cancellationToken);

		public Task CloseAsync(CancellationToken cancellationToken)
		{
			LetGo = true;
			_state = WebSocketState.Closed;
			_inbox.Writer.TryWrite(null);
			return Task.CompletedTask;
		}

		public void Abort() => _ = CloseAsync(CancellationToken.None);

		public void Dispose() { }
	}

	private sealed class Factory(ITerminalSocket socket) : ITerminalSocketFactory
	{
		public string? Key { get; private set; }

		public ITerminalSocket Create(string? key)
		{
			Key = key;
			return socket;
		}
	}

	private static (WebSocketClientService Client, List<string> Surfaced, Factory Factory) NewClient(FakeResumeJs js, JoinedSocket socket)
	{
		var factory = new Factory(socket);
		var client = new WebSocketClientService(NullLogger<WebSocketClientService>.Instance, new TerminalResumeStore(js), sockets: factory);
		var surfaced = new List<string>();
		client.MessageReceived += (_, message) => { lock (surfaced) surfaced.Add(message); };
		return (client, surfaced, factory);
	}

	private static string[] Snapshot(List<string> list)
	{
		lock (list) return [.. list];
	}

	[Test]
	public async Task A_tab_joining_a_session_sends_no_first_frame_and_reads_its_backlog()
	{
		var js = new FakeResumeJs { Reloaded = false };
		var socket = new JoinedSocket("tok-1", [Token("tok-1"), Seq(1, "one"), Seq(2, "two")]);
		var (client, surfaced, factory) = NewClient(js, socket);

		await client.ConnectAsync("ws://game.test/ws", Alice, signIn: true);

		await Assert.That(client.Resumed).IsTrue().Because("the session is logged in, or about to be, by the tab that opened it");
		await Assert.That(client.IsConnected).IsTrue();
		await Assert.That(await Eventually.TrueAsync(() => Snapshot(surfaced).Length == 2)).IsTrue();
		await Assert.That(Snapshot(surfaced)).IsEquivalentTo(["one", "two"]);
		await Assert.That(socket.Sent).IsEmpty().Because("the first frame went from the tab that opened the socket");
		await Assert.That(factory.Key).IsEqualTo("ws://game.test/ws|play|alice|#5:100");

		await client.SendAsync("say hi");
		await Assert.That(socket.Sent.Single()).Contains("say hi");
		await client.DisposeAsync();
	}

	[Test]
	public async Task A_tab_coming_back_to_a_session_it_showed_restores_its_screen_and_skips_what_it_showed()
	{
		var js = new FakeResumeJs();
		js.Seed(AliceKey, "{\"token\":\"tok-1\",\"lastSeq\":2}");
		var socket = new JoinedSocket("tok-1", [Token("tok-1"), Seq(1, "one"), Seq(2, "two"), Seq(3, "three")]);
		var (client, surfaced, _) = NewClient(js, socket);
		var reattached = 0;
		client.Reattached += (_, _) => reattached++;

		await client.ConnectAsync("ws://game.test/ws", Alice);

		await Assert.That(reattached).IsEqualTo(1).Because("the screen the page kept comes back first, as on a resume");
		await Assert.That(await Eventually.TrueAsync(() => Snapshot(surfaced).Length == 1)).IsTrue();
		await Assert.That(Snapshot(surfaced)).IsEquivalentTo(["three"]);
		await client.DisposeAsync();
	}

	[Test]
	public async Task A_tab_joining_another_session_than_the_one_it_kept_shows_that_session_from_its_start()
	{
		var js = new FakeResumeJs();
		js.Seed(AliceKey, "{\"token\":\"tok-old\",\"lastSeq\":40}");
		var socket = new JoinedSocket("tok-new", [Token("tok-new"), Seq(1, "one"), Seq(2, "two")]);
		var (client, surfaced, _) = NewClient(js, socket);
		var reattached = 0;
		client.Reattached += (_, _) => reattached++;

		await client.ConnectAsync("ws://game.test/ws", Alice);

		await Assert.That(reattached).IsEqualTo(0);
		await Assert.That(await Eventually.TrueAsync(() => Snapshot(surfaced).Length == 2)).IsTrue()
			.Because("its frames count from 1, so the 40 the page kept must not swallow them");
		await Assert.That(Snapshot(surfaced)).IsEquivalentTo(["one", "two"]);
		await client.DisposeAsync();
	}

	[Test]
	public async Task Another_tab_holding_the_session_is_known_and_disconnecting_only_lets_go()
	{
		var js = new FakeResumeJs { Reloaded = false };
		var socket = new JoinedSocket("tok-1", [Token("tok-1")], holders: 2);
		var (client, _, _) = NewClient(js, socket);

		await client.ConnectAsync("ws://game.test/ws", Alice);
		await Assert.That(client.SharedWithOtherTabs).IsTrue();

		await client.DisconnectAsync();

		await Assert.That(socket.LetGo).IsTrue();
		await Assert.That(socket.Sent).IsEmpty().Because("leaving sends nothing: the other tab plays on");
	}

	[Test]
	public async Task A_connection_without_an_identity_is_never_shared()
	{
		var js = new FakeResumeJs { Reloaded = false };
		var socket = new JoinedSocket(null, []);
		var (client, _, factory) = NewClient(js, socket);

		await client.ConnectAsync("ws://game.test/ws");

		await Assert.That(factory.Key).IsNull().Because("a guest or a typed login keeps a socket of its own");
		await client.DisposeAsync();
	}
}
