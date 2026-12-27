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

	private static MapRoomTypes Types(TileMapSummaryDto? set, bool landmarks = false, bool drawsRooms = true) => new(Legend, ["tavern", "ooc", null, "tavern"], set, [], landmarks, drawsRooms);

	private static readonly string Standard = string.Join(' ', StandardTypes.All.Where(type => !type.Landmark).Select(type => type.Name));

	private static readonly string Landmarks = string.Join(' ', StandardTypes.All.Where(type => type.Landmark).Select(type => type.Name));

	private static string Names(IEnumerable<MapRoomTypeChoice> choices) => string.Join(' ', choices.Select(choice => choice.Type));

	[Test]
	public async Task TheLegendComesFirstThenTheMapsRoomsThenTheStandardTypesThenTheSetsOwn()
	{
		var offered = Types(Set).Matching("");

		await Assert.That(Names(offered)).IsEqualTo($"ooc {Standard} road");
		await Assert.That(offered.Take(2).Select(choice => choice.Source)).IsEquivalentTo(
			[MapRoomTypeSource.Legend, MapRoomTypeSource.Standard]);
		await Assert.That(offered[^1].Source).IsEqualTo(MapRoomTypeSource.Set);
		await Assert.That(offered[^1].Alike).IsEquivalentTo(["path"]);
		var city = offered.Single(choice => choice.Type == "city");
		await Assert.That(city.Alike).IsEquivalentTo(["street", "square", "plaza", "paving"]);
		await Assert.That(city.Group).IsEqualTo(StandardTypeGroup.Town);
	}

	[Test]
	public async Task ARoomIndoorsHasThePictureOfTheSetInsideTheBuildings()
	{
		var rooms = new TileMapSummaryDto("land/rooms", "Rooms", "land", "/preview", [new("floor", ["inside"]), new("stove", ["kitchen"]) { Category = "rooms" }], []);
		MapRoomTypeChoice First(string type, bool landmark, TileMapSummaryDto? inside) => new MapRoomTypes(Legend, [], Set, [], landmark, drawsRooms: true, inside).Matching(type)[0];

		await Assert.That((First("inside", false, rooms).Picture?.Name, First("inside", false, rooms).DrawnAs)).IsEqualTo(("floor", null));
		await Assert.That(First("kitchen", true, rooms).Picture?.Name).IsEqualTo("stove");
		await Assert.That(First("city", false, rooms).Picture?.Name).IsEqualTo("street");
		var described = new MapRoomTypes([new("inside", "Indoors", null, null)], [], Set, [], false, drawsRooms: true, rooms).Matching("inside")[0];
		await Assert.That(described.Picture?.Name).IsEqualTo("floor").Because("the legend only names the type");
		await Assert.That(First("inside", false, null).DrawnAs).IsEqualTo("city").Because("the street set draws the room itself");
	}

	[Test]
	public async Task LandmarksAreOfferedApartFromTerrains()
	{
		var withOwn = Set with { Grounds = [.. Set.Grounds, new("statue", ["statue", "idol"]) { Category = "monuments" }] };
		var offered = Types(withOwn, landmarks: true).Matching("");

		await Assert.That(Names(offered)).IsEqualTo($"ooc dock tavern {Landmarks} statue").Because("ooc may be either");
		await Assert.That(offered.Single(choice => choice.Type == "inn").Alike).IsEquivalentTo(["bar", "pub", "hotel"]).Because("the map has a tavern already");
		await Assert.That(Names(Types(withOwn).Matching(""))).DoesNotContain("statue").And.DoesNotContain("tavern");
		await Assert.That(Names(Types(withOwn, landmarks: true).Matching("forest"))).IsEqualTo("forest").Because("any word may be typed");
	}

	[Test]
	public async Task ALandmarkThatIsOnlyGroundInTheSetHasNoPicture()
	{
		var harbours = Set with { Grounds = [.. Set.Grounds.Where(ground => !ground.Types.Contains("harbour")), new("sea", ["water", "harbour"]) { Category = "water" }] };

		var harbour = Types(harbours, landmarks: true).Matching("harbour")[0];

		await Assert.That((harbour.Plain, harbour.Picture)).IsEqualTo((true, null)).Because("the room shows its terrain, not the sea");
	}

	[Test]
	public async Task EachIsShownAsTheMapDrawsIt()
	{
		var pictures = Types(Set, landmarks: true).Matching("").ToDictionary(choice => choice.Type, choice => choice.Picture?.Name);

		await Assert.That(pictures["dock"]).IsEqualTo("road").Because("the legend names that ground");
		await Assert.That(pictures["tavern"]).IsEqualTo("inn");
		await Assert.That(pictures["ooc"]).IsNull();
		await Assert.That(pictures["smithy"]).IsNull().Because("the set has no smithy, shop or building, and a city is no landmark");
		await Assert.That(Types(Set).Matching("town")[0].Picture?.Name).IsEqualTo("street");
	}

	[Test]
	public async Task ATypeTheSetHasNoPictureForSaysWhatARoomIsDrawnAs()
	{
		var types = Types(Set).Matching("").ToDictionary(choice => choice.Type);

		await Assert.That(types["town"].DrawnAs).IsEqualTo("city");
		await Assert.That((types["city"].DrawnAs, types["city"].Plain, types["road"].DrawnAs, types["road"].Plain)).IsEqualTo((null, false, null, false)).Because("both have a picture");
		var landmarks = Types(Set, landmarks: true).Matching("").ToDictionary(choice => choice.Type);
		await Assert.That((landmarks["inn"].Plain, landmarks["tavern"].Plain, landmarks["smithy"].Plain)).IsEqualTo((false, false, true));
		var village = Set with { Grounds = [new("village", ["village"]) { Category = "homes" }] };
		await Assert.That(Types(village, landmarks: true).Matching("smithy")[0].DrawnAs).IsEqualTo("town").Because("a house stands for it");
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
		await Assert.That(types["corridor"].DrawnAs).IsEqualTo("inside");
	}

	[Test]
	public async Task WithoutATileSetTheMapsOwnTypesAreOffered() =>
		await Assert.That(Names(Types(null).Matching(null))).IsEqualTo($"ooc {Standard}");

	[Test]
	public async Task WhatIsTypedComesFirstSoThatEnterKeepsIt()
	{
		await Assert.That(Names(Types(Set, landmarks: true).Matching("pu"))).IsEqualTo("pu pub");
		await Assert.That(Types(Set).Matching("pu")[0].Source).IsEqualTo(MapRoomTypeSource.Typed);
		await Assert.That(Names(Types(Set, landmarks: true).Matching("INN"))).IsEqualTo("inn");
		await Assert.That(Names(Types(Set).Matching("character"))).IsEqualTo("character ooc").Because("the legend calls it that");
	}
}
