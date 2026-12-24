using System.Buffers.Binary;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// Which 1,024 ids an <see cref="IdBlock"/> holds: how many axes they have, and the block's number.
/// <para>
/// Plain ids have one axis: id / 1,024 is the number and the remainder the place in the block. A point's block is a
/// square of 32 by 32 on its first two axes, x and y, at one value of every further axis. Its number is the further
/// axes, last one highest, then the square's row and column, so key order is level by level, bottom row first.
/// </para>
/// </summary>
internal readonly record struct IdBlockKey(byte Axes, long Number) : IComparable<IdBlockKey>
{
	internal const int Side = 32;
	private const int SideBits = 5;

	/// <summary>A key's bytes after the set's name: the axes, then the number, big-endian.</summary>
	internal const int Bytes = 1 + 8;

	public int CompareTo(IdBlockKey other) => (Axes, Number).CompareTo((other.Axes, other.Number));

	internal void Write(Span<byte> into)
	{
		into[0] = Axes;
		BinaryPrimitives.WriteInt64BigEndian(into[1..], Number);
	}

	internal static IdBlockKey Read(ReadOnlySpan<byte> key) => new(key[^Bytes], BinaryPrimitives.ReadInt64BigEndian(key[^8..]));

	/// <summary>The bits of the number that hold axis <paramref name="axis"/>: all of a further axis, the square of x and y.</summary>
	private static int FieldBits(int axes, int axis) => axes == 1 ? 53 : IdBox.AxisBits(axes) - (axis < 2 ? SideBits : 0);

	/// <summary>Where axis <paramref name="axis"/> starts in the number: x lowest, then y, then the further axes.</summary>
	private static int FieldShift(int axes, int axis)
	{
		var shift = 0;
		for (var below = 0; below < axis; below++) shift += FieldBits(axes, below);
		return shift;
	}

	/// <summary>An axis's part of the number: which block along that axis holds <paramref name="value"/>.</summary>
	private static long Field(int axes, int axis, long value)
		=> axes == 1 ? value / IdBlock.Ids : (value - IdBox.Reach(axes).First) >> (axis < 2 ? SideBits : 0);

	/// <summary>The lowest value of axis <paramref name="axis"/> in this block.</summary>
	internal long Start(int axis)
	{
		var field = Number >> FieldShift(Axes, axis) & (1L << FieldBits(Axes, axis)) - 1;
		return Axes == 1 ? field * IdBlock.Ids : (field << (axis < 2 ? SideBits : 0)) + IdBox.Reach(Axes).First;
	}

	/// <summary>The ids of this block that are in <paramref name="box"/>, which has as many axes and reaches this block.</summary>
	internal void Fill(ref IdBlock block, IdBox box)
	{
		if (Axes == 1)
		{
			var (first, last) = Inside(box.Axes[0], Start(0), IdBlock.Ids);
			if (first <= last) block.FillPlaces(first, last);
			return;
		}

		var (left, right) = Inside(box.Axes[0], Start(0), Side);
		var (bottom, top) = Inside(box.Axes[1], Start(1), Side);
		for (var row = bottom; row <= top && left <= right; row++) block.FillPlaces(row * Side + left, row * Side + right);
	}

	private static (int First, int Last) Inside(IdRange range, long start, int length)
		=> ((int)Math.Clamp(range.First - start, 0, length), (int)Math.Clamp(range.Last - start, -1, length - 1));

	/// <summary>How many blocks <paramref name="box"/> reaches, or <see cref="long.MaxValue"/> when that many or more.</summary>
	internal static long Reached(IdBox box)
	{
		var blocks = (UInt128)1;
		for (var axis = 0; axis < box.Axes.Count; axis++)
		{
			var (low, high) = Fields(box, axis);
			blocks = UInt128.Min(blocks * (ulong)(high - low + 1), long.MaxValue);
		}

		return (long)blocks;
	}

	private static (long Low, long High) Fields(IdBox box, int axis)
		=> (Field(box.Axes.Count, axis, box.Axes[axis].First), Field(box.Axes.Count, axis, box.Axes[axis].Last));

	/// <summary>
	/// The first block at or after <paramref name="number"/> that <paramref name="box"/> reaches, or null past its last. A
	/// walk of stored blocks that has left the box seeks there, so a box with an open side reads no more than what is stored.
	/// </summary>
	internal static IdBlockKey? NextIn(IdBox box, long number)
	{
		var axes = box.Axes.Count;
		if (number >> FieldShift(axes, axes) != 0) return null;

		Span<long> fields = stackalloc long[axes];
		Span<long> low = stackalloc long[axes];
		Span<long> high = stackalloc long[axes];
		for (var axis = 0; axis < axes; axis++)
		{
			(low[axis], high[axis]) = Fields(box, axis);
			fields[axis] = number >> FieldShift(axes, axis) & (1L << FieldBits(axes, axis)) - 1;
		}

		for (var axis = axes - 1; axis >= 0; axis--)
		{
			if (fields[axis] >= low[axis] && fields[axis] <= high[axis]) continue;

			var raised = axis;
			if (fields[axis] > high[axis])
			{
				// Past the box on this axis: the next step up is on the nearest higher axis with room left.
				do raised++;
				while (raised < axes && fields[raised] == high[raised]);
				if (raised == axes) return null;
				fields[raised]++;
				raised--;
			}

			for (; raised >= 0; raised--) fields[raised] = low[raised];
			break;
		}

		var next = 0L;
		for (var axis = 0; axis < axes; axis++) next |= fields[axis] << FieldShift(axes, axis);
		return new IdBlockKey((byte)axes, next);
	}
}
