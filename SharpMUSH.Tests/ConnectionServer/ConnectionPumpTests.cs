using SharpMUSH.SocketServer.Models;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Tests.ConnectionServer.TestSchedulers;

namespace SharpMUSH.Tests.ConnectionServer;

public class ConnectionPumpTests
{
	private sealed class FakeTransport(params string?[] frames) : IDuplexTransport
	{
		private readonly Queue<string?> _frames = new(frames);
		public List<byte[]> Sent { get; } = [];
		public bool Closed { get; private set; }
		public string Kind => "fake";
		public string RemoteIp => "1.2.3.4";
		public string Hostname => "host";
		public bool IsSecure => false;

		public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
		{
			Sent.Add(data.ToArray());
			return Task.CompletedTask;
		}

		public Task<string?> ReceiveTextAsync(CancellationToken ct)
			=> Task.FromResult(_frames.Count > 0 ? _frames.Dequeue() : null);

		public Task CloseAsync(CancellationToken ct = default)
		{
			Closed = true;
			return Task.CompletedTask;
		}
	}

	// A transport that plays its frames, then — once, when the socket drains (before it reports the
	// drop with null) — runs an injected callback. Used to interleave a "connection-steal" by a newer
	// pump into the exact window between this pump's receive loop ending and its finally running.
	private sealed class DrainCallbackTransport(Func<Task> onDrain, params string?[] frames) : IDuplexTransport
	{
		private readonly Queue<string?> _frames = new(frames);
		private bool _fired;
		public List<byte[]> Sent { get; } = [];
		public bool Closed { get; private set; }
		public bool FailSends { get; set; }
		public string Kind => "fake";
		public string RemoteIp => "1.2.3.4";
		public string Hostname => "host";
		public bool IsSecure => false;

		public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
		{
			if (FailSends) return Task.FromException(new IOException("socket gone"));
			Sent.Add(data.ToArray());
			return Task.CompletedTask;
		}

		public async Task<string?> ReceiveTextAsync(CancellationToken ct)
		{
			if (_frames.Count > 0) return _frames.Dequeue();
			if (!_fired) { _fired = true; await onDrain(); }
			return null;
		}

		public Task CloseAsync(CancellationToken ct = default)
		{
			Closed = true;
			return Task.CompletedTask;
		}
	}

	// A replay store that honours its cancellation token (like the real JetStream store, whose
	// PublishAsync throws when the token is canceled), so a canceled token in the output path is observable.
	private sealed class CtHonoringReplayStore : ITerminalReplayStore
	{
		public List<byte[]> Appended { get; } = [];
		private long _seq;

		public ValueTask<(long Seq, byte[] Wrapped)> AppendAsync(string session, byte[] rawUtf8, CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();
			var seq = ++_seq;
			var wrapped = SeqEnvelope.Wrap(seq, rawUtf8);
			Appended.Add(wrapped);
			return ValueTask.FromResult((seq, wrapped));
		}

		public ValueTask<ReplayOpening> OpenAsync(string session, long lastSeq, CancellationToken ct = default)
			=> new TerminalReplayStore().OpenAsync(session, 0, ct);

		public ValueTask<RecallOpening> OpenRecallAsync(string session, long lastSeq, CancellationToken ct = default)
			=> new TerminalReplayStore().OpenRecallAsync(session, 0, ct);

		public ValueTask DropAsync(string session, CancellationToken ct = default) => ValueTask.CompletedTask;
	}

	// Records which sessions were dropped, to prove end-of-session cleanup fires.
	private sealed class DropRecordingReplayStore : ITerminalReplayStore
	{
		public List<string> Dropped { get; } = [];
		private long _seq;

		public ValueTask<(long Seq, byte[] Wrapped)> AppendAsync(string session, byte[] rawUtf8, CancellationToken ct = default)
		{
			var seq = ++_seq;
			return ValueTask.FromResult((seq, SeqEnvelope.Wrap(seq, rawUtf8)));
		}

