using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What the ground of every place is drawn with, beyond the place itself.</summary>
/// <param name="Space">The kind of space the places are in; null when none are stored.</param>
/// <param name="Legend">The legend entries, by terrain type.</param>
/// <param name="Pictured">The terrain types a tile set's pictures draw.</param>
public sealed record MapGroundLook(string? Space, IReadOnlyDictionary<string, MapLegendDto> Legend, IReadOnlySet<string> Pictured)
{
	public bool Equals(MapGroundLook? other) => ReferenceEquals(this, other) || other is not null && Space == other.Space && Pictured.SetEquals(other.Pictured)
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

	/// <summary>The icons on its ground, once they are worked out.</summary>
	public IReadOnlyList<MapIconKind>? Icons { get; set; }

	/// <summary>The blocks <paramref name="places"/> make; one that looks as it did in <paramref name="before"/> is that same block.</summary>
	public static List<MapGroundBlock> Of(IReadOnlyList<MapCellDto> places, IReadOnlySet<MapCellDto> marked, MapGroundLook look, IReadOnlyList<MapGroundBlock>? before = null)
	{
		var drawn = (before ?? []).ToDictionary(block => (block.Column, block.Row));
		var same = before is [var first, ..] && first.Look == look ? first.Look : look;
		return
		[
			.. places.GroupBy(place => (Column: (int)Math.Floor(place.X / (double)Side), Row: (int)Math.Floor(place.Y / (double)Side)))
				.Select(block => new MapGroundBlock(block.Key.Column, block.Key.Row, [.. block.Select(place => (place, marked.Contains(place)))], same))
				.Select(block => drawn.TryGetValue((block.Column, block.Row), out var there) && there.Equals(block) ? there : block),
		];
	}

	public bool Equals(MapGroundBlock? other) => ReferenceEquals(this, other) || other is not null && (Column, Row) == (other.Column, other.Row) && Look == other.Look && Places.SequenceEqual(other.Places);

	public override int GetHashCode() => HashCode.Combine(Column, Row, Places.Count);
}

/// <summary>One look an icon on the ground has.</summary>
/// <param name="Style">Its place's tone, as CSS; null without one.</param>
/// <param name="Odd">Whether its place is in an odd column of a hex map, or an odd row of a pointy one: those stand half a place off the others.</param>
/// <param name="Pictured">Whether a tile set's picture is drawn in its stead.</param>
public readonly record struct MapIconKind(string Svg, string? Style, bool Odd, bool Pictured);

/// <summary>
/// The looks of the icons on a map's ground, each numbered: two are equal when they number the same looks the same way for the same kind of
/// space, so painting with a terrain already on the map defines nothing again.
/// </summary>
public sealed record MapIconKinds(IReadOnlyDictionary<MapIconKind, int> Numbers, string? Space)
{
	public static readonly MapIconKinds None = new(new Dictionary<MapIconKind, int>(), null);

	/// <summary>Numbers <paramref name="kinds"/> in an order of their own, so that which place comes first makes no difference.</summary>
	public static MapIconKinds Of(IEnumerable<MapIconKind> kinds, string? space) => new(kinds.Distinct()
		.OrderBy(kind => kind.Svg, StringComparer.Ordinal).ThenBy(kind => kind.Style, StringComparer.Ordinal).ThenBy(kind => kind.Odd)
		.Select((kind, number) => (kind, number)).ToDictionary(each => each.kind, each => each.number), space);

	public bool Equals(MapIconKinds? other) => ReferenceEquals(this, other) || other is not null && Space == other.Space && Numbers.Count == other.Numbers.Count
		&& Numbers.All(each => other.Numbers.TryGetValue(each.Key, out var there) && there == each.Value);

	public override int GetHashCode() => HashCode.Combine(Space, Numbers.Count);
}
