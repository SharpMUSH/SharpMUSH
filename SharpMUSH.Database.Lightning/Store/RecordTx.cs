using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// Reads and writes a table's value as the record type its <see cref="RecordTable{T}"/> declares, through that
/// type's source-generated metadata. Keys stay bytes built with <see cref="Keys"/>; only the value is a record.
/// </summary>
internal static class RecordTx
{
	public static bool TryGetRecord<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key, [MaybeNullWhen(false)] out T record)
	{
		// Decoded from the page itself: the stored bytes are never copied out.
		if (!tx.Native().TryGetSpan(table.Def, key, out var bytes))
		{
			record = default;
			return false;
		}

		record = table.Decode(bytes);
		return true;
	}

	/// <summary>The record under <paramref name="key"/>, or <see langword="null"/> when there is none.</summary>
	public static T? GetRecord<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key) where T : class
		=> tx.TryGetRecord(table, key, out var record) ? record : null;

	/// <summary>The record under <paramref name="key"/>, or <see cref="NotFound"/>; map it with <see cref="FoundQuery"/>.</summary>
	public static Found<T> FindRecord<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key)
		=> tx.TryGetRecord(table, key, out var record) ? record : new NotFound();

	public static void PutRecord<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key, T record)
		=> tx.Put(table.Def, key, table.Encode(record));

	/// <summary><see cref="PutRecord{T}"/> for a table whose keys grow (an id or a time first): see
	/// <see cref="INativeTx.PutInOrder"/>. A key that turns out not to be the largest is written all the same.</summary>
	public static void PutRecordInOrder<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key, T record)
		=> tx.Native().PutInOrder(table.Def, key, table.Encode(record));

	/// <summary>
	/// Replaces the record under <paramref name="key"/> with what <paramref name="change"/> makes of it. Returns
	/// <see langword="false"/>, and writes nothing, when there is no record there.
	/// </summary>
	public static bool UpdateRecord<T>(this ITx tx, RecordTable<T> table, ReadOnlySpan<byte> key, Func<T, T> change)
	{
		if (!tx.TryGetRecord(table, key, out var record)) return false;
		tx.PutRecord(table, key, change(record));
		return true;
	}

	/// <summary>Every record whose key starts with <paramref name="prefix"/>, in key order (<c>[]</c> for the whole table).</summary>
	public static IEnumerable<T> Records<T>(this ITx tx, RecordTable<T> table, byte[] prefix)
		=> table.Def.Duplicates
			? tx.Range(table.Def, prefix).Select(entry => table.Decode(entry.Value))
			: DecodedInChunks(tx.Native(), table, prefix);

	/// <summary>How many records <see cref="Records{T}"/> decodes in place before handing them on: small enough
	/// that a caller who stops after the first few pays for few, large enough to amortise the reseek.</summary>
	internal const int RecordChunk = 64;

	/// <summary>
	/// <see cref="Records{T}"/> for a table with one value per key: each chunk is decoded straight from the pages
	/// (no key or value is copied out), and the next chunk reseeks just past the last key decoded. A cursor cannot
	/// be held across a <c>yield</c>, so the chunk is the unit that crosses it. All chunks read the same
	/// transaction, so the result is the same as one cursor walk.
	/// </summary>
	private static IEnumerable<T> DecodedInChunks<T>(INativeTx tx, RecordTable<T> table, byte[] prefix)
	{
		var records = new List<T>(RecordChunk);
		byte[]? after = null;
		while (true)
		{
			records.Clear();
			after = ReadChunk(tx, table, prefix, after, records);
			foreach (var record in records) yield return record;
			if (after is null) yield break;
		}
	}

	/// <summary>Decodes up to <see cref="RecordChunk"/> records after <paramref name="after"/> (from the start of
	/// the prefix when null) into <paramref name="into"/>; returns the last key decoded when the chunk filled up, or
	/// null when the prefix ran out.</summary>
	private static byte[]? ReadChunk<T>(INativeTx tx, RecordTable<T> table, byte[] prefix, byte[]? after, List<T> into)
	{
		byte[]? last = null;
		tx.Scan(table.Def, prefix, after, (key, value) =>
		{
			if (after is not null && key.SequenceEqual(after)) return true;
			into.Add(table.Decode(value));
			if (into.Count < RecordChunk) return true;
			last = key.ToArray();
			return false;
		});
		return last;
	}

	/// <summary>As <see cref="Records{T}"/>, with each record's key.</summary>
	public static IEnumerable<(byte[] Key, T Record)> RecordEntries<T>(this ITx tx, RecordTable<T> table, byte[] prefix)
		=> tx.Range(table.Def, prefix).AsRecords(table);

	/// <summary>
	/// Decodes each value of entries already read from <paramref name="table"/>, one at a time. A write job that changes
	/// the table it scans reads the range into a list first (<c>tx.Range(…).ToList().AsRecords(table)</c>), so the list
	/// holds the stored bytes, not every decoded record at once.
	/// </summary>
	public static IEnumerable<(byte[] Key, T Record)> AsRecords<T>(this IEnumerable<(byte[] Key, byte[] Value)> entries,
		RecordTable<T> table)
	{
		foreach (var (key, value) in entries) yield return (key, table.Decode(value));
	}

	/// <summary>As <see cref="Records{T}"/>, newest key first.</summary>
	public static IEnumerable<T> RecordsReverse<T>(this ITx tx, RecordTable<T> table, byte[] prefix)
	{
		foreach (var (_, value) in tx.RangeReverse(table.Def, prefix)) yield return table.Decode(value);
	}

	/// <summary>Every record stored as a duplicate value under <paramref name="key"/>, in value order.</summary>
	public static IEnumerable<T> DupRecords<T>(this ITx tx, RecordTable<T> table, byte[] key)
	{
		foreach (var value in tx.Dups(table.Def, key)) yield return table.Decode(value);
	}
}
