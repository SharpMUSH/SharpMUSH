using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;

namespace SharpMUSH.Server.Consumers;

/// <summary>Rechecks current authorization before a transport attaches to a remembered session.</summary>
public sealed class SessionResumeConsumer(
	IConnectionStateStore store,
	IConnectionService connections,
	IAccountService accounts,
	IMediator mediator,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	IMessageBus bus,
	ILogger<SessionResumeConsumer> logger,
	Microsoft.Extensions.Hosting.IHostApplicationLifetime? lifetime = null) : IMessageConsumer<SessionResumeRequestMessage>
{
	public async Task HandleAsync(SessionResumeRequestMessage message, CancellationToken cancellationToken = default)
	{
		var accepted = false;
		var retryable = false;
		try
		{
			if (lifetime is not null && (!lifetime.ApplicationStarted.IsCancellationRequested || lifetime.ApplicationStopping.IsCancellationRequested))
				throw new IOException("Engine startup or shutdown is in progress.");
			accepted = await AuthorizeAsync(message, cancellationToken);
		}
		catch (Exception ex)
		{
			retryable = true;
			logger.LogWarning(ex, "Session resume authorization failed for handle {Handle}", message.Handle);
		}

		await bus.Publish(new SessionResumeResponseMessage(message.RequestId, message.Handle,
			message.SessionId, accepted, retryable), cancellationToken);
	}

	private async Task<bool> AuthorizeAsync(SessionResumeRequestMessage request, CancellationToken ct)
	{
		var persisted = await store.GetConnectionAsync(request.Handle, ct);
		var current = connections.Get(request.Handle);
		if (persisted is null || current is null || string.IsNullOrWhiteSpace(request.SessionId)
			|| persisted.Handle != request.Handle
			|| persisted.Metadata.GetValueOrDefault("SessionId") != request.SessionId
			|| current.Metadata.GetValueOrDefault("SessionId") != request.SessionId
			|| persisted.Metadata.GetValueOrDefault("ResumeRevoked") == "1"
			|| current.Metadata.GetValueOrDefault("ResumeRevoked") == "1"
			|| persisted.ConnectionType != "websocket"
			|| current.Metadata.GetValueOrDefault("ConnectionType") != "websocket"
			|| persisted.State != current.State.ToString()
			|| current.State is not (IConnectionService.ConnectionState.LoggedIn or IConnectionService.ConnectionState.AccountMode)
			|| (persisted.Metadata.GetValueOrDefault("SSL") == "1" && !request.IsSecure))
			return false;

		if (persisted.Metadata.TryGetValue("ResumeExpiresAt", out var expiry)
			&& (!long.TryParse(expiry, out var expiresAt) || expiresAt < 0
				|| (expiresAt > 0 && expiresAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())))
			return false;

		var options = configuration.CurrentValue;
		if (SitelockMatcher.IsBlocked(options.SitelockRules.Rules, request.IpAddress, request.Hostname,
			SitelockMatcher.ConnectFlag)) return false;

		SharpPlayer? player = null;
		if (current.State == IConnectionService.ConnectionState.LoggedIn)
		{
			if (!DBRef.TryParse(persisted.PlayerObjid, out var reference) || reference is not { IsObjid: true }
				|| current.Ref != reference) return false;
			if (await mediator.Send(new GetObjectNodeQuery(reference.Value), ct) is not (AnySharpObject and SharpPlayer found)) return false;
			player = found;
			if (new DBRef(player.Object.Key, player.Object.CreationTime) != reference.Value) return false;
		}
		else if (persisted.PlayerObjid is not null || current.Ref is not null) return false;

		var accountId = persisted.Metadata.GetValueOrDefault("AccountId");
		if (accountId != current.Metadata.GetValueOrDefault("AccountId")) return false;
		var owner = player is null ? null : await accounts.GetAccountForCharacterAsync(current.Ref!.Value, ct);
		if (accountId is not null)
		{
			var account = await accounts.GetByIdAsync(accountId, ct);
			if (account is not { IsActive: true } || (player is not null && owner?.Id != accountId)) return false;
		}
		else if (player is null) return false;
		if (owner is { IsActive: false }) return false;

		var guest = player is not null && await GuestCharacters.IsGuestAsync(player);
		if (guest && (!options.Net.Guests || SitelockMatcher.IsBlocked(options.SitelockRules.Rules,
			request.IpAddress, request.Hostname, SitelockMatcher.GuestFlag))) return false;
		if (!options.Net.Logins && (guest || player is null || !await new AnySharpObject(player).CanLoginWhileClosed()))
			return false;
		if (player is not null && await new AnySharpObject(player).IsNoConnect(options, ct)) return false;

		// Authorization never binds a player or emits a second login event. Reconciliation owns that state.
		if (!await store.TryUpdateTransportAsync(request.Handle, request.SessionId, persisted.PlayerObjid,
			persisted.State, request.IpAddress, request.Hostname, request.IsSecure, request.OrderedPrompts, ct)) return false;
		if (!ReferenceEquals(connections.Get(request.Handle), current)
			|| current.Metadata.GetValueOrDefault("SessionId") != request.SessionId
			|| current.Metadata.GetValueOrDefault("ResumeRevoked") == "1"
			|| current.Metadata.GetValueOrDefault("AccountId") != accountId) return false;
		current.Metadata["InternetProtocolAddress"] = request.IpAddress;
		current.Metadata["HostName"] = request.Hostname;
		current.Metadata["SSL"] = request.IsSecure ? "1" : "0";
		current.Metadata[ConnectionEstablishedMessage.OrderedPromptsMetadata] = request.OrderedPrompts ? "1" : "0";
		return true;
	}
}

