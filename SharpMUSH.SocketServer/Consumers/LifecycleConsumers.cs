using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;

namespace SharpMUSH.SocketServer.Consumers;

/// <summary>
/// The main process started: players hear so, and it is told again where this server listens, since it keeps that in
/// memory (<see cref="TelnetListenersMessage"/>).
/// </summary>
public class MainProcessReadyConsumer(EngineLifecycleNoticeService notices, IMessageBus bus, ConnectionServerOptions options,
	ILogger<MainProcessReadyConsumer> logger)
	: IMessageConsumer<MainProcessReadyMessage>
{
	public async Task HandleAsync(MainProcessReadyMessage message, CancellationToken cancellationToken = default)
	{
		await notices.NotifyAsync(message.Timestamp, true, cancellationToken);
		try
		{
			await bus.Publish(MsspReportRequestService.Listeners(options), cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			// The notice went out; until this reaches the main process, a port of 0 reports the connection server's default.
			logger.LogWarning(ex, "Could not tell the main process which telnet ports this server listens on");
		}
	}
}

public class MainProcessShutdownConsumer(EngineLifecycleNoticeService notices)
	: IMessageConsumer<MainProcessShutdownMessage>
{
	public Task HandleAsync(MainProcessShutdownMessage message, CancellationToken cancellationToken = default)
		=> notices.NotifyAsync(message.Timestamp, false, cancellationToken);
}
