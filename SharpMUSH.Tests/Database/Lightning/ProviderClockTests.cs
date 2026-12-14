using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Migration;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// The times the provider stamps (a new object's creation time, a migration's mark) come from the clock it was
/// given, not the machine's, and a staging world built from it keeps that clock.
/// </summary>
public class ProviderClockTests
{
	private static readonly DateTimeOffset Then = new(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

	private string _path = null!;
	private LightningDatabase _db = null!;

	private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	[Before(Test)]
	public async Task Setup()
	{
		_path = Path.Join(Path.GetTempPath(), "provider-clock-" + Guid.NewGuid().ToString("N"));
		_db = new LightningDatabase(NullLogger<LightningDatabase>.Instance,
			new LightningStoreOptions { Path = _path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null,
			clock: new FrozenClock(Then));
		await _db.Migrate();
	}

	[After(Test)]
	public async Task Cleanup()
	{
		await _db.DisposeAsync();
		await FixtureDirectoryCleanup.DeleteAsync(_path);
	}

	[Test]
	public async Task ANewObjectIsCreatedAtTheClocksTime()
	{
		var god = (await _db.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();

		var room = await _db.CreateRoomAsync("Room", god);

		await Assert.That(room.CreationMilliseconds).IsEqualTo(Then.ToUnixTimeMilliseconds());
	}

	[Test]
	public async Task EveryMigrationMarkCarriesTheClocksTime()
	{
		var stamps = _db.Store.Read(tx => LightningDatabase.CoreMigrations
			.Select(m => tx.GetRecord<MigrationRecord>(Tables.Meta, MigrationMarks.Key(m.Id))?.AppliedUnixMs)
			.ToArray());

		await Assert.That(stamps).All().Satisfy(s => s.IsEqualTo(Then.ToUnixTimeMilliseconds()));
	}

	[Test]
	public async Task AStagingWorldUsesTheLiveWorldsClock()
	{
		var staging = await _db.CreateStagingAsync();
		try
		{
			var god = (await staging.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();

			var room = await staging.CreateRoomAsync("Room", god);

			await Assert.That(room.CreationMilliseconds).IsEqualTo(Then.ToUnixTimeMilliseconds());
		}
		finally
		{
			await staging.AbortAsync();
			await staging.DisposeAsync();
		}
	}
}
