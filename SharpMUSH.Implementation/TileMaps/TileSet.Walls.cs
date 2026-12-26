using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The grounds whose places join into a wall.</summary>
public sealed partial class TileSet
{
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
}
