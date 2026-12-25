namespace SharpMUSH.Client.Components.Map;

/// <summary>A few of the things a map draws, for a layer of their own: two are equal when they hold the same, in the same surroundings.</summary>
/// <param name="At">Which few they are, counted from the first.</param>
/// <param name="Of">The things themselves.</param>
/// <param name="Surroundings">What they are drawn from besides themselves; null when that is nothing.</param>
public sealed record MapFew<T>(int At, IReadOnlyList<T> Of, object? Surroundings)
{
	/// <summary>How many are in a layer.</summary>
	private const int Size = 40;

	/// <summary><paramref name="all"/>, a few at a time. A few that are as they were in <paramref name="before"/> are those same ones.</summary>
	public static List<MapFew<T>> Split(IEnumerable<T> all, object? surroundings, IReadOnlyList<MapFew<T>> before) =>
	[
		.. all.Chunk(Size).Select((few, at) => new MapFew<T>(at, few, surroundings)).Select(few => few.At < before.Count && before[few.At].Equals(few) ? before[few.At] : few),
	];

	public bool Equals(MapFew<T>? other) => ReferenceEquals(this, other) || other is not null && At == other.At && Equals(Surroundings, other.Surroundings) && Of.SequenceEqual(other.Of);

	public override int GetHashCode() => HashCode.Combine(At, Of.Count);
}
