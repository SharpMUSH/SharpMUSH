using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>The types Edit map offers for a room (<see cref="MapRoomTypes"/>).</summary>
public class MapRoomTypesTests
{
	private static readonly TileMapSummaryDto Set = new("land/overworld", "Overworld", "land", "/preview",
		[new("street", ["city", "street"]), new("inn", ["inn", "tavern", "pub"]), new("road", ["road", "path"])], []);

	private static readonly IReadOnlyList<MapLegendDto> Legend = [new("ooc", "Out of character", null, null), new("dock", "Dock", "blue", null) { Tile = "road" }];

	private static MapRoomTypes Types(TileMapSummaryDto? set, bool drawsRooms = true) => new(Legend, ["tavern", "ooc", null, "tavern"], set, [], drawsRooms);

	private static readonly string Standard = string.Join(' ', StandardTypes.All.Select(type => type.Name));

	private static string Names(IEnumerable<MapRoomTypeChoice> choices) => string.Join(' ', choices.Select(choice => choice.Type));

	[Test]
	public async Task TheLegendComesFirstThenTheMapsRoomsThenTheStandardTypesThenTheSetsOwn()
	{
		var offered = Types(Set).Matching("");

		await Assert.That(Names(offered)).IsEqualTo($"ooc dock tavern {Standard} road");
		await Assert.That(offered.Take(4).Select(choice => choice.Source)).IsEquivalentTo(
			[MapRoomTypeSource.Legend, MapRoomTypeSource.Legend, MapRoomTypeSource.Map, MapRoomTypeSource.Standard]);
		await Assert.That(offered[^1].Source).IsEqualTo(MapRoomTypeSource.Set);
		await Assert.That(offered[^1].Alike).IsEquivalentTo(["path"]);
		var inn = offered.Single(choice => choice.Type == "inn");
		await Assert.That(inn.Alike).IsEquivalentTo(["bar", "pub", "hotel"]).Because("the map has a tavern already");
		await Assert.That(inn.Group).IsEqualTo(StandardTypeGroup.Town);
	}

	[Test]
	public async Task EachIsShownAsTheMapDrawsIt()
	{
		var pictures = Types(Set).Matching("").ToDictionary(choice => choice.Type, choice => choice.Picture?.Name);

		await Assert.That(pictures["dock"]).IsEqualTo("road").Because("the legend names that ground");
		await Assert.That(pictures["tavern"]).IsEqualTo("inn");
		await Assert.That(pictures["ooc"]).IsNull();
		await Assert.That(pictures["smithy"]).IsEqualTo("street").Because("the set has no smithy, shop or building, and a city is the nearest to those");
	}

	[Test]
	public async Task ATypeTheSetHasNoPictureForSaysWhatARoomIsDrawnAs()
	{
		var types = Types(Set).Matching("").ToDictionary(choice => choice.Type);

		await Assert.That(types["smithy"].DrawnAs).IsEqualTo("city");
		foreach (var own in new[] { "inn", "city", "tavern", "dock", "road" })
			await Assert.That((types[own].DrawnAs, types[own].Plain)).IsEqualTo((null, false)).Because($"{own} has a picture");
		await Assert.That(types["ooc"].Plain).IsTrue();
		await Assert.That(Types(Set).Matching("moonbase")[0].Plain).IsTrue();
		await Assert.That(Types(Set, drawsRooms: false).Matching("").Any(choice => choice.Plain || choice.DrawnAs is not null)).IsFalse()
			.Because("a painted map draws no room by its type");
		await Assert.That(Types(null).Matching("").Any(choice => choice.Plain || choice.DrawnAs is not null)).IsFalse();
	}

	[Test]
	public async Task TheWallOfAnIndoorMapStandsForNoOtherType()
	{
		var manor = new TileMapSummaryDto("land/manor", "Manor", "land", "/preview", [new("floor", ["floor"]), new("garden", ["garden", "grass"]) { AroundRooms = true }], []);
		var types = Types(manor).Matching("").ToDictionary(choice => choice.Type);

		await Assert.That((types["hills"].Picture, types["hills"].Plain)).IsEqualTo((null, true));
		await Assert.That((types["field"].Picture?.Name, types["field"].Plain)).IsEqualTo(("garden", false)).Because("grass is another word for a field");
		await Assert.That(types["kitchen"].DrawnAs).IsEqualTo("inside");
	}

	[Test]
	public async Task WithoutATileSetTheMapsOwnTypesAreOffered() =>
		await Assert.That(Names(Types(null).Matching(null))).IsEqualTo($"ooc dock tavern {Standard}");

	[Test]
	public async Task WhatIsTypedComesFirstSoThatEnterKeepsIt()
	{
		await Assert.That(Names(Types(Set).Matching("pu"))).IsEqualTo("pu pub");
		await Assert.That(Types(Set).Matching("pu")[0].Source).IsEqualTo(MapRoomTypeSource.Typed);
		await Assert.That(Names(Types(Set).Matching("INN"))).IsEqualTo("inn");
		await Assert.That(Names(Types(Set).Matching("character"))).IsEqualTo("character ooc").Because("the legend calls it that");
	}
}
