using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.SocketServer.ProtocolHandlers;

namespace SharpMUSH.SocketServer.Services;

/// <summary>Restores resumable browser sessions and removes records with no surviving transport.</summary>
public class ConnectionCleanupService(
	IConnectionStateStore stateStore,
	ILogger<ConnectionCleanupService> logger,
	ConnectionPump pump,
	IConfiguration configuration,
	SharpMUSH.Messaging.Abstractions.IMessageBus bus,
	IResumeTokenStore resumeTokens) : IHostedService
{
	public async Task StartAsync(CancellationToken cancellationToken)
	{
		var grace = TimeSpan.FromSeconds(configuration.GetValue("Session:GraceSeconds", 1800.0));
		await Parallel.ForEachAsync(await stateStore.GetAllConnectionsAsync(cancellationToken),
			new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
			async (record, ct) =>
		{
			var (handle, data) = record;
			using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
			deadline.CancelAfter(TimeSpan.FromSeconds(10));
			try
			{
				var expiry = ResumeExpiry(data, grace);
				if (data.ConnectionType == "websocket"
					&& data.Metadata.GetValueOrDefault("ResumeRevoked") != "1"
					&& Guid.TryParseExact(data.Metadata.GetValueOrDefault("SessionId"), "N", out _)
					&& expiry > DateTimeOffset.UtcNow)
				{
					await pump.RestoreDormantAsync(data, expiry, deadline.Token);
					logger.LogInformation("Restored dormant browser session {Handle} until {Expiry}", handle, expiry);
				}
				else
				{
					await SealAsync(data, expiry, ct);
					// Its own deadline, from here: however long the seal took, the record is still removed.
					using var ending = CancellationTokenSource.CreateLinkedTokenSource(ct);
					ending.CancelAfter(TimeSpan.FromSeconds(10));
					await stateStore.RemoveConnectionAsync(handle, ending.Token);
					if (data.Metadata.GetValueOrDefault("SessionId") is { Length: > 0 } sessionId)
						await bus.Publish(new SharpMUSH.Messaging.Messages.ConnectionClosedMessage(
							handle, DateTimeOffset.UtcNow, sessionId), ending.Token);
				}
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception ex)
			{
				logger.LogWarning(ex, "Could not recover persisted connection {Handle}; continuing startup", handle);
			}
		});
	}

	/// <summary>
	/// A browser session whose hold ran out while no server held it ends as one that ran out here does: its output is
	/// kept for the tab to recall. Best effort, on a deadline of its own: a seal that cannot be written in time leaves the
	/// tab to log in fresh, and the record is still removed and its close still announced.
	/// </summary>
	private async Task SealAsync(ConnectionStateData data, DateTimeOffset expiry, CancellationToken ct)
	{
		if (data.Metadata.GetValueOrDefault("SessionId") is not { Length: > 0 } ended
			|| ConnectionPump.SealOf(data, expiry < DateTimeOffset.UtcNow ? expiry : DateTimeOffset.UtcNow) is not { } seal)
			return;
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(5));
		try
		{
			await resumeTokens.SealAsync(ended, seal, deadline.Token);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
		{
			logger.LogWarning(ex, "Could not keep the output of ended session {Handle} for recall", data.Handle);
		}
	}

	internal static DateTimeOffset ResumeExpiry(ConnectionStateData data, TimeSpan grace)
	{
		if (long.TryParse(data.Metadata.GetValueOrDefault("ResumeExpiresAt"), out var deadline) && deadline > 0)
			return DateTimeOffset.FromUnixTimeMilliseconds(deadline);
		// Allow one heartbeat interval in addition to grace after an abrupt owner loss.
		return data.LastSeen.Add(grace).AddMinutes(1);
	}

	public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
