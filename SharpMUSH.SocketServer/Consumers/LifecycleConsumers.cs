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
	private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
	private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(1);

	public async Task HandleAsync(MainProcessReadyMessage message, CancellationToken cancellationToken = default)
	{
		await notices.NotifyAsync(message.Timestamp, true, cancellationToken);
		await ReportListenersAsync(cancellationToken);
	}

	/// <summary>
	/// Publishes the ports until one publish succeeds: nothing else sends them once this server has its MSSP report, so a
	/// failure is retried here, further apart each time, without telling players of the start again.
	/// </summary>
	private async Task ReportListenersAsync(CancellationToken cancellationToken)
	{
		var retry = FirstRetry;
		while (true)
		{
			try
			{
				await bus.Publish(MsspReportRequestService.Listeners(options), cancellationToken);
				return;
			}
			catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
			{
				logger.LogWarning(ex, "Could not tell the main process which telnet ports this server listens on; trying again in {Retry}",
					retry);
			}

			await Task.Delay(retry, cancellationToken);
			retry = TimeSpan.FromTicks(Math.Min(retry.Ticks * 2, LongestRetry.Ticks));
		}
	}
}

public class MainProcessShutdownConsumer(EngineLifecycleNoticeService notices)
	: IMessageConsumer<MainProcessShutdownMessage>
{
	public Task HandleAsync(MainProcessShutdownMessage message, CancellationToken cancellationToken = default)
		=> notices.NotifyAsync(message.Timestamp, false, cancellationToken);
}
