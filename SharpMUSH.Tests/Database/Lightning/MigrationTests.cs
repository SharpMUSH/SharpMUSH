using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Seed;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Migration;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Database.Lightning;

public class MigrationTests
{
	[Test]
	public async Task MigrateRefreshesExistingListenParentTypeRestrictions()
	{
		var path = Path.Combine(Path.GetTempPath(), "listen-parent-seed-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);
		try
		{
			await db.Migrate();
			await db.Store.WriteAsync(tx => tx.Put(Tables.Flag, Keys.Upper("LISTEN_PARENT"), Codec.Serialize(
				new FlagRecord { Name = "LISTEN_PARENT", Symbol = "^", TypeRestrictions = ["PLAYER"], System = true })));
			await db.Migrate();
			var flag = db.Store.Read(tx => tx.TryGet(Tables.Flag, Keys.Upper("LISTEN_PARENT"), out var value)
				? Codec.Deserialize<FlagRecord>(value) : throw new InvalidOperationException("Missing LISTEN_PARENT seed"));
			await Assert.That(flag.TypeRestrictions).IsEquivalentTo(["PLAYER", "THING", "ROOM"]);
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}
	}
	[Test]
	public async Task MigrateKeepsTheKeysOnASeededAttributeEntry()
	{
		var path = Path.Combine(Path.GetTempPath(), "seed-entry-keys-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);
		try
		{
			await db.Migrate();
			var name = AttributeEntrySeed.Entries.First().Name;
			await db.SetAttributeEntryLockAsync(name, AttributeLockKind.Read, "=#7");
			await db.SetAttributeEntryLockAsync(name, AttributeLockKind.Write, "role^clerk");
			await db.Migrate();
			var entry = db.Store.Read(tx => tx.TryGet(Tables.AttrEntry, Keys.Upper(name), out var value)
				? Codec.Deserialize<AttributeEntryRecord>(value) : throw new InvalidOperationException("Missing seeded entry"));
			await Assert.That(entry.ReadLock).IsEqualTo("=#7");
			await Assert.That(entry.WriteLock).IsEqualTo("role^clerk");
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}
	}

	/// <summary>ICTIME comes watched, and a restart does not watch it again once staff have stopped that.</summary>
	[Test]
	public async Task ASeededWatchIsGivenOnce()
	{
		var path = Path.Combine(Path.GetTempPath(), "seed-entry-watch-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);
		try
		{
			await db.Migrate();
			await Assert.That(Watch()).IsEqualTo("WATCH`ICTIME WATCH`ICTIME`*");
			await db.SetAttributeWatchAsync("ICTIME", null);
			await db.Migrate();
			await Assert.That(Watch()).IsNull();
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}

		string? Watch() => db.Store.Read(tx => tx.TryGet(Tables.AttrEntry, Keys.Upper("ICTIME"), out var value)
			? Codec.Deserialize<AttributeEntryRecord>(value).Watch : throw new InvalidOperationException("Missing seeded entry"));
	}

	// relations: null — this fixture bypasses the host's Mediator cache, unlike the production wiring.
	private static LightningDatabase Create(string path) => new(NullLogger<LightningDatabase>.Instance,
		new LightningStoreOptions { Path = path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);

	[Test]
	public async Task MigrateSeedsTheWorldOnceAndIsIdempotent()
	{
		var path = Path.Combine(Path.GetTempPath(), "sharpmush-lmdb-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);

		try
		{
			await db.Migrate();
			await db.Migrate();

			await Assert.That(db.Store.Count(Tables.Obj)).IsEqualTo(10);
			await Assert.That(db.Store.Count(Tables.Flag)).IsEqualTo(66);
			await Assert.That(db.Store.Count(Tables.AttrEntry)).IsEqualTo(228);

			var next = db.Store.Read(tx => tx.TryGet(Tables.Meta, Keys.Str("next_dbref"), out var v) ? Keys.ReadDbref(v) : -1);
			await Assert.That(next).IsEqualTo(10);

			var godName = db.Store.Read(tx => tx.TryGet(Tables.Obj, Keys.Dbref(1), out var v)
				? Codec.Deserialize<ObjectRecord>(v).Name
				: null);
			await Assert.That(godName).IsEqualTo("God");

			var migrations = db.Store.Read(tx => tx.Range(Tables.Meta, Keys.Str("mig:")).Select(e => Codec.Deserialize<MigrationRecord>(e.Value).Id).ToArray());
			await Assert.That(migrations).IsEquivalentTo([LightningDatabase.InitialMigrationId, LightningDatabase.AccountCredentialMigrationId, LightningDatabase.SessionDigestMigrationId, LightningDatabase.OnboardingMigrationId, LightningDatabase.ArrivalOrderMigrationId, LightningDatabase.AttributeCountMigrationId, WikiCategoryCheckpointCodec.MigrationId, LightningDatabase.WikiCountMigrationId, LightningDatabase.WikiTitleMigrationId, LightningDatabase.ReferenceStampMigrationId, LightningDatabase.FreeNumberMigrationId, LightningDatabase.FeedLineMigrationId, LightningDatabase.AccountBucketMigrationId, LightningDatabase.AttributeLockMigrationId, LightningDatabase.WikiMembersMigrationId, LightningDatabase.MailThreadMigrationId, LightningDatabase.FormMigrationId, LightningDatabase.IdSetMigrationId, LightningDatabase.RoleLimitMigrationId, LightningDatabase.TileSetMigrationId, LightningDatabase.ObjidListMigrationId])
				.Because("a new world records exactly the initial seed, account credential, session digest, onboarding, arrival order, attribute count, category value, wiki count, wiki title, reference stamp, free number, feed line, account bucket, attribute lock, wiki private page, mail thread, form, id set, role limit, tile set and object ID list migrations");
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}
	}

	[Test]
	public async Task InitialMigrationSeedsShowcaseObjectImagesOnce()
	{
		var path = Path.Combine(Path.GetTempPath(), "showcase-image-seed-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);

		try
		{
			await db.Migrate();

			foreach (var seed in InitialObjectImageSeed.Objects)
			{
				await AssertAttribute(seed.Dbref, "IMAGE", seed.Image);
				await AssertAttribute(seed.Dbref, "IMAGE`BANNER", seed.Banner);
				await AssertAttribute(seed.Dbref, "IMAGE`ALT", seed.Alt);
				await AssertAttribute(seed.Dbref, "IMAGE`FOCAL", seed.Focal);
			}

			var god = (await db.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
			await db.SetAttributeAsync(new DBRef(0), ["IMAGE"], MString.Plain("/custom/room-zero.webp"), god);
			await db.Migrate();

			await AssertAttribute(0, "IMAGE", "/custom/room-zero.webp");
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}

		async Task AssertAttribute(long dbref, string longName, string expected)
		{
			var attribute = await db.GetAttributeAsync(new DBRef((int)dbref), longName.Split('`')).LastAsync();
			await Assert.That(attribute.Value.ToPlainText()).IsEqualTo(expected);
			var expectedFlags = longName == "IMAGE"
				? new[] { "no_command", "visual", "prefixmatch", "public", "branch" }
				: ["no_command", "visual", "prefixmatch", "public"];
			await Assert.That(attribute.Flags.Select(flag => flag.Name).ToArray())
				.IsEquivalentTo(expectedFlags);
		}
	}

	/// <summary>
	/// A flag an administrator created with <c>@flag/add</c> is not the seed's to redefine. PennMUSH's
	/// own built-in add path refuses the same way: <c>add_flag_generic</c> (<c>src/flags.c:2252</c>)
	/// opens with a "Don't double-add" guard that returns <c>FLAG_EXISTS</c> and leaves the existing
	/// definition alone. The seed keeps overwriting the rows it owns — that is how a corrected
	/// definition such as MYOPIC splitting off MISTRUST reaches an existing world — and <c>System</c>
	/// is exactly the line between the two, since <c>@flag/add</c> never sets it.
	/// </summary>
	[Test]
	public async Task MigrateLeavesAUserCreatedFlagAlone()
	{
		var path = Path.Combine(Path.GetTempPath(), "user-flag-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);

		try
		{
			await db.Migrate();

			// A world where an admin added UNINSPECTED themselves, as the shipped help once described it.
			await db.Store.WriteAsync(tx => tx.Put(Tables.Flag, Keys.Upper("UNINSPECTED"), Codec.Serialize(
				new FlagRecord
				{
					Name = "UNINSPECTED",
					Symbol = "u",
					SetPermissions = ["FLAG^WIZARD"],
					UnsetPermissions = ["FLAG^WIZARD"],
					TypeRestrictions = ["PLAYER", "THING", "ROOM", "EXIT"],
					System = false
				})));

			await db.Migrate();

			var flag = db.Store.Read(tx => tx.TryGet(Tables.Flag, Keys.Upper("UNINSPECTED"), out var value)
				? Codec.Deserialize<FlagRecord>(value) : throw new InvalidOperationException("Missing UNINSPECTED"));

			await Assert.That(flag.System).IsFalse()
				.Because("the seed must not take ownership of a row an administrator created");
			await Assert.That(flag.TypeRestrictions).IsEquivalentTo(["PLAYER", "THING", "ROOM", "EXIT"])
				.Because("narrowing it to ROOM would strand every player already holding the flag");
			await Assert.That(flag.SetPermissions).IsEquivalentTo(["FLAG^WIZARD"]);
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}
	}

	/// <summary>The same line for powers, which <c>@power/add</c> creates the same way.</summary>
	[Test]
	public async Task MigrateLeavesAUserCreatedPowerAlone()
	{
		var path = Path.Combine(Path.GetTempPath(), "user-power-" + Guid.NewGuid().ToString("N"));
		var db = Create(path);

		try
		{
			await db.Migrate();

			await db.Store.WriteAsync(tx => tx.Put(Tables.Power, Keys.Upper("Quotas"), Codec.Serialize(
				new PowerRecord
				{
					Name = "Quotas",
					Alias = "",
					Symbol = "",
					SetPermissions = ["FLAG^WIZARD"],
					UnsetPermissions = ["FLAG^WIZARD"],
					TypeRestrictions = [],
					System = false,
					Disabled = false
				})));

			await db.Migrate();

			var power = db.Store.Read(tx => tx.TryGet(Tables.Power, Keys.Upper("Quotas"), out var value)
				? Codec.Deserialize<PowerRecord>(value) : throw new InvalidOperationException("Missing Quotas"));

			await Assert.That(power.System).IsFalse();
			await Assert.That(power.SetPermissions).IsEquivalentTo(["FLAG^WIZARD"]);
		}
		finally
		{
			await db.DisposeAsync();
			await FixtureDirectoryCleanup.DeleteAsync(path);
		}
	}

}
