using System.Globalization;
using NSubstitute;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Plugins.Map3D;
using MapDrawing = SharpMUSH.Plugins.Map3D.MapDrawing;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>What the World map's 3D view reads of a map and hands to its script.</summary>
public class MapDrawingTests
{
	private static readonly MapDto Wilds = new(new("#59", "Wilds", MapKinds.Coordinates, null), null,
		[new("#85", "Camp", [0, 0, 0], null)], [], "#85", Truncated: false)
	{
		Space = new(MapSpaces.Hex, -20, -20, 20, 20, [0, 1]),
		Legend = [new("forest", "Forest", "green", "forest"), new("water", "Deep water", "blue", "~")],
	};

	private static IMapViewHost Host()
	{
		var host = Substitute.For<IMapViewHost>();
		host.ToneToken(Arg.Any<string?>()).Returns(call => call.Arg<string?>() is { } tone ? $"--hue-{tone}" : null);
		host.IconSvg(Arg.Any<string?>()).Returns(call => call.Arg<string?>() == "forest" ? "<path/>" : null);
		return host;
	}

	private static MapViewState State(MapDto map, int level = 0, int levels = 2, MapViewPlace? place = null) =>
		new(map, [.. map.Rooms.Select(room => new MapViewRoom(room, 0, -96, 96, 96, 0, false, true))],
			[.. Enumerable.Range(0, levels).Select(at => new MapViewLevel(at, $"Level {at}"))], level, null, place, []);

	[Test]
	public async Task ASmallMapIsReadWhole() =>
		await Assert.That(MapDrawing.Window(Wilds.Space!, 2, 0, 0)).IsEqualTo((-20, -20, 20, 20, false));

	[Test]
	[Arguments(1, 0, 0)]
	[Arguments(8, 900, -900)]
	[Arguments(64, -1000, 1000)]
	[Arguments(500, 1000, 1000)]
	public async Task ALargeMapIsReadAroundAPlaceWithinItsStoredPlacesAndTheLimit(int levels, int x, int y)
	{
		var (left, bottom, right, top, clipped) = MapDrawing.Window(new(MapSpaces.Square, -1000, -1000, 1000, 1000, []), levels, x, y);

		await Assert.That(clipped).IsTrue();
		await Assert.That(left >= -1000 && right <= 1000 && bottom >= -1000 && top <= 1000).IsTrue();
		await Assert.That(left <= x && x <= right && bottom <= y && y <= top).IsTrue();
		var side = right - left + 1;
		await Assert.That(side).IsEqualTo(top - bottom + 1);
		await Assert.That(side * side <= MapCellsDto.MaxCells).IsTrue();
		await Assert.That(side == 16 || side * side * levels <= MapDrawing.MostPlaces).IsTrue();
	}

	[Test]
	public async Task AWindowNearTheEdgeOfTheNumbersDoesNotOverflow()
	{
		var (left, _, right, _, _) = MapDrawing.Window(new(MapSpaces.Square, int.MinValue, 0, int.MaxValue, 0, []), 4, int.MaxValue, 0);

		await Assert.That(right).IsEqualTo(int.MaxValue);
		await Assert.That(left).IsGreaterThan(0);
	}

	[Test]
	[Arguments(0, 0)]
	[Arguments(50, 18)]
	[Arguments(99, 36)]
	public async Task OfAVeryTallMapTheLevelsAroundTheOneOnShowAreDrawn(int level, int first)
	{
		var levels = MapDrawing.Levels(State(Wilds, level, levels: 100));

		await Assert.That(levels.Count).IsEqualTo(MapDrawing.MostLevels);
		await Assert.That(levels[0].Level).IsEqualTo(first);
	}

