using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Plugins;

namespace MapAuroraPlugin;

/// <summary>
/// A kind of map layer drawn by a script of the plugin's own, through the slot <c>engine/map-effect</c>. A builder finds
/// "Northern lights" among the layers in a map's settings, with the three settings below, and the map keeps it as
/// <c>{"kind":"map-aurora/lights"}</c>.
/// </summary>
[SharpPlugin]
public sealed class Plugin : PluginBase, IMapEffectSource
{
	public override string Id => "map-aurora";
	public override string Version => "1.0.0";

	public IEnumerable<MapEffect> GetMapEffects() =>
	[
		new(new MapLayerKind("lights", MapLayerGround.Level,
			[
				MapField.Colour("colour", "#50ffb0"),
				MapField.Number("strength", 0, 100, 60),
				MapField.Number("pace", 0, 3, 1, 0.1) with { Name = "Pace" },
			],
			[
				// A veil of night under the script's light: a kind may mix the engine's drawings with its own.
				new MapLayerPart(MapDrawing.Tint, new Dictionary<string, MapSetting> { ["colour"] = "#0a1440", ["strength"] = 45 }),
				new MapLayerPart(MapDrawing.Script),
			]) { Name = "Northern lights" },
			"aurora.js"),
	];
}
