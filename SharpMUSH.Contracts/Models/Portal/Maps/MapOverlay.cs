using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Play;

namespace SharpMUSH.Library.Models.Portal.Maps;

/// <summary>
/// Something a plugin draws on the World map at <c>/map</c>, over its rooms and places: the tokens of a game, a claim
/// on land. It is on the flat map and in every view with room for it (<see cref="MapView.Overlays"/>). The plugin's entry type gives it through <c>IMapOverlaySource</c>, the interface of the <c>engine/map-overlay</c>
/// slot, and the page draws <paramref name="ComponentType"/> with the open map as its <see cref="IMapOverlayHost"/>.
/// </summary>
/// <param name="Key">The overlay's name within its plugin, in lower case (<c>tokens</c>): what the browser remembers a reader's choice by.</param>
/// <param name="Label">What the button that shows and hides it says.</param>
/// <param name="Assembly">The file name of the plugin's assembly holding the component, <c>MyPlugin.dll</c>.</param>
/// <param name="ComponentType">
/// The full name of the Blazor component that draws it. It declares
/// <c>[Parameter] public IMapOverlayHost Host { get; set; }</c>.
/// </param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapOverlay(string Key, string Label, string Assembly, string ComponentType)
{
	/// <summary>
	/// The packages of the play connection it hears, <c>my-plugin.moved</c> or <c>my-plugin.*</c>. <see cref="IMapOverlayHost.Play"/>
	/// delivers no others.
	/// </summary>
	public IReadOnlyList<string> Packages { get; init; } = [];

	/// <summary>The softcode package that turns it on, <c>my-package</c>: it is offered only while the game has that installed. Null offers it always.</summary>
	public string? Requires { get; init; }
}

/// <summary>
/// The World map page as an overlay sees it: what a view of the map sees, the live messages the overlay declared, and the
/// server's addresses.
///
/// <para>The component draws inside the map, which moves and zooms it. It places things with three custom properties of the
/// map around it: a point at x, y in the drawing units of <see cref="MapViewRoom"/> stands at
/// <c>left: calc((x - var(--map-left)) * var(--map-unit)); top: calc((y - var(--map-top)) * var(--map-unit))</c>, and
/// <c>--map-unit</c> is also the size of one unit.</para>
///
/// <para>A view may look at the map from the side. The overlay then lies on the ground, and what should stand up on it has the style
/// <c>transform: var(--map-stand, none)</c> with its <c>transform-origin</c> at its foot. <see cref="IMapOverlaidHost"/> lists what else such a view gives.</para>
///
/// <para>What it puts in a <c>&lt;SectionContent SectionId="Host"&gt;</c> is drawn beside the map, or below it on a narrow page. What it puts in
/// a <c>&lt;SectionContent SectionId="Host.Bar"&gt;</c> is a bar over the map, which stays where it is while the map moves.</para>
///
/// <para>Its members never change; a later capability is a new interface the host also implements.</para>
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IMapOverlayHost : IMapViewHost
{
	/// <summary>
	/// The tab's play session, limited to the overlay's <see cref="MapOverlay.Packages"/>. Nothing arrives while the reader
	/// isn't playing in this tab, so an overlay also reads its state from the server now and then.
	/// </summary>
	IPlaySession Play { get; }

	/// <summary>
	/// Shows the map in another of its realities, a layer of <see cref="MapDto.Realities"/>. The page then draws every overlay anew,
	/// with a host of its own. The game does not remember it as the reader's choice.
	/// </summary>
	Task ChooseRealityAsync(string reality);

	/// <summary>The <c>SectionId</c> of the bar over the map.</summary>
	object Bar { get; }

	/// <summary>
	/// Asks the server as the signed-in reader. <paramref name="address"/> begins with <c>api/</c>: another server cannot be asked.
	/// </summary>
	/// <param name="method"><c>GET</c>, <c>POST</c>, <c>PUT</c>, <c>PATCH</c> or <c>DELETE</c>.</param>
	/// <param name="address">The address on this server, <c>api/my-plugin/50</c>.</param>
	/// <param name="json">What to send as the body, or null for none.</param>
	Task<MapOverlayAnswer> SendAsync(string method, string address, string? json = null);
}

/// <summary>
/// For an overlay that has walls and doors of its own, which a view that looks at the map from the side puts up. The page's
/// <see cref="IMapOverlayHost"/> implements it too: an overlay asks with <c>Host is IMapSolidsHost solids</c>.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IMapSolidsHost
{
	/// <summary>Puts these up in the place of those it gave before.</summary>
	void PutUp(IReadOnlyList<MapSolid> solids);
}

/// <summary>What the server answered an overlay.</summary>
/// <param name="Status">The HTTP status, or 0 when the server could not be reached.</param>
/// <param name="Body">What it sent back; empty when it sent nothing.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapOverlayAnswer(int Status, string Body)
{
	/// <summary>Whether the server did what was asked.</summary>
	public bool Succeeded => Status is >= 200 and < 300;
}
