using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>The heights, pictures, grounds and decoration painted on places: the values each kind takes, and how a plan of them is written.</summary>
public class MapDetailTests
{
	[Test]
	[Arguments(MapDetail.Height, " +3 ", "3")]
	[Arguments(MapDetail.Height, "-1000", "-1000")]
	[Arguments(MapDetail.Height, "None", "none")]
	[Arguments(MapDetail.Tile, "Tiles-Scifi/frontier/wreck:2 on beach*2.0", "tiles-scifi/frontier/wreck:2 on beach*2")]
	[Arguments(MapDetail.Tile, "own/balloon*1", "own/balloon")]
	[Arguments(MapDetail.Tile, "none", "none")]
	[Arguments(MapDetail.Ground, "Water", "water")]
	[Arguments(MapDetail.Decor, "none", "none")]
	[Arguments(MapDetail.Decor, "ALL", "all")]
	public async Task AValueIsStoredInOneForm(string kind, string given, string stored) =>
		await Assert.That(MapDetail.Read(kind, given).Expect<string>()).IsEqualTo(stored);

	[Test]
	[Arguments(MapDetail.Height, "1001")]
	[Arguments(MapDetail.Height, "2.5")]
	[Arguments(MapDetail.Height, "")]
	[Arguments(MapDetail.Tile, "grass")]
	[Arguments(MapDetail.Tile, "own/balloon*9")]
	[Arguments(MapDetail.Tile, "own/balloon on a|b")]
	[Arguments(MapDetail.Ground, "deep water")]
	[Arguments(MapDetail.Decor, "some")]
	public async Task WhatAKindDoesNotTakeIsRefused(string kind, string given) =>
		await Assert.That(MapDetail.Read(kind, given).Expect<Error<string>>().Value).IsNotEmpty();

	[Test]
	public async Task APlanOfDetailsReadsBackTheSame()
	{
		var details = new MapDetails(2, new Dictionary<string, IReadOnlyDictionary<(int X, int Y), string?>>
		{
			[MapDetail.Tile] = new Dictionary<(int X, int Y), string?> { [(12, 4)] = "tiles-scifi/frontier/wreck on beach*2", [(-3, 9)] = null, [(0, -1)] = "own/balloon*0.75" },
			[MapDetail.Height] = new Dictionary<(int X, int Y), string?> { [(6, 2)] = "3", [(7, 2)] = "-12", [(6, 3)] = null },
			[MapDetail.Decor] = new Dictionary<(int X, int Y), string?> { [(1, 1)] = "none" },
			[MapDetail.Ground] = new Dictionary<(int X, int Y), string?>(),
		});

		var read = MapDetails.Read(details.Write(), 2);

		await Assert.That(read.Kinds.Keys).IsEquivalentTo([MapDetail.Tile, MapDetail.Height, MapDetail.Decor]);
		foreach (var (kind, places) in read.Kinds) await Assert.That(places).IsEquivalentTo(details.Kinds[kind]);
	}

	[Test]
	public async Task WhatCannotBeReadIsLeftOut()
	{
		await Assert.That(MapDetails.Read("weather@0,0=r:rain|r;height@0,0=h:tall|h;decor@1,1=n:none|n;tile", 0).Write()).IsEqualTo("decor@1,1=n:none|n");
		await Assert.That(MapDetails.Read(null, 0).IsEmpty).IsTrue();
		await Assert.That(MapDetails.Read("height@0,0=h:5|h;height@1,1=h:7|h", 0).Write()).IsEqualTo("height@0,0=a:5|a").Because("a kind is read once");
	}

	[Test]
	public async Task DetailsChangeOnlyTheirOwnPlacesAndKinds()
	{
		var cells = new MapCellsDto(0, 0, 0, 1, 0, [new(0, 0, "grass") { Height = 2, Tile = "own/balloon", TileSize = 2 }, new(1, 0, "grass") { Height = 2 }], [], false);

		var shown = MapDetails.Read("height@0,0=h:5|h;decor@0,0=n:none|n;tile@0,0=|-", 0).Over(cells).Cells;

		await Assert.That((shown[0].Height, shown[0].Bare, shown[0].Tile, shown[0].TileSize)).IsEqualTo((5, true, null, null));
		await Assert.That(shown[1]).IsEqualTo(cells.Cells[1]);
		await Assert.That(MapDetails.Read("height@0,0=h:5|h", 1).Over(cells)).IsSameReferenceAs(cells).Because("they are on another level");
	}
}
