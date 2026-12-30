using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// A socket that died while the page slept (a phone in another app, a network change) still reads open in the
/// browser and carries nothing. The client finds it by asking (a <c>ping</c> the socket server answers with a
/// <c>pong</c>), drops one that does not answer and resumes the session on a new socket; a line typed meanwhile waits
/// for that rather than going into the dead socket. Time is a manual clock throughout.
/// </summary>
public class WebSocketClientLivenessTests
{
	private const string Uri = "ws://game.test/ws";

	private static string Token(string token, params string[] reads) =>
		JsonSerializer.Serialize(new { type = "resumeToken", token, reads });

	/// <summary>
	/// A socket that answers as the socket server does: a hello with a token, a resume with <c>reattached</c> and a
	/// token, a ping with a pong. <see cref="Silent"/> makes it a socket that died without closing: what is sent is
	/// lost, and nothing comes back.
	/// </summary>
	private sealed class FakeSocket(string[] reads) : ITerminalSocket
	{
		private readonly Channel<string?> _inbox = Channel.CreateUnbounded<string?>();
		private WebSocketState _state = WebSocketState.None;

		public ConcurrentQueue<string> Sent { get; } = new();
		public bool Silent { get; set; }

		/// <summary>The socket never opens: a try on a network that changed under it.</summary>
		public bool NeverOpens { get; init; }

		public WebSocketState State => _state;

		public async Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
		{
			if (NeverOpens) await Task.Delay(Timeout.Infinite, cancellationToken);
			_state = WebSocketState.Open;
		}

		public Task SendAsync(string text, CancellationToken cancellationToken)
		{
			Sent.Enqueue(text);
			if (Silent) return Task.CompletedTask;
			using var frame = JsonDocument.Parse(text.StartsWith('{') ? text : "{}");
			var type = frame.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
			switch (type)
			{
				case "hello":
					Push(Token("tok-1", reads));
					break;
				case "resume":
					Push("{\"type\":\"reattached\"}");
					Push(Token("tok-2", reads));
					break;
				case "ping":
					Push(JsonSerializer.Serialize(new { type = "pong", id = frame.RootElement.GetProperty("id").GetString() }));
					break;
			}
			return Task.CompletedTask;
		}

		public void Push(string frame) => _inbox.Writer.TryWrite(frame);

		/// <summary>The server closed the socket.</summary>
		public void CloseFromServer()
		{
			_state = WebSocketState.Closed;
			_inbox.Writer.TryWrite(null);
		}

		public async Task<string?> ReceiveAsync(CancellationToken cancellationToken) => await _inbox.Reader.ReadAsync(cancellationToken);

		public Task CloseAsync(CancellationToken cancellationToken)
		{
			CloseFromServer();
			return Task.CompletedTask;
		}

		public void Abort()
		{
			_state = WebSocketState.Aborted;
			_inbox.Writer.TryWrite(null);
		}

		public void Dispose() { }
	}

	private sealed class Sockets(string[] reads) : ITerminalSocketFactory
	{
		private readonly ConcurrentQueue<FakeSocket> _made = new();

		public FakeSocket[] Made => [.. _made];

		/// <summary>How many of the next sockets never open.</summary>
		public int NeverOpening { get; set; }

		public ITerminalSocket Create(string? key)
		{
			var socket = new FakeSocket(reads) { NeverOpens = NeverOpening-- > 0 };
			_made.Enqueue(socket);
			return socket;
		}
	}

	private sealed class FakePage : IPageLifecycle
	{
		public bool Online { get; private set; } = true;
		public bool Visible { get; set; } = true;
		public event Action? Returned;
		public event Action? OnlineChanged;
		public void Start() { }
		public void Return() => Returned?.Invoke();

		public void SetOnline(bool online)
		{
			Online = online;
			OnlineChanged?.Invoke();
		}
	}

	private sealed record Harness(WebSocketClientService Client, Sockets Sockets, FakePage Page, ManualTime Time,
		ConcurrentQueue<ConnectionPhase> Phases) : IAsyncDisposable
	{
		public FakeSocket Socket(int index) => Sockets.Made[index];

		public static string[] Pings(FakeSocket socket) => [.. socket.Sent.Where(f => f.Contains("\"type\":\"ping\""))];

		public static string[] Lines(FakeSocket socket) => [.. socket.Sent.Where(f => f.Contains("\"type\":\"line\""))];

		/// <summary>Moves the clock on a little at a time until <paramref name="condition"/> holds, as a page's timers would.</summary>
		public async Task<bool> AdvanceUntilAsync(Func<bool> condition, TimeSpan step, int steps = 200)
		{
			for (var i = 0; i < steps; i++)
			{
				if (condition()) return true;
				Time.Advance(step);
				await Task.Delay(5);
			}
			return condition();
		}

		public async ValueTask DisposeAsync() => await Client.DisposeAsync();
	}

