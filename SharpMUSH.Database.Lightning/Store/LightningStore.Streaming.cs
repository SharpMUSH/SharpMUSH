using System.Runtime.CompilerServices;

using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

public sealed partial class LightningStore
{
	/// <summary>
	/// Streams a prefix range a page at a time, every page read from one snapshot taken when the stream begins
	/// (<see cref="BeginStreamSnapshot"/>): what was committed before the first page is all there is, and
	/// nothing written while the stream runs shows up in it. No gate is held across the consumer's awaits; the
	/// next page resumes strictly after the last entry.
	/// </summary>
	public async IAsyncEnumerable<(byte[] Key, byte[] Value)> RangeAsync(TableDef table, byte[] prefix,
		int pageSize = 256, [EnumeratorCancellation] CancellationToken ct = default)
	{
		byte[]? lastKey = null;
		byte[]? lastValue = null;
		var dup = table.Duplicates;
		using var snapshot = BeginStreamSnapshot();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			var page = snapshot.Read(tx =>
				(lastKey is null ? tx.Range(table, prefix) : tx.RangeFrom(table, prefix, lastKey, dup ? lastValue : null))
					.Take(pageSize).ToList());
			foreach (var entry in page) yield return entry;
			if (page.Count < pageSize) yield break;
			(lastKey, lastValue) = page[^1];
		}
	}

	/// <summary>
	/// As <see cref="RangeAsync"/>, but the scan starts at <paramref name="startKey"/> (inclusive) instead of the
	/// start of the table, with no prefix restriction on where it ends — the caller stops the enumeration itself
	/// once the keys run past whatever upper bound it cares about. Every page after the first re-seeks to the
	/// last entry it yielded, which is <paramref name="startKey"/>'s own semantics carried forward: a start key
	/// and no prefix bound. The empty prefix below says exactly that — not "scan the table from the top".
	/// </summary>
	public async IAsyncEnumerable<(byte[] Key, byte[] Value)> RangeFromKeyAsync(TableDef table, byte[] startKey,
		int pageSize = 256, [EnumeratorCancellation] CancellationToken ct = default)
	{
		byte[]? lastKey = null;
		byte[]? lastValue = null;
		var dup = table.Duplicates;
		using var snapshot = BeginStreamSnapshot();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			var page = snapshot.Read(tx =>
				(lastKey is null ? tx.RangeFromKey(table, startKey) : tx.RangeFrom(table, prefix: [], lastKey, dup ? lastValue : null))
					.Take(pageSize).ToList());
			foreach (var entry in page) yield return entry;
			if (page.Count < pageSize) yield break;
			(lastKey, lastValue) = page[^1];
		}
	}

	/// <summary>The first page of <see cref="RangeMapAsync{T}"/> and <see cref="DupsMapAsync{T}"/>: small, so a
	/// consumer that stops after the first few items (<c>AnyAsync</c>, <c>FirstOrDefaultAsync</c>) pays for a few
	/// rows rather than a full page. Each page after it doubles, up to the caller's page size.</summary>
	internal const int FirstMapPageSize = 16;

	/// <summary>
	/// <see cref="RangeAsync"/> with each entry turned into its item inside the transaction that read it:
	/// <paramref name="map"/> gets that page's <see cref="ITx"/> and may read whatever else the item needs (the
	/// row an index entry names, say) from the same snapshot. An entry mapped to <see langword="null"/> is skipped.
	/// Pages start at <see cref="FirstMapPageSize"/> entries and double up to <paramref name="pageSize"/>, and each
	/// resumes strictly after the last entry the previous one read, so the order is the table's key (and
	/// duplicate) order exactly as one <see cref="ITx.Range"/> would give it.
	/// <para>
	/// Every page reads the one snapshot the stream took when it began, as <see cref="RangeAsync"/> does: the
	/// rows a page joins to are the versions the first page would have seen, and a write that commits while the
	/// stream runs is in none of it. <paramref name="map"/> runs inside the transaction, so it decodes and maps only:
	/// it must not await, open another read, or run unbounded work, and what it returns must not point into
	/// the transaction (the store already hands it copies).
	/// </para>
	/// </summary>
	public IAsyncEnumerable<T> RangeMapAsync<T>(TableDef table, byte[] prefix, Func<ITx, byte[], byte[], T?> map,
		int pageSize = 256, CancellationToken ct = default) where T : class
		=> PagedMapAsync<T>(table, prefix, exactKey: false, (tx, key, value, sink) =>
		{
			if (map(tx, key, value) is { } item)
			{
				sink.Add(item);
			}
		}, pageSize, ct);

	/// <summary>
	/// The duplicate values stored under exactly <paramref name="key"/>, in value order, each mapped inside the
	/// page's transaction — <see cref="ITx.Dups"/> paged the way <see cref="RangeMapAsync{T}"/> pages a range.
	/// </summary>
	public IAsyncEnumerable<T> DupsMapAsync<T>(TableDef table, byte[] key, Func<ITx, byte[], T?> map,
		int pageSize = 256, CancellationToken ct = default) where T : class
		=> PagedMapAsync<T>(table, key, exactKey: true, (tx, _, value, sink) =>
		{
			if (map(tx, value) is { } item)
			{
				sink.Add(item);
			}
		}, pageSize, ct);

	/// <summary>
	/// <see cref="DupsMapAsync{T}"/> for a value-type item, such as the <c>DBRef</c> a ref projection yields:
	/// an entry mapped to <see langword="null"/> is skipped, and the paging is the same.
	/// </summary>
	public IAsyncEnumerable<T> DupsMapValuesAsync<T>(TableDef table, byte[] key, Func<ITx, byte[], T?> map,
		int pageSize = 256, CancellationToken ct = default) where T : struct
		=> PagedMapAsync<T>(table, key, exactKey: true, (tx, _, value, sink) =>
		{
			if (map(tx, value) is { } item)
			{
				sink.Add(item);
			}
		}, pageSize, ct);

	private bool IsFixedDuplicateTable(TableDef table)
		=> _tableSnapshot.ByName.TryGetValue(table.Name, out var entry)
			&& (entry.Flags & LightningDB.DatabaseOpenFlags.DuplicatesFixed) == LightningDB.DatabaseOpenFlags.DuplicatesFixed;

	/// <summary>One page of <see cref="PagedMapAsync{T}"/> over a fixed-size duplicate table, read a native page of
	/// values at a time; the same shape the cursor walk returns.</summary>
	private static (List<T> Items, int Read, bool Ended, byte[]? Key, byte[]? Value) MapFixedDupPage<T>(ITx tx, TableDef table,
		byte[] key, byte[]? afterValue, int limit, PageMapper<T> map)
	{
		var values = ((Tx)tx).FixedDupPage(table, key, afterValue, limit, out var ended);
		var mapped = new List<T>(values.Count);
		foreach (var value in values) map(tx, key, value, mapped);
		return (mapped, values.Count, ended, values.Count > 0 ? key : null, values.Count > 0 ? values[^1] : null);
	}

	/// <summary>Maps one entry, adding what it yields (nothing, for an entry the caller skips) to the page.</summary>
	private delegate void PageMapper<T>(ITx tx, byte[] key, byte[] value, List<T> sink);

	private async IAsyncEnumerable<T> PagedMapAsync<T>(TableDef table, byte[] prefix, bool exactKey,
		PageMapper<T> map, int pageSize, [EnumeratorCancellation] CancellationToken ct)
	{
		if (pageSize < 1)
		{
			throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "A page holds at least one entry.");
		}

		byte[]? lastKey = null;
		byte[]? lastValue = null;
		var dup = table.Duplicates;
		var take = Math.Min(FirstMapPageSize, pageSize);
		var fixedDuplicates = exactKey && IsFixedDuplicateTable(table);
		using var snapshot = BeginStreamSnapshot();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			var limit = take;
			var (items, read, ended, pageKey, pageValue) = snapshot.Read(tx =>
			{
				if (fixedDuplicates)
				{
					return MapFixedDupPage(tx, table, prefix, lastValue, limit, map);
				}

				var mapped = new List<T>();
				byte[]? k = null;
				byte[]? v = null;
				var count = 0;
				var entries = lastKey is null ? tx.Range(table, prefix) : tx.RangeFrom(table, prefix, lastKey, dup ? lastValue : null);
				foreach (var (key, value) in entries)
				{
					// Range matches by prefix; a duplicate read wants this key's values and no longer key's.
					if (exactKey && !key.AsSpan().SequenceEqual(prefix))
					{
						return (mapped, count, true, k, v);
					}

					count++;
					(k, v) = (key, value);
					map(tx, key, value, mapped);

					if (count == limit)
					{
						return (mapped, count, false, k, v);
					}
				}

				return (mapped, count, true, k, v);
			});

			foreach (var item in items)
			{
				ct.ThrowIfCancellationRequested();
				yield return item;
			}

			if (ended || read < limit || pageKey is null)
			{
				yield break;
			}

			(lastKey, lastValue) = (pageKey, pageValue);
			take = Math.Min(take * 2, pageSize);
		}
	}
}
