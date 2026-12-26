using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// A turn or a flip of copied places or rooms around (0, 0): (x, y) goes to (<paramref name="XX"/> x + <paramref name="XY"/> y,
/// <paramref name="YX"/> x + <paramref name="YY"/> y).
/// </summary>
public readonly record struct MapTurn(int XX, int XY, int YX, int YY)
{
	/// <summary>Clockwise to the next side: a quarter turn, or on a hex map a sixth.</summary>
	public static MapTurn Right(string space) => MapSpaces.IsHex(space) ? new(1, 1, -1, 0) : new(0, 1, -1, 0);

	/// <summary>West and east trade places.</summary>
	public static MapTurn FlipAcross(string space) => space switch
	{
		MapSpaces.Hex => new(-1, 0, 1, 1),
		MapSpaces.PointyHex => new(-1, -1, 0, 1),
		_ => new(-1, 0, 0, 1),
	};

	/// <summary>North and south trade places.</summary>
	public static MapTurn FlipDown(string space) => space switch
	{
		MapSpaces.Hex => new(1, 0, -1, -1),
		MapSpaces.PointyHex => new(1, 1, 0, -1),
		_ => new(1, 0, 0, -1),
	};

	public (int X, int Y) Of(int x, int y) => (XX * x + XY * y, YX * x + YY * y);

	/// <summary>The side that the side <paramref name="side"/> of a place becomes.</summary>
	public string Side(string space, string side)
	{
		var (x, y, _) = MapSides.Beyond(space, 0, 0, side);
		if ((x, y) == (0, 0)) return side;
		var (toX, toY) = Of(x, y);
		return MapSides.Toward(space, toX, toY);
	}

	/// <summary>An exit's names, <c>;</c> between them, with each compass direction among them (<c>North</c>, <c>n</c>) as it is after the turn.</summary>
	public string Names(string names)
	{
		var turn = this;
		return string.Join(';', names.Split(';', StringSplitOptions.TrimEntries).Select(Turned));

		string Turned(string name)
		{
			foreach (var (dx, dy) in Around)
			{
				var from = MapPlan.DirectionNames(dx, dy, 0)!.Value.To.Split(';');
				var at = Array.FindIndex(from, direction => direction.Equals(name, StringComparison.OrdinalIgnoreCase));
				if (at < 0) continue;
				var (toX, toY) = turn.Of(dx, dy);
				var to = MapPlan.DirectionNames(toX, toY, 0)!.Value.To.Split(';')[at];
				return char.IsUpper(name[0]) ? char.ToUpperInvariant(to[0]) + to[1..] : to.ToLowerInvariant();
			}
			return name;
		}
	}

	private static readonly (int X, int Y)[] Around = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];
}
