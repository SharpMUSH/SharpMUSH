using System.Diagnostics.CodeAnalysis;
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

	public static void PutRecord<T>(this ITx tx, TableDef table, ReadOnlySpan<byte> key, T record)
		=> tx.Put(table, key, Codec.Serialize(record));
}
