using System.Collections.Concurrent;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.SocketServer.Services;

public interface ISessionResumeAuthorizationService
{
	Task<bool> AuthorizeAsync(long handle, string session, IDuplexTransport transport, CancellationToken ct);

	/// <summary>
	/// Whether the engine lets <paramref name="transport"/> recall the output of <paramref name="session"/>, which ended
	/// when its hold ran out: the account is still active and still owns the character, and the character could connect
	/// from here now.
	/// </summary>
	Task<bool> AuthorizeRecallAsync(string session, SealedSession seal, IDuplexTransport transport, CancellationToken ct);
}

public sealed class SessionResumeAuthorizationService(IMessageBus bus, NatsConsumerRegistry consumers)
	: ISessionResumeAuthorizationService
{
	private readonly ConcurrentDictionary<Guid, TaskCompletionSource<SessionResumeResponseMessage>> _pending = new();

	public async Task<bool> AuthorizeAsync(long handle, string session, IDuplexTransport transport, CancellationToken ct)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(15));
		ct = deadline.Token;
		await consumers.WaitUntilReadyAsync(ct);
		var id = Guid.NewGuid();
		var completion = new TaskCompletionSource<SessionResumeResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		_pending[id] = completion;
		try
		{
			await bus.Publish(new SessionResumeRequestMessage(id, handle, session,
				transport.RemoteIp, transport.Hostname, transport.IsSecure)
			{ OrderedPrompts = true }, ct);
			var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
			if (response.Handle != handle || response.SessionId != session) return false;
			if (response.Retryable) throw new IOException("Engine authorization is temporarily unavailable.");
			return response.Accepted;
		}
		finally { _pending.TryRemove(id, out _); }
	}

	public void Complete(SessionResumeResponseMessage response)
	{
		if (_pending.TryGetValue(response.RequestId, out var pending)) pending.TrySetResult(response);
	}

	private readonly ConcurrentDictionary<Guid, TaskCompletionSource<SessionRecallResponseMessage>> _recalls = new();

	public async Task<bool> AuthorizeRecallAsync(string session, SealedSession seal, IDuplexTransport transport, CancellationToken ct)
	{
		if (seal.Secure && !transport.IsSecure) return false;
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(15));
		ct = deadline.Token;
		await consumers.WaitUntilReadyAsync(ct);
		var id = Guid.NewGuid();
		var completion = new TaskCompletionSource<SessionRecallResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		_recalls[id] = completion;
		try
		{
			await bus.Publish(new SessionRecallRequestMessage(id, session, seal.PlayerObjid, seal.AccountId,
				transport.RemoteIp, transport.Hostname, transport.IsSecure), ct);
			var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
			return response.SessionId == session && response.Accepted;
		}
		finally { _recalls.TryRemove(id, out _); }
	}

	public void Complete(SessionRecallResponseMessage response)
	{
		if (_recalls.TryGetValue(response.RequestId, out var pending)) pending.TrySetResult(response);
	}
}

public sealed class SessionRecallResponseConsumer(SessionResumeAuthorizationService authorization)
	: IMessageConsumer<SessionRecallResponseMessage>
{
	public Task HandleAsync(SessionRecallResponseMessage message, CancellationToken cancellationToken = default)
	{
		authorization.Complete(message);
		return Task.CompletedTask;
	}
}

public sealed class SessionResumeResponseConsumer(SessionResumeAuthorizationService authorization)
	: IMessageConsumer<SessionResumeResponseMessage>
{
	public Task HandleAsync(SessionResumeResponseMessage message, CancellationToken cancellationToken = default)
	{
		authorization.Complete(message);
		return Task.CompletedTask;
	}
}
