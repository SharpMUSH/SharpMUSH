using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>The details a plan paints on one level, used to show the map with the plan applied.</summary>
/// <param name="Kinds">For each kind of <see cref="MapDetail"/>, the places that change and the new value of each; null for a value that is removed.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapDetails(int Level, IReadOnlyDictionary<string, IReadOnlyDictionary<(int X, int Y), string?>> Kinds)
{
	public static MapDetails Nothing(int level) => new(level, new Dictionary<string, IReadOnlyDictionary<(int X, int Y), string?>>());

	public bool IsEmpty => Kinds.All(kind => kind.Value.Count == 0);

	/// <summary>The details as one line of text: for each kind its name, an <c>@</c>, the first place, an <c>=</c> and <see cref="LandRows"/>, with a <c>;</c> between kinds. Empty when nothing changes.</summary>
	public string Write() => string.Join(';', Kinds.Where(kind => kind.Value.Count > 0).OrderBy(kind => kind.Key, StringComparer.Ordinal)
		.Select(kind => LandRows.Write(kind.Value) is var (x, y, rows) ? string.Create(CultureInfo.InvariantCulture, $"{kind.Key}@{x},{y}={rows}") : ""));

	/// <summary>Reads the text that <see cref="Write"/> gives. A kind that is not known, or cannot be read, is left out. Only the first part of each kind is read, which bounds the work.</summary>
	public static MapDetails Read(string? text, int level)
	{
		var kinds = new Dictionary<string, IReadOnlyDictionary<(int X, int Y), string?>>();
		var seen = new HashSet<string>();
		foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
		{
			if (part.Split('@', 2) is not [var kind, var rest] || !MapDetail.Kinds.Contains(kind) || !seen.Add(kind)) continue;
			if (MapGround.ReadPlaces(rest, value => MapDetail.Read(kind, value)) is IReadOnlyDictionary<(int X, int Y), string?> places) kinds[kind] = places;
		}
		return new(level, kinds);
	}

	/// <summary><paramref name="cells"/> with these details on their places.</summary>
	public MapCellsDto Over(MapCellsDto cells) => IsEmpty || cells.Level != Level ? cells : cells with { Cells = [.. cells.Cells.Select(Over)] };

	private MapCellDto Over(MapCellDto cell)
	{
		foreach (var (kind, places) in Kinds)
			if (places.TryGetValue((cell.X, cell.Y), out var value)) cell = cell.With(kind, value);
		return cell;
	}
}