	private static async Task<Harness> ConnectedAsync(params string[] reads)
	{
		reads = reads.Length == 0 ? ["line", "naws", "ttype", "environ", "oob", "ping"] : reads;
		var sockets = new Sockets(reads);
		var page = new FakePage();
		var time = new ManualTime();
		var client = new WebSocketClientService(NullLogger<WebSocketClientService>.Instance, new TerminalResumeStore(new FakeResumeJs()),
			sockets: sockets, page: page, time: time);
		var phases = new ConcurrentQueue<ConnectionPhase>();
		client.StatusChanged += () => phases.Enqueue(client.Status.Phase);
		await client.ConnectAsync(Uri);
		// The token frame says what the socket server reads; nothing is asked until it has come.
		await Eventually.TrueAsync(() => client.ReadsControl("line"));
		return new Harness(client, sockets, page, time, phases);
	}

	[Test]
	public async Task A_first_connect_that_cannot_reach_the_server_keeps_trying_rather_than_failing()
	{
		var sockets = new Sockets(["line", "naws", "ttype", "environ", "oob", "ping"]) { NeverOpening = 1 };
		var page = new FakePage();
		var time = new ManualTime();
		await using var client = new WebSocketClientService(NullLogger<WebSocketClientService>.Instance,
			new TerminalResumeStore(new FakeResumeJs()), sockets: sockets, page: page, time: time);
		var h = new Harness(client, sockets, page, time, new ConcurrentQueue<ConnectionPhase>());

		var connecting = client.ConnectAsync(Uri);
		await h.AdvanceUntilAsync(() => connecting.IsCompleted, TimeSpan.FromSeconds(1), steps: 15);
		await connecting;
		await Assert.That(client.Deferred).IsTrue().Because("the connect is left to the reconnect, not thrown at the player");
		await Assert.That(client.Status.Recovering).IsTrue();

		await Assert.That(await h.AdvanceUntilAsync(() => client.IsConnected, TimeSpan.FromSeconds(1))).IsTrue();
		await Assert.That(await Eventually.TrueAsync(() => client.Status.Phase == ConnectionPhase.Connected)).IsTrue();
		await Assert.That(sockets.Made.Length).IsEqualTo(2);
	}

	[Test]
	public async Task A_quiet_socket_is_asked_whether_it_works_and_kept_when_it_answers()
	{
		await using var h = await ConnectedAsync();

		h.Time.Advance(TimeSpan.FromSeconds(24));
		await Task.Delay(20);
		await Assert.That(Harness.Pings(h.Socket(0))).IsEmpty().Because("a socket is asked only once it has been quiet a while");

		h.Time.Advance(TimeSpan.FromSeconds(1));
		await Assert.That(await Eventually.TrueAsync(() => Harness.Pings(h.Socket(0)).Length == 1)).IsTrue();
		await h.AdvanceUntilAsync(() => false, TimeSpan.FromSeconds(1), steps: 15);

		await Assert.That(h.Sockets.Made.Length).IsEqualTo(1).Because("it answered, so it is kept");
		await Assert.That(h.Client.Status.Phase).IsEqualTo(ConnectionPhase.Connected);
	}

	[Test]
	public async Task A_control_frame_sent_while_a_quiet_socket_is_asked_goes_out_once_it_answers()
	{
		await using var h = await ConnectedAsync();
		h.Socket(0).Silent = true;

		h.Time.Advance(TimeSpan.FromSeconds(25));
		await Assert.That(await Eventually.TrueAsync(() => Harness.Pings(h.Socket(0)).Length == 1)).IsTrue();
		const string naws = "{\"type\":\"naws\",\"cols\":100,\"rows\":40}";
		await h.Client.SendControlAsync(naws);
		await Assert.That(h.Socket(0).Sent).DoesNotContain(naws).Because("it waits for the answer");

		using var ping = JsonDocument.Parse(Harness.Pings(h.Socket(0))[0]);
		h.Socket(0).Push(JsonSerializer.Serialize(new { type = "pong", id = ping.RootElement.GetProperty("id").GetString() }));

		await Assert.That(await Eventually.TrueAsync(() => h.Socket(0).Sent.Contains(naws))).IsTrue();
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(1);
	}

