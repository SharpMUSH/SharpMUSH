using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Library.Plugins;

/// <summary>
/// The <c>engine/map-view</c> slot: a plugin entry type implements this to add ways of drawing the World map to
/// <c>/map</c>, each a compiled Blazor component in one of the plugin's assemblies. The reader chooses between them and
/// the portal's own flat map.
///
/// <para>A view of a plugin the server ships is always offered. One of an installed plugin is offered only while
/// <c>allow_browser_code</c> is on, since its code runs in every reader's browser.</para>
///
/// <para>Like <see cref="IApplicationSource"/>, contributing a view is a <b>load-once</b> seam: the plugin is not
/// hot-unloadable. Added in plugin contract 4.2.0.</para>
/// </summary>
public interface IMapViewSource
{
	/// <summary>The views this plugin adds, in the order their buttons are drawn.</summary>
	IEnumerable<MapView> GetMapViews();
}