/// <summary>
/// Decides whether a tab may recall the output of a session that ended when its hold ran out
/// (<see cref="SessionRecallRequestMessage"/>). The session is gone, so this asks of the character it played what a
/// login asks now: the account is active and owns it, it is no guest, it may connect from this address, and logins are
/// open to it. What it was told belongs to that account, and only while it still owns the character.
/// </summary>
public sealed class SessionRecallConsumer(
	IAccountService accounts,
	IMediator mediator,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	IMessageBus bus,
	ILogger<SessionRecallConsumer> logger) : IMessageConsumer<SessionRecallRequestMessage>
{
	public async Task HandleAsync(SessionRecallRequestMessage message, CancellationToken cancellationToken = default)
	{
		var accepted = false;
		var retryable = false;
		try
		{
			accepted = await AuthorizeAsync(message, cancellationToken);
		}
		catch (Exception ex)
		{
			retryable = true;
			logger.LogWarning(ex, "Recall authorization failed for session {Session}", message.SessionId);
		}

		await bus.Publish(new SessionRecallResponseMessage(message.RequestId, message.SessionId, accepted, retryable),
			cancellationToken);
	}

	private async Task<bool> AuthorizeAsync(SessionRecallRequestMessage request, CancellationToken ct)
	{
		var options = configuration.CurrentValue;
		if (SitelockMatcher.IsBlocked(options.SitelockRules.Rules, request.IpAddress, request.Hostname,
			SitelockMatcher.ConnectFlag)) return false;
		if (!DBRef.TryParse(request.PlayerObjid, out var reference) || reference is not { IsObjid: true }) return false;
		if (await mediator.Send(new GetObjectNodeQuery(reference.Value), ct) is not (AnySharpObject and SharpPlayer player)
			|| new DBRef(player.Object.Key, player.Object.CreationTime) != reference.Value) return false;
		// The same rule as the login it replaces: the character's account, when it has one, may sign in. A session
		// bound through an account (telnet account mode) also needs the character still to be that account's.
		var account = await accounts.GetAccountForCharacterAsync(reference.Value, ct);
		if (account is { IsActive: false }) return false;
		if (request.AccountId is { Length: > 0 } bound && account?.Id != bound) return false;
		if (await GuestCharacters.IsGuestAsync(player)) return false;
		if (!options.Net.Logins && !await new AnySharpObject(player).CanLoginWhileClosed()) return false;
		return !await new AnySharpObject(player).IsNoConnect(options, ct);
	}
}

/// <summary>
/// The connection server rebound a socket to a session (<see cref="SessionResumedMessage"/>). When it is
/// the incarnation this engine knows, logged in as a player, the connect-time state is sent again: see
/// <see cref="ConnectionResumedNotification"/>.
/// </summary>
public sealed class SessionResumedConsumer(IConnectionService connections, IPublisher publisher,
	IConnectionHoldAnnounceService holds, IMediator mediator, ILogger<SessionResumedConsumer> logger)
	: IMessageConsumer<SessionResumedMessage>
{
	public async Task HandleAsync(SessionResumedMessage message, CancellationToken cancellationToken = default)
	{
		if (connections.Get(message.Handle) is not { } connection
			|| connection.Metadata.GetValueOrDefault("SessionId") != message.SessionId)
			return;

		connections.Update(message.Handle, "Detached", "0");
		if (connection is not { State: IConnectionService.ConnectionState.LoggedIn, Ref: { } player })
			return;

		// The character was said to have partially disconnected while the tab was away: it is back.
		if (connection.Metadata.GetValueOrDefault(SessionDetachedConsumer.HeldAnnouncedMetadata) == "1")
		{
			connections.Update(message.Handle, SessionDetachedConsumer.HeldAnnouncedMetadata, "0");
			// The room hearing it is a courtesy: the tab gets its state back below whatever happens here.
			try
			{
				if (await mediator.Send(new GetObjectNodeQuery(player), cancellationToken) is AnySharpObject and SharpPlayer found)
					await holds.AnnounceReturnedAsync(found, connection.IsHidden);
			}
			catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
			{
				logger.LogWarning(ex, "Could not announce that {Handle} reconnected", message.Handle);
			}
		}

		await publisher.Publish(new ConnectionResumedNotification(message.Handle, player), cancellationToken);
	}
}

