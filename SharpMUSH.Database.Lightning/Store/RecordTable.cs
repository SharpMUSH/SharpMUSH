using System.Text.Json.Serialization.Metadata;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>A table read through the record helpers, whatever the record type of its values.</summary>
public interface IRecordTable
{
	TableDef Def { get; }
}

/// <summary>
/// A table whose values are all <typeparamref name="T"/>, or a view that reads them as <typeparamref name="T"/> (a
/// table holding rows of several kinds, such as <see cref="Tables.Meta"/>, gets one view per kind). The record
/// helpers in <see cref="RecordTx"/> take only these, so a value is always read and written as the type its table
/// declares, through that type's source-generated metadata. It converts to its <see cref="TableDef"/> for the
/// byte-level calls on <see cref="ITx"/>.
/// </summary>
public sealed class RecordTable<T> : IRecordTable
{
	internal RecordTable(TableDef def, JsonTypeInfo<T> info)
	{
		Def = def;
		Info = info;
	}

	public TableDef Def { get; }

	public string Name => Def.Name;

	internal JsonTypeInfo<T> Info { get; }

	internal T Decode(ReadOnlySpan<byte> bytes) => Codec.Deserialize(bytes, Info);

	internal byte[] Encode(T record) => Codec.Serialize(record, Info);

	public static implicit operator TableDef(RecordTable<T> table) => table.Def;
}

internal static class RecordTables
{
	/// <summary>Declares that <paramref name="def"/>'s values are <typeparamref name="T"/>.</summary>
	public static RecordTable<T> Holding<T>(this TableDef def, JsonTypeInfo<T> info) => new(def, info);
}
