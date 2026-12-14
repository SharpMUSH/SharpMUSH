using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// The provider's native read paths: fixed-size duplicates read a page at a time, records decoded in place, and
/// in-order puts. Each is checked against what the plain cursor walk returns.
/// </summary>
public class NativeReadTests
{
	private readonly List<string> _paths = [];

	private LightningStore Open()
	{
		var path = Path.Combine(Path.GetTempPath(), "sharpmush-lmdb-native-" + Guid.NewGuid().ToString("N"));
		_paths.Add(path);
		return new LightningStore(new LightningStoreOptions { Path = path, MapSize = 256L << 20 });
	}

	[After(Test)]
	public Task Cleanup()
	{
		foreach (var path in _paths.Where(Directory.Exists))
		{
			try
			{
				Directory.Delete(path, recursive: true);
			}
			catch (IOException)
			{
				// Best-effort, as in LightningStoreTests.
			}
		}

		return Task.CompletedTask;
	}

	private static async Task Fill(LightningStore store, TableDef table, long key, IEnumerable<long> values)
		=> await store.WriteAsync(tx =>
		{
			foreach (var value in values) tx.Put(table, Keys.Dbref(key), Keys.Dbref(value));
			return 0;
		});

	private static List<long> CursorWalk(ITx tx, TableDef table, long key)
		=> tx.Range(table, Keys.Dbref(key)).Where(e => e.Key.AsSpan().SequenceEqual(Keys.Dbref(key)))
			.Select(e => Keys.ReadDbref(e.Value)).ToList();

