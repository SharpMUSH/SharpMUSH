using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;

namespace SharpMUSH.SocketServer.Consumers;

/// <summary>
/// The main process started: players hear so, and it is told again which telnet ports players reach this server on
/// (<see cref="TelnetListenersMessage"/>), in case it missed the last report.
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
			// The notice went out; the next MSSP report request carries the ports again.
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
