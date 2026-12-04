using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Tests.ConnectionServer.TestSchedulers;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>
/// A browser session whose hold runs out ends for the game as it always did, but its output is kept for the tab that
/// held it: that tab's next resume gets the frames it missed, once, before its fresh session begins.
/// </summary>
public class SessionRecallTests
{
	private sealed record Rig(
		IMessageBus Bus,
		ConnectionPump Pump,
		ConnectionServerService Connections,
		ResumeTokenService Tokens,
		TerminalReplayStore Replay,
		ManualScheduler Scheduler,
		ISessionResumeAuthorizationService Authorization,
		DescriptorGeneratorService Descriptors);

	private static ConnectionStateData Held(string session, string? account = "account-1", string presence = "play") => new()
	{
		Handle = 9, PlayerObjid = "#5:1234", State = "LoggedIn", IpAddress = "old", Hostname = "old",
		ConnectionType = "websocket", ConnectedAt = DateTimeOffset.UtcNow, LastSeen = DateTimeOffset.UtcNow,
		Metadata = account is null
			? new() { ["SessionId"] = session, ["PresenceClass"] = presence }
			: new() { ["SessionId"] = session, ["AccountId"] = account, ["PresenceClass"] = presence }
	};

	private static async Task<Rig> HeldSessionAsync(ConnectionStateData data, bool authorized = true,
		Func<TerminalReplayStore, ITerminalReplayStore>? store = null, Exception? authorizationFails = null)
	{
		var bus = Substitute.For<IMessageBus>();
		var connections = new ConnectionServerService(NullLogger<ConnectionServerService>.Instance, bus);
		var state = Substitute.For<IConnectionStateStore>();
		state.GetConnectionAsync(9, Arg.Any<CancellationToken>()).Returns(data);
		var tokens = new ResumeTokenService();
		var replay = new TerminalReplayStore();
		var scheduler = new ManualScheduler();
		var authorization = Substitute.For<ISessionResumeAuthorizationService>();
		if (authorizationFails is null)
			authorization.AuthorizeRecallAsync(Arg.Any<string>(), Arg.Any<SealedSession>(), Arg.Any<IDuplexTransport>(),
				Arg.Any<CancellationToken>()).Returns(authorized);
		else
			authorization.AuthorizeRecallAsync(Arg.Any<string>(), Arg.Any<SealedSession>(), Arg.Any<IDuplexTransport>(),
				Arg.Any<CancellationToken>()).Returns<Task<bool>>(_ => throw authorizationFails);
		var descriptors = new DescriptorGeneratorService(new ConnectionServerOptions());
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, connections, bus, descriptors,
			store?.Invoke(replay) ?? replay, tokens,
			new SessionSinkRegistry(), new DetachedSessionTracker(scheduler), TimeSpan.FromMinutes(2), state, authorization);
		await pump.RestoreDormantAsync(data, DateTimeOffset.UtcNow.AddMinutes(1), default);
		return new Rig(bus, pump, connections, tokens, replay, scheduler, authorization, descriptors);
	}

	/// <summary>Runs the hold's expiry, and waits for the ended session's output to be kept or purged.</summary>
	private static async Task ExpireAsync(Rig rig, string session, bool expectSeal)
	{
		await rig.Scheduler.Captured!();
		await Assert.That(rig.Connections.Get(9)).IsNull();
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (expectSeal && await rig.Tokens.TryGetSealAsync(session) is not SealedSession && DateTime.UtcNow < deadline)
			await Task.Delay(10);
	}

	private static string ResumeFrame(string token, long lastSeq, bool recall = true) =>
		$"{{\"type\":\"resume\",\"token\":\"{token}\",\"lastSeq\":{lastSeq},\"recall\":{(recall ? "true" : "false")}}}";

	[Test]
	public async Task A_hold_that_runs_out_keeps_the_output_and_the_tab_recalls_what_it_missed()
	{
		var data = Held("session");
		var rig = await HeldSessionAsync(data);
		var output = rig.Connections.Get(9)!.OutputFunction;
		await output(Encoding.UTF8.GetBytes("seen before the drop"));
		await output(Encoding.UTF8.GetBytes("missed: Alice says, hello"));
		await output(Encoding.UTF8.GetBytes("missed: Bob waves"));
		var token = await rig.Tokens.MintAsync(9, "session");

		await ExpireAsync(rig, "session", expectSeal: true);
		var seal = await rig.Tokens.TryGetSealAsync("session");
		await Assert.That(seal is SealedSession { PlayerObjid: "#5:1234", AccountId: "account-1" }).IsTrue();

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 1));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		var sent = transport.Sent;
		var start = sent.FindIndex(frame => frame.Contains("\"recallStart\""));
		var end = sent.FindIndex(frame => frame.Contains("\"recallEnd\""));
		var fresh = sent.FindIndex(frame => frame.Contains("\"resumeToken\""));
		await Assert.That(start).IsGreaterThanOrEqualTo(0);
		await Assert.That(sent[start]).Contains("\"complete\":true");
		await Assert.That(end).IsGreaterThan(start);
		await Assert.That(fresh).IsGreaterThan(end);
		var recalled = sent[(start + 1)..end];
		await Assert.That(recalled.Count).IsEqualTo(2);
		await Assert.That(recalled[0]).Contains("Alice says, hello");
		await Assert.That(recalled[1]).Contains("Bob waves");
		await Assert.That(sent.Any(frame => frame.Contains("seen before the drop"))).IsFalse();
		await Assert.That(sent.Any(frame => frame.Contains("reattached"))).IsFalse();
		// The tab logs itself back in, so its fresh session draws no connect screen between the recall and the login.
		await rig.Bus.Received(1).Publish(Arg.Is<SharpMUSH.Messaging.Messages.ConnectionEstablishedMessage>(m => m.SignIn),
			Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_tab_signed_in_with_a_login_token_is_kept_without_an_account()
	{
		// The portal's Play tab signs in with a one-time token, which binds the character and no account.
		var rig = await HeldSessionAsync(Held("session", account: null));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed: Alice says, hello"));
		var token = await rig.Tokens.MintAsync(9, "session");

		await ExpireAsync(rig, "session", expectSeal: true);
		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is SealedSession { PlayerObjid: "#5:1234", AccountId: "" })
			.IsTrue();

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);
		await Assert.That(transport.Sent.Exists(frame => frame.Contains("missed: Alice says, hello"))).IsTrue();
	}

	[Test]
	public async Task A_recall_happens_once()
	{
		var rig = await HeldSessionAsync(Held("session"));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed once"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var first = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(first, rig.Descriptors.GetNextWebSocketDescriptor(), default);
		var second = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(second, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(first.Sent.Any(frame => frame.Contains("missed once"))).IsTrue();
		await Assert.That(second.Sent.Any(frame => frame.Contains("recallStart") || frame.Contains("missed once"))).IsFalse();
		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is NotFound).IsTrue();
		await Assert.That((await rig.Replay.OpenRecallAsync("session", 0)).Frames.ReadAsync().ToBlockingEnumerable().Count())
			.IsEqualTo(0);
	}

	[Test]
	public async Task A_tab_that_does_not_read_a_recall_gets_none_and_the_output_is_released()
	{
		var rig = await HeldSessionAsync(Held("session"));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0, recall: false));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(transport.Sent.Any(frame => frame.Contains("recallStart") || frame.Contains("missed"))).IsFalse();
		await Assert.That(transport.Sent.Any(frame => frame.Contains("resumeToken"))).IsTrue();
		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is NotFound).IsTrue();
	}

	[Test]
	public async Task A_recall_the_engine_refuses_sends_nothing_of_the_ended_session()
	{
		var rig = await HeldSessionAsync(Held("session"), authorized: false);
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("private"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(transport.Sent.Any(frame => frame.Contains("recallStart") || frame.Contains("private"))).IsFalse();
		await Assert.That(transport.Sent.Any(frame => frame.Contains("resumeToken"))).IsTrue();
		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is NotFound).IsTrue();
	}

	[Test]
	public async Task A_recall_the_engine_does_not_answer_in_time_starts_a_fresh_session()
	{
		var rig = await HeldSessionAsync(Held("session"), authorizationFails: new TimeoutException("engine busy"));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("private"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(transport.Sent.Any(frame => frame.Contains("recallStart") || frame.Contains("private"))).IsFalse();
		await Assert.That(transport.Sent.Any(frame => frame.Contains("resumeToken"))).IsTrue();
	}

	/// <summary>
	/// Output being written when the hold runs out lands in the kept history, and is recalled with the rest: the write
	/// that finds the session ended does not purge what the tab is owed.
	/// </summary>
	[Test]
	public async Task Output_written_as_the_hold_runs_out_is_kept_for_the_tab()
	{
		HeldAppendStore? held = null;
		var rig = await HeldSessionAsync(Held("session"), store: inner => held = new HeldAppendStore(inner));
		var token = await rig.Tokens.MintAsync(9, "session");
		held!.HoldNext();
		var writing = rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed: said as it ended")).AsTask();
		await held.Appending;

		await ExpireAsync(rig, "session", expectSeal: true);
		held.Release();
		await writing;

		await Assert.That(held.Dropped).IsFalse();
		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);
		await Assert.That(transport.Sent.Exists(frame => frame.Contains("missed: said as it ended"))).IsTrue();
	}

	[Test]
	public async Task Kept_output_that_cannot_be_read_starts_a_fresh_session()
	{
		var rig = await HeldSessionAsync(Held("session"), store: inner => new UnreadableRecallStore(inner));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(transport.Sent.Any(frame => frame.Contains("recallStart"))).IsFalse();
		await Assert.That(transport.Sent.Any(frame => frame.Contains("resumeToken"))).IsTrue();
	}

	[Test]
	public async Task Kept_output_that_stops_being_readable_ends_the_recall_short()
	{
		var rig = await HeldSessionAsync(Held("session"), store: inner => new BreaksMidRecallStore(inner));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed: first page"));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("missed: second page"));
		var token = await rig.Tokens.MintAsync(9, "session");
		await ExpireAsync(rig, "session", expectSeal: true);

		var transport = new RecordingTransport(ResumeFrame(token, lastSeq: 0));
		await rig.Pump.RunAsync(transport, rig.Descriptors.GetNextWebSocketDescriptor(), default);

		await Assert.That(transport.Sent.Exists(frame => frame.Contains("missed: first page"))).IsTrue();
		await Assert.That(transport.Sent.Exists(frame => frame.Contains("missed: second page"))).IsFalse();
		await Assert.That(transport.Sent.Exists(frame => frame.Contains("\"type\":\"recallEnd\",\"complete\":false"))).IsTrue();
		await Assert.That(transport.Sent.Any(frame => frame.Contains("resumeToken"))).IsTrue();
	}

	/// <summary>A store whose recall reads its first frame and then loses the stream.</summary>
	private sealed class BreaksMidRecallStore(TerminalReplayStore inner) : ITerminalReplayStore
	{
		public ValueTask<(long Seq, byte[] Wrapped)> AppendAsync(string session, byte[] rawUtf8, CancellationToken ct = default)
			=> inner.AppendAsync(session, rawUtf8, ct);

		public ValueTask<ReplayOpening> OpenAsync(string session, long lastSeq, CancellationToken ct = default)
			=> inner.OpenAsync(session, lastSeq, ct);

		public async ValueTask<RecallOpening> OpenRecallAsync(string session, long lastSeq, CancellationToken ct = default)
		{
			var opening = await inner.OpenRecallAsync(session, lastSeq, ct);
			return opening with { Frames = new FirstFrameOnly(opening.Frames) };
		}

		public ValueTask DropAsync(string session, CancellationToken ct = default) => inner.DropAsync(session, ct);

		private sealed class FirstFrameOnly(ReplayFrames inner) : ReplayFrames
		{
			public override async IAsyncEnumerable<byte[]> ReadAsync(
				[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
			{
				await foreach (var frame in inner.ReadAsync(ct))
				{
					yield return frame;
					throw new IOException("stream unavailable");
				}
			}

			public override ValueTask DisposeAsync() => inner.DisposeAsync();
		}
	}

	private sealed class UnreadableRecallStore(TerminalReplayStore inner) : ITerminalReplayStore
	{
		public ValueTask<(long Seq, byte[] Wrapped)> AppendAsync(string session, byte[] rawUtf8, CancellationToken ct = default)
			=> inner.AppendAsync(session, rawUtf8, ct);

		public ValueTask<ReplayOpening> OpenAsync(string session, long lastSeq, CancellationToken ct = default)
			=> inner.OpenAsync(session, lastSeq, ct);

		public ValueTask<RecallOpening> OpenRecallAsync(string session, long lastSeq, CancellationToken ct = default)
			=> throw new IOException("stream unavailable");

		public ValueTask DropAsync(string session, CancellationToken ct = default) => inner.DropAsync(session, ct);
	}

	/// <summary>An in-memory store whose next append waits until the test lets it finish.</summary>
	private sealed class HeldAppendStore(TerminalReplayStore inner) : ITerminalReplayStore
	{
		private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _appending = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _hold;
		public bool Dropped { get; private set; }
		public Task Appending => _appending.Task;

		public void HoldNext() => _hold = 1;
		public void Release() => _release.TrySetResult();

		public async ValueTask<(long Seq, byte[] Wrapped)> AppendAsync(string session, byte[] rawUtf8, CancellationToken ct = default)
		{
			if (Interlocked.Exchange(ref _hold, 0) == 1)
			{
				_appending.TrySetResult();
				await _release.Task;
			}
			return await inner.AppendAsync(session, rawUtf8, ct);
		}

		public ValueTask<ReplayOpening> OpenAsync(string session, long lastSeq, CancellationToken ct = default)
			=> inner.OpenAsync(session, lastSeq, ct);

		public ValueTask<RecallOpening> OpenRecallAsync(string session, long lastSeq, CancellationToken ct = default)
			=> inner.OpenRecallAsync(session, lastSeq, ct);

		public ValueTask DropAsync(string session, CancellationToken ct = default)
		{
			Dropped = true;
			return inner.DropAsync(session, ct);
		}
	}

	[Test]
	public async Task A_portal_background_session_is_not_kept()
	{
		var rig = await HeldSessionAsync(Held("session", "account-1", "portal"));
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("not kept"));
		await ExpireAsync(rig, "session", expectSeal: false);
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while ((await rig.Replay.OpenRecallAsync("session", 0)).Frames.ReadAsync().ToBlockingEnumerable().Any()
			&& DateTime.UtcNow < deadline)
			await Task.Delay(10);

		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is NotFound).IsTrue();
		await Assert.That((await rig.Replay.OpenRecallAsync("session", 0)).Frames.ReadAsync().ToBlockingEnumerable().Any())
			.IsFalse();
	}

	[Test]
	public async Task A_logout_still_purges_the_output()
	{
		var data = Held("session");
		data.Metadata["ResumeRevoked"] = "1";
		var rig = await HeldSessionAsync(data);
		await rig.Connections.Get(9)!.OutputFunction(Encoding.UTF8.GetBytes("gone"));
		await ExpireAsync(rig, "session", expectSeal: false);
		await Assert.That(await rig.Tokens.TryGetSealAsync("session") is NotFound).IsTrue();
	}

	[Test]
	public async Task The_in_memory_store_recalls_what_is_left_and_says_when_some_is_gone()
	{
		var store = new TerminalReplayStore();
		for (var i = 0; i < 205; i++) await store.AppendAsync("session", Encoding.UTF8.GetBytes($"frame {i + 1}"));

		var partial = await store.OpenRecallAsync("session", 2);
		await Assert.That(partial.Complete).IsFalse();
		await Assert.That(partial.Frames.ReadAsync().ToBlockingEnumerable().Count()).IsEqualTo(200);

		var whole = await store.OpenRecallAsync("session", 200);
		await Assert.That(whole.Complete).IsTrue();
		await Assert.That(whole.Frames.ReadAsync().ToBlockingEnumerable().Select(SeqEnvelope.ReadSeq).ToArray())
			.IsEquivalentTo(new long[] { 201, 202, 203, 204, 205 });
	}

	[Test]
	public async Task The_seal_frames_read_as_the_portal_expects()
	{
		var start = Encoding.UTF8.GetString(SeqEnvelope.RecallStart(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), false));
		await Assert.That(start).IsEqualTo("{\"type\":\"recallStart\",\"endedAt\":1700000000000,\"complete\":false}");
		await Assert.That(Encoding.UTF8.GetString(SeqEnvelope.RecallEnd())).IsEqualTo("{\"type\":\"recallEnd\",\"complete\":true}");
		await Assert.That(Encoding.UTF8.GetString(SeqEnvelope.RecallEnd(false)))
			.IsEqualTo("{\"type\":\"recallEnd\",\"complete\":false}");
		await Assert.That(SeqEnvelope.ReadsRecall(ResumeFrame("t", 3))).IsTrue();
		await Assert.That(SeqEnvelope.ReadsRecall(ResumeFrame("t", 3, recall: false))).IsFalse();
		await Assert.That(SeqEnvelope.ReadsRecall("{\"type\":\"resume\",\"token\":\"t\",\"lastSeq\":3}")).IsFalse();
		await Assert.That(SeqEnvelope.ReadsRecall("{\"type\":\"hello\",\"recall\":true}")).IsFalse();
	}

	[Test]
	[Arguments("account-1")]
	[Arguments("acct:with:colons")]
	[Arguments("")]
	public async Task A_kept_seal_reads_back_as_written(string account)
	{
		var stored = string.Join(':', "1", "1700000000000", "1",
			Convert.ToHexString(Encoding.UTF8.GetBytes(account)), "#5:1234");
		await Assert.That(NatsKvResumeTokenStore.ParseSeal(stored) is SealedSession
		{
			PlayerObjid: "#5:1234", Secure: true
		} seal && seal.AccountId == account && seal.EndedAt == DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000)).IsTrue();
		await Assert.That(NatsKvResumeTokenStore.ParseSeal("2:1:1:00:#5:1") is NotFound).IsTrue();
		await Assert.That(NatsKvResumeTokenStore.ParseSeal("1:x:1:00:#5:1") is NotFound).IsTrue();
		await Assert.That(NatsKvResumeTokenStore.ParseSeal(null) is NotFound).IsTrue();
	}

	private sealed class RecordingTransport(string first) : IDuplexTransport
	{
		private bool _first = true;
		public List<string> Sent { get; } = [];
		public string Kind => "websocket";
		public string RemoteIp => "new";
		public string Hostname => "new";
		public bool IsSecure => true;

		public Task<string?> ReceiveTextAsync(CancellationToken ct)
		{
			if (!_first) return Task.FromResult<string?>(null);
			_first = false;
			return Task.FromResult<string?>(first);
		}

		public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
		{
			Sent.Add(Encoding.UTF8.GetString(data.Span));
			return Task.CompletedTask;
		}

		public Task CloseAsync(CancellationToken ct = default) => Task.CompletedTask;
	}
}
