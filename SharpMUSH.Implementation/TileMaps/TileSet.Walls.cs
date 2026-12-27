using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The grounds whose places join into a wall.</summary>
public sealed partial class TileSet
{
	/// <summary>The face of the walls between the rooms of an indoor set; null for a set of the outdoors, or one whose walls have none.</summary>
	internal Art? RoomWall => Spec.Rooms is { Indoors: true } rooms && Code(rooms.Around[0], null) is >= 0 and var code && code < Grounds.Count ? Layers[Grounds[code].Layer].Cliff : null;

	/// <summary>Whether a picture is a piece of a wall whose places join.</summary>
	internal bool IsPiece(Cover cover) => Grounds.Zip(Spec.Grounds).Any(ground => ground.Second.Wall is not null && ground.First.Cover.Contains(cover))
		|| Loans.Any(loan => loan.Wall is not null && loan.Covers.Contains(cover));

	/// <summary>Whether a picture is a door or a window of an indoor set, which lies on the face of a wall.</summary>
	internal bool Hangs(Cover cover) => Spec.Rooms is { Indoors: true } rooms && PictureOf(cover) is { } name
		&& (name == rooms.Door || name == rooms.SideDoor || name == rooms.FrontDoor || rooms.Windows.Contains(name));

	/// <summary>A place's part in a wall.</summary>
	/// <param name="Family">Names the wall: places with the same one join.</param>
	/// <param name="Ground">The ground that has the pictures of the wall.</param>
	/// <param name="Spec">How the wall is drawn.</param>
	/// <param name="Part">What the place is in it.</param>
	internal sealed record WallPiece(string Family, Ground Ground, TileWallSpec Spec, TileWallPart Part);

	/// <summary>The wall that a place drawn as <paramref name="code"/> is a part of; null when it is none.</summary>
	internal WallPiece? WallOf(int code)
	{
		if (code >= FirstLoan) return Loans[code - FirstLoan].Wall;
		if (code < 0 || code >= Grounds.Count || Spec.Grounds[code].Wall is not { } wall) return null;
		if (wall.Of is not { } of) return new(Spec.Grounds[code].Id, Grounds[code], wall, wall.Part);
		return _ids.TryGetValue(of, out var whole) && Spec.Grounds[whole].Wall is { } its ? new(of, Grounds[whole], its, wall.Part) : null;
	}

	/// <summary>Whether a wall runs up to a place drawn as <paramref name="code"/>, such as a castle, without the place being a part of it.</summary>
	internal bool RunsUpTo(WallPiece wall, int code) => code >= 0 && code < Grounds.Count && wall.Spec.Joins.Contains(Spec.Grounds[code].Id);

	/// <summary>Whether a place drawn as <paramref name="code"/> is water that runs through a wall.</summary>
	internal bool IsWater(int code) => code >= 0 && code < Grounds.Count && IsWater(Spec.Grounds[code]);

	/// <summary>Whether a ground is water. The rivers of a set for the sky are not <c>liquid</c>, as they lie on land that hangs in the air.</summary>
	internal static bool IsWater(TileGroundSpec ground) => ground.Liquid || ground.Types.Contains("river");
}
