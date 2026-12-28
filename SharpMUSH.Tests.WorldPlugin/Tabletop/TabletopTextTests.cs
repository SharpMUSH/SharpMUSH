using System.Text.Json;
using SharpMUSH.Library.API;
using SharpMUSH.Plugins.Tabletop;
using SharpMUSH.Plugins.Tabletop.Commands;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Tests.WorldPlugin.Tabletop;

/// <summary>What a tabletop writes and reads: its drawing in letters, the JSON of the rules, directions and names.</summary>
public class TabletopTextTests
{
	private static string Draw(WorldGround ground, IEnumerable<TabletopToken> tokens, IReadOnlySet<(int X, int Y)>? seen, bool secrets, params TabletopDoor[] doors) =>
		TabletopDrawing.Text(new TabletopBoard(ground, doors, new Dictionary<string, double>(), TabletopDiagonal.One), tokens, seen, 1, 1, 1, secrets);

	[Test]
	public async Task ASquareMapIsDrawnWithItsWallsDoorsAndTokens()
	{
		var ground = TabletopBoardTests.Ground(MapSpaces.Square, ["..m", "...", "..."], (0, 0, 0, 1, TabletopBoardTests.Wall), (1, 1, 1, 0, TabletopBoardTests.Wall));
		TabletopToken[] tokens = [new("1", "Ann", 0, 2), new("12", "Ogre", 1, 0) { Size = 2 }];
		await Assert.That(Draw(ground, tokens, null, true, new(0, 2, 1, 0, TabletopDoorState.Closed), new(1, 2, 1, 0, TabletopDoorState.Open), new(1, 0, 0, 1, TabletopDoorState.Secret)))
			.IsEqualTo(" 1+ .' m\n . 12|12\n-- SS\n . 12 12\n\n. Floor   m Mud");
	}

	[Test]
	public async Task ASecretDoorIsAWallToAPlayerAndWhatNobodySeesIsBlank()
	{
		var ground = TabletopBoardTests.Ground(MapSpaces.Square, ["...", "...", "..."]);
		var seen = new HashSet<(int X, int Y)> { (0, 0), (1, 0), (0, 1) };
		var drawn = Draw(ground, [new("1", "Ann", 0, 0)], seen, false, new(0, 0, 1, 0, TabletopDoorState.Secret), new(1, 2, 1, 0, TabletopDoorState.Closed));
		await Assert.That(drawn).IsEqualTo("""
			.
			1| .

			. Floor
			""");
	}

	[Test]
	[Arguments("Locked", true, TabletopDoorState.Locked)]
	[Arguments("none", true, null)]
	[Arguments("clsoed", false, null)]
	[Arguments("1", false, null)]
	[Arguments("", false, null)]
	public async Task ADoorIsTakenAwayOnlyByName(string word, bool known, TabletopDoorState? expected)
	{
		await Assert.That(TabletopParts.Door(word, out var state)).IsEqualTo(known);
		await Assert.That(state).IsEqualTo(expected);
	}

	[Test]
	public async Task SoftcodesJsonIsReadWithNumbersWrittenAsText()
	{
		var sheet = TabletopJson.Sheet("""
			{"bars":[{"name":"HP","value":"7","max":12,"tone":"danger"},{"name":"AP"},{"value":1,"max":2}],
			 "conditions":[" prone ","  ",{"name":"asleep","icon":"night-sleep"},"",{"icon":"x"}],"size":"9","picture":"http://example.com/a.png"}
			""");
		await Assert.That(sheet.Bars).IsEquivalentTo([new TabletopBar("HP", 7, 12, "danger")]);
		await Assert.That(sheet.Conditions).IsEquivalentTo([new TabletopCondition("prone"), new TabletopCondition("asleep", "night-sleep")]);
		await Assert.That((sheet.Size, sheet.Picture)).IsEqualTo((TabletopJson.MostSize, null)).Because("a picture comes from this server or over https");
		await Assert.That(() => TabletopJson.Sheet("[]")).Throws<JsonException>();
		await Assert.That(() => TabletopJson.Sheet("HP 7")).Throws<JsonException>();

		var actions = TabletopJson.Actions("""[{"label":"Attack","command":"+attack <targets>","target":1},{"label":"Nothing"},{"label":"Rest","command":"+rest","target":0}]""").ToList();
		await Assert.That(actions.Select(action => (action.Label, action.Command, action.NeedsTarget))).IsEquivalentTo([("Attack", "+attack <targets>", true), ("Rest", "+rest", false)]);
	}

