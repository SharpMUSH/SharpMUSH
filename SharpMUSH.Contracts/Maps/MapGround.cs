using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>The terrain a plan paints on one level, used to show the map with the plan applied.</summary>
/// <param name="Places">The places that change, each with its new terrain type; null for a place that is erased.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapGround(int Level, IReadOnlyDictionary<(int X, int Y), string?> Places)
{
	/// <summary>The largest number of places: the largest window, plus the places around it that affect its pictures.</summary>
	public const int Most = (MapCellsDto.MaxSide + 2 * Beside) * (MapCellsDto.MaxSide + 2 * Beside);

	/// <summary>How many places outside a window can still affect its pictures.</summary>
	public const int Beside = 8;

	/// <summary>Reads the text that <see cref="Write"/> gives: <c>x,y=</c>, followed by <see cref="LandRows"/>.</summary>
	public static Result<MapGround> Read(string text, int level) =>
		ReadPlaces(text, type => type.Length > 0 && LandTypes.IsType(type) ? type : new Error<string>($"'{type}' can't be a terrain type. Use letters, digits, _ and -.")) switch
		{
			IReadOnlyDictionary<(int X, int Y), string?> places => new MapGround(level, places),
			Error<string> error => error,
		};

	/// <summary>Reads <c>x,y=</c>, followed by <see cref="LandRows"/> with values that <paramref name="value"/> reads.</summary>
	internal static Result<IReadOnlyDictionary<(int X, int Y), string?>> ReadPlaces(string text, Func<string, Result<string>> value)
	{
		if (text.Split('=', 2) is not [var start, var rows] || start.Split(',') is not [var across, var up]
			|| !int.TryParse(across, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
			|| !int.TryParse(up, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
			|| Math.Abs((long)x) > Furthest || Math.Abs((long)y) > Furthest) return new Error<string>("Give the first place, an =, and then the rows. Example: 3,4=g:grass|3g");
		return LandRows.Read(rows, Most, value) switch
		{
			LandRows read => read.Places.ToDictionary(place => (x + place.Right, y - place.Down), place => place.Type),
			Error<string> error => error,
		};
	}

	/// <summary>The largest coordinate allowed. The pixel position of a place further out would not fit in a number.</summary>
	private const int Furthest = int.MaxValue / 1024;

	/// <summary>The terrain as one line of text; empty when nothing changes.</summary>
	public string Write() => Places.Count > 0 && LandRows.Write(Places) is var (x, y, rows) ? string.Create(CultureInfo.InvariantCulture, $"{x},{y}={rows}") : "";

	/// <summary><paramref name="space"/>, made larger to include the painted places.</summary>
	public MapSpaceDto Over(MapSpaceDto space)
	{
		var painted = Places.Where(place => place.Value is not null).Select(place => place.Key).ToList();
		if (painted.Count == 0) return space;
		var hex = MapSpaces.IsHex(space.Kind);
		return space.With(new(space.Kind, painted.Min(place => place.X), painted.Min(place => place.Y), painted.Max(place => place.X), painted.Max(place => place.Y), [Level])
		{
			LeanLeast = hex ? painted.Min(place => MapSpaceDto.Lean(space.Kind, place.X, place.Y)) : null,
			LeanMost = hex ? painted.Max(place => MapSpaceDto.Lean(space.Kind, place.X, place.Y)) : null,
		});
	}

	/// <summary>
	/// <paramref name="cells"/> with the painted terrain. A place keeps its name and items. It is closed if the other places with its new terrain
	/// type are closed.
	/// </summary>
	public MapCellsDto Over(MapCellsDto cells)
	{
		if (Places.Count == 0 || cells.Level != Level) return cells;
		var closed = cells.Cells.Where(cell => cell.Closed).DistinctBy(cell => cell.Type).ToDictionary(cell => cell.Type, cell => cell.Reason, StringComparer.Ordinal);
		var stored = cells.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
		var shown = new List<MapCellDto>(cells.Cells.Count);
		foreach (var cell in cells.Cells)
		{
			if (!Places.TryGetValue((cell.X, cell.Y), out var type) || type == cell.Type) shown.Add(cell);
			else if (type is not null) shown.Add(Painted(cell, type));
		}

		shown.AddRange(Places.Where(place => place.Value is not null && !stored.Contains(place.Key)
				&& place.Key.X >= cells.Left && place.Key.X <= cells.Right && place.Key.Y >= cells.Bottom && place.Key.Y <= cells.Top)
			.Select(place => Painted(new(place.Key.X, place.Key.Y, place.Value!), place.Value!)));
		return cells with { Cells = shown };

		MapCellDto Painted(MapCellDto cell, string type) => cell with { Type = type, Closed = closed.ContainsKey(type), Reason = closed.GetValueOrDefault(type) };
	}
}
