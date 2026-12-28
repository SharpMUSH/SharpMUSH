using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The sides of a place by letter, as <see cref="MapWallDto.Side"/> has them. Two places that touch share a side, which is
/// kept once, on the one of them that owns it.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class MapSides
{
	/// <summary>The side of a place that the step (dx, dy) leads through.</summary>
	public static string Toward(string space, int dx, int dy) => (dx, dy) switch
	{
		(0, 1) => space == MapSpaces.PointyHex ? "ne" : "n",
		(0, -1) => space == MapSpaces.PointyHex ? "sw" : "s",
		(1, 0) => space == MapSpaces.Hex ? "ne" : "e",
		(-1, 0) => space == MapSpaces.Hex ? "sw" : "w",
		(1, -1) => "se",
		_ => "nw",
	};

	/// <summary>The sides of a place that others on its level lie beyond, clockwise from the north; none on a graph map.</summary>
	public static IReadOnlyList<string> Of(string space) => space switch
	{
		MapSpaces.Hex => ["n", "ne", "se", "s", "sw", "nw"],
		MapSpaces.PointyHex => ["ne", "e", "se", "sw", "w", "nw"],
		MapSpaces.Graph => [],
		_ => ["n", "e", "s", "w"],
	};

	/// <summary>The same side as the place beyond it has it: the south side of the place to the north.</summary>
	public static (int X, int Y, string Side) Beyond(string space, int x, int y, string side)
	{
		var pointy = space == MapSpaces.PointyHex;
		return side switch
		{
			"n" => (x, y + 1, "s"),
			"s" => (x, y - 1, "n"),
			"e" => (x + 1, y, "w"),
			"w" => (x - 1, y, "e"),
			"ne" => pointy ? (x, y + 1, "sw") : (x + 1, y, "sw"),
			"sw" => pointy ? (x, y - 1, "ne") : (x - 1, y, "ne"),
			"se" => (x + 1, y - 1, "nw"),
			"nw" => (x - 1, y + 1, "se"),
			_ => (x, y, side),
		};
	}

	/// <summary>The place and side that own the side <paramref name="side"/> of the place at x and y.</summary>
	public static (int X, int Y, string Side) Owner(string space, int x, int y, string side) => side switch
	{
		"s" => (x, y - 1, "n"),
		"w" => (x - 1, y, "e"),
		"sw" when space == MapSpaces.PointyHex => (x, y - 1, "ne"),
		"sw" => (x - 1, y, "ne"),
		"nw" => (x - 1, y + 1, "se"),
		_ => (x, y, side),
	};
}
