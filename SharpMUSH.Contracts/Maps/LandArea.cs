using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// A rectangle of places to make land on, starting from its southwest corner. On a hex map its rows or columns zigzag, as they do on the map.
/// </summary>
/// <param name="Space">A square or hex kind from <see cref="MapSpaces"/>; graph maps have no rectangles.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record LandArea(string Space, int X, int Y, int Width, int Height)
{
	/// <summary>The number of places. Land can be made on at most <see cref="LandMaker.MostPlaces"/> at once.</summary>
	public long Count => (long)Width * Height;

	public bool Fits => Width > 0 && Height > 0 && Count <= LandMaker.MostPlaces;

	public IEnumerable<(int X, int Y)> Places => LandMaker.Box(Space, X, Y, Width, Height);

	/// <summary>The smallest rectangle that contains both places.</summary>
	public static LandArea Between(string space, (int X, int Y) one, (int X, int Y) other)
	{
		var ((oneColumn, oneRow), (otherColumn, otherRow)) = (Upright(space, one), Upright(space, other));
		return Of(space, Math.Min(oneColumn, otherColumn), Math.Min(oneRow, otherRow), Math.Max(oneColumn, otherColumn), Math.Max(oneRow, otherRow));
	}

	/// <summary>The rectangle around all places of <paramref name="space"/>; null when the map is empty.</summary>
	public static LandArea? Whole(MapSpaceDto space)
	{
		if (space.Levels.Count == 0) return null;
		if (!MapSpaces.IsHex(space.Kind)) return Of(space.Kind, space.Left, space.Bottom, space.Right, space.Top);
		// A hex map's limits are stored as MapSpaceDto.Lean values. These are twice the straight row or column, plus one in every second one.
		var (least, most) = (Half(space.LeanLeast ?? MapSpaceDto.Lean(space.Kind, space.Left, space.Bottom)), Half(space.LeanMost ?? MapSpaceDto.Lean(space.Kind, space.Right, space.Top)));
		return space.Kind == MapSpaces.PointyHex ? Of(space.Kind, least, space.Bottom, most, space.Top) : Of(space.Kind, space.Left, least, space.Right, most);
	}

	/// <summary>The rectangle between these straight columns and rows, with the edges included.</summary>
	private static LandArea Of(string space, int left, int bottom, int right, int top)
	{
		var (x, y) = space switch
		{
			MapSpaces.Hex => (left, bottom - Half(left)),
			MapSpaces.PointyHex => (left - Half(bottom), bottom),
			_ => (left, bottom),
		};
		return new(space, x, y, right - left + 1, top - bottom + 1);
	}

	/// <summary>The straight column and row of a place, as on squared paper. On a hex map these differ from its x and y.</summary>
	private static (int Column, int Row) Upright(string space, (int X, int Y) place) => space switch
	{
		MapSpaces.Hex => (place.X, place.Y + Half(place.X)),
		MapSpaces.PointyHex => (place.X + Half(place.Y), place.Y),
		_ => place,
	};

	private static int Half(int value) => (int)Math.Floor(value / 2d);
}
