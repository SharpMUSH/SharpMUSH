using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Library.Plugins;

/// <summary>
/// The <c>engine/map-overlay</c> slot: a plugin entry type implements this to draw on the flat World map at <c>/map</c>, over
/// its rooms and places, each overlay a compiled Blazor component in one of the plugin's assemblies. Every overlay is on until
/// the reader hides it. None is drawn while the map is edited, or in another view.
///
/// <para>An overlay of a plugin the server ships is always offered. One of an installed plugin is offered only while
/// <c>allow_browser_code</c> is on, since its code runs in every reader's browser.</para>
///
/// <para>Like <see cref="IMapViewSource"/>, contributing an overlay is a <b>load-once</b> seam: the plugin is not
/// hot-unloadable. Added in plugin contract 4.4.0.</para>
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IMapOverlaySource
{
	/// <summary>The overlays this plugin adds, in the order they are drawn: a later one lies over an earlier one.</summary>
	IEnumerable<MapOverlay> GetMapOverlays();
}
