using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;

namespace SharpMUSH.Server.Services.Listings;

/// <summary>
/// Asks mu*index once an hour where a submitted game stands, so the listings page follows it from
/// queued to listed without the admin pressing anything. A game never submitted is not looked up.
/// </summary>
public sealed class DirectoryListingRefreshService(
	DirectoryListingService listings,
	TimeProvider clock,
	ILogger<DirectoryListingRefreshService> logger) : BackgroundService
{
	public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using var timer = new PeriodicTimer(Interval, clock);
		try
		{
			while (await timer.WaitForNextTickAsync(stoppingToken))
			{
				await TickAsync(stoppingToken);
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			// Shutting down.
		}
	}

	public async Task TickAsync(CancellationToken cancellationToken)
	{
		try
		{
			if ((await listings.MuIndexStatusAsync()).State is not MuIndexListingState.NotSubmitted)
			{
				await listings.RefreshAsync(cancellationToken);
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning(ex, "Refreshing the mu*index listing failed");
		}
	}
}
