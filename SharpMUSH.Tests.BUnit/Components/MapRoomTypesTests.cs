using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>The types Edit map offers for a room (<see cref="MapRoomTypes"/>).</summary>
public class MapRoomTypesTests
{
	private static readonly TileMapSummaryDto Set = new("land/overworld", "Overworld", "land", "/preview",
		[new("street", ["city", "street"]), new("inn", ["inn", "tavern", "pub"]), new("road", ["road"])], []);

	private static readonly IReadOnlyList<MapLegendDto> Legend = [new("ooc", "Out of character", null, null), new("dock", "Dock", "blue", null) { Tile = "road" }];

	private static MapRoomTypes Types(TileMapSummaryDto? set) => new(Legend, ["tavern", "ooc", null, "tavern"], set, []);

	private static string Names(IEnumerable<MapRoomTypeChoice> choices) => string.Join(' ', choices.Select(choice => choice.Type));

	[Test]
	public async Task TheLegendComesFirstThenTheMapsRoomsThenOneTypeForEachGround()
	{
		var offered = Types(Set).Matching("");

		await Assert.That(Names(offered)).IsEqualTo("ooc dock tavern city inn road");
		await Assert.That(offered.Select(choice => choice.Source)).IsEquivalentTo(
			[MapRoomTypeSource.Legend, MapRoomTypeSource.Legend, MapRoomTypeSource.Map, MapRoomTypeSource.Set, MapRoomTypeSource.Set, MapRoomTypeSource.Set]);
		await Assert.That(offered.Single(choice => choice.Type == "inn").Alike).IsEquivalentTo(["pub"]).Because("the map has a tavern already");
	}

	[Test]
	public async Task EachIsShownAsTheMapDrawsIt()
	{
		var pictures = Types(Set).Matching("").ToDictionary(choice => choice.Type, choice => choice.Picture?.Name);

		await Assert.That(pictures["dock"]).IsEqualTo("road").Because("the legend names that ground");
		await Assert.That(pictures["tavern"]).IsEqualTo("inn");
		await Assert.That(pictures["ooc"]).IsNull();
	}

	[Test]
	public async Task WithoutATileSetTheMapsOwnTypesAreOffered() =>
		await Assert.That(Names(Types(null).Matching(null))).IsEqualTo("ooc dock tavern");

	[Test]
	public async Task WhatIsTypedComesFirstSoThatEnterKeepsIt()
	{
		await Assert.That(Names(Types(Set).Matching("pu"))).IsEqualTo("pu pub");
		await Assert.That(Types(Set).Matching("pu")[0].Source).IsEqualTo(MapRoomTypeSource.Typed);
		await Assert.That(Names(Types(Set).Matching("INN"))).IsEqualTo("inn");
		await Assert.That(Names(Types(Set).Matching("character"))).IsEqualTo("character ooc").Because("the legend calls it that");
	}
}
