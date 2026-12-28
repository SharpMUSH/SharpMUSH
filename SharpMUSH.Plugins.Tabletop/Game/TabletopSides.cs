using SharpMUSH.Library.API;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>The directions of a map's squares or hexagons, by the letters players type.</summary>
public static class TabletopSides
{
	private static readonly Dictionary<string, (int Dx, int Dy)> Square = new()
	{
		["n"] = (0, 1), ["e"] = (1, 0), ["s"] = (0, -1), ["w"] = (-1, 0), ["ne"] = (1, 1), ["se"] = (1, -1), ["sw"] = (-1, -1), ["nw"] = (-1, 1),
	};

	private static readonly Dictionary<string, (int Dx, int Dy)> Hex = new()
	{
		["n"] = (0, 1), ["ne"] = (1, 0), ["se"] = (1, -1), ["s"] = (0, -1), ["sw"] = (-1, 0), ["nw"] = (-1, 1),
	};

	private static readonly Dictionary<string, (int Dx, int Dy)> PointyHex = new()
	{
		["ne"] = (0, 1), ["e"] = (1, 0), ["se"] = (1, -1), ["sw"] = (0, -1), ["w"] = (-1, 0), ["nw"] = (-1, 1),
	};

	private static Dictionary<string, (int Dx, int Dy)> Of(string space) => space switch
	{
		MapSpaces.Hex => Hex,
		MapSpaces.PointyHex => PointyHex,
		_ => Square,
	};

	/// <summary>The step a direction names, by its letters or in full (<c>north</c>, <c>southeast</c>); null when the map has no such direction.</summary>
	public static (int Dx, int Dy)? Parse(string space, string text)
	{
		var letters = text.Trim().ToLowerInvariant().Replace("north", "n").Replace("south", "s").Replace("east", "e").Replace("west", "w");
		return Of(space).TryGetValue(letters, out var step) ? step : null;
	}

	/// <summary>The letters of a step; empty for one that goes to no neighbour.</summary>
	public static string Letter(string space, int dx, int dy) => Of(space).FirstOrDefault(side => side.Value == (dx, dy)).Key ?? "";

	/// <summary>The directions a map has, for telling someone who named another.</summary>
	public static string All(string space) => string.Join(", ", Of(space).Keys);
}
