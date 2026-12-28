using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop;
using SharpMUSH.Plugins.Tabletop.Game;
using TUnit.Assertions.Enums;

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

	private static readonly TabletopStage Crypt = new("3", "1", "The Old Crypt", "#10:1000", 0, "#5:1000")
	{
		Sight = false,
		Range = 0,
		Called = ["#6:1000"],
		Tokens = [new("1", "Ghoul", 0, 0) { Hidden = true, Speed = 0, Range = 0, Order = 0, Bars = [new("HP", 0, 7)], Conditions = [new("prone")] }],
		Doors = [new(0, 0, 1, 0, TabletopDoorState.Closed)],
	};

	private static readonly TabletopGame Thursday = new("3", "Thursday")
	{
		Seats = [new("#5:1000", TabletopPart.Storyteller), new("#6:1000", TabletopPart.Player)],
		Places = ImmutableDictionary<string, string>.Empty.Add("#6:1000", "1"),
		Staged = 2,
		Numbered = 1,
		Stages = [Crypt, Crypt with { Id = "2", Name = "The Lower Crypt", Tokens = [] }],
	};

	[Test]
	public async Task ATabletopIsReadBackWithItsPeopleItsStagesAndWhoIsWhere()
	{
		await new TabletopStore(_db).PutAsync(Thursday);

		var game = new TabletopStore(_db).Get("3")!;
		await Assert.That(game.Seats).IsEquivalentTo(Thursday.Seats);
		await Assert.That(game.Places["#6:1000"]).IsEqualTo("1");
		await Assert.That(game.Stages.Select(stage => stage.Address)).IsEquivalentTo(["3/1", "3/2"], CollectionOrdering.Matching);
		await Assert.That((game.Staged, game.Numbered)).IsEqualTo((2, 1));
		var read = game.Stages[0];
		await Assert.That(read.Sight).IsFalse();
		await Assert.That(read.Range).IsEqualTo(0);
		await Assert.That(read.Called).Contains("#6:1000");
		await Assert.That(read.Doors).IsEquivalentTo(Crypt.Doors);
		var token = read.Tokens.Single();
		await Assert.That((token.Hidden, token.Speed, token.Range, token.Order)).IsEqualTo((true, 0d, 0, 0d));
		await Assert.That(token.Bars.Single()).IsEqualTo(Crypt.Tokens[0].Bars[0]);
		await Assert.That(token.Conditions.Single()).IsEqualTo(Crypt.Tokens[0].Conditions[0]);
	}

	[Test]
	public async Task AStageThatWasRemovedAndATabletopThatEndedStayGone()
	{
		var store = new TabletopStore(_db);
		await store.PutAsync(Thursday);
		await store.PlayAsync("#6:1000", "3");
		await store.PutAsync(Thursday with { Stages = [Crypt] });
		var read = new TabletopStore(_db);
		await Assert.That(read.Get("3")!.Stages.Select(stage => stage.Id)).IsEquivalentTo(["1"]);
		await Assert.That(read.Playing("#6:1000")).IsEqualTo("3");

		await store.RemoveAsync("3");
		read = new TabletopStore(_db);
		await Assert.That(read.Get("3")).IsNull();
		await Assert.That(read.Playing("#6:1000")).IsNull();
		await Assert.That(read.NewId()).IsNotEqualTo("3").Because("an address that somebody wrote down never names another tabletop");
	}
}
