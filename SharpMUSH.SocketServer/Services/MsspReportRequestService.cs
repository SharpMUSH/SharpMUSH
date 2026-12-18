using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.SocketServer.Configuration;

namespace SharpMUSH.SocketServer.Services;

/// <summary>
/// Asks the main process for the MSSP report and the output settings when this connection server starts,
/// so a restarted one does not wait for either to change before it uses them. It asks again, further apart
/// each time, until both arrive: the first request can be answered before this server's consumers exist
/// (its first start, or a recreated stream), each consumer is created on its own, and an unchanged report
/// is not sent again on its own. Each request goes with the telnet ports this server listens on
/// (<see cref="TelnetListenersMessage"/>), which the game's <c>port</c> and <c>ssl_port</c> follow.
/// </summary>
public sealed class MsspReportRequestService(
	IMessageBus bus,
	MsspReportHolder holder,
	OutputSettingsHolder settings,
	ConnectionServerOptions options,
	ILogger<MsspReportRequestService> logger)
	: BackgroundService
{
	private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
	private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(1);

	/// <summary>The telnet ports <paramref name="options"/> opens: TelnetSslPort only when it is above 0, as Program does.</summary>
	public static TelnetListenersMessage Listeners(ConnectionServerOptions options) =>
		new(options.TelnetPort, Math.Max(0, options.TelnetSslPort));

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		var retry = FirstRetry;
		var received = Task.WhenAll(holder.Received, settings.Received);
		while (!received.IsCompleted && !stoppingToken.IsCancellationRequested)
		{
			try
			{
				await bus.Publish(Listeners(options), stoppingToken);
				await bus.Publish(new MSSPReportRequestMessage(DateTimeOffset.UtcNow), stoppingToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogWarning(ex, "Could not ask the main process for the MSSP report");
			}

			await Task.WhenAny(received, Task.Delay(retry, stoppingToken));
			retry = TimeSpan.FromTicks(Math.Min(retry.Ticks * 2, LongestRetry.Ticks));
		}
	}
}