	[Test]
	public async Task ThePlacesACharacterHasNotSeenAreCovered()
	{
		var cells = new MapCellsDto(0, 0, 0, 3, 1, [new(0, 0, "forest")], [], false) { Explored = new([new(1, 2, 3), new(0, 1, 1)], [new(0, 0, 0)]) };

		await Assert.That(MapDrawing.Places(Wilds, cells, Host()).Unexplored).IsEquivalentTo([2, 1, 3, 1, 1, 0]);
		await Assert.That(MapDrawing.Places(Wilds, cells with { Explored = null }, Host()).Unexplored).IsEmpty();
	}

	[Test]
	public async Task TheDrawingOpensOnTheChosenPlaceElseTheReadersRoomElseTheMiddle()
	{
		await Assert.That(MapDrawing.Middle(State(Wilds, place: new(7, 8, 1)), Wilds.Space!)).IsEqualTo((7, 8));
		await Assert.That(MapDrawing.Middle(State(Wilds), Wilds.Space!)).IsEqualTo((0, 0));
		var elsewhere = Wilds with { Here = null, Space = new(MapSpaces.Square, 10, 20, 30, 40, [0]) };
		await Assert.That(MapDrawing.Middle(State(elsewhere), elsewhere.Space!)).IsEqualTo((20, 30));
	}

	[Test]
	[Arguments("/assets/camp.jpg", null, "/assets/camp.jpg")]
	[Arguments("https://pictures.example/camp.jpg", "meadow", "https://pictures.example/camp.jpg")]
	[Arguments("/assets/camp.jpg", "forest", null)]
	[Arguments("//elsewhere.example/camp.jpg", null, null)]
	[Arguments("javascript:alert(1)", null, null)]
	public async Task ARoomTakesItsColourFromItsPictureOnlyWhereTheMapGivesItNone(string picture, string? environment, string? drawn)
	{
		var state = State(Wilds with { Rooms = [Wilds.Rooms[0] with { Picture = picture, Environment = environment }] });

		var room = MapDrawing.Of(state, Host(), state.Levels, clipped: false).Rooms.Single();

		await Assert.That(room.Picture).IsEqualTo(drawn);
		await Assert.That(room.Token).IsEqualTo(environment == "forest" ? "--hue-green" : null);
	}

	[Test]
	[Arguments("forest", null, "--hue-green")]
	[Arguments("meadow", "forest", "--hue-green")]
	[Arguments("forest", "inn", "--hue-green")]
	[Arguments("meadow", "inn", null)]
	public async Task ARoomHasTheColourOfItsLandmarkElseOfItsTerrain(string environment, string? landmark, string? token)
	{
		var state = State(Wilds with { Rooms = [Wilds.Rooms[0] with { Environment = environment, Landmark = landmark }] });

		await Assert.That(MapDrawing.Of(state, Host(), state.Levels, clipped: false).Rooms.Single().Token).IsEqualTo(token);
	}

	[Test]
	public async Task AnExitThatStraysGoesOverTheRoomsUnlessAnotherBetweenTheTwoIsStraight()
	{
		var map = Wilds with
		{
			Exits =
			[
				new("#1", "North", [], "#85", "#86", null), new("#2", "West", [], "#86", "#85", null),
				new("#3", "Slide", [], "#87", "#85", null), new("#4", "East", [], "#86", "#87", null),
			],
		};
		var state = State(map) with { Strays = new HashSet<string> { "#2", "#3" } };

		var exits = MapDrawing.Of(state, Host(), state.Levels, clipped: false).Exits;

		await Assert.That(exits.Where(exit => exit.Over).Select(exit => (exit.A, exit.B))).IsEquivalentTo([("#87", "#85")]);
	}

	[Test]
	public async Task ARoadBothWaysIsOneLineAndAOneWayExitKeepsItsDirection()
	{
		var map = Wilds with
		{
			Exits =
			[
				new("#1", "North", [], "#85", "#86", null), new("#2", "South", [], "#86", "#85", null),
				new("#3", "Slide", [], "#87", "#85", null), new("#4", "Circle", [], "#85", "#85", null),
			],
		};

		var drawing = MapDrawing.Of(State(map), Host(), State(map).Levels, clipped: false);

		await Assert.That(drawing.Exits).IsEquivalentTo([new DrawnExit("#85", "#86", true), new DrawnExit("#87", "#85", false)]);
		await Assert.That(drawing.Kind).IsEqualTo(MapSpaces.Hex);
	}

