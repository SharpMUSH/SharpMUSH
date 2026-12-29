using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Plugins;

namespace SharpMUSH.Plugins.Map3D;

/// <summary>
/// Adds the 3D view to the World map page, through the <c>engine/map-view</c> slot. The plugin holds no data and no
/// commands: the view draws what the page and its map reads already give the reader.
/// </summary>
[SharpPlugin]
public sealed class Map3DPlugin : PluginBase, IMapViewSource
{
	public override string Id => "map-3d";
	public override string Version => "1.0.0";

	public IEnumerable<MapView> GetMapViews() =>
		[new("levels", "3D", "SharpMUSH.Plugins.Map3D.dll", "SharpMUSH.Plugins.Map3D.Map3DView") { Overlays = true }];
}
