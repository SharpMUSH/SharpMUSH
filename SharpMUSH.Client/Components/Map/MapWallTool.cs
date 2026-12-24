using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A side of a place, as that place has it.</summary>
public readonly record struct MapSide(int X, int Y, string Side);

/// <summary>What a builder can draw on the sides of places. Each brush sets whether people can walk through a side and see through it.</summary>
/// <param name="Key">Its name: a side's state (<c>wall</c>, <c>oneway</c>, <c>lock</c>, <c>open</c> or <see cref="MapPlan.OrdinarySide"/>), or <c>window</c> or <c>curtain</c>.</param>
/// <param name="State">The state it gives a side.</param>
/// <param name="Sight">Whether the side can be seen through; empty leaves it to the map's own setting.</param>
public sealed record MapWallBrush(string Key, string State, string Sight)
{
	/// <summary>A wall that can be seen through.</summary>
	public static readonly MapWallBrush Window = new("window", "wall", MapSight.Clear);

	/// <summary>An open side that cannot be seen through.</summary>
	public static readonly MapWallBrush Curtain = new("curtain", "open", MapSight.Blocked);

	private static readonly MapWallBrush[] Every =
		[Plain("wall"), Window, Plain("lock"), Plain("oneway"), Curtain, Plain("open")];

	/// <summary>The brushes there are, with one that puts a side back as it ordinarily is when drawing for one reality.</summary>
	public static IReadOnlyList<MapWallBrush> For(string? reality) => reality is null ? Every : [.. Every, Plain(MapPlan.OrdinarySide)];

	/// <summary>Whether a refused mover is told why.</summary>
	public bool Refuses => State is "wall" or "lock" or "oneway";

	private static MapWallBrush Plain(string state) => new(state, state, "");
}

/// <summary>What the builder's Walls section and the map share while sides are being drawn.</summary>
public sealed class MapWallTool
{
	/// <summary>What is being drawn; null when nothing is.</summary>
	public MapWallBrush? Brush { get; set; }

	/// <summary>A drag makes a box and draws on its outline; otherwise a drag draws along the sides it follows.</summary>
	public bool Around { get; set; }

	/// <summary>One-way sides lead the other way.</summary>
	public bool Reverse { get; set; }

	/// <summary>What a mover refused at the sides drawn next is told.</summary>
	public string Reason { get; set; } = "";
}