		public ValueTask<ReplayOpening> OpenAsync(string session, long lastSeq, CancellationToken ct = default)
			=> new TerminalReplayStore().OpenAsync(session, 0, ct);

		public ValueTask<RecallOpening> OpenRecallAsync(string session, long lastSeq, CancellationToken ct = default)
			=> new TerminalReplayStore().OpenRecallAsync(session, 0, ct);

		public ValueTask DropAsync(string session, CancellationToken ct = default)
		{
			Dropped.Add(session);
			return ValueTask.CompletedTask;
		}
	}

	private static ConnectionPump MakePump(
		IMessageBus bus,
		IConnectionServerService conn,
		IDescriptorGeneratorService desc,
		ITerminalReplayStore? replay = null,
		IResumeTokenStore? resume = null,
		SessionSinkRegistry? registry = null,
		DetachedSessionTracker? tracker = null,
		OutputSettingsHolder? settings = null)
		=> new(
			NullLogger<ConnectionPump>.Instance,
			conn,
			bus,
			desc,
			replay ?? new TerminalReplayStore(),
			resume ?? new ResumeTokenService(),
			registry ?? new SessionSinkRegistry(),
			tracker ?? new DetachedSessionTracker(new ManualScheduler()),
			TimeSpan.FromSeconds(120),
			settings: settings);

	[Test]
	public async Task Publishes_input_frame_then_detaches_on_close()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var tracker = new DetachedSessionTracker(new ManualScheduler());
		var pump = MakePump(bus, conn, desc, tracker: tracker);
		var transport = new FakeTransport("{\"type\":\"hello\"}", "look", null);

		await pump.RunAsync(transport, candidateHandle: 42, CancellationToken.None);

