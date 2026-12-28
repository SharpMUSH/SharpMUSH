using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The grounds whose places join into a wall.</summary>
public sealed partial class TileSet
{
	/// <summary>The face of the walls between the rooms of an indoor set; null for a set of the outdoors, or one whose walls have none.</summary>
	internal Art? RoomWall => Spec.Rooms is { Indoors: true } rooms && GroundAt(Code(rooms.Around[0])) is { } wall ? Layers[wall.Layer].Cliff : null;

	/// <summary>Where a picture shows a wall from the front, in as many columns as a place is wide.</summary>
	/// <param name="First">The first of those, counted from the left side of the picture.</param>
	/// <param name="Side">How many columns that is.</param>
	/// <param name="Part">What the piece is whose sides look like this.</param>
	/// <param name="Square">Whether the piece goes on over the sides of its place, and not through a corner of it.</param>
	internal sealed record WallFace(Cover Cover, int First, int Side, TileWallPart Part, bool Square);

	/// <summary>The number of the picture of a wall that runs from west to east.</summary>
	private const int Along = 2 + 8;

	/// <summary>
	/// For a picture that is a piece of a wall whose places join, what the sides of that piece look like, which it does not show: the wall as it runs from west to east,
	/// or the gate if it is one. Null for any other picture.
	/// </summary>
	internal WallFace? FaceOf(Cover cover)
	{
		var walls = Grounds.Select(ground => (Pieces: ground.Cover, ground.Spec.Wall)).Concat(Loans.Select(loan => (Pieces: loan.Wall?.Ground.Cover ?? [], loan.Wall?.Spec)));
		foreach (var (pieces, wall) in walls)
		{
			var at = wall is null ? -1 : Enumerable.Range(0, pieces.Count).FirstOrDefault(number => ReferenceEquals(pieces[number], cover), -1);
			if (wall is null || at < 0) continue;
			var part = new[] { (wall.Gate, TileWallPart.Gate), (wall.Water, TileWallPart.Water), (wall.Tower, TileWallPart.Tower) }.FirstOrDefault(piece => piece.Item1 == at, (at, TileWallPart.Wall)).Item2;
			var opening = part is TileWallPart.Gate or TileWallPart.Water;
			// A tower, and a wall that runs through a corner, have the sides of the plain wall.
			var from = opening || at < wall.Looks ? cover : pieces[0];
			var variant = opening ? 0 : Along;
			return from.Spec.Variants > variant ? new(from, variant * from.Width + Math.Max(0, (from.Width - Side) / 2), Math.Min(Side, from.Width), part, opening || at < wall.Looks) : null;
		}

		return null;
	}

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
	internal WallPiece? WallOf(int code) => LoanAt(code)?.Wall ?? (GroundAt(code) is { Spec.Wall: { } wall } ground ? PieceOf(ground, wall) : null);

	/// <summary>A gate or a tower names the wall it is a part of (<see cref="TileWallSpec.Of"/>), which has the pictures.</summary>
	private WallPiece? PieceOf(Ground ground, TileWallSpec wall)
	{
		var whole = wall.Of is { } of ? GroundAt(_ids.GetValueOrDefault(of, -1)) : ground;
		return whole is { Spec: { Wall: { } its, Id: var family } } ? new(family, whole, its, wall.Part) : null;
	}

	/// <summary>Whether a wall runs up to a place drawn as <paramref name="code"/>, such as a castle, without the place being a part of it.</summary>
	internal bool RunsUpTo(WallPiece wall, int code) => GroundAt(code) is { } ground && wall.Spec.Joins.Contains(ground.Spec.Id);

	/// <summary>Whether a place drawn as <paramref name="code"/> is water that runs through a wall.</summary>
	internal bool IsWater(int code) => GroundAt(code) is { } ground && IsWater(ground.Spec);

	/// <summary>Whether a ground is water. The rivers of a set for the sky are not <c>liquid</c>, as they lie on land that hangs in the air.</summary>
	internal static bool IsWater(TileGroundSpec ground) => ground.Liquid || ground.Types.Contains("river");

	/// <summary>Whether a ground runs down a cliff: water and lava do, and the open sky, which some sets draw as a liquid, does not.</summary>
	private static bool Falls(TileGroundSpec ground) => IsWater(ground) && !ground.Types.Any(type => type is "air" or "sky" or "void");
}
