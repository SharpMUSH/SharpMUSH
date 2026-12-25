using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What the ground of every place is drawn with, beyond the place itself.</summary>
/// <param name="Space">The kind of space the places are in; null when none are stored.</param>
/// <param name="Legend">The legend entries, by terrain type.</param>
/// <param name="Pictured">The terrain types a tile set's pictures draw.</param>
public sealed record MapGroundLook(string? Space, IReadOnlyDictionary<string, MapLegendDto> Legend, IReadOnlySet<string> Pictured)
{
	public bool Equals(MapGroundLook? other) => other is not null && Space == other.Space && Pictured.SetEquals(other.Pictured)
		&& Legend.Count == other.Legend.Count && Legend.All(entry => other.Legend.TryGetValue(entry.Key, out var there) && there == entry.Value);

	public override int GetHashCode() => HashCode.Combine(Space, Legend.Count, Pictured.Count);
}

/// <summary>
/// A square block of a world map's places, drawn together: two are equal when their ground looks the same, so painting one place draws its
/// block again and no other.
/// </summary>
/// <param name="Places">The places, and whether each has a button that shows its icon.</param>
public sealed record MapGroundBlock(int Column, int Row, IReadOnlyList<(MapCellDto Place, bool Marked)> Places, MapGroundLook Look)
{
	/// <summary>The side of a block, in places.</summary>
	private const int Side = 16;

	public static List<MapGroundBlock> Of(IReadOnlyList<MapCellDto> places, IReadOnlySet<MapCellDto> marked, MapGroundLook look) =>
		[.. places.GroupBy(place => (Column: (int)Math.Floor(place.X / (double)Side), Row: (int)Math.Floor(place.Y / (double)Side)))
			.Select(block => new MapGroundBlock(block.Key.Column, block.Key.Row, [.. block.Select(place => (place, marked.Contains(place)))], look))];

	public bool Equals(MapGroundBlock? other) => other is not null && (Column, Row) == (other.Column, other.Row) && Look == other.Look && Places.SequenceEqual(other.Places);

	public override int GetHashCode() => HashCode.Combine(Column, Row, Places.Count);
}
