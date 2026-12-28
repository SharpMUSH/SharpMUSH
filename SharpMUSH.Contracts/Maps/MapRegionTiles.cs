using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>What a tile set draws a map inside another map as, on the map around it.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class MapRegionTiles
{
	/// <summary>In a region's <c>MAP`TILE</c>: no picture, only its outline and name.</summary>
	public const string None = "none";

	/// <summary>
	/// What one with neither a <c>MAP`TILE</c> nor a <c>MAP`LANDMARK</c> is drawn as: the first of these that the set has a picture for.
	/// One larger than a place gets no picture by itself, because it may be a whole country.
	/// </summary>
	public static IReadOnlyList<string> Types { get; } = ["city", "town", "castle", "village"];

	public static bool IsNone(string? tile) => string.Equals(tile?.Trim(), None, StringComparison.OrdinalIgnoreCase);
}