	// 0 and 1 matter: one value lives in the node itself and LMDB has no duplicate page to hand back.
	[Test]
	[Arguments(0)]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(40)]
	[Arguments(5000)]
	public async Task FixedDuplicatesMatchTheCursorWalk(int count)
	{
		using var store = Open();
		await Fill(store, Tables.RevLocation, 7, Enumerable.Range(0, count).Select(i => (long)(i * 3 + 1)));
		await Fill(store, Tables.RevLocation, 8, [99]);

		var (walk, dups, dbrefs) = store.Read(tx =>
		{
			var refs = new List<long>();
			tx.Native().DupDbrefs(Tables.RevLocation, Keys.Dbref(7), refs);
			return (CursorWalk(tx, Tables.RevLocation, 7), tx.Dups(Tables.RevLocation, Keys.Dbref(7)).Select(v => Keys.ReadDbref(v)).ToList(), refs);
		});

		await Assert.That(walk.Count).IsEqualTo(count);
		await Assert.That(dups).IsEquivalentTo(walk, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(dbrefs).IsEquivalentTo(walk, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	[Arguments(1, 7)]
	[Arguments(5000, 256)]
	[Arguments(5000, 1)]
	public async Task PagedDuplicateMapsResumeOnFixedTables(int count, int pageSize)
	{
		using var store = Open();
		var expected = Enumerable.Range(0, count).Select(i => (long)(i * 2 + 5)).ToList();
		await Fill(store, Tables.RevLocation, 3, expected);
		await Fill(store, Tables.RevLocation, 4, [1]);

		var seen = new List<long>();
		await foreach (var dbref in store.DupsMapValuesAsync<long>(Tables.RevLocation, Keys.Dbref(3), (_, value) => Keys.ReadDbref(value), pageSize))
		{
			seen.Add(dbref);
		}

		await Assert.That(seen).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task VariableDuplicatesStillWalkValueByValue()
	{
		using var store = Open();
		await store.WriteAsync(tx =>
		{
			tx.Put(Tables.RevChanMember, Keys.Dbref(1), "a"u8);
			tx.Put(Tables.RevChanMember, Keys.Dbref(1), "bcd"u8);
			return 0;
		});

		var values = store.Read(tx => tx.Dups(Tables.RevChanMember, Keys.Dbref(1)).Select(v => Keys.ReadStr(v)).ToList());
		await Assert.That(values).IsEquivalentTo(["a", "bcd"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(() => store.Read(tx =>
		{
			tx.Native().DupDbrefs(Tables.RevChanMember, Keys.Dbref(1), []);
			return 0;
		})).Throws<NotSupportedException>();
	}

	// Chunks are RecordChunk long; the counts straddle the chunk boundary and the prefix's neighbours.
	[Test]
	[Arguments(0)]
	[Arguments(1)]
	[Arguments(RecordTx.RecordChunk)]
	[Arguments(RecordTx.RecordChunk + 1)]
	[Arguments(RecordTx.RecordChunk * 3 + 5)]
	public async Task RecordsDecodedInPlaceMatchTheCopiedRange(int count)
	{
		using var store = Open();
		await store.WriteAsync(tx =>
		{
			tx.PutRecord(Tables.MetaDictionaryStates, "rows/"u8, Row(-1));
			for (var i = 0; i < count; i++) tx.PutRecord(Tables.MetaDictionaryStates, Keys.Str($"rows/{i:D5}"), Row(i));
			tx.PutRecord(Tables.MetaDictionaryStates, "rowt"u8, Row(-2));
			tx.PutRecord(Tables.MetaDictionaryStates, "rowr"u8, Row(-3));
			return 0;
		});

		var (inPlace, copied, firstTwo) = store.Read(tx => (
			tx.Records(Tables.MetaDictionaryStates, Keys.Str("rows/")).ToList(),
			tx.Range(Tables.Meta, Keys.Str("rows/")).Select(e => Codec.Deserialize<DictionaryStateRecord>(e.Value)).ToList(),
			tx.Records(Tables.MetaDictionaryStates, Keys.Str("rows/")).Take(2).ToList()));

		await Assert.That(inPlace.Count).IsEqualTo(count + 1);
		await Assert.That(inPlace).IsEquivalentTo(copied, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(firstTwo).IsEquivalentTo(copied.Take(2), TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	// Any record the provider's JSON context knows will do; the numbers make each row distinct.
	private static DictionaryStateRecord Row(int n) => new() { Id = n, Rows = n * 7L, Complete = n % 2 == 0 };

	[Test]
	public async Task InOrderPutsLandWhereverTheKeyBelongs()
	{
		using var store = Open();
		await store.WriteAsync(tx =>
		{
			var native = tx.Native();
			native.PutInOrder(Tables.Roll, Keys.Dbref(10), "ten"u8);
			native.PutInOrder(Tables.Roll, Keys.Dbref(20), "twenty"u8);
			// Not the largest key: LMDB refuses the append and the put goes through the tree.
			native.PutInOrder(Tables.Roll, Keys.Dbref(15), "fifteen"u8);
			// An existing key is overwritten, as Put does.
			native.PutInOrder(Tables.Roll, Keys.Dbref(20), "TWENTY"u8);
			return 0;
		});

		var rows = store.Read(tx => tx.Range(Tables.Roll, []).Select(e => (Keys.ReadDbref(e.Key), Keys.ReadStr(e.Value))).ToList());
		await Assert.That(rows).IsEquivalentTo([(10L, "ten"), (15L, "fifteen"), (20L, "TWENTY")],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task SpanReadsSeeTheSameBytesAsCopies()
	{
		using var store = Open();
		await store.WriteAsync(tx =>
		{
			tx.Put(Tables.Meta, "k"u8, "value"u8);
			return 0;
		});

		var (found, value, missing) = store.Read(tx =>
		{
			var hit = tx.Native().TryGetSpan(Tables.Meta, "k"u8, out var span);
			var bytes = span.ToArray();
			return (hit, bytes, tx.Native().TryGetSpan(Tables.Meta, "nope"u8, out _));
		});

		await Assert.That(found).IsTrue();
		await Assert.That(Keys.ReadStr(value)).IsEqualTo("value");
		await Assert.That(missing).IsFalse();
	}
}