	[Test]
	[Arguments("/api/wiki-assets/7/isle.webp", true)]
	[Arguments("https://example.com/isle.png", true)]
	[Arguments("http://example.com/isle.png", false)]
	[Arguments("//example.com/isle.png", false)]
	[Arguments("javascript:alert(1)", false)]
	public async Task OnlyASitePathOrAnHttpsPictureIsShown(string url, bool shown)
	{
		var isle = new MapDto(new("#53", "Isle", MapKinds.Graph, null), [900, 640], [], [], null, Truncated: false) { Backdrop = url };

		var picture = MapDrawing.Of(State(isle), Host(), State(isle).Levels, clipped: false).Picture!;

		await Assert.That(picture.Url).IsEqualTo(shown ? url : null);
		await Assert.That((picture.W, picture.H)).IsEqualTo((900, 640));
	}

	[Test]
	public async Task PlacesThatLookAlikeShareALookAndARoomsPlaceLeavesTheNameToTheRoom()
	{
		var cells = new MapCellsDto(1, -20, -20, 20, 20,
			[
				new(0, 0, "forest") { Room = "#85", Name = "Camp" }, new(1, 0, "forest"),
				new(2, 0, "water") { Closed = true, Name = "Ford", People = 2 }, new(3, 0, "forest") { Room = "#99", Name = "Hidden hut" },
			],
			[new(0, 0, "n", MapWallKinds.Wall, null)], false);

		var places = MapDrawing.Places(Wilds, cells, Host());

		await Assert.That(places.Palette).IsEquivalentTo([new DrawnKind("forest", "Forest", "--hue-green", "<path/>", null), new DrawnKind("water", "Deep water", "--hue-blue", null, "~")]);
		await Assert.That(places.Cells).IsEquivalentTo([0, 0, 0, (int)PlaceFlags.Room, 1, 0, 0, 0, 2, 0, 1, (int)PlaceFlags.Closed, 3, 0, 0, 0]);
		await Assert.That(places.Names).IsEquivalentTo([new DrawnName(2, 0, "Ford · 2"), new DrawnName(3, 0, "Hidden hut")])
			.Because("a room the reader may not see is not drawn, so its place keeps the name it was given");
		await Assert.That(places.Walls).IsEquivalentTo([new DrawnWall(0, 0, "n", MapWallKinds.Wall)]);
	}

	[Test]
	public async Task APlaceIsAsHighAsItSaysElseAsItsTypeOnTheMapItself()
	{
		var map = Wilds with { Legend = [new("hill", "Hill", null, null) { Height = 2 }, new("peak", "Peak", null, null) { Height = 5, Inherited = true }] };
		var cells = new MapCellsDto(0, 0, 0, 3, 0, [new(0, 0, "hill"), new(1, 0, "hill") { Height = 4 }, new(2, 0, "peak"), new(3, 0, "hill") { Height = 0 }], [], false);

		var places = MapDrawing.Places(map, cells, Host());

		await Assert.That(places.Palette.Select(kind => kind.Height)).IsEquivalentTo([2, 4, 0, 0]);
	}

	[Test]
	[Arguments(128, 64, 44, true, 1, 64)]
	[Arguments(32, 64, 44, true, 1, 32)]
	[Arguments(128, 244, 244, true, 1, 16)]
	[Arguments(128, 20, 20, true, 1, 128)]
	[Arguments(128, 64, 44, false, 3, 32)]
	[Arguments(16, 1000, 1000, false, 60, 16)]
	public async Task TilePicturesAreAskedForInNoMoreThanTheGraphicsMemoryHolds(int wanted, int width, int height, bool chosen, int levels, int asked)
		=> await Assert.That(MapDrawing.Detail(wanted, width, height, chosen, levels)).IsEqualTo(asked);

