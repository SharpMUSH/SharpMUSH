namespace SharpMUSH.Library.Maps;

/// <summary>What follows a room's dbref in the keys of the rooms a builder tries out on a map drawn with a tile set. The dbref alone is for its ground or picture.</summary>
public static class MapRoomKeys
{
	public const string Terrain = "/terrain", Landmark = "/landmark";

	/// <summary>The shape of the streets of the room before it; of the whole map when no room is.</summary>
	public const string Streets = "/streets";
}
