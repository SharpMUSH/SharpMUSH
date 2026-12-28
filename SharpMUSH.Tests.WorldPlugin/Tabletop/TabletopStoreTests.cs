using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Tests.WorldPlugin.Tabletop;

/// <summary>The tabletops in a real LMDB world, read again as a server does when it starts.</summary>
public class TabletopStoreTests
{
	private string _path = null!;
	private LightningDatabase _db = null!;

	[Before(Test)]
	public async Task Open()
	{
		_path = Path.Join(Path.GetTempPath(), "sharpmush-tabletops-" + Guid.NewGuid().ToString("N"));
		_db = new LightningDatabase(NullLogger<LightningDatabase>.Instance,
			new LightningStoreOptions { Path = _path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);
		await _db.Migrate();
	}

	[After(Test)]
	public async Task Close()
	{
		await _db.DisposeAsync();
		try
		{
			if (Directory.Exists(_path)) Directory.Delete(_path, recursive: true);
		}
		catch (IOException)
		{
			// Best-effort: a lingering mdb.lck can outlive the writer join.
		}
	}

	[Test]
	public async Task ATabletopIsReadBackWithSightOffAndARangeOfNothing()
	{
		var game = new TabletopGame("3", "#10:1000", 0, "The Old Crypt", "#5:1000")
		{
			Sight = false,
			Range = 0,
			Numbered = 1,
			Tokens = [new("1", "Ghoul", 0, 0) { Hidden = true, Speed = 0, Range = 0, Order = 0, Bars = [new("HP", 0, 7)], Conditions = [new("prone")] }],
			Doors = [new(0, 0, 1, 0, TabletopDoorState.Closed)],
		};
		await new TabletopStore(_db).PutAsync(game);

		var read = new TabletopStore(_db).Get("3")!;
		await Assert.That(read.Sight).IsFalse();
		await Assert.That(read.Range).IsEqualTo(0);
		await Assert.That(read.Doors).IsEquivalentTo(game.Doors);
		var token = read.Tokens.Single();
		await Assert.That((token.Hidden, token.Speed, token.Range, token.Order)).IsEqualTo((true, 0d, 0, 0d));
		await Assert.That(token.Bars.Single()).IsEqualTo(game.Tokens[0].Bars[0]);
		await Assert.That(token.Conditions.Single()).IsEqualTo(game.Tokens[0].Conditions[0]);
	}
}
