using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// Reads and writes a table's value as one of the JSON records in <c>Records/</c>, through <see cref="Codec"/>.
/// Keys stay bytes built with <see cref="Keys"/>; only the value is a record.
/// </summary>
internal static class RecordTx
{
	public static bool TryGetRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key, [MaybeNullWhen(false)] out T record)
	{
		if (!tx.TryGet(table, key, out var bytes))
		{
			record = default;
			return false;
		}

		record = Codec.Deserialize<T>(bytes);
		return true;
	}

	/// <summary>The record under <paramref name="key"/>, or <see langword="null"/> when there is none.</summary>
	public static T? GetRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key) where T : class
		=> tx.TryGet(table, key, out var bytes) ? Codec.Deserialize<T>(bytes) : null;

	/// <summary>The record under <paramref name="key"/>, or <see cref="NotFound"/>; map it with <see cref="FoundQuery"/>.</summary>
	public static Found<T> FindRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key)
		=> tx.TryGetRecord<T>(table, key, out var record) ? record : new NotFound();
	public static void PutRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key, T record)
		=> tx.Put(table, key, Codec.Serialize(record));

	/// <summary>
	/// Replaces the record under <paramref name="key"/> with what <paramref name="change"/> makes of it. Returns
	/// <see langword="false"/>, and writes nothing, when there is no record there.
	/// </summary>
	public static bool UpdateRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key, Func<T, T> change)
	{
		if (!tx.TryGetRecord<T>(table, key, out var record)) return false;
		tx.PutRecord(table, key, change(record));
		return true;
	}

	/// <summary>Every record whose key starts with <paramref name="prefix"/>, in key order (<c>[]</c> for the whole table).</summary>
	public static IEnumerable<T> Records<T>(this ITx tx, TableDef table, byte[] prefix)
		=> tx.Range(table, prefix).Select(entry => Codec.Deserialize<T>(entry.Value));

	/// <summary>Every record stored as a duplicate value under <paramref name="key"/>, in value order.</summary>
	public static IEnumerable<T> DupRecords<T>(this ITx tx, TableDef table, byte[] key)
		=> tx.Dups(table, key).Select(value => Codec.Deserialize<T>(value));
}
