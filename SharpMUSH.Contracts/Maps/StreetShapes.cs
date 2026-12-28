using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>The shapes of the streets and paths that a tile set draws on a map of rooms: what <c>MAP`STREETS</c> holds, on a room or on the map.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class StreetShapes
{
	public const string Straight = "straight", Bending = "bending";

	/// <summary>The shape <paramref name="value"/> names, in any case; null for none of them.</summary>
	public static string? Read(string? value) => value?.Trim().ToLowerInvariant() is Straight or Bending ? value.Trim().ToLowerInvariant() : null;
}
