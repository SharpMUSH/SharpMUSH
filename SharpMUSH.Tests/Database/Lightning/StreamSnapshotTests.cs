using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>Every page of a stream reads the one snapshot the stream took when it began.</summary>
public class StreamSnapshotTests
{
	private readonly List<string> _paths = [];

	private LightningStore Open()
	{
		var path = Path.Combine(Path.GetTempPath(), "sharpmush-lmdb-" + Guid.NewGuid().ToString("N"));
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
				// Best-effort, as in StreamingTests.
			}
		}

		return Task.CompletedTask;
	}

	private static async Task Seed(LightningStore store, int count) => await store.WriteAsync(tx =>
	{
		for (var i = 0L; i < count; i++) tx.Put(Tables.Location.Reverse, Keys.Dbref(5), Keys.Dbref(i));
		tx.Put(Tables.Obj, Keys.Dbref(1), Keys.Str("before"));
	});

	/// <summary>A write that commits mid-stream changes neither the rows a later page lists nor the rows it joins to.</summary>
	[Test]
	public async Task LaterPagesSeeNeitherNewRowsNorChangedJoins()
	{
		using var store = Open();
		await Seed(store, 1000);
		var seen = new List<(long Value, string Joined)>();

		await foreach (var row in store.DupsMapAsync(Tables.Location.Reverse, Keys.Dbref(5), (tx, value) =>
			tx.TryGet(Tables.Obj, Keys.Dbref(1), out var joined) ? new Row(Keys.ReadDbref(value), Keys.ReadStr(joined)) : null))
		{
			seen.Add((row.Value, row.Joined));
			if (seen.Count == 1)
			{
				await store.WriteAsync(tx =>
				{
					tx.Put(Tables.Location.Reverse, Keys.Dbref(5), Keys.Dbref(5000));
					tx.Delete(Tables.Location.Reverse, Keys.Dbref(5), Keys.Dbref(999));
					tx.Put(Tables.Obj, Keys.Dbref(1), Keys.Str("after"));
				});
			}
		}

		await Assert.That(seen.Count).IsEqualTo(1000);
		await Assert.That(seen.Select(r => r.Value)).Contains(999L);
		await Assert.That(seen.Select(r => r.Value)).DoesNotContain(5000L);
		await Assert.That(seen.All(r => r.Joined == "before")).IsTrue();
		var fresh = await store.DupsMapValuesAsync(Tables.Location.Reverse, Keys.Dbref(5), (_, v) => (long?)Keys.ReadDbref(v)).ToListAsync();
		await Assert.That(fresh).Contains(5000L);
		await Assert.That(fresh).DoesNotContain(999L);
	}

	/// <summary>A command that writes and then lists sees its own write: the snapshot is taken when the stream begins.</summary>
	[Test]
	public async Task AStreamBegunAfterAWriteSeesIt()
	{
		using var store = Open();
		await Seed(store, 10);
		await store.WriteAsync(tx => tx.Put(Tables.Location.Reverse, Keys.Dbref(5), Keys.Dbref(77)));

		var values = await store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5)).Select(e => Keys.ReadDbref(e.Value)).ToListAsync();

		await Assert.That(values).Contains(77L);
	}

	/// <summary>A stream open while the world is closed and reopened fails on its next page instead of reading the reopened world.</summary>
	[Test]
	public async Task ClosingTheWorldEndsOpenStreams()
	{
		using var store = Open();
		await Seed(store, 1000);
		await using var stream = store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5), pageSize: 10).GetAsyncEnumerator();
		await Assert.That(await stream.MoveNextAsync()).IsTrue();
		await Assert.That(store.OpenStreamSnapshots).IsEqualTo(1);

		await Task.Run(store.WipeDirectory);

		for (var i = 1; i < 10; i++) await stream.MoveNextAsync();
		await Assert.That(async () => await stream.MoveNextAsync()).Throws<ObjectDisposedException>();
	}

	/// <summary>A finished, abandoned or failed stream gives its snapshot back.</summary>
	[Test]
	public async Task StreamsReleaseTheirSnapshot()
	{
		using var store = Open();
		await Seed(store, 100);

		await store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5), pageSize: 10).CountAsync();
		await store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5), pageSize: 10).FirstAsync();
		await Assert.That(async () => await store.DupsMapAsync<Row>(Tables.Location.Reverse, Keys.Dbref(5),
			(_, _) => throw new InvalidOperationException("map failed")).CountAsync()).Throws<InvalidOperationException>();

		await Assert.That(store.OpenStreamSnapshots).IsEqualTo(0);
	}

	/// <summary>A stream inside another stream's loop takes a snapshot of its own and neither waits on the other.</summary>
	[Test]
	public async Task NestedStreamsEachHoldTheirOwnSnapshot()
	{
		using var store = Open();
		await Seed(store, 50);
		var pairs = 0;

		await foreach (var outer in store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5), pageSize: 10))
		{
			await foreach (var inner in store.RangeAsync(Tables.Location.Reverse, Keys.Dbref(5), pageSize: 10))
			{
				await Assert.That(store.OpenStreamSnapshots).IsEqualTo(2);
				pairs++;
			}
		}

		await Assert.That(pairs).IsEqualTo(2500);
		await Assert.That(store.OpenStreamSnapshots).IsEqualTo(0);
	}

	private sealed record Row(long Value, string Joined);
}
