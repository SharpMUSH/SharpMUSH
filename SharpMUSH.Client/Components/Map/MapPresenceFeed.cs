using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Asks again and again who is where on a map and what its rooms offer, while the browser tab is in view.</summary>
public sealed class MapPresenceFeed(WorldMapService maps, IPortalVisibility? visibility, TimeProvider time)
{
	public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

	/// <param name="shown">The map on show and its reality, asked each time; null while there is nothing to follow.</param>
	/// <param name="told">Takes each answer. The map on show may be another one by then.</param>
	public async Task RunAsync(Func<(int Map, string? Reality)?> shown, Func<(int Map, string? Reality), MapNowDto, Task> told, CancellationToken stopped)
	{
		using var timer = new PeriodicTimer(Wait, time);
		try
		{
			while (await timer.WaitForNextTickAsync(stopped))
			{
				if (visibility is { IsVisible: false } || shown() is not { } map) continue;
				if (await maps.NowAsync(map.Map, map.Reality) is MapNowDto now && !stopped.IsCancellationRequested) await told(map, now);
			}
		}
		catch (OperationCanceledException)
		{
			// Whoever asked has left.
		}
	}
}
