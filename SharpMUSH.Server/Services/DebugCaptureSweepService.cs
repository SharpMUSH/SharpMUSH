using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Services.DebugCapture;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Keeps the portal's debug captures from leaving objects changed: at startup it puts back what a capture cut short
/// by a restart changed, then it stops every capture the portal stopped asking about or that reached its time limit.
/// </summary>
public sealed class DebugCaptureSweepService(IDebugCaptureService captures, TimeProvider clock,
	ILogger<DebugCaptureSweepService> logger) : BackgroundService
{
	private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			await captures.RestoreLeftoversAsync(stoppingToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogError(ex, "Putting back the debug captures a restart cut short failed; it is tried again at the next start");
		}

		using var timer = new PeriodicTimer(Interval, clock);
		try
		{
			while (await timer.WaitForNextTickAsync(stoppingToken))
			{
				try
				{
					await captures.SweepAsync(stoppingToken);
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					logger.LogError(ex, "Debug capture sweep failed; it is retried on the next pass");
				}
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			// The host is stopping; the next start puts back whatever a running capture changed.
		}
	}
}
