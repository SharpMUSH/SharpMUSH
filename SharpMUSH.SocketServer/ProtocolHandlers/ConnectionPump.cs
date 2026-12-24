using System.Text;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.Utilities;
using TelnetNegotiationCore.Gmcp;

namespace SharpMUSH.SocketServer.ProtocolHandlers;

/// <summary>
/// Owns the shared connection lifecycle. Output is sequence-wrapped and buffered for replay, routed
/// through a per-handle <see cref="SessionSink"/> so it can be rebound to a new socket on reconnect.
/// On drop the session is DETACHED (held for a grace window) instead of disconnected, so a quick
/// reconnect rebinds to the same handle and the engine never logs the character out.
/// </summary>
public sealed class ConnectionPump(
	ILogger<ConnectionPump> logger,
	IConnectionServerService connectionService,
	IMessageBus publishEndpoint,
	IDescriptorGeneratorService descriptorGenerator,
	ITerminalReplayStore replayStore,
	IResumeTokenStore resumeTokens,
	SessionSinkRegistry sinkRegistry,
	DetachedSessionTracker detachedTracker,
	TimeSpan grace,
	SharpMUSH.Library.Services.Interfaces.IConnectionStateStore? stateStore = null,
	ISessionResumeAuthorizationService? authorization = null,
	ConnectionTrafficCounters? traffic = null,
	OutputSettingsHolder? settings = null)
{
	private readonly ConnectionTrafficCounters _traffic = traffic ?? new ConnectionTrafficCounters();

	public async Task RunAsync(IDuplexTransport transport, long candidateHandle, CancellationToken ct)
	{
		try { await RunCoreAsync(transport, candidateHandle, ct); }
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Connection handshake or teardown failed for {Handle}", candidateHandle);
			var sink = sinkRegistry.Get(candidateHandle);
			if (sink is not null && sink.Detach(transport))
			{
				ScheduleExpiry(candidateHandle, sink.SessionId, grace);
				using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
				await AnnounceDetachedAsync(candidateHandle, sink.SessionId, DateTimeOffset.UtcNow.Add(grace), deadline.Token);
			}
			else if (connectionService.Get(candidateHandle) is null)
				descriptorGenerator.ReleaseWebSocketDescriptor(candidateHandle);
			await CloseTransportAsync(transport);
		}
	}

	private async Task RunCoreAsync(IDuplexTransport transport, long candidateHandle, CancellationToken ct)
	{
		long handle;
		string session;

		var firstFrame = await transport.ReceiveTextAsync(ct);
		if (firstFrame is null)
		{
			descriptorGenerator.ReleaseWebSocketDescriptor(candidateHandle);
			return; // peer closed before saying anything
		}

		var resume = SeqEnvelope.TryReadResume(firstFrame, out var token, out var lastSeq);
		var claim = resume ? await resumeTokens.TryResolveAsync(token, ct) : (Found: false, Handle: 0L, Session: "");
		if (claim.Found && await TryRebindAsync(transport, claim.Handle, claim.Session, token, lastSeq,
			SeqEnvelope.ReadsRecall(firstFrame), ct) is { } rebound)
		{
			descriptorGenerator.ReleaseWebSocketDescriptor(candidateHandle);
			(handle, session) = rebound;
			await AnnounceResumedAsync(handle, session, ct);
		}
		else
		{
			var recalled = false;
			if (claim.Found)
			{
				recalled = await RecallAsync(transport, claim.Session, token, lastSeq, SeqEnvelope.ReadsRecall(firstFrame), ct);
				await resumeTokens.InvalidateAsync(token, ct);
			}
			handle = candidateHandle;
			// A tab that recalled logs itself back in, so the connect screen would only stand between the lines it
			// missed and its login.
			session = await RegisterFreshAsync(transport, handle, ReadPresenceClass(firstFrame),
				recalled || SeqEnvelope.ReadsSignIn(firstFrame),
				SeqEnvelope.ReadTerminalTypes(firstFrame), ct);
			// A failed authorization must not reveal old output. Fresh registration has its own token.
			if (!resume && !SeqEnvelope.IsHello(firstFrame))
				await PublishInputAsync(handle, firstFrame, ct);
		}

		try
		{
			while (!ct.IsCancellationRequested)
			{
				var message = await transport.ReceiveTextAsync(ct);
				if (message is null) break;
				if (message.Length == 0) continue;
				if (!ReferenceEquals(sinkRegistry.Get(handle)?.Current, transport)) break;
				// Answered here, on the socket that asked: the game never hears it, and a replay never repeats it.
				if (WebSocketControlFrame.TryParsePing(message, out var pingId))
				{
					await SendTransportAsync(transport, SeqEnvelope.Pong(pingId), ct);
					continue;
				}
				await PublishInputAsync(handle, message, ct);
			}
		}
		catch (OperationCanceledException)
		{
			// Expected on shutdown / RequestAborted.
		}
		catch (System.Net.WebSockets.WebSocketException ex)
			when (ex.WebSocketErrorCode == System.Net.WebSockets.WebSocketError.ConnectionClosedPrematurely)
		{
			// A browser tab closed or a network dropped without the close handshake: routine, so one line.
			logger.LogWarning("Connection {Handle} closed without a close handshake", handle);
		}
		catch (Exception ex)
		{
			// Intentional per-connection boundary: an unexpected error on one connection is logged and
			// the session detached (finally), never allowed to escape and disrupt the server.
			logger.LogError(ex, "Error pumping connection {Handle}", handle);
		}
		finally
		{
			// Only tear down if THIS pump's transport is still the sink's active one. If a newer pump
			// rebound this handle while we were exiting (connection-steal), it has already Attached its own
			// transport and cancelled the grace timer — so our exit must not detach its transport or
			// schedule a disconnect for the live session it now owns. Ownership is "I am sink.Current".
			var sink = sinkRegistry.Get(handle);
			if (sink is not null && ReferenceEquals(sink.Current, transport))
			{
				// Detach (hold the session) instead of disconnecting; the grace timer does the real
				// disconnect if the client does not come back.
				using var teardown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
				var acquired = await sink.OutputGate.WaitAsync(TimeSpan.FromSeconds(5));
				var detached = false;
				var heldUntil = DateTimeOffset.UtcNow.Add(grace);
				if (!acquired)
				{
					if (sink.Detach(transport))
					{
						ScheduleExpiry(handle, session, grace);
						detached = true;
					}
				}
				else try
					{
						if (ReferenceEquals(sink.Current, transport))
						{
							sink.Detach();
							detached = true;
							try { await SetExpiryAsync(handle, heldUntil, teardown.Token); }
							finally { ScheduleExpiry(handle, session, grace); }
						}
					}
					finally { sink.OutputGate.Release(); }
				if (detached) await AnnounceDetachedAsync(handle, session, heldUntil, teardown.Token);
			}
		}
	}

	/// <summary>
	/// Rebind to a live handle; returns the (handle, session), or null to fall back to the fresh path. A tab that reads
	/// <c>linesLost</c> (<paramref name="readsGap"/>) keeps its session when some of the frames it missed are gone: it is
	/// sent the newest ones still kept, after a <c>linesLost</c> frame. An older tab starts a fresh session instead.
	/// </summary>
	private async Task<(long Handle, string Session)?> TryRebindAsync(IDuplexTransport transport,
		long oldHandle, string oldSession, string token, long lastSeq, bool readsGap, CancellationToken ct)
	{
		var sink = sinkRegistry.Get(oldHandle);
		if (sink is null || sink.SessionId != oldSession || connectionService.Get(oldHandle) is null) return null;
		await sink.ResumeGate.WaitAsync(ct);
		try
		{
			if (sinkRegistry.Get(oldHandle) != sink || connectionService.Get(oldHandle) is null) return null;
			if (authorization is not null && !await authorization.AuthorizeAsync(oldHandle, oldSession, transport, ct))
				return null;
			SharpMUSH.Library.Services.Interfaces.ConnectionStateData? persisted = null;
			if (stateStore is not null)
			{
				persisted = await stateStore.GetConnectionAsync(oldHandle, ct);
				if (persisted?.Metadata.GetValueOrDefault("SessionId") != oldSession) return null;
			}
			using var attachDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
			attachDeadline.CancelAfter(TimeSpan.FromSeconds(5));
			await sink.OutputGate.WaitAsync(attachDeadline.Token);
			try
			{
				if (sink.Ended || connectionService.Get(oldHandle) is null) return null;
				var opening = await replayStore.OpenAsync(oldSession, lastSeq, ct);
				var linesLost = false;
				if (opening is IncompleteReplay gap)
				{
					if (!readsGap)
					{
						logger.LogInformation("Replay for {Handle} is incomplete ({Reason}); starting a fresh session", oldHandle, gap.Reason);
						return null;
					}
					logger.LogInformation("Replay for {Handle} is incomplete ({Reason}); sending the frames still kept", oldHandle, gap.Reason);
					opening = (await replayStore.OpenRecallAsync(oldSession, lastSeq, ct)).Frames;
					linesLost = true;
				}
				if (opening is not ReplayFrames frames) return null;
				await using var replay = frames;
				var consumed = await resumeTokens.TryConsumeAsync(token, ct);
				if (!consumed.Found || consumed.Handle != oldHandle || consumed.Session != oldSession) return null;
				// Logout and this transition CAS the same persisted incarnation. Perform the fence
				// after token consumption and before sending any remembered output.
				if (stateStore is not null)
				{
					if (persisted is null || !await stateStore.TryUpdateTransportAsync(oldHandle, oldSession,
						persisted.PlayerObjid, persisted.State, transport.RemoteIp, transport.Hostname, transport.IsSecure, orderedPrompts: true, ct))
						return null;
				}
				if (sink.Ended || connectionService.Get(oldHandle) is null) return null;
				detachedTracker.Reattach(oldHandle);
				var previous = sink.Current;
				sink.Detach();
				if (previous is not null) await CloseTransportAsync(previous, ct);
				await SendTransportAsync(transport, SeqEnvelope.Reattached(), ct);
				if (linesLost) await SendTransportAsync(transport, SeqEnvelope.LinesLost(), ct);
				// Sent as read, a page at a time, while this resume still holds the output gate: live output
				// cannot overtake the replay, and memory does not grow with the session's history. Frames
				// vanishing part-way throw, so the resume fails instead of claiming a complete history; the
				// frames still kept after a gap end short instead, and the tab is told so.
				await foreach (var frame in replay.ReadAsync(ct))
					await SendTransportAsync(transport, frame, ct);
				if (linesLost && replay.Short) await SendTransportAsync(transport, SeqEnvelope.LinesLost(), ct);
				var newToken = await resumeTokens.MintAsync(oldHandle, oldSession, ct);
				await SendTransportAsync(transport, SeqEnvelope.ResumeToken(newToken), ct);
				sink.TokenIssuedAt = DateTimeOffset.UtcNow;
				await SetExpiryAsync(oldHandle, null, ct);
				if (!sink.TryAttach(transport)) return null;
				return (oldHandle, oldSession);
			}
			catch
			{
				ScheduleExpiry(oldHandle, oldSession, grace);
				throw;
			}
			finally { sink.OutputGate.Release(); }
		}
		finally { sink.ResumeGate.Release(); }
	}

	/// <summary>
	/// Tells the engine the session resumed, so it re-sends the state a connect sends (room, channels):
	/// replay covers only the frames after the client's lastSeq, and a reloaded page has none of the
	/// earlier ones. A failure costs the client that refresh, not the connection.
	/// </summary>
	private async Task AnnounceResumedAsync(long handle, string session, CancellationToken ct)
	{
		try
		{
			await publishEndpoint.Publish(new SessionResumedMessage(handle, session), ct);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
		{
			logger.LogWarning(ex, "Could not announce the resumed session for {Handle}; its state is not re-sent", handle);
		}
	}

	/// <summary>
	/// Tells the engine the session is held with nobody reading it, so the player stops counting as online
	/// until it resumes or expires. A failure leaves the player listed until then, nothing worse.
	/// </summary>
	private async Task AnnounceDetachedAsync(long handle, string session, DateTimeOffset heldUntil, CancellationToken ct)
	{
		try
		{
			await publishEndpoint.Publish(new SessionDetachedMessage(handle, session, heldUntil), ct);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Could not announce the held session for {Handle}; it stays listed as online", handle);
		}
	}

	private async Task SetExpiryAsync(long handle, DateTimeOffset? expiry, CancellationToken ct)
	{
		if (stateStore is not null)
			await stateStore.UpdateMetadataAsync(handle, "ResumeExpiresAt", expiry?.ToUnixTimeMilliseconds().ToString() ?? "0", ct);
	}

	private void ScheduleExpiry(long handle, string session, TimeSpan remaining) =>
		detachedTracker.Detach(handle, async () =>
		{
			var sink = sinkRegistry.Get(handle);
			if (sink is null || sink.SessionId != session) return;
			await sink.ResumeGate.WaitAsync();
			try
			{
				if (sink.Current is not null) return;
				sink.SealOnEnd = await SealForAsync(handle, session);
				try { await connectionService.DisconnectAsync(handle); }
				finally
				{
					_traffic.End(handle);
					descriptorGenerator.ReleaseWebSocketDescriptor(handle);
					sinkRegistry.Remove(handle);
				}
			}
			finally { sink.ResumeGate.Release(); }
		}, remaining);

	public async Task RestoreDormantAsync(SharpMUSH.Library.Services.Interfaces.ConnectionStateData data,
		DateTimeOffset expiry, CancellationToken ct)
	{
		var session = data.Metadata["SessionId"];
		await SetExpiryAsync(data.Handle, expiry, ct);
		descriptorGenerator.ReserveWebSocketDescriptor(data.Handle);
		var sink = sinkRegistry.GetOrCreate(data.Handle);
		sink.SessionId = session;
		connectionService.RestoreDormant(data, CreateOutput(data.Handle, session, sink), CreateDisconnect(data.Handle, session, sink));
		ScheduleExpiry(data.Handle, session, expiry - DateTimeOffset.UtcNow);
	}

	private static async Task SendTransportAsync(IDuplexTransport transport, ReadOnlyMemory<byte> data, CancellationToken ct = default)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(5));
		await transport.SendAsync(data, deadline.Token).WaitAsync(deadline.Token);
	}

	private async Task CloseTransportAsync(IDuplexTransport transport, CancellationToken ct = default)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(5));
		try { await transport.CloseAsync(deadline.Token).WaitAsync(deadline.Token); }
		catch (Exception ex) { logger.LogDebug(ex, "Transport close did not complete cleanly"); }
	}

	private Func<byte[], ValueTask> CreateOutput(long handle, string session, SessionSink sink) => async data =>
	{
		await sink.OutputGate.WaitAsync();
		try
		{
			if (sink.Ended) return;
			var (_, wrapped) = await replayStore.AppendAsync(session, data, CancellationToken.None);
			if (sink.Ended)
			{
				// The session ended while this frame was written. A hold that ran out keeps the output for its tab, this
				// frame with it; any other ending purges what the cleanup may already have dropped before this append.
				if (sink.SealOnEnd is not null) return;
				using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
				await replayStore.DropAsync(session, cleanup.Token);
				return;
			}
			if (sink.Current is not { } current) return;
			var counter = _traffic.For(handle);
			counter.Writing(wrapped.Length);
			try
			{
				await SendTransportAsync(current, wrapped);
				counter.Written(wrapped.Length);
			}
			catch (Exception ex)
			{
				counter.Dropped(wrapped.Length);
				logger.LogWarning(ex, "Socket output failed for {Handle}; preserving replay and detaching transport", handle);
				if (sink.Detach(current))
				{
					var heldUntil = DateTimeOffset.UtcNow.Add(grace);
					using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
					try { await SetExpiryAsync(handle, heldUntil, deadline.Token); }
					catch (Exception expiryError) { logger.LogWarning(expiryError, "Could not persist detached expiry for {Handle}", handle); }
					finally { ScheduleExpiry(handle, session, grace); }
					await CloseTransportAsync(current);
					using var announce = new CancellationTokenSource(TimeSpan.FromSeconds(5));
					await AnnounceDetachedAsync(handle, session, heldUntil, announce.Token);
				}
			}
		}
		finally { sink.OutputGate.Release(); }
	};

	private Action CreateDisconnect(long handle, string session, SessionSink sink) => () =>
	{
		var current = sink.End();
		var seal = sink.SealOnEnd;
		sinkRegistry.Remove(handle);
		_traffic.End(handle);
		descriptorGenerator.ReleaseWebSocketDescriptor(handle);
		detachedTracker.Reattach(handle);
		TimerGraceScheduler.Fire(async () =>
		{
			using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			// A hold that ran out keeps the session's output for the tab that held it; anything else purges it.
			if (seal is not null)
			{
				try
				{
					await resumeTokens.SealAsync(session, seal, cleanup.Token);
					logger.LogInformation("Session {Handle} ended unclaimed; its output is kept for its tab to recall", handle);
					return;
				}
				catch (Exception ex)
				{
					logger.LogWarning(ex, "Could not keep the output of ended session {Handle} for recall; purging it", handle);
				}
			}
			try
			{
				await sink.OutputGate.WaitAsync(cleanup.Token);
				try { await replayStore.DropAsync(session, cleanup.Token); }
				finally { sink.OutputGate.Release(); }
			}
			catch (Exception ex) { logger.LogWarning(ex, "Could not purge replay for ended session {Handle}", handle); }
			try
			{
				if (current is not null)
				{
					try { await SendTransportAsync(current, SeqEnvelope.Bye()); }
					finally { await CloseTransportAsync(current); }
				}
			}
			finally
			{
				for (var attempt = 0; attempt < 5; attempt++)
				{
					using var revokeDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
					try { await resumeTokens.RevokeSessionAsync(session, revokeDeadline.Token).AsTask().WaitAsync(revokeDeadline.Token); break; }
					catch (Exception ex)
					{
						logger.LogWarning(ex, "Session revocation failed for {Handle}; attempt {Attempt}", handle, attempt + 1);
						await Task.Delay(TimeSpan.FromSeconds(1));
					}
				}
			}
		}, ex => logger.LogError(ex, "Error closing transport for handle {Handle}", handle));
	};

	/// <summary>
	/// Who an expiring session played, for its seal: only a play session logged in as a character of an account is kept
	/// for recall. A guest has no account, and its character may be someone else's next; the portal's background terminal
	/// shows nothing. Null leaves the ending as any other, purged.
	/// </summary>
	private async Task<SealedSession?> SealForAsync(long handle, string session)
	{
		if (stateStore is null || connectionService.Get(handle) is not { PresenceClass: "play" }) return null;
		try
		{
			using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			return await stateStore.GetConnectionAsync(handle, deadline.Token) is { } data
				&& data.Metadata.GetValueOrDefault("SessionId") == session
				? SealOf(data, DateTimeOffset.UtcNow)
				: null;
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Could not read who ended session {Handle} played; its output is purged", handle);
			return null;
		}
	}

	/// <summary>The seal of a session that ended at <paramref name="endedAt"/>, when it is one a tab may recall.</summary>
	internal static SealedSession? SealOf(SharpMUSH.Library.Services.Interfaces.ConnectionStateData data, DateTimeOffset endedAt) =>
		data is { ConnectionType: "websocket", PlayerObjid: { Length: > 0 } player }
		&& data.Metadata.GetValueOrDefault("PresenceClass", "play") == "play"
		&& data.Metadata.GetValueOrDefault("ResumeRevoked") != "1"
			? new SealedSession(player, data.Metadata.GetValueOrDefault("AccountId") ?? string.Empty, endedAt,
				data.Metadata.GetValueOrDefault("SSL") == "1")
			: null;

	/// <summary>
	/// Answers a resume whose session is gone. When it ended because its hold ran out, and the tab reads a recall, the
	/// tab gets the frames it missed once the engine allows it, between a <c>recallStart</c> and a <c>recallEnd</c>,
	/// before the fresh session begins. The token is spent first: the request that spends it owns the ended session, so
	/// it recalls once, and a request that loses the race leaves the winner's frames alone. The owner then releases the
	/// ended session's output whatever the outcome: its tab has come back, and it cannot be recalled a second time.
	/// </summary>
	/// <returns>Whether the tab was sent a recall.</returns>
	private async Task<bool> RecallAsync(IDuplexTransport transport, string session, string token, long lastSeq,
		bool readsRecall, CancellationToken ct)
	{
		if (await resumeTokens.TryGetSealAsync(session, ct) is not SealedSession seal) return false;
		var spent = await resumeTokens.TryConsumeAsync(token, ct);
		if (!spent.Found || spent.Session != session) return false;
		try
		{
			if (!readsRecall || !await RecallAllowedAsync(session, seal, transport, ct)) return false;
			RecallOpening opening;
			try
			{
				opening = await replayStore.OpenRecallAsync(session, lastSeq, ct);
			}
			catch (Exception ex) when (!ct.IsCancellationRequested)
			{
				logger.LogWarning(ex, "Could not read the kept output of ended session {Session}; starting a fresh session", session);
				return false;
			}
			await using var frames = opening.Frames;
			await SendTransportAsync(transport, SeqEnvelope.RecallStart(seal.EndedAt, opening.Complete), ct);
			var (sent, whole) = await SendRecalledAsync(transport, session, frames, ct);
			await SendTransportAsync(transport, SeqEnvelope.RecallEnd(whole), ct);
			logger.LogInformation("Recalled {Count} frames of ended session {Session} (complete: {Complete})",
				sent, session, opening.Complete && whole);
			return true;
		}
		finally
		{
			await ReleaseEndedAsync(session);
		}
	}

	/// <summary>
	/// Sends the kept frames in order. A page of them that cannot be read ends the recall short, so the tab is told some
	/// lines are missing and still logs in; a frame the tab cannot be sent is a lost connection and is thrown.
	/// </summary>
	/// <returns>How many frames were sent, and whether every kept frame was.</returns>
	private async Task<(int Sent, bool Whole)> SendRecalledAsync(IDuplexTransport transport, string session,
		ReplayFrames frames, CancellationToken ct)
	{
		var sent = 0;
		await using var reader = frames.ReadAsync(ct).GetAsyncEnumerator(ct);
		while (true)
		{
			try
			{
				if (!await reader.MoveNextAsync()) return (sent, !frames.Short);
			}
			catch (Exception ex) when (!ct.IsCancellationRequested)
			{
				logger.LogWarning(ex, "Kept output of ended session {Session} stopped being readable after {Count} frames", session, sent);
				return (sent, false);
			}
			await SendTransportAsync(transport, reader.Current, ct);
			sent++;
		}
	}

	/// <summary>
	/// The engine's answer to a recall. An engine that does not answer in time is a refusal: the tab logs in fresh rather
	/// than losing its connection over the lines it missed.
	/// </summary>
	private async Task<bool> RecallAllowedAsync(string session, SealedSession seal, IDuplexTransport transport,
		CancellationToken ct)
	{
		if (authorization is null) return false;
		try
		{
			return await authorization.AuthorizeRecallAsync(session, seal, transport, ct);
		}
		catch (Exception ex) when (!ct.IsCancellationRequested)
		{
			logger.LogWarning(ex, "Recall of ended session {Session} was not authorized in time; starting a fresh session", session);
			return false;
		}
	}

	private async Task ReleaseEndedAsync(string session)
	{
		using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		try
		{
			await resumeTokens.RevokeSessionAsync(session, cleanup.Token);
			await resumeTokens.ForgetSealAsync(session, cleanup.Token);
			await replayStore.DropAsync(session, cleanup.Token);
		}
		catch (Exception ex) { logger.LogWarning(ex, "Could not release ended session {Session} after its tab returned", session); }
	}

	/// <summary>
	/// The presence class carried on the first frame — "play" for a real interactive session, "portal" for
	/// a background query connection. Read from either a hello or a resume-to-dead first frame; defaults to
	/// "play" so telnet and older clients are unaffected.
	/// </summary>
	private static string ReadPresenceClass(string firstFrame)
	{
		if (SeqEnvelope.TryReadHello(firstFrame, out var helloClass))
			return helloClass;
		if (SeqEnvelope.TryReadResume(firstFrame, out _, out _, out var resumeClass))
			return resumeClass;
		return "play";
	}

	/// <summary>Registers a fresh session and returns its per-incarnation session id.</summary>
	/// <param name="terminalTypes">What the first frame says the terminal is, recorded with the registration so the
	/// connection's first line (a guest or token login, and the connect hooks it runs) already reads it.</param>
	private async Task<string> RegisterFreshAsync(IDuplexTransport transport, long handle, string presenceClass, bool signIn,
		IReadOnlyList<string>? terminalTypes, CancellationToken ct)
	{
		// A fresh incarnation gets a unique session id. Replay is keyed by it (never by the reusable
		// handle), so a recycled handle's new occupant can never read this session's buffer, and vice
		// versa — closing the cross-session replay leak at its root rather than relying on purge timing.
		var session = Guid.NewGuid().ToString("N");

		var sink = sinkRegistry.GetOrCreate(handle);
		sink.Attach(transport);
		_traffic.Start(handle);

		sink.SessionId = session;
		var output = CreateOutput(handle, session, sink);
		await connectionService.RegisterAsync(handle, transport.RemoteIp, transport.Hostname, transport.Kind,
			output, output, () => Encoding.UTF8, CreateDisconnect(handle, session, sink),
			presenceClass: presenceClass, isSecure: transport.IsSecure, sessionId: session, signIn: signIn, terminalTypes: terminalTypes,
			cancellationToken: ct);

		var token = await resumeTokens.MintAsync(handle, session, ct);
		await SendTransportAsync(transport, SeqEnvelope.ResumeToken(token), ct);
		sink.TokenIssuedAt = DateTimeOffset.UtcNow;
		return session;
	}

	/// <summary>
	/// A browser's <c>oob</c> frame is GMCP: its Core session reads it first (keeping <c>Core.Supports</c> and answering
	/// <c>Core.Ping</c>), and then it reaches the game as a telnet client's GMCP does.
	/// </summary>
	private async Task PublishGmcpAsync(long handle, string package, string data, CancellationToken ct)
	{
		if (sinkRegistry.Get(handle) is { } sink)
		{
			sink.Gmcp ??= CreateGmcpSession(handle);
			await sink.Gmcp.HandleAsync(package, data);
		}

		await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
			handle, new GMCPSignalMessage(handle, package, data), ct);
	}

	/// <summary>
	/// A WebSocket connection's GMCP Core session. What it sends (a <c>Core.Ping</c> answer) goes out in the envelope
	/// the browser reads its packages in; a change to the modules listed reaches the game as a telnet client's does.
	/// The session outlives the socket that made it (a resumed socket keeps the list), so it holds no socket's
	/// cancellation token: a resumed socket's change must not be published with the closed one's.
	/// </summary>
	private GmcpServerSession CreateGmcpSession(long handle) =>
		new((package, data) => connectionService.Get(handle) is { } connection
			? connection.OutputFunction(WebSocketControlFrame.OobEnvelope(package, data))
			: ValueTask.CompletedTask)
		{
			OnSupportsChangedAsync = async modules =>
			{
				IReadOnlyList<string> listed =
					[.. modules.Select(module => new GmcpModule(module.Key, module.Value).ToString())];
				connectionService.UpdateCapabilities(handle, current => current with { GmcpModules = GmcpSupports.Format(listed) });
				await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
					handle, new GMCPSupportsMessage(handle, listed), CancellationToken.None);
			}
		};

	private async Task PublishInputAsync(long handle, string message, CancellationToken ct)
	{
		_traffic.For(handle).Received(Encoding.UTF8.GetByteCount(message));
		var isLine = WebSocketControlFrame.TryParseLine(message, out var line);
		var length = isLine ? line!.Length : message.Length;
		if (connectionService.Get(handle) is { } sender && sender.RefusesInput(length, settings?.GuestInputLimit ?? 0))
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new InputRefusedMessage(handle, length, sender.SessionId), ct);
		else if (isLine)
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new WebSocketInputMessage(handle, line!, connectionService.Get(handle)?.SessionId), ct);
		else if (WebSocketControlFrame.TryParseNaws(message, out var cols, out var rows))
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new NAWSUpdateMessage(handle, rows, cols), ct);
		else if (WebSocketControlFrame.TryParseTerminalTypes(message, out var types))
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new TerminalTypeNegotiatedMessage(handle, types), ct);
		else if (WebSocketControlFrame.TryParseTimeZone(message, out var zone))
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new ClientTimeZoneMessage(handle, zone), ct);
		else if (WebSocketControlFrame.TryParseForm(message, out var form, out var answers))
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new FormSentMessage(handle, form, answers, connectionService.Get(handle)?.SessionId), ct);
		else if (WebSocketControlFrame.TryParseOob(message, out var package, out var data))
			await PublishGmcpAsync(handle, package, data, ct);
		else if (WebSocketControlFrame.IsReservedFrame(message))
			logger.LogDebug("Dropped a control frame this socket server does not read on handle {Handle}", handle);
		else
			await ConnectionInputPublisher.PublishAsync(publishEndpoint, connectionService, logger,
				handle, new WebSocketInputMessage(handle, message, connectionService.Get(handle)?.SessionId), ct);
	}
}
