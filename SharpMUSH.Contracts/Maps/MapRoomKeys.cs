using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>What follows a room's dbref in the keys of the rooms a builder tries out on a map drawn with a tile set. The dbref alone is for its ground or picture.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class MapRoomKeys
{
	public const string Terrain = "/terrain", Landmark = "/landmark";

	/// <summary>For a map inside the map: where it is to stand, as <c>x,y,z</c>, and how large it is to be, as <c>width,height</c>. Empty text for no place or size.</summary>
	public const string At = "/at", Size = "/size";

	/// <summary>The shape of the streets of the room before it; of the whole map when no room is.</summary>
	public const string Streets = "/streets";
}
