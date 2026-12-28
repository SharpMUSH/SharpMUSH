using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>What the room maker can make.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class RoomKinds
{
	/// <summary>Streets with buildings beside them, on one level.</summary>
	public const string Town = "town";

	/// <summary>The inside of one building: corridors and rooms, on one or more floors.</summary>
	public const string Building = "building";

	public static IReadOnlyList<string> All { get; } = [Town, Building];
}

/// <summary>How the streets of a town run.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TownShapes
{
	/// <summary>Two straight main streets that cross, with lanes off them.</summary>
	public const string Crossroads = "crossroads";

	/// <summary>Straight streets in even blocks.</summary>
	public const string Grid = "grid";

	/// <summary>Main streets with bends, with lanes off them.</summary>
	public const string Winding = "winding";

	/// <summary>Two main streets that cross, and a street around the middle of the town. A small area gets <see cref="Crossroads"/>.</summary>
	public const string Ring = "ring";

	public static IReadOnlyList<string> All { get; } = [Crossroads, Grid, Winding, Ring];
}

/// <summary>The settings for making a town or a building. The same settings on the same area, with the same rooms around it, always make the same rooms.</summary>
/// <param name="Seed">The number that decides the details.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record RoomRecipe(int Seed)
{
	public const int MostShops = 12, MostFloors = 8, MostSpecial = 24;

	/// <summary>One of <see cref="RoomKinds"/>.</summary>
	public string Kind { get; init; } = RoomKinds.Town;

	/// <summary>One of <see cref="TownShapes"/>.</summary>
	public string Shape { get; init; } = TownShapes.Crossroads;

	/// <summary>
	/// The special buildings of a town, at most <see cref="MostSpecial"/>. Those listed first get a place first, and a name that is listed twice is
	/// built twice. <see cref="RoomMaker.TownBuildings"/> have places they prefer; any other landmark type may be used too.
	/// </summary>
	public IReadOnlyList<string> Buildings { get; init; } = ["hall", "inn", "temple", "smithy"];

	/// <summary>The number of shops in a town.</summary>
	public int Shops { get; init; } = 2;

	/// <summary>The share of the free space beside the streets that gets homes, in percent.</summary>
	public int Homes { get; init; } = 30;

	/// <summary>What people live in: the type of the rooms <see cref="Homes"/> makes.</summary>
	public string Dwelling { get; init; } = "home";

	/// <summary>What stands in the middle of the square, a landmark type such as <c>fountain</c>; empty for nothing.</summary>
	public string Centre { get; init; } = "";

	/// <summary>Whether a town has a gate at the end of each main street, so that a tile set draws a wall around it.</summary>
	public bool Walls { get; init; }

	/// <summary>Whether the main streets of a town are avenues.</summary>
	public bool Avenues { get; init; }

	/// <summary>Whether the side streets of a town that end between the buildings are alleys.</summary>
	public bool Alleys { get; init; }

	/// <summary>What a building is, from <see cref="RoomMaker.BuildingTypes"/>.</summary>
	public string Building { get; init; } = "inn";

	/// <summary>The number of floors of a building, without the cellar.</summary>
	public int Floors { get; init; } = 1;

	/// <summary>Whether a building has a cellar.</summary>
	public bool Cellar { get; init; }

	/// <summary>The number of floors made without the cellar: <see cref="Floors"/>, from 1 to <see cref="MostFloors"/>.</summary>
	public int Storeys => Math.Clamp(Floors, 1, MostFloors);

	/// <summary>The number of floors made, with the cellar.</summary>
	public int Levels => Storeys + (Cellar ? 1 : 0);

	/// <summary>Whether a building may have a room larger than one cell.</summary>
	public bool LargeRooms { get; init; } = true;
}

/// <summary>What a made room is, for its name.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum MadeRoomPart
{
	/// <summary>The place in the middle of a town where the main streets cross.</summary>
	Square,
	Street,

	/// <summary>A room off a street or a corridor. <see cref="MadeRoom.Type"/> says which.</summary>
	Room,

	/// <summary>The first room inside the front door of a building, when it is part of the corridor.</summary>
	Entrance,
	Corridor,

	/// <summary>The room with the exits up and down, when it is part of the corridor.</summary>
	Stairs,

	/// <summary>A gate at the end of a main street of a town with walls. <see cref="MadeRoom.Side"/> says on which side of the town.</summary>
	Gate,
}

/// <summary>A room of a made town or building.</summary>
/// <param name="X">The cell of its southwest corner.</param>
/// <param name="Y">The cell of its southwest corner.</param>
/// <param name="Type">What it is: a name from <see cref="StandardTypes"/>, or a landmark type of the builder's own.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeRoom(int X, int Y, int Level, MadeRoomPart Part, string Type)
{
	/// <summary>How many cells wide it is.</summary>
	public int Width { get; init; } = 1;

	/// <summary>How many cells high it is on the map.</summary>
	public int Height { get; init; } = 1;

	/// <summary>What stands in it, for the square of a town; null for nothing, and for any other room.</summary>
	public string? Landmark { get; init; }

	/// <summary>Which street a street room is part of, from 0 for the main street.</summary>
	public int Street { get; init; }

	/// <summary>For a gate, the way out of the town through it: one of its two numbers is 1 or -1, for east and north or for west and south.</summary>
	public (int East, int North) Side { get; init; }
}

/// <summary>Two rooms to join with an exit each way.</summary>
/// <param name="From">The place of the first room in <see cref="MadeRooms.Rooms"/>.</param>
/// <param name="To">The place of the second room.</param>
/// <param name="East">1 when the second room is east of the first, -1 when it is west.</param>
/// <param name="North">1 when the second room is north of the first, -1 when it is south.</param>
/// <param name="Up">1 when the second room is above the first, -1 when it is below.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeWay(int From, int To, int East, int North, int Up)
{
	/// <summary>The kind of street a tile set draws it as, <c>alley</c> or <c>avenue</c>; null for the ordinary one.</summary>
	public string? Street { get; init; }
}

/// <summary>A made room to join with an exit each way to a room that was on the map before.</summary>
/// <param name="Room">The place of the made room in <see cref="MadeRooms.Rooms"/>.</param>
/// <param name="X">The cell of the other room, beside the made room.</param>
/// <param name="Y">The cell of the other room.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeJoin(int Room, int X, int Y);

/// <summary>A made town or building.</summary>
/// <param name="Rooms">Its rooms. Every room but the first is joined to at least one before it.</param>
/// <param name="Joins">Where it joins the rooms that were there before, at the first room if anywhere; empty when none of them is beside it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeRooms(IReadOnlyList<MadeRoom> Rooms, IReadOnlyList<MadeWay> Ways, IReadOnlyList<MadeJoin> Joins)
{
	public static MadeRooms None { get; } = new([], [], []);
}

/// <summary>A room that is on the map already.</summary>
/// <param name="Joinable">Whether exits may be made in it.</param>
/// <param name="Street">Whether it is a street, or has no type.</param>
/// <param name="Water">Whether it is water, which a harbour is placed beside.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct RoomThere(bool Joinable, bool Street, bool Water);
