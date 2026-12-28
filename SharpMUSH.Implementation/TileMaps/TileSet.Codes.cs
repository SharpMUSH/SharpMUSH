namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// What the numbers of a map's places mean (<see cref="Code"/>): first the grounds, then the kinds of way, then what is borrowed from other
/// sets. A number below 0 is a place with nothing. Each lookup here gives null for a number that is not of its kind.
/// </summary>
public sealed partial class TileSet
{
	/// <summary>The number of the first of <see cref="Loans"/>.</summary>
	internal int FirstLoan => Grounds.Count + WayKinds.Count;

	/// <summary>The ground that has a number.</summary>
	internal Ground? GroundAt(int code) => code >= 0 && code < Grounds.Count ? Grounds[code] : null;

	/// <summary>The ways of the kind that has a number.</summary>
	internal int[]? WaysAt(int code) => code >= Grounds.Count && code < FirstLoan ? WayKinds[code - Grounds.Count] : null;

	/// <summary>The terrain type of the kind of way that has a number.</summary>
	internal string? WayType(int code) => IsWay(code) ? Spec.Ways.SelectMany(way => way.Types).Distinct(StringComparer.Ordinal).ElementAt(code - Grounds.Count) : null;

	/// <summary>What is borrowed under a number.</summary>
	internal TileLoan? LoanAt(int code) => code >= FirstLoan ? Loans[code - FirstLoan] : null;

	/// <summary>Whether a number is a kind of way's.</summary>
	internal bool IsWay(int code) => WaysAt(code) is not null;

	/// <summary>Whether a number is that of a ground with tiles of its own.</summary>
	internal bool IsOwnGround(int code) => GroundAt(code) is { Spec.IsLand: true };

	/// <summary>The layer of the ground that has a number; null for a ground that has the one around it under it, as a wall may.</summary>
	internal int? GroundLayer(int code) => GroundAt(code) is { Anywhere: false } ground ? ground.Layer : null;

	/// <summary>The layer that a place with a number always has under it: its ground, or what its way or its borrowed picture is on. Null when that depends on the ground around it.</summary>
	internal int? LayerUnder(int code) => GroundLayer(code) ?? WaysAt(code)?.Select(way => Ways[way].On).FirstOrDefault(on => on is not null) ?? LoanAt(code)?.On;

	/// <summary>What may stand on a place with a number.</summary>
	internal IReadOnlyList<Cover> Standing(int code) => GroundAt(code)?.Cover ?? LoanAt(code)?.Covers ?? [];

	/// <summary>The first ground with tiles of its own that is a layer.</summary>
	internal int GroundOf(int layer) => Enumerable.Range(0, Grounds.Count).FirstOrDefault(code => IsOwnGround(code) && Grounds[code].Layer == layer);

	/// <summary>The ground that <see cref="Open"/> is.</summary>
	internal int OpenGround => GroundOf(Open);

	/// <summary>Whether two kinds of way are one road where they meet.</summary>
	internal bool RunsInto(int code, int other) => code == other || WaysAt(code)!.Any(one => WaysAt(other)!.Any(way => IsOneRoad(one, way)));

	/// <summary>Whether two ways are one road where they meet: one runs on as the other, or they are the same kind on different ground.</summary>
	internal bool IsOneRoad(int way, int other) => Ways[way].RunsOn.Contains(other) || IsOneKind(way, other);

	/// <summary>Whether two ways are one kind on different ground, and not kinds of their own, as an alley and an avenue are.</summary>
	internal bool IsOneKind(int way, int other) => Ways[way].Spec.Types.Intersect(Ways[other].Spec.Types).Any();

	/// <summary>The strip that hangs down from a layer over what is below it on the screen: a bank over a liquid when it has one, else its cliff.</summary>
	internal Art? Hanging(int above, bool overLiquid) => (overLiquid ? Layers[above].Bank : null) ?? Layers[above].Cliff;

	/// <summary>The foam of a liquid. A deep middle has that of the liquid it is in.</summary>
	internal Art? FoamOf(int layer) => Layers[Whole(layer)].Foam;

	/// <summary>Whether a pixel of one of the set's pictures shows, and is not see-through.</summary>
	internal bool IsSolid(int pixel) => Smooth ? pixel >>> 24 > 127 : pixel != 0;
}
