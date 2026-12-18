using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;

namespace SharpMUSH.SocketServer.Consumers;

/// <summary>
/// The main process started: players hear so, and it is told again where this server listens, since it keeps that in
/// memory (<see cref="TelnetListenersMessage"/>).
/// </summary>
public class MainProcessReadyConsumer(EngineLifecycleNoticeService notices, IMessageBus bus, ConnectionServerOptions options)
	: IMessageConsumer<MainProcessReadyMessage>
{
	public async Task HandleAsync(MainProcessReadyMessage message, CancellationToken cancellationToken = default)
	{
		await bus.Publish(MsspReportRequestService.Listeners(options), cancellationToken);
		await notices.NotifyAsync(message.Timestamp, true, cancellationToken);
	}
}

public class MainProcessShutdownConsumer(EngineLifecycleNoticeService notices)
	: IMessageConsumer<MainProcessShutdownMessage>
{
	public Task HandleAsync(MainProcessShutdownMessage message, CancellationToken cancellationToken = default)
		=> notices.NotifyAsync(message.Timestamp, false, cancellationToken);
}
