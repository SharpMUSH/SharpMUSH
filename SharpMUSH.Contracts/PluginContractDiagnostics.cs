namespace SharpMUSH.Library;

/// <summary>
/// The compiler errors that mark parts of the plugin contract as experimental. A plugin that uses such a part doesn't build until
/// its project lists the error in <c>NoWarn</c>. By that its author accepts that the part may change or go away in any release,
/// without a new major version of the contract.
/// </summary>
public static class PluginContractDiagnostics
{
	/// <summary>
	/// The land and town makers, tile sets as the server reads them, and the pictures drawn with them. What the slots
	/// <c>engine/map-view</c> and <c>engine/map-effect-kind</c> need is not marked, except for what a view
	/// reads about tile sets: the map's settings in <c>MapDto.Tiles</c> and the pictures from <c>IMapPicturesHost</c>.
	/// </summary>
	public const string Maps = "SHARPMAP001";
}
