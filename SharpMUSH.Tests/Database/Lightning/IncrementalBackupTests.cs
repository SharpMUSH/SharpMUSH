using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// Incremental restore points: a chain starts with every page of the world, each later point carries only the pages
/// that changed, and restoring any point rebuilds exactly the world that point recorded, or says why it cannot.
/// </summary>
public class IncrementalBackupTests
{
	private static string TempPath() => Path.Combine(Path.GetTempPath(), "sharpmush-incr-" + Guid.NewGuid().ToString("N"));

	private static void Delete(string path)
	{
		if (!Directory.Exists(path)) return;
		try
		{
			Directory.Delete(path, recursive: true);
		}
		catch (IOException)
		{
			// Best-effort: a lingering lock file can outlive the writer thread's join.
		}
	}

	private static (LightningDatabase Db, LightningWorldBackupService Backups) Fixture(string path, string root, int keep = 2)
	{
		var db = new LightningDatabase(NullLogger<LightningDatabase>.Instance,
			new LightningStoreOptions { Path = path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(),
			relations: null);
		var backups = new LightningWorldBackupService(db, new WorldBackupOptions { Root = root, Keep = keep }, true,
			NullLogger<LightningWorldBackupService>.Instance);
		return (db, backups);
	}

	private static byte[] Random(int length, int seed)
	{
		var bytes = new byte[length];
		new Random(seed).NextBytes(bytes);
		return bytes;
	}

	private static byte[]? Get(LightningStore store, string key)
		=> store.Read(tx => tx.TryGet(Tables.Meta, Keys.Str(key), out var value) ? value.ToArray() : null);

	private static LightningStore Open(string path) => new(new LightningStoreOptions { Path = path, MapSize = 256L << 20 });

	[Test]
	public async Task IncrementsCarryOnlyTheChangedPagesAndEachPointRestoresItsOwnWorld()
	{
		var path = TempPath();
		var root = TempPath();
		var targets = new List<string>();
		var (db, backups) = Fixture(path, root);
		try
		{
			await db.Migrate();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("first"), Keys.Str("1")));
			var full = (await backups.CreateAsync(new BackupProvenance("scheduled"))).Expect<WorldBackup>();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("second"), Keys.Str("2")));
			var increment = (await backups.CreateAsync(new BackupProvenance("scheduled"))).Expect<WorldBackup>();

			var points = WorldBackupChain.Read(full.Path);
			await Assert.That(points.Count).IsEqualTo(2);
			await Assert.That(points[0].Point.IsFull).IsTrue();
			await Assert.That(points[1].Point.Sequence).IsEqualTo(1);
			await Assert.That(points[1].Point.Previous).IsEqualTo(full.Name);
			await Assert.That(points[0].Point.PagesWritten).IsEqualTo(points[0].Point.ImagePages);
			// One small write touches a handful of pages, not the world.
			await Assert.That(points[1].Point.PagesWritten).IsLessThan(points[1].Point.ImagePages / 2);
			await Assert.That(increment.SizeBytes).IsLessThan(full.SizeBytes);
			await Assert.That(increment.Status).Contains("increment 1");

			foreach (var (point, hasSecond) in new[] { (full, false), (increment, true) })
			{
				var target = TempPath();
				targets.Add(target);
				var restored = WorldBackupChain.Restore(root, point.Name, target).Expect<WorldBackupChain.RestoredWorld>();
				await Assert.That(restored.Point.Name).IsEqualTo(point.Name);
				using var copy = Open(target);
				await Assert.That(Get(copy, "first")).IsNotNull();
				await Assert.That(Get(copy, "second") is not null).IsEqualTo(hasSecond);
			}
		}
		finally
		{
			await db.DisposeAsync();
			Delete(path);
			Delete(root);
			targets.ForEach(Delete);
		}
	}

	/// <summary>
	/// The case LMDB's own incremental dump gets wrong: a value large enough to need overflow pages is deleted, and
	/// only part of its freed run is reused, leaving the old value's middle in the file. Comparing whole pages does
	/// not read page headers, so the stale bytes are just bytes, and the rebuilt world matches.
	/// </summary>
	[Test]
	public async Task AFreedLargeValueWhoseSpaceIsPartlyReusedRestoresExactly()
	{
		var path = TempPath();
		var root = TempPath();
		var target = TempPath();
		var (db, backups) = Fixture(path, root);
		try
		{
			await db.Migrate();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("large"), Random(200_000, 1)));
			(await backups.CreateAsync()).Expect<WorldBackup>();

			await db.Store.WriteAsync(tx => tx.Delete(Tables.Meta, Keys.Str("large")));
			for (var i = 0; i < 4; i++)
			{
				var n = i;
				await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str($"small{n}"), Random(10, n)));
			}

			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("medium"), Random(40_000, 9)));
			var point = (await backups.CreateAsync()).Expect<WorldBackup>();

			WorldBackupChain.Restore(root, point.Name, target).Expect<WorldBackupChain.RestoredWorld>();
			using var copy = Open(target);
			await Assert.That(Get(copy, "large")).IsNull();
			await Assert.That(Get(copy, "medium")).IsEquivalentTo(Random(40_000, 9));
			await Assert.That(Get(copy, "small3")).IsEquivalentTo(Random(10, 3));
		}
		finally
		{
			await db.DisposeAsync();
			Delete(path);
			Delete(root);
			Delete(target);
		}
	}

	/// <summary>Once a chain's increments weigh as much as its full copy, the next run starts a new chain.</summary>
	[Test]
	public async Task AChainEndsOnceItsIncrementsOutweighItsFullCopy()
	{
		var path = TempPath();
		var root = TempPath();
		var (db, backups) = Fixture(path, root);
		try
		{
			await db.Migrate();
			var first = (await backups.CreateAsync()).Expect<WorldBackup>();
			var chains = new HashSet<string> { first.Path };
			for (var i = 0; i < 20 && chains.Count == 1; i++)
			{
				var n = i;
				// Rewrites the same keys with new bytes, so the world stays the same size while its pages change.
				await db.Store.WriteAsync(tx =>
				{
					for (var k = 0; k < 40; k++) tx.Put(Tables.Meta, Keys.Str($"churn{k}"), Random(30_000, n * 100 + k));
				});
				chains.Add((await backups.CreateAsync()).Expect<WorldBackup>().Path);
			}

			await Assert.That(chains.Count).IsEqualTo(2);
			var newest = backups.List()[0];
			await Assert.That(newest.Status).Contains("full copy");
			await Assert.That(Path.GetFileName(newest.Path)).IsEqualTo(newest.Name);
		}
		finally
		{
			await db.DisposeAsync();
			Delete(path);
			Delete(root);
		}
	}

	[Test]
	public async Task ARestoreRefusesAnOccupiedTargetAndADamagedIncrement()
	{
		var path = TempPath();
		var root = TempPath();
		var target = TempPath();
		var (db, backups) = Fixture(path, root);
		try
		{
			await db.Migrate();
			(await backups.CreateAsync()).Expect<WorldBackup>();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("later"), Random(5_000, 4)));
			var increment = (await backups.CreateAsync()).Expect<WorldBackup>();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("latest"), Random(5_000, 5)));
			var after = (await backups.CreateAsync()).Expect<WorldBackup>();

			Directory.CreateDirectory(target);
			await File.WriteAllTextAsync(Path.Join(target, WorldBackupChain.WorldFileName), "a world");
			var occupied = WorldBackupChain.Restore(root, null, target).Expect<Error<string>>();
			await Assert.That(occupied.Value).Contains("already holds a world");
			File.Delete(Path.Join(target, WorldBackupChain.WorldFileName));

			var pages = Path.Join(increment.Path, increment.Name + WorldBackupChain.PagesExtension);
			var bytes = await File.ReadAllBytesAsync(pages);
			bytes[^1] ^= 0xFF;
			await File.WriteAllBytesAsync(pages, bytes);

			var damaged = WorldBackupChain.Restore(root, after.Name, target).Expect<Error<string>>();
			await Assert.That(damaged.Value).Contains(increment.Name).And.Contains("damaged");
			await Assert.That(File.Exists(Path.Join(target, WorldBackupChain.WorldFileName))).IsFalse();
			await Assert.That(Directory.EnumerateFiles(target).Any()).IsFalse();

			File.Delete(pages);
			var listed = backups.List();
			await Assert.That(listed.Single(b => b.Name == after.Name).IsRecoverable).IsFalse();
			await Assert.That(listed.Single(b => b.Name == after.Name).Status).Contains(increment.Name);
		}
		finally
		{
			await db.DisposeAsync();
			Delete(path);
			Delete(root);
			Delete(target);
		}
	}

	[Test]
	public async Task RestoringWithoutAPointNameRebuildsTheNewest()
	{
		var path = TempPath();
		var root = TempPath();
		var target = TempPath();
		var (db, backups) = Fixture(path, root);
		try
		{
			await db.Migrate();
			(await backups.CreateAsync()).Expect<WorldBackup>();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Meta, Keys.Str("newest"), Keys.Str("yes")));
			var newest = (await backups.CreateAsync()).Expect<WorldBackup>();

			var restored = WorldBackupChain.Restore(root, null, target).Expect<WorldBackupChain.RestoredWorld>();

			await Assert.That(restored.Point.Name).IsEqualTo(newest.Name);
			await Assert.That(restored.Applied).IsEqualTo(2);
			using var copy = Open(target);
			await Assert.That(Get(copy, "newest")).IsNotNull();
			var missing = WorldBackupChain.Restore(root, "20000101-000000-000", TempPath()).Expect<Error<string>>();
			await Assert.That(missing.Value).Contains("no restore point named");
		}
		finally
		{
			await db.DisposeAsync();
			Delete(path);
			Delete(root);
			Delete(target);
		}
	}
}