	[Test]
	public async Task ALevelsPicturesComeInThePaletteTheMapAsksFor()
	{
		var pictures = new MapPicturesDto("land/painted", 0, MapPicturesDto.PictureSide, 4, [new("day", "", "000000", null), new("night", "Night", "000000", null)], "night",
			["forest"], [new(0, -1, "/api/map-pictures/abc.webp")])
		{ Size = 32, Smooth = true, Effects = new([32, 0, 0, -32], [new([new("tint", new Dictionary<string, MapSetting>())])]), Edge = [-16, -16, 48, 16], EdgeHeight = 3, Cliffs = new("/api/map-pictures/cliffs.webp", [], new Dictionary<string, int> { ["forest"] = 0 }) };

		var drawn = MapDrawing.Pictures(new MapViewPictures(pictures, 48, -48, 3, 3));

		await Assert.That((drawn.X, drawn.Y, drawn.Across, drawn.Down, drawn.Side, drawn.Smooth)).IsEqualTo((48, -48, 3, 3, MapPicturesDto.PictureSide, true));
		await Assert.That(drawn.Palette.Id).IsEqualTo("night");
		await Assert.That(drawn.Effects).IsEqualTo(pictures.Effects);
		await Assert.That(drawn.Edge!).IsEquivalentTo([-16, -16, 48, 16]);
		await Assert.That((drawn.EdgeHeight, drawn.Cliffs)).IsEqualTo((3, pictures.Cliffs));
		await Assert.That(MapDrawing.Palette(pictures with { Palette = "gone" }).Id).IsEqualTo("day");
	}

	[Test]
	public async Task ARoofHidesTheRoomsOfItsBuildingButForTheOneItsDoorLeadsTo()
	{
		var pictures = new MapPicturesDto("land/painted", 0, MapPicturesDto.PictureSide, 4, [new("day", "", "000000", null)], "day", ["forest"], [])
		{ Buildings = [new("#2", ["#2", "#3", "#4"], false, [0, 0, 32, 32]), new("#5", ["#5", "#6"], true, [32, 0, 64, 32])] };

		var drawn = MapDrawing.Pictures(new MapViewPictures(pictures, 0, 0, 1, 1));

		await Assert.That(drawn.Roofed).IsEquivalentTo(new Dictionary<string, string> { ["#3"] = "#2", ["#4"] = "#2" });
	}

	[Test]
	public async Task ALevelWithANightEffectHasTheColoursOfNight()
	{
		var pictures = new MapPicturesDto("land/painted", 0, MapPicturesDto.PictureSide, 4, [new("day", "", "000000808080", null), new("night", "Night", "000000202040", null)], "day", ["forest"], [])
		{ Effects = new([32, 0, 0, -32], [new([new("night", new Dictionary<string, MapSetting> { ["strength"] = 100, ["warmth"] = 0 })])]) };

		var palette = MapDrawing.Palette(pictures);

		await Assert.That((palette.Id, palette.Colours, palette.Day!.Colours)).IsEqualTo(("day", "000000202040", "000000808080"));
	}

	[Test]
	public async Task EveryLanguageOfThePortalHasEveryWord()
	{
		var english = ViewStrings.For(CultureInfo.InvariantCulture).EnumerateObject().Select(word => word.Name).ToList();

		foreach (var code in PortalLocales.Codes)
		{
			var words = ViewStrings.For(CultureInfo.GetCultureInfo(code));
			await Assert.That(words.EnumerateObject().Select(word => word.Name)).IsEquivalentTo(english).Because(code);
			await Assert.That(words.EnumerateObject().All(word => !string.IsNullOrWhiteSpace(word.Value.GetString()))).IsTrue().Because(code);
			foreach (var named in new[] { "canvas", "places" })
				await Assert.That(words.GetProperty(named).GetString()!).Contains("{0}").Because(code);
			if (code != "en") await Assert.That(words.GetProperty("spread").GetString()).IsNotEqualTo("Space between levels").Because(code);
		}
	}
}
