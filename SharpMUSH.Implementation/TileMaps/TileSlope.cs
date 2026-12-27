namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// A road that runs from one place to a place beside it on ground of another height. The ground slopes under it, and beside it over
/// <see cref="Reach"/> tiles from its middle, so a cliff between the two gets lower towards the road and has a gap where the road is.
/// </summary>
/// <param name="From">The first place.</param>
/// <param name="To">The second place.</param>
/// <param name="Start">Where it starts to climb or go down, as a share of the way from the middle of the first place to that of the second. Below 0 is before the first.</param>
/// <param name="Length">How long it climbs or goes down, as a share of the same way.</param>
/// <param name="Half">Half the width of the road, in tiles.</param>
/// <param name="Reach">How far from its middle the ground is level again, in tiles.</param>
/// <param name="Left">
/// Whether the same slope goes on at the left, as seen from the first place, where the road is several places wide. On a hex map the ground between
/// the middles of the two places and that of the place on that side is then one even slope.
/// </param>
/// <param name="Right">Whether it goes on at the right.</param>
/// <param name="Hex">Whether it is on a hex map.</param>
public sealed record TileSlope((int X, int Y) From, (int X, int Y) To, float Start, float Length, float Half, float Reach, bool Left, bool Right, bool Hex)
{
	/// <summary>The widest half of a road that slopes as one, as a share of its reach. A wider one starts to level out before its edge.</summary>
	private const float WidestHalf = 0.75f;

	/// <summary>How far the row of middles beside a road is on a hex map, and the corners of a place, in tiles.</summary>
	private const float HexRow = 0.8660254f, HexCorner = 0.5773503f;

	/// <summary>What the slope does to the ground at a point.</summary>
	/// <param name="along">How far the point is along the way from the middle of the first place, as a share of it.</param>
	/// <param name="across">How far it is to the right of that way, in tiles.</param>
	/// <returns>How far the ground follows the road, from 1 on it to 0 where it is level, and how much of the climb the road has behind it there.</returns>
	public (float Follows, float Done) At(float along, float across)
	{
		var done = Math.Clamp((along - Start) / Length, 0, 1);
		if (across < 0 ? Left : Right) return Hex ? Between(along, Math.Abs(across) / HexRow) : (Math.Abs(across) < 0.5f ? 1 : 0, done);
		var reach = Reach;
		// Before the two places it stays inside those it goes through: a hexagon is narrowest at its sides.
		if (Hex && along is < 0 or > 1) reach = Math.Min(reach, HexCorner * (1 - Math.Abs(along - MathF.Round(along))));
		var half = Math.Min(Half, reach * WidestHalf);
		var near = Math.Clamp((reach - Math.Abs(across)) / (reach - half), 0, 1);
		return (near * near * (3 - 2 * near), done);
	}

	/// <summary>
	/// The even slope between three middles. Each place has the part of it nearest its own, and takes its share of the height of each of the others
	/// from the slope to that one.
	/// </summary>
	private static (float Follows, float Done) Between(float along, float third)
	{
		var second = along - third / 2;
		var first = 1 - second - third;
		if (first < 0 || second < 0 || third > Math.Max(first, second)) return (0, 0);
		return (1, first >= second ? second : 1 - first);
	}
}