	[Test]
	public async Task A_hidden_page_does_not_ask_and_asks_at_once_when_it_is_back()
	{
		await using var h = await ConnectedAsync();
		h.Page.Visible = false;

		await h.AdvanceUntilAsync(() => false, TimeSpan.FromSeconds(5), steps: 20);
		await Assert.That(Harness.Pings(h.Socket(0))).IsEmpty()
			.Because("a hidden page's timers run late, so its answers would be judged late");

		h.Page.Visible = true;
		h.Page.Return();
		await Assert.That(await Eventually.TrueAsync(() => Harness.Pings(h.Socket(0)).Length == 1)).IsTrue();
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(1);
	}

	[Test]
	public async Task A_socket_that_stops_answering_is_dropped_and_the_session_resumed_on_a_new_one()
	{
		await using var h = await ConnectedAsync();
		var reattached = 0;
		h.Client.Reattached += (_, _) => reattached++;
		h.Socket(0).Silent = true;

		// The socket is open before the server has answered the resume; the phase changes once it has.
		await Assert.That(await h.AdvanceUntilAsync(() => h.Sockets.Made.Length == 2 && h.Client.Status.Phase == ConnectionPhase.Connected, TimeSpan.FromSeconds(1)))
			.IsTrue().Because("an unanswered ping drops the socket and a reconnect follows");

		await Assert.That(await Eventually.TrueAsync(() => h.Socket(0).State == WebSocketState.Aborted)).IsTrue()
			.Because("the reconnect can be done before the old socket is aborted");
		await Assert.That(h.Socket(1).Sent.First()).Contains("\"type\":\"resume\"").Because("the session is resumed, not logged into again");
		await Assert.That(reattached).IsEqualTo(1);
		await Assert.That(h.Phases.ToArray()).Contains(ConnectionPhase.Reconnecting);
		await Assert.That(h.Client.Status.Phase).IsEqualTo(ConnectionPhase.Connected);
	}

	[Test]
	public async Task A_line_typed_as_the_page_comes_back_waits_for_the_check_and_goes_on_the_next_socket()
	{
		await using var h = await ConnectedAsync();
		// The phone was in another app: the socket died and the page heard nothing.
		h.Time.Advance(TimeSpan.FromSeconds(6));
		h.Socket(0).Silent = true;

		h.Page.Return();
		await Assert.That(await Eventually.TrueAsync(() => Harness.Pings(h.Socket(0)).Length == 1)).IsTrue()
			.Because("coming back asks at once");
		await h.Client.SendAsync("say I'm back");

		await Assert.That(Harness.Lines(h.Socket(0))).IsEmpty().Because("the line waits for the socket to answer");
		await Assert.That(h.Client.Status.Queued).IsEqualTo(1);

		h.Time.Advance(TimeSpan.FromSeconds(1));
		await Assert.That(await Eventually.TrueAsync(() => h.Client.Status.Phase == ConnectionPhase.Checking)).IsTrue()
			.Because("a slow answer is shown");

		await Assert.That(await h.AdvanceUntilAsync(() => Harness.Lines(h.Sockets.Made.ElementAtOrDefault(1) ?? h.Socket(0)).Length == 1
			&& h.Sockets.Made.Length == 2, TimeSpan.FromMilliseconds(500))).IsTrue();
		await Assert.That(Harness.Lines(h.Socket(1)).Single()).Contains("say I'm back");
		await Assert.That(Harness.Lines(h.Socket(0))).IsEmpty().Because("nothing was written into the dead socket");
		await Assert.That(h.Client.Status.Queued).IsEqualTo(0);
	}

	[Test]
	public async Task Coming_back_to_a_working_socket_shows_no_check_and_sends_at_once()
	{
		await using var h = await ConnectedAsync();
		h.Time.Advance(TimeSpan.FromSeconds(6));

		h.Page.Return();
		await h.Client.SendAsync("look");

		await Assert.That(await Eventually.TrueAsync(() => Harness.Lines(h.Socket(0)).Length == 1)).IsTrue();
		await Assert.That(Harness.Pings(h.Socket(0)).Length).IsEqualTo(1);
		await Assert.That(h.Phases.ToArray()).DoesNotContain(ConnectionPhase.Checking).Because("a prompt answer is not worth a flicker");
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(1);
	}

