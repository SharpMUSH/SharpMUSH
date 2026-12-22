using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Catches what a plugin's map view throws, tells the frame, and draws nothing in its place: the frame says what happened.</summary>
public sealed class MapViewBoundary : ErrorBoundary
{
	[Parameter, EditorRequired] public Action<Exception> OnFailed { get; set; } = default!;

	protected override Task OnErrorAsync(Exception exception)
	{
		OnFailed(exception);
		return Task.CompletedTask;
	}
}
