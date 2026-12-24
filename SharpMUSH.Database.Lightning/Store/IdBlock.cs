using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// 1,024 ids of a set, a bit each: which those are is <see cref="IdBlockKey"/>'s to say. Stored as one tag
/// byte and the shortest of four forms: nothing more when every id is in, the ids' places in the block (two bytes
/// each), runs of them (first and last place, two bytes each), or all 128 bytes of bits.
/// </summary>
[InlineArray(Words)]
internal struct IdBlock
{
	internal const int Words = 16;
	internal const int Ids = Words * 64;
	private const int BitBytes = Ids / 8;

	/// <summary>The longest stored form: the tag and every bit.</summary>
	internal const int MaxStored = 1 + BitBytes;

	private const byte Full = 1;
	private const byte List = 2;
	private const byte Runs = 3;
	private const byte Bits = 4;

	private ulong _word0;

	internal readonly int Count
	{
		get
		{
			var count = 0;
			foreach (var word in this) count += BitOperations.PopCount(word);
			return count;
		}
	}

	internal readonly bool Has(int place) => (this[place >> 6] >> (place & 63) & 1) != 0;

	/// <summary>Puts in every place from <paramref name="first"/> to <paramref name="last"/>.</summary>
	internal void FillPlaces(int first, int last)
	{
		for (var word = first >> 6; word <= last >> 6; word++)
		{
			var low = word == first >> 6 ? first & 63 : 0;
			var high = word == last >> 6 ? last & 63 : 63;
			this[word] |= ulong.MaxValue >> (63 - (high - low)) << low;
		}
	}

	internal void Or(in IdBlock other)
	{
		for (var i = 0; i < Words; i++) this[i] |= other[i];
	}

	internal void And(in IdBlock other)
	{
		for (var i = 0; i < Words; i++) this[i] &= other[i];
	}

	internal void AndNot(in IdBlock other)
	{
		for (var i = 0; i < Words; i++) this[i] &= ~other[i];
	}

	/// <summary>The next run of places in the block at or after <paramref name="from"/>, or false when there is none.</summary>
	internal readonly bool NextRun(int from, out int first, out int last)
	{
		first = Next(from, set: true);
		last = first < Ids ? Next(first, set: false) - 1 : first;
		return first < Ids;
	}

	private readonly int Next(int from, bool set)
	{
		for (var place = from; place < Ids; place = (place | 63) + 1)
		{
			var word = (set ? this[place >> 6] : ~this[place >> 6]) >> (place & 63);
			if (word != 0) return place + BitOperations.TrailingZeroCount(word);
		}

		return Ids;
	}

	/// <summary>Writes the block's shortest form into <paramref name="into"/> and returns that part. The block is not empty.</summary>
	internal readonly ReadOnlySpan<byte> Encode(Span<byte> into)
	{
		var count = Count;
		if (count == Ids)
		{
			into[0] = Full;
			return into[..1];
		}

		var runs = 0;
		for (var from = 0; NextRun(from, out _, out var last); from = last + 1) runs++;

		var listBytes = count * 2;
		var runBytes = runs * 4;
		if (Math.Min(listBytes, runBytes) >= BitBytes)
		{
			into[0] = Bits;
			for (var i = 0; i < Words; i++) BinaryPrimitives.WriteUInt64LittleEndian(into[(1 + i * 8)..], this[i]);
			return into[..MaxStored];
		}

		var asRuns = runBytes < listBytes;
		into[0] = asRuns ? Runs : List;
		var at = 1;
		for (var from = 0; NextRun(from, out var first, out var last); from = last + 1)
		{
			if (asRuns)
			{
				BinaryPrimitives.WriteUInt16LittleEndian(into[at..], (ushort)first);
				BinaryPrimitives.WriteUInt16LittleEndian(into[(at + 2)..], (ushort)last);
				at += 4;
				continue;
			}

			for (var place = first; place <= last; place++, at += 2) BinaryPrimitives.WriteUInt16LittleEndian(into[at..], (ushort)place);
		}

		return into[..at];
	}

	internal static IdBlock Decode(ReadOnlySpan<byte> stored)
	{
		var block = new IdBlock();
		var body = stored[1..];
		switch (stored[0])
		{
			case Full:
				block.FillPlaces(0, Ids - 1);
				break;
			case List:
				for (var at = 0; at < body.Length; at += 2)
				{
					var place = BinaryPrimitives.ReadUInt16LittleEndian(body[at..]);
					block[place >> 6] |= 1UL << (place & 63);
				}

				break;
			case Runs:
				for (var at = 0; at < body.Length; at += 4)
				{
					block.FillPlaces(BinaryPrimitives.ReadUInt16LittleEndian(body[at..]), BinaryPrimitives.ReadUInt16LittleEndian(body[(at + 2)..]));
				}

				break;
			case Bits:
				for (var i = 0; i < Words; i++) block[i] = BinaryPrimitives.ReadUInt64LittleEndian(body[(i * 8)..]);
				break;
			default:
				throw new InvalidDataException($"An id set block has an unknown form {stored[0]}.");
		}

		return block;
	}
}
