namespace SharpMUSH.Library.Models.IdSets;

/// <summary>The numbers from <paramref name="First"/> to <paramref name="Last"/>, both included.</summary>
public readonly record struct IdRange(long First, long Last)
{
	public bool IsOne => First == Last;

	/// <summary>How many numbers it holds: 2^63 for every id, one more than a long takes.</summary>
	public ulong Length => (ulong)(Last - First) + 1;
}

/// <summary>
/// A run of ids, or a box of points: a range on each axis. With one axis its numbers are plain ids, 0 and up; with
/// two to six they are places such as x/y/z, which may be negative. Ids and points of different axes never meet, so
/// one set can hold both.
/// </summary>
public readonly record struct IdBox
{
	/// <summary>The most axes a point may have.</summary>
	public const int MaxAxes = 6;

	private readonly IdRange[] _axes;

	public IdBox(params IdRange[] axes) => _axes = axes;

	public IReadOnlyList<IdRange> Axes => _axes ?? [];

	/// <summary>
	/// The numbers an axis takes on a point of <paramref name="axes"/> axes: the 63 bits a place is kept in, shared
	/// between them. Two axes reach past a billion each way, three past a million.
	/// </summary>
	public static IdRange Reach(int axes)
		=> axes == 1 ? new IdRange(0, long.MaxValue) : new IdRange(-(1L << (AxisBits(axes) - 1)), (1L << (AxisBits(axes) - 1)) - 1);

	/// <summary>The bits each axis of a point of <paramref name="axes"/> axes is kept in.</summary>
	public static int AxisBits(int axes) => 63 / axes;

	/// <summary>How many ids or points it holds, or <see cref="long.MaxValue"/> when that many or more.</summary>
	public long Size => (long)Axes.Aggregate((UInt128)1, (size, axis) => UInt128.Min(size * axis.Length, long.MaxValue));

	/// <summary>Each id or point in the box, x going fastest.</summary>
	public IEnumerable<IdBox> Each()
	{
		var at = Axes.Select(axis => axis.First).ToArray();
		while (true)
		{
			yield return new IdBox([.. at.Select(value => new IdRange(value, value))]);

			var axis = 0;
			while (axis < at.Length && at[axis] == Axes[axis].Last) at[axis] = Axes[axis++].First;
			if (axis == at.Length) yield break;
			at[axis]++;
		}
	}

	public bool Equals(IdBox other) => Axes.SequenceEqual(other.Axes);

	public override int GetHashCode() => Axes.Aggregate(Axes.Count, HashCode.Combine);

	public override string ToString() => IdText.Format(this);
}

/// <summary>Which ids and points are meant: every one, or those in <paramref name="Boxes"/>.</summary>
public sealed record IdSelection(bool Every, IReadOnlyList<IdBox> Boxes)
{
	public static readonly IdSelection All = new(true, []);

	public static IdSelection Of(params IReadOnlyList<IdBox> boxes) => new(false, boxes);
}