		await bus.Received(1).Publish(
			Arg.Is<WebSocketInputMessage>(m => m.Handle == 42 && m.Input == "look"),
			Arg.Any<CancellationToken>());
		// Drop now DETACHES rather than disconnecting immediately.
		await conn.DidNotReceive().DisconnectAsync(42);
		await Assert.That(tracker.IsDetached(42)).IsTrue();
		// The engine is told, so the held session stops counting as online.
		await bus.Received(1).Publish(
			Arg.Is<SessionDetachedMessage>(m => m.Handle == 42 && m.HeldUntil != default),
			Arg.Any<CancellationToken>());
	}

	[Test]
	[Arguments("{\"type\":\"environ\",\"vars\":{}}")]
	[Arguments("{\"type\":\"environ\",\"vars\":{\"TZ\":5}}")]
	[Arguments("{\"type\":\"environ\",\"vars\":{\"TZ\":\"\"}}")]
	[Arguments("{\"type\":\"environ\",\"vars\":")]
	[Arguments("{\"type\":\"environ\"} trailing")]
	public async Task Malformed_environment_control_never_becomes_a_command(string frame)
	{
		var bus = Substitute.For<IMessageBus>();
		var pump = MakePump(bus, Substitute.For<IConnectionServerService>(), Substitute.For<IDescriptorGeneratorService>());
		await pump.RunAsync(new FakeTransport("{\"type\":\"hello\"}", frame), 42, CancellationToken.None);

		await bus.DidNotReceive().Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());
		await bus.DidNotReceive().Publish(Arg.Any<ClientTimeZoneMessage>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_ping_is_answered_on_the_socket_and_never_reaches_the_game()
	{
		var bus = Substitute.For<IMessageBus>();
		var pump = MakePump(bus, Substitute.For<IConnectionServerService>(), Substitute.For<IDescriptorGeneratorService>());
		var transport = new FakeTransport("{\"type\":\"hello\"}", "{\"type\":\"ping\",\"id\":\"7\"}");
		await pump.RunAsync(transport, 42, CancellationToken.None);

		var sent = transport.Sent.Select(Encoding.UTF8.GetString).ToArray();
		await Assert.That(sent).Contains("{\"type\":\"pong\",\"id\":\"7\"}")
			.Because("a browser cannot see the WebSocket's own pings, so it asks, and hears back on the same socket");
		await bus.DidNotReceive().Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());
		await bus.DidNotReceive().Publish(Arg.Any<GMCPSignalMessage>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Environment_control_updates_metadata_without_admitting_a_command()
	{
		var bus = Substitute.For<IMessageBus>();
		var pump = MakePump(bus, Substitute.For<IConnectionServerService>(), Substitute.For<IDescriptorGeneratorService>());
		await pump.RunAsync(new FakeTransport("{\"type\":\"hello\"}",
			"{\"type\":\"environ\",\"vars\":{\"TZ\":\"America/Chicago\"}}"), 42, CancellationToken.None);

		await bus.Received(1).Publish(Arg.Is<ClientTimeZoneMessage>(m => m.Handle == 42 && m.Zone == "America/Chicago"), Arg.Any<CancellationToken>());
		await bus.DidNotReceive().Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Fragmented_environment_and_adjacent_commands_keep_their_message_boundaries()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		using var client = new TcpClient();
		var accept = listener.AcceptTcpClientAsync(timeout.Token);
		await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
		using var server = await accept;
		using var browserSocket = WebSocket.CreateFromStream(client.GetStream(), false, null, Timeout.InfiniteTimeSpan);
		using var gatewaySocket = WebSocket.CreateFromStream(server.GetStream(), true, null, Timeout.InfiniteTimeSpan);
		var bus = Substitute.For<IMessageBus>();
		var pump = MakePump(bus, Substitute.For<IConnectionServerService>(), Substitute.For<IDescriptorGeneratorService>());
		var running = pump.RunAsync(new WebSocketTransport(gatewaySocket, "127.0.0.1", "localhost"), 42, timeout.Token);

		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"hello\"}"), WebSocketMessageType.Text, true, timeout.Token);
		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"envi"), WebSocketMessageType.Text, false, timeout.Token);
		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("ron\",\"vars\":{\"TZ\":\"America/Chicago\"}}"), WebSocketMessageType.Text, true, timeout.Token);
		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("say {\"type\":\"environ\"}"), WebSocketMessageType.Text, true, timeout.Token);
		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"chat\",\"text\":\"hello\"}"), WebSocketMessageType.Text, true, timeout.Token);
		await browserSocket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"line\",\"text\":\"{\\\"type\\\":\\\"chat\\\"}\"}"), WebSocketMessageType.Text, true, timeout.Token);
		await browserSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
		await running.WaitAsync(timeout.Token);

		await bus.Received(1).Publish(Arg.Is<ClientTimeZoneMessage>(m => m.Zone == "America/Chicago"), Arg.Any<CancellationToken>());
		await bus.Received(2).Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());
		await bus.Received(1).Publish(Arg.Is<WebSocketInputMessage>(m => m.Input == "say {\"type\":\"environ\"}"), Arg.Any<CancellationToken>());
		// A frame of a type this server does not read (a newer portal's) is dropped; a line frame carries JSON as text.
		await bus.DidNotReceive().Publish(Arg.Is<WebSocketInputMessage>(m => m.Input == "{\"type\":\"chat\",\"text\":\"hello\"}"), Arg.Any<CancellationToken>());
		await bus.Received(1).Publish(Arg.Is<WebSocketInputMessage>(m => m.Input == "{\"type\":\"chat\"}"), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Environment_frames_after_resume_update_the_original_handle_without_commands()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = new ConnectionServerService(NullLogger<ConnectionServerService>.Instance, bus);
		var resume = new ResumeTokenService();
		var registry = new SessionSinkRegistry();
		var pump = MakePump(bus, conn, Substitute.For<IDescriptorGeneratorService>(), resume: resume, registry: registry);
		await pump.RunAsync(new FakeTransport("{\"type\":\"hello\"}"), 42, CancellationToken.None);
		var token = await resume.MintAsync(42, registry.Get(42)!.SessionId);
		var reconnect = new FakeTransport($"{{\"type\":\"resume\",\"token\":\"{token}\",\"lastSeq\":0}}",
			"{\"type\":\"environ\",\"vars\":{\"TZ\":\"America/Chicago\"}}", "{\"type\":\"environ\",\"vars\":{}}");

		await pump.RunAsync(reconnect, 99, CancellationToken.None);

		await Assert.That(reconnect.Sent.Any(b => Encoding.UTF8.GetString(b).Contains("reattached"))).IsTrue();
		await bus.Received(1).Publish(Arg.Is<ClientTimeZoneMessage>(m => m.Handle == 42 && m.Zone == "America/Chicago"), Arg.Any<CancellationToken>());
		await bus.DidNotReceive().Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Forced_disconnect_sends_bye_before_closing_the_socket()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();

		// Capture the forced-disconnect action the pump hands to RegisterAsync (what DisconnectAsync runs
		// on QUIT / ban / @boot).
		Action? forcedDisconnect = null;
		_ = conn.RegisterAsync(
			Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Do<Action>(a => forcedDisconnect = a),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());

		var pump = MakePump(bus, conn, desc);
		// Fire the captured forced-disconnect while the socket is still attached to the sink (before the
		// receive loop drains and the finally detaches), mirroring an engine-initiated QUIT.
		var transport = new DrainCallbackTransport(() => { forcedDisconnect!(); return Task.CompletedTask; },
			"{\"type\":\"hello\"}");

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		// The last frame the client saw before the close is the {"type":"bye"} logout notice, so it knows to
		// stop auto-reconnecting.
		await Assert.That(transport.Closed).IsTrue();
		var last = System.Text.Encoding.UTF8.GetString(transport.Sent[^1]);
		await Assert.That(last).Contains("\"type\":\"bye\"");
	}

	[Test]
	public async Task A_failed_send_announces_the_held_session()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var tracker = new DetachedSessionTracker(new ManualScheduler());
		Func<byte[], ValueTask>? output = null;
		_ = conn.RegisterAsync(
			Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Do<Func<byte[], ValueTask>>(o => output = o), Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());

		var pump = MakePump(bus, conn, desc, tracker: tracker);
		DrainCallbackTransport? transport = null;
		// The socket dies on a send while the pump is still reading, so the output path detaches it first.
		transport = new DrainCallbackTransport(async () =>
		{
			transport!.FailSends = true;
			await output!("hi"u8.ToArray());
		}, "{\"type\":\"hello\"}");

		await pump.RunAsync(transport, candidateHandle: 42, CancellationToken.None);

		await Assert.That(tracker.IsDetached(42)).IsTrue();
		await bus.Received(1).Publish(
			Arg.Is<SessionDetachedMessage>(m => m.Handle == 42 && m.HeldUntil != default),
			Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task First_frame_that_merely_contains_hello_is_published_not_swallowed()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var pump = MakePump(bus, conn, desc);
		// A real first command whose text contains the substring "hello" (with quotes) — NOT the
		// {"type":"hello"} handshake. It must reach the game, not be misread as the hello frame and dropped.
		var transport = new FakeTransport("say \"hello\"", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		await bus.Received(1).Publish(
			Arg.Is<WebSocketInputMessage>(m => m.Handle == 7 && m.Input == "say \"hello\""),
			Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Output_still_buffers_after_the_connection_token_is_canceled()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new CtHonoringReplayStore();

		Func<byte[], ValueTask>? output = null;
		_ = conn.RegisterAsync(
			Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Do<Func<byte[], ValueTask>>(o => output = o),
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(), Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());

		var pump = MakePump(bus, conn, desc, replay);
		using var cts = new CancellationTokenSource();
		var transport = new FakeTransport("{\"type\":\"hello\"}", null);

		await pump.RunAsync(transport, candidateHandle: 7, cts.Token);

		// The socket dropped: RequestAborted (the connection token) is now canceled. Engine output during
		// the detached grace window must STILL be buffered for replay — the output path must not be
		// coupled to the dropped socket's cancellation token.
		cts.Cancel();
		await output!(System.Text.Encoding.UTF8.GetBytes("engine output"));

		await Assert.That(replay.Appended).IsNotEmpty();
	}

	[Test]
	public async Task Resume_to_dead_does_not_replay_without_a_current_session()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new TerminalReplayStore();
		var resume = new ResumeTokenService();

		// A now-DEAD session under handle 5 (conn.Get(5) is null → the rebind path fails, resume-to-dead
		// fires). Its buffered output lives under a per-incarnation session id, and its token carries that id.
		const string deadSession = "dead-incarnation";
		await replay.AppendAsync(deadSession, System.Text.Encoding.UTF8.GetBytes("one")); // seq 1
		await replay.AppendAsync(deadSession, System.Text.Encoding.UTF8.GetBytes("two")); // seq 2
		var deadToken = await resume.MintAsync(5, deadSession);

		var pump = MakePump(bus, conn, desc, replay, resume);
		// The client reconnects onto the SAME, now-recycled handle 5 with the dead session's token.
		var transport = new FakeTransport($"{{\"type\":\"resume\",\"token\":\"{deadToken}\",\"lastSeq\":1}}", null);

		await pump.RunAsync(transport, candidateHandle: 5, CancellationToken.None);

		// A token alone cannot reveal history after its session is gone or revoked.
		var seqs = transport.Sent
			.Where(b => SeqEnvelope.TryReadSeq(b, out _))
			.Select(SeqEnvelope.ReadSeq)
			.ToArray();
		await Assert.That(seqs).IsEmpty();

		// The consumed token is spent (single-use), so a retry can't re-fetch the buffer.
		var (stillValid, _, _) = await resume.TryResolveAsync(deadToken);
		await Assert.That(stillValid).IsFalse();
	}

	[Test]
	public async Task Grace_expiry_releases_the_sessions_replay_state()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = new ConnectionServerService(NullLogger<ConnectionServerService>.Instance, bus);
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new DropRecordingReplayStore();
		var scheduler = new ManualScheduler();
		var tracker = new DetachedSessionTracker(scheduler);
		var pump = MakePump(bus, conn, desc, replay, tracker: tracker);
		var transport = new FakeTransport("{\"type\":\"hello\"}", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);
		await scheduler.Captured!(); // grace expires → the session is over for good

		// The fresh session's per-incarnation id is released so its seq bookkeeping cannot accumulate.
		await Assert.That(replay.Dropped.Count).IsEqualTo(1);
	}

	[Test]
	public async Task Registers_fresh_connection_on_hello()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var pump = MakePump(bus, conn, desc);
		var transport = new FakeTransport("{\"type\":\"hello\"}", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		await conn.Received(1).RegisterAsync(
			7, "1.2.3.4", "host", "fake",
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Registers_fresh_connection_with_the_hello_presence_class()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var pump = MakePump(bus, conn, desc);
		var transport = new FakeTransport("{\"type\":\"hello\",\"class\":\"portal\"}", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		await conn.Received(1).RegisterAsync(
			7, "1.2.3.4", "host", "fake",
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			"portal", sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());
	}

	/// <summary>
	/// The terminal types on the hello are registered with the connection, so the login it sends next already reads
	/// them in terminfo() (#2896).
	/// </summary>
	[Test]
	public async Task Registers_fresh_connection_with_the_hello_terminal_types()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var pump = MakePump(bus, conn, desc);
		var transport = new FakeTransport("{\"type\":\"hello\",\"signIn\":true,\"types\":[\"SHARPMUSH-PORTAL\",\"ANSI\"]}", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		await conn.Received(1).RegisterAsync(
			7, "1.2.3.4", "host", "fake",
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>(), signIn: true,
			terminalTypes: Arg.Is<IReadOnlyList<string>?>(t => t != null && t.SequenceEqual(new[] { "SHARPMUSH-PORTAL", "ANSI" })));
	}

	[Test]
	public async Task Registers_fresh_connection_defaulting_presence_class_to_play()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var pump = MakePump(bus, conn, desc);
		var transport = new FakeTransport("{\"type\":\"hello\"}", null);

		await pump.RunAsync(transport, candidateHandle: 7, CancellationToken.None);

		await conn.Received(1).RegisterAsync(
			7, "1.2.3.4", "host", "fake",
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(),
			Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			"play", sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Reconnect_within_grace_rebinds_to_the_same_handle()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new TerminalReplayStore();
		var resume = new ResumeTokenService();
		var registry = new SessionSinkRegistry();
		var tracker = new DetachedSessionTracker(new ManualScheduler());

		// Model a live handle 9 that produced output and is currently detached (socket dropped).
		conn.Get(9).Returns(new ConnectionServerService.ConnectionData(
			9, null, ConnectionServerService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
			() => System.Text.Encoding.UTF8, () => { }, null,
			new SharpMUSH.SocketServer.Models.ProtocolCapabilities(), null, "websocket"));
		var sink9 = registry.GetOrCreate(9);
		sink9.Detach();
		const string session9 = "live-incarnation-9";
		sink9.SessionId = session9;
		await replay.AppendAsync(session9, System.Text.Encoding.UTF8.GetBytes("one")); // seq 1
		await replay.AppendAsync(session9, System.Text.Encoding.UTF8.GetBytes("two")); // seq 2
		var token = await resume.MintAsync(9, session9);

		var pump = MakePump(bus, conn, desc, replay, resume, registry, tracker);
		var transport = new FakeTransport($"{{\"type\":\"resume\",\"token\":\"{token}\",\"lastSeq\":1}}", null);

		await pump.RunAsync(transport, candidateHandle: 99, CancellationToken.None);

		// Rebound: a fresh handle 99 was NOT registered, and its descriptor was released.
		await conn.DidNotReceive().RegisterAsync(
			99, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
			Arg.Any<Func<System.Text.Encoding>>(), Arg.Any<Action>(),
			Arg.Any<Func<string, string, ValueTask>?>(),
			Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities?>(),
			sessionId: Arg.Any<string?>(), cancellationToken: Arg.Any<CancellationToken>());
		desc.Received(1).ReleaseWebSocketDescriptor(99);

		// The reconnecting transport received the reattach ack (proves it was attached to session 9
		// before the subsequent drop re-detached it in the finally).
		await Assert.That(transport.Sent.Any(b => System.Text.Encoding.UTF8.GetString(b).Contains("reattached"))).IsTrue();

		// Sent = [ {"type":"reattached"}, replayed seq 2 ]
		var seqs = transport.Sent
			.Where(b => SeqEnvelope.TryReadSeq(b, out _))
			.Select(SeqEnvelope.ReadSeq)
			.ToArray();
		await Assert.That(seqs).IsEquivalentTo(new[] { 2L });

		// The resume frame is not published as a game command.
		await bus.DidNotReceive().Publish(Arg.Any<WebSocketInputMessage>(), Arg.Any<CancellationToken>());

		// The engine is told, so it re-sends the session's current state (docs/design/d1/README.md §7.1):
		// a reloaded page has none of it, and replay covers only what came after its lastSeq.
		await bus.Received(1).Publish(
			Arg.Is<SessionResumedMessage>(m => m.Handle == 9 && m.SessionId == session9), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_refused_resume_does_not_announce_a_resumed_session()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var resume = new ResumeTokenService();
		var deadToken = await resume.MintAsync(5, "dead-incarnation");
		var pump = MakePump(bus, conn, desc, resume: resume);
		var transport = new FakeTransport($"{{\"type\":\"resume\",\"token\":\"{deadToken}\",\"lastSeq\":1}}", null);

		await pump.RunAsync(transport, candidateHandle: 5, CancellationToken.None);

		await bus.DidNotReceive().Publish(Arg.Any<SessionResumedMessage>(), Arg.Any<CancellationToken>());
	}

	/// <summary>
	/// A tab back within the hold whose missed frames were not all kept still resumes its session, when it reads
	/// <c>linesLost</c>: the frames still kept follow that note. A tab that does not read it starts fresh, as before.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task A_resume_whose_missed_frames_were_not_all_kept(bool readsRecall)
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new TerminalReplayStore();
		var resume = new ResumeTokenService();
		var registry = new SessionSinkRegistry();

		conn.Get(9).Returns(new ConnectionServerService.ConnectionData(
			9, null, ConnectionServerService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
			() => System.Text.Encoding.UTF8, () => { }, null,
			new SharpMUSH.SocketServer.Models.ProtocolCapabilities(), null, "websocket"));
		registry.GetOrCreate(9).Detach();
		registry.GetOrCreate(9).SessionId = "live-incarnation-9";
		for (var i = 1; i <= 210; i++)
			await replay.AppendAsync("live-incarnation-9", System.Text.Encoding.UTF8.GetBytes($"line {i}"));
		var token = await resume.MintAsync(9, "live-incarnation-9");

		var pump = MakePump(bus, conn, desc, replay, resume, registry);
		var transport = new FakeTransport(
			$"{{\"type\":\"resume\",\"token\":\"{token}\",\"lastSeq\":1,\"recall\":{(readsRecall ? "true" : "false")}}}", null);

		await pump.RunAsync(transport, candidateHandle: 99, CancellationToken.None);

		var sent = transport.Sent.Select(b => System.Text.Encoding.UTF8.GetString(b)).ToList();
		var reattached = sent.FindIndex(f => f.Contains("\"reattached\""));
		if (!readsRecall)
		{
			await Assert.That(reattached).IsEqualTo(-1);
			return;
		}
		var lost = sent.FindIndex(f => f.Contains("\"linesLost\""));
		var seqs = transport.Sent.Where(b => SeqEnvelope.TryReadSeq(b, out _)).Select(SeqEnvelope.ReadSeq).ToList();
		await Assert.That(reattached).IsEqualTo(0);
		await Assert.That(lost).IsEqualTo(1);
		await Assert.That(seqs).IsEquivalentTo(Enumerable.Range(11, 200).Select(i => (long)i),
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(sent.Count(f => f.Contains("\"linesLost\""))).IsEqualTo(1);
		await Assert.That(sent.FindIndex(f => f.Contains("resumeToken"))).IsGreaterThan(lost);
	}

	[Test]
	public async Task Reattach_rotates_the_resume_token()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var replay = new TerminalReplayStore();
		var resume = new ResumeTokenService();
		var registry = new SessionSinkRegistry();

		conn.Get(9).Returns(new ConnectionServerService.ConnectionData(
			9, null, ConnectionServerService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
			() => System.Text.Encoding.UTF8, () => { }, null,
			new SharpMUSH.SocketServer.Models.ProtocolCapabilities(), null, "websocket"));
		registry.GetOrCreate(9).Detach();
		registry.GetOrCreate(9).SessionId = "live-incarnation-9";
		var oldToken = await resume.MintAsync(9, "live-incarnation-9");

		var pump = MakePump(bus, conn, desc, replay, resume, registry);
		var transport = new FakeTransport($"{{\"type\":\"resume\",\"token\":\"{oldToken}\",\"lastSeq\":0}}", null);

		await pump.RunAsync(transport, candidateHandle: 99, CancellationToken.None);

		// The used token is now spent ...
		var (oldStillValid, _, _) = await resume.TryResolveAsync(oldToken);
		await Assert.That(oldStillValid).IsFalse();

		// ... and a fresh token was issued that resolves to the same handle.
		var newTokenFrame = transport.Sent
			.Select(b => System.Text.Encoding.UTF8.GetString(b))
			.First(s => s.Contains("resumeToken"));
		var newToken = System.Text.Json.JsonDocument.Parse(newTokenFrame).RootElement.GetProperty("token").GetString()!;
		var (newValid, newHandle, newSession) = await resume.TryResolveAsync(newToken);
		await Assert.That(newValid).IsTrue();
		await Assert.That(newHandle).IsEqualTo(9L);
		// The rotated token stays bound to the SAME incarnation, so a further drop still replays this session.
		await Assert.That(newSession).IsEqualTo("live-incarnation-9");
	}

	[Test]
	public async Task Old_pump_exit_does_not_detach_a_transport_a_newer_pump_stole()
	{
		var bus = Substitute.For<IMessageBus>();
		var conn = Substitute.For<IConnectionServerService>();
		var desc = Substitute.For<IDescriptorGeneratorService>();
		var registry = new SessionSinkRegistry();
		var tracker = new DetachedSessionTracker(new ManualScheduler());

		// The newer pump's transport — attached to the sink by the "steal" and expected to survive.
		var newerTransport = new FakeTransport();

		// The old pump owns handle 7 (fresh registration attaches its own transport to the sink). When its
		// socket drains, simulate a NEWER pump that rebound handle 7 in the meantime — exactly what
		// TryRebindAsync does: Attach its own transport to the sink and cancel the grace timer.
		var oldTransport = new DrainCallbackTransport(
			() =>
			{
				registry.Get(7)!.Attach(newerTransport); // newer pump now owns the sink
				tracker.Reattach(7);                      // and cancelled any pending grace timer
				return Task.CompletedTask;
			},
			"look");

		var pump = MakePump(bus, conn, desc, registry: registry, tracker: tracker);
		await pump.RunAsync(oldTransport, candidateHandle: 7, CancellationToken.None);

		// The old pump's finally must recognize it no longer owns the sink and leave the steal intact:
		// the newer transport stays attached, no disconnect is scheduled for the now-live session.
		await Assert.That(ReferenceEquals(registry.Get(7)!.Current, newerTransport)).IsTrue();
		await Assert.That(tracker.IsDetached(7)).IsFalse();
		await conn.DidNotReceive().DisconnectAsync(7);
		await bus.DidNotReceive().Publish(Arg.Any<SessionDetachedMessage>(), Arg.Any<CancellationToken>());
	}

	private static ConnectionServerService.ConnectionData Connection(string? player, int? limit) => new(42, player,
		ConnectionServerService.ConnectionState.Connected, _ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
		() => { }, null, new ProtocolCapabilities(), null)
	{ InputLimit = limit };

	/// <summary>Before anyone logs in the guest limit holds; a player's own holds after, and only once it is known.</summary>
	[Test]
	[Arguments(null, null, true)]
	[Arguments("#7", 200, true)]
	[Arguments("#7", 1000, false)]
	[Arguments("#7", null, false)]
	public async Task A_line_over_the_connections_limit_is_reported_instead_of_sent_on(string? player, int? limit, bool refused)
	{
		var bus = Substitute.For<IMessageBus>();
		var connections = Substitute.For<IConnectionServerService>();
		connections.Get(42).Returns(Connection(player, limit));
		var settings = new OutputSettingsHolder();
		settings.Replace(new OutputSettingsMessage(new Dictionary<string, string>()) { GuestInputLimit = 300 });
		var line = new string('x', 500);

		await MakePump(bus, connections, Substitute.For<IDescriptorGeneratorService>(), settings: settings)
			.RunAsync(new FakeTransport("{\"type\":\"hello\"}", line), 42, CancellationToken.None);

		await bus.Received(refused ? 1 : 0).Publish(Arg.Is<InputRefusedMessage>(m => m.Handle == 42 && m.Length == 500), Arg.Any<CancellationToken>());
		await bus.Received(refused ? 0 : 1).Publish(Arg.Is<WebSocketInputMessage>(m => m.Input == line), Arg.Any<CancellationToken>());
	}
}
