using System.Buffers.Binary;
using LightningDB;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>Sees one entry in place: both spans point into the mapped page and end with the call.
/// Returns false to stop the walk.</summary>
internal delegate bool SpanVisitor(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value);

/// <summary>
/// The provider's own reads and writes that hand out spans into LMDB's mapped pages instead of copies, and
/// its bulk forms. Internal on purpose: <see cref="ITx"/> is part of the plugin contract, and a span that
/// outlives its transaction reads whatever page LMDB puts there next. Every span here is valid only inside the
/// call that produced it, or until the next native call on the same transaction.
/// </summary>
internal interface INativeTx
{
	/// <summary><see cref="ITx.TryGet"/> without the copy: <paramref name="value"/> points into the page.</summary>
	bool TryGetSpan(TableDef table, ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value);

	/// <summary>Every entry whose key starts with <paramref name="prefix"/>, in order, seen in place, until
	/// <paramref name="visit"/> returns false. Returns how many entries were visited.</summary>
	int Scan(TableDef table, ReadOnlySpan<byte> prefix, SpanVisitor visit);

	/// <summary>
	/// The dbrefs stored as duplicates of <paramref name="key"/> in a fixed-size duplicate table, appended to
	/// <paramref name="into"/> in stored order. Reads a whole LMDB page of them per native call.
	/// </summary>
	void DupDbrefs(TableDef table, ReadOnlySpan<byte> key, List<long> into);

	/// <summary>
	/// <see cref="ITx.Put"/> for a key that sorts after every key in the table, which LMDB then writes without
	/// searching the tree. A key that does not (LMDB answers <c>MDB_KEYEXIST</c>) falls back to an ordinary put,
	/// so the result is the same either way; only the speed differs.
	/// </summary>
	void PutInOrder(TableDef table, ReadOnlySpan<byte> key, ReadOnlySpan<byte> value);
}

internal static class NativeTxExtensions
{
	/// <summary>The native form of a transaction the store handed out. Every <see cref="ITx"/> the provider sees
	/// comes from <see cref="LightningStore"/>, which implements both.</summary>
	public static INativeTx Native(this ITx tx)
		=> tx as INativeTx ?? throw new NotSupportedException($"{tx.GetType().Name} is not a native Lightning transaction.");
}

public sealed partial class LightningStore
{
	private sealed partial class Tx : INativeTx
	{
		public bool TryGetSpan(TableDef table, ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value)
		{
			var code = tx.Get(Db(table), key, out value);
			if (code == MDBResultCode.NotFound) { value = default; return false; }
			if (code != MDBResultCode.Success) throw LightningStoreException.From(code, $"get {table}");
			return true;
		}

		public int Scan(TableDef table, ReadOnlySpan<byte> prefix, SpanVisitor visit)
		{
			var cursor = tx.CreateValueCursor(Db(table));
			try
			{
				var positioned = prefix.IsEmpty ? cursor.First() : cursor.SetRange(prefix);
				if (!FoundNative(positioned, "scan position")) return 0;
				var visited = 0;
				do
				{
					if (!Keys.StartsWith(cursor.CurrentKey, prefix)) break;
					visited++;
					if (!visit(cursor.CurrentKey, cursor.CurrentValue)) break;
				} while (FoundNative(cursor.Next(), "scan next"));
				return visited;
			}
			finally
			{
				cursor.Dispose();
			}
		}

		public void DupDbrefs(TableDef table, ReadOnlySpan<byte> key, List<long> into)
		{
			RequireFixedDuplicates(table);
			using var cursor = tx.CreateCursor(Db(table));
			if (!FoundNative(cursor.Set(key), "duplicate page seek")) return;
			var code = cursor.GetMultiple<ulong>(out var page);
			if (FoundNative(code, "duplicate page") && page.IsEmpty)
			{
				// A key with one value keeps it in the node itself, with no duplicate page: LMDB answers
				// GET_MULTIPLE with success and no data, and the value is the cursor's current one.
				var (current, _, single) = cursor.GetCurrent();
				if (FoundNative(current, "cursor current")) into.Add(Keys.ReadDbref(single.AsSpan()));
				return;
			}
			while (FoundNative(code, "duplicate page"))
			{
				foreach (var raw in page)
				{
					into.Add(unchecked((long)BinaryPrimitives.ReverseEndianness(raw)));
				}
				code = cursor.NextMultiple<ulong>(out page);
			}
		}

		public void PutInOrder(TableDef table, ReadOnlySpan<byte> key, ReadOnlySpan<byte> value)
		{
			var db = Db(table);
			var code = tx.Put(db, key, value, PutOptions.AppendData);
			if (code == MDBResultCode.KeyExist) code = tx.Put(db, key, value);
			if (code != MDBResultCode.Success) throw LightningStoreException.From(code, $"put {table}");
		}

		private bool IsFixedDuplicates(TableDef table)
			=> (tables.ByName[table.Name].Flags & DatabaseOpenFlags.DuplicatesFixed) == DatabaseOpenFlags.DuplicatesFixed;

		private void RequireFixedDuplicates(TableDef table)
		{
			if (!IsFixedDuplicates(table))
				throw new NotSupportedException($"Duplicate pages need a fixed-size duplicate table: {table.Name}.");
		}

		/// <summary>
		/// <see cref="Dups"/> for a fixed-size duplicate table: one native call per page of values rather than two
		/// per value. A page is copied out whole before its values are handed on, because an iterator cannot keep a
		/// span across a yield.
		/// </summary>
		private IEnumerable<byte[]> FixedDups(TableDef table, byte[] key)
		{
			using var cursor = tx.CreateCursor(Db(table));
			if (!FoundNative(cursor.Set(key), "duplicates seek")) yield break;
			var (current, _, first) = cursor.GetCurrent();
			if (!FoundNative(current, "cursor current")) yield break;
			var firstValue = first.CopyToNewArray();
			var size = firstValue.Length;
			if (size == 0)
			{
				yield return [];
				yield break;
			}

			var page = ReadPage(cursor, first: true);
			if (page is { Length: 0 })
			{
				// One value lives in the node itself, with no duplicate page (see DupDbrefs).
				yield return firstValue;
				yield break;
			}
			while (page is not null)
			{
				for (var offset = 0; offset + size <= page.Length; offset += size)
				{
					yield return page[offset..(offset + size)];
				}
				page = ReadPage(cursor, first: false);
			}
		}

		private static byte[]? ReadPage(LightningCursor cursor, bool first)
		{
			var code = first ? cursor.GetMultiple(out var page) : cursor.NextMultiple(out page);
			return FoundNative(code, "duplicate page") ? page.ToArray() : null;
		}
	}
}
