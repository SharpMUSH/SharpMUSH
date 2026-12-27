using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>A flat map that is closed while it is still setting itself up, as when a reader picks 3D at once.</summary>
public class MapCanvasLeavingTests : TrackingBunitContext
{
	/// <summary>A browser that has not answered the first call yet.</summary>
	private sealed class SlowBrowser : IJSRuntime
	{
		public TaskCompletionSource Answer { get; } = new();
		public List<string> Calls { get; } = [];

		public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

		public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
		{
			Calls.Add(identifier);
			await Answer.Task;
			return default!;
		}
	}

	[Test]
	public async Task AMapClosedBeforeTheBrowserAnswersAsksItNothingMore()
	{
		var browser = new SlowBrowser();
		Services.AddMudServices().AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>().AddSingleton<IJSRuntime>(browser);
		var map = new MapDto(new("#1", "Town", MapKinds.Coordinates, null), null, [new MapRoomDto("#100", "Square", [0, 0, 0], null)], [], null, Truncated: false);
		var cut = Render<MapCanvas>(parameters => parameters.Add(canvas => canvas.Layout, new MapLayout(map)).Add(canvas => canvas.OnView, _ => { }));
		var before = browser.Calls.Where(call => call.StartsWith("SharpMUSH.map", StringComparison.Ordinal)).ToList();

		await cut.InvokeAsync(async () => await cut.Instance.DisposeAsync());
		await cut.InvokeAsync(browser.Answer.SetResult);
		await cut.InvokeAsync(() => { });

		await Assert.That(before).IsEquivalentTo(["SharpMUSH.mapGestures"]);
		await Assert.That(browser.Calls.Where(call => call.StartsWith("SharpMUSH.map", StringComparison.Ordinal))).IsEquivalentTo(before);
	}
}