	[Test]
	public async Task BarsAndConditionsOnOfferAreReadAsWhoeverBringsThemWritesThem()
	{
		var bars = TabletopJson.Bars("""[{"name":"HP","max":"30","tone":"green","steps":"5 1 x -2 1","new":1},{"name":"Stress","max":9,"value":0,"steps":[2],"command":"+stress <token>=<change>"},"Luck",{"max":3}]""");
		await Assert.That(bars).IsEquivalentTo([
			new TabletopOfferedBar(new TabletopBar("HP", 30, 30, "green") { Steps = "1 5" }, true),
			new TabletopOfferedBar(new TabletopBar("Stress", 0, 9) { Steps = "2", Command = "+stress <token>=<change>" }, false),
			new TabletopOfferedBar(new TabletopBar("Luck", 10, 10), false),
		]);
		await Assert.That(TabletopJson.Conditions("Dazed| Hexed ||")).IsEquivalentTo([new TabletopCondition("Dazed"), new TabletopCondition("Hexed")]);
		await Assert.That(TabletopJson.Conditions("""[{"name":"Dazed","icon":"/a.png","hint":"Loses a turn.","command":"+daze <address>=<state>"}]"""))
			.IsEquivalentTo([new TabletopCondition("Dazed", "/a.png") { Hint = "Loses a turn.", Command = "+daze <address>=<state>" }]);
		await Assert.That(TabletopJson.Bars("[]")).IsEmpty();
		await Assert.That(() => TabletopJson.Bars("HP")).Throws<JsonException>();
		await Assert.That(() => TabletopJson.Bars("""{"name":"HP"}""")).Throws<JsonException>();
	}

	[Test]
	[Arguments("https://example.com/a.png", true)]
	[Arguments("/api/media/a.png", true)]
	[Arguments("//example.com/a.png", false)]
	[Arguments("javascript:alert(1)", false)]
	[Arguments("data:image/png;base64,AA", false)]
	public async Task OnlyThisServersPicturesAndThoseOverHttpsAreShown(string address, bool shown) =>
		await Assert.That(TabletopJson.Picture(address)).IsEqualTo(shown ? address : null);

	[Test]
	public async Task DirectionsAreReadByLetterAndByName()
	{
		await Assert.That(TabletopSides.Parse(MapSpaces.Square, " NorthEast ")).IsEqualTo((1, 1));
		await Assert.That(TabletopSides.Parse(MapSpaces.Hex, "ne")).IsEqualTo((1, 0));
		await Assert.That(TabletopSides.Parse(MapSpaces.Hex, "e")).IsNull();
		await Assert.That(TabletopSides.Parse(MapSpaces.PointyHex, "e")).IsEqualTo((1, 0));
		foreach (var space in new[] { MapSpaces.Square, MapSpaces.Hex, MapSpaces.PointyHex })
			foreach (var side in TabletopBoard.Sides(space))
				await Assert.That(TabletopSides.Parse(space, TabletopSides.Letter(space, side.Dx, side.Dy))).IsEqualTo(side);
	}

	/// <summary>A button types a token's name as the player who presses it, so a name brings no softcode along.</summary>
	[Test]
	public async Task ANameThatAButtonTypesHoldsNoSoftcode() =>
		await Assert.That(TabletopService.Typed("Bob[set(me,WIZARD)];@destroy me\u0007=%#")).IsEqualTo("BobsetmeWIZARD@destroy me#");

	[Test]
	public async Task TheHighestInOrderMovesFirstAndTiesGoToTheOlderToken()
	{
		var stage = new TabletopStage("5", "2", "Crypt", "#1:1", 0, "#2:2")
		{
			Tokens = [new("2", "B", 0, 0) { Order = 12 }, new("10", "J", 0, 0) { Order = 12 }, new("3", "C", 0, 0) { Order = 20 }, new("4", "D", 0, 0)],
		};
		await Assert.That(stage.Order().Select(token => token.Id)).IsEquivalentTo(["3", "2", "10"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	[Arguments("5", "5", null, null, "")]
	[Arguments("5/2/7", "5", "2", "7", "")]
	[Arguments("5/2/7/bar/HP", "5", "2", "7", "bar/HP")]
	[Arguments("5/system", "5", null, null, "system")]
	public async Task AnAddressIsNumbersAndWhatFollowsThem(string text, string game, string? stage, string? token, string rest) =>
		await Assert.That(TabletopAddress.Parse(text)).IsEqualTo(new TabletopAddress(game, stage, token, rest));

	[Test]
	[Arguments("Crypt/2")]
	[Arguments("/5")]
	[Arguments("")]
	public async Task WhatBeginsWithNoNumberIsNoAddress(string text) => await Assert.That(TabletopAddress.Parse(text)).IsNull();
}