	[Test]
	public async Task While_offline_a_reconnect_waits_for_the_network_and_tries_as_soon_as_it_is_back()
	{
		await using var h = await ConnectedAsync();
		h.Page.SetOnline(false);
		h.Socket(0).CloseFromServer();

		await Assert.That(await h.AdvanceUntilAsync(() => h.Client.Status.Phase == ConnectionPhase.Offline, TimeSpan.FromSeconds(1)))
			.IsTrue();
		var made = h.Sockets.Made.Length;
		await h.AdvanceUntilAsync(() => false, TimeSpan.FromSeconds(1), steps: 30);
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(made).Because("no tries are spent while there is no network");

		h.Page.SetOnline(true);
		await Assert.That(await Eventually.TrueAsync(() => h.Client.IsConnected)).IsTrue()
			.Because("the network coming back starts the next try at once, with no clock moved");
		await Assert.That(await Eventually.TrueAsync(() => h.Client.Status.Phase == ConnectionPhase.Connected)).IsTrue();
	}

	[Test]
	public async Task Try_now_starts_the_next_reconnect_at_once()
	{
		await using var h = await ConnectedAsync();
		h.Socket(0).CloseFromServer();
		await Assert.That(await Eventually.TrueAsync(() => h.Client.Status is { Phase: ConnectionPhase.Reconnecting, NextAttempt: not null }))
			.IsTrue();

		await h.Client.RetryNowAsync();

		await Assert.That(await Eventually.TrueAsync(() => h.Client.IsConnected)).IsTrue();
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(2);
	}

	[Test]
	public async Task Try_now_gives_up_a_try_whose_socket_never_opens_and_starts_another()
	{
		await using var h = await ConnectedAsync();
		h.Sockets.NeverOpening = 1;
		h.Socket(0).CloseFromServer();
		await Assert.That(await h.AdvanceUntilAsync(() => h.Sockets.Made.Length == 2, TimeSpan.FromMilliseconds(250))).IsTrue();

		await h.Client.RetryNowAsync();

		// Well before the try would have timed out by itself.
		await Assert.That(await Eventually.TrueAsync(() => h.Client.IsConnected)).IsTrue();
		await Assert.That(h.Sockets.Made.Length).IsEqualTo(3);
	}

	[Test]
	public async Task A_socket_server_that_reads_no_ping_is_never_sent_one()
	{
		await using var h = await ConnectedAsync("line", "naws", "ttype", "environ");
		h.Time.Advance(TimeSpan.FromSeconds(6));
		h.Page.Return();
		await h.AdvanceUntilAsync(() => false, TimeSpan.FromSeconds(5), steps: 20);
		await h.Client.SendAsync("look");

		await Assert.That(Harness.Pings(h.Socket(0))).IsEmpty().Because("an older socket server would run it as a command");
		await Assert.That(await Eventually.TrueAsync(() => Harness.Lines(h.Socket(0)).Length == 1)).IsTrue();
	}
}

/// <summary>A clock that moves only when told, firing the timers made on it as it passes them.</summary>
internal sealed class ManualTime : TimeProvider
{
	private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
	private readonly Lock _gate = new();
	private readonly List<ManualTimer> _timers = [];
	private long _ticks;

	public override long TimestampFrequency => TimeSpan.TicksPerSecond;

	public override long GetTimestamp()
	{
		lock (_gate) return _ticks;
	}

	public override DateTimeOffset GetUtcNow()
	{
		lock (_gate) return Epoch + TimeSpan.FromTicks(_ticks);
	}

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		var timer = new ManualTimer(this, callback, state);
		timer.Change(dueTime, period);
		return timer;
	}

	public void Advance(TimeSpan by)
	{
		long target;
		lock (_gate) target = _ticks + by.Ticks;
		while (true)
		{
			ManualTimer? next;
			lock (_gate)
			{
				next = _timers.Where(t => t.Due is { } due && due <= target).MinBy(t => t.Due);
				if (next is null)
				{
					_ticks = target;
					return;
				}
				_ticks = Math.Max(_ticks, next.Due!.Value);
				next.Due = next.Period > 0 ? _ticks + next.Period : null;
			}
			next.Fire();
		}
	}

	private sealed class ManualTimer(ManualTime clock, TimerCallback callback, object? state) : ITimer
	{
		public long? Due { get; set; }
		public long Period { get; private set; }

		public void Fire() => callback(state);

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			lock (clock._gate)
			{
				Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._ticks + dueTime.Ticks;
				Period = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
				if (!clock._timers.Contains(this)) clock._timers.Add(this);
			}
			return true;
		}

		public void Dispose()
		{
			lock (clock._gate) clock._timers.Remove(this);
		}

		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}
}
