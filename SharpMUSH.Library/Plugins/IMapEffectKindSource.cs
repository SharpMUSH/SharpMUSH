using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Plugins;

/// <summary>
/// The <c>engine/map-effect-kind</c> slot: a plugin entry type implements this to add kinds of effect for maps with tile pictures,
/// drawn by a script of its own in every view of the map. A builder puts one on a map as any other effect, and calls it
/// <c>plugin/kind</c>.
///
/// <para>A shipped plugin's effects are always offered; an installed one's only while <c>allow_browser_code</c> is on, since
/// the script runs in every reader's browser.</para>
///
/// <para>Like <see cref="IMapViewSource"/>, this is a <b>load-once</b> seam: the plugin is not hot-unloadable. Added in plugin
/// contract 4.3.0.</para>
/// </summary>
public interface IMapEffectKindSource
{
	/// <summary>The kinds of effect this plugin adds, in the order the map settings offer them.</summary>
	IEnumerable<MapEffect> GetMapEffects();
}

/// <summary>A kind of map effect and the script that draws it.</summary>
/// <param name="Kind">
/// What a builder may set on it and what it draws: a part whose drawing is <see cref="MapDrawing.Script"/> is the script's,
/// which is told every one of the kind's settings; the others are drawn as any kind's are. It has a <see cref="MapEffectKind.Name"/>.
/// </param>
/// <param name="Script">
/// The file name of the script in the plugin's own folder, <c>aurora.js</c>: a module whose default export is
/// <c>start(gl)</c>. For an installed plugin, one of its package's <c>binaries</c>.
/// </param>
public sealed record MapEffect(MapEffectKind Kind, string Script);
