using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// A part of the map's drawing that is drawn again only when <see cref="Of"/> changes. A large map has tens of thousands of elements, and
/// every press of a button on the page renders the map: without this, each press would go through all of them.
/// </summary>
public sealed class MapLayer : ComponentBase
{
	/// <summary>Everything the content is drawn from, compared by value. What is left out of it does not show until something in it changes.</summary>
	[Parameter, EditorRequired] public object Of { get; set; } = default!;

	[Parameter] public RenderFragment? ChildContent { get; set; }

	private object? _drawn;

	protected override bool ShouldRender() => !Equals(_drawn, Of);

	protected override void BuildRenderTree(RenderTreeBuilder builder)
	{
		_drawn = Of;
		builder.AddContent(0, ChildContent);
	}
}