/// <summary>
/// The connection server is holding a session whose client dropped (<see cref="SessionDetachedMessage"/>).
/// Until it resumes, nobody is at the other end, so the player is not online
/// (<see cref="IConnectionService.ConnectionData.IsPresent"/>). A play session still held once
/// <see cref="SettleDelay"/> has passed is said to have partially disconnected
/// (<see cref="IConnectionHoldAnnounceService.AnnounceHeldAsync"/>), and the character's other connections are told:
/// a page reload or a moment without signal comes back sooner, and says nothing.
/// </summary>
public sealed class SessionDetachedConsumer(
	IConnectionService connections,
	IConnectionHoldAnnounceService holds,
	IMediator mediator,
	INotifyService notify,
	TimeProvider time,
	ILogger<SessionDetachedConsumer> logger)
	: IMessageConsumer<SessionDetachedMessage>
{
	/// <summary>Connection metadata: <c>1</c> once a held session was said to have partially disconnected.</summary>
	public const string HeldAnnouncedMetadata = SharpMUSH.Implementation.Handlers.ConnectionStateEventHandler.HeldAnnouncedMetadata;

	/// <summary>How long a session is held before it is said to have partially disconnected.</summary>
	public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(10);

	/// <summary>The delay this consumer waits; <see cref="SettleDelay"/> unless a test sets another.</summary>
	public TimeSpan Settle { get; init; } = SettleDelay;

	public Task HandleAsync(SessionDetachedMessage message, CancellationToken cancellationToken = default)
	{
		if (connections.Get(message.Handle) is not { } connection
			|| connection.Metadata.GetValueOrDefault("SessionId") != message.SessionId)
			return Task.CompletedTask;

		// The latest drop's hold is the one its timer checks for: an earlier timer still running finds another and stays
		// quiet, and the flag keeps a hold already announced from being announced again.
		connections.Update(message.Handle, "Detached", message.HeldUntil.ToUnixTimeMilliseconds().ToString());
		if (connection is not { State: IConnectionService.ConnectionState.LoggedIn, Ref: not null }
			|| connection.PresenceClass == PresenceClasses.Portal)
			return Task.CompletedTask;

		return Settle <= TimeSpan.Zero
			? AnnounceIfStillHeldAsync(message)
			: AnnounceLaterAsync(message);
	}

	private Task AnnounceLaterAsync(SessionDetachedMessage message)
	{
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(Settle, time);
				await AnnounceIfStillHeldAsync(message);
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "Could not announce the held session {Handle}", message.Handle);
			}
		});
		return Task.CompletedTask;
	}

	/// <summary>
	/// Says the session has partially disconnected, unless it is back, was said to already, or is held again by a later
	/// drop than <paramref name="message"/> (whose own settle delay has not passed yet).
	/// </summary>
	public async Task AnnounceIfStillHeldAsync(SessionDetachedMessage message)
	{
		if (!StillHeld(message, out var player, out var hidden)
			|| connections.Get(message.Handle)?.Metadata.GetValueOrDefault(HeldAnnouncedMetadata) == "1")
			return;

		connections.Update(message.Handle, HeldAnnouncedMetadata, "1");
		await foreach (var other in connections.Get(player)
			.Where(c => c.Handle != message.Handle && c.IsPresent))
		{
			// A tab back meanwhile ends the telling: it is said to have reconnected instead.
			if (!StillHeld(message, out _, out _)) return;
			// One connection that cannot be told is no reason the others, or the room, are not.
			try { await notify.Notify(other.Handle, ErrorMessages.Notifications.YouHavePartiallyDisconnected); }
			catch (Exception ex) { logger.LogWarning(ex, "Could not tell {Handle} of the partial disconnect", other.Handle); }
		}
		if (await mediator.Send(new GetObjectNodeQuery(player)) is AnySharpObject and SharpPlayer found
			&& StillHeld(message, out _, out _))
			await holds.AnnounceHeldAsync(found, hidden);
	}

	private bool StillHeld(SessionDetachedMessage message, out DBRef player, out bool hidden)
	{
		player = default;
		hidden = false;
		if (connections.Get(message.Handle) is not { State: IConnectionService.ConnectionState.LoggedIn, Ref: { } bound } connection
			|| connection.Metadata.GetValueOrDefault("SessionId") != message.SessionId
			|| !connection.IsDetached
			|| connection.Metadata.GetValueOrDefault("Detached") != message.HeldUntil.ToUnixTimeMilliseconds().ToString())
			return false;
		player = bound;
		hidden = connection.IsHidden;
		return true;
	}
}
