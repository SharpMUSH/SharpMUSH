using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Plugins.Tabletop;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Tests.WorldPlugin.Tabletop;

/// <summary>Taking back what a storyteller did, around what others did since.</summary>
public class TabletopUndoTests
{
	private static readonly TabletopToken Ghoul = new("1", "Ghoul", 0, 0) { Bars = [new("Stress", 5, 9), new("Armour", 2, 2)], Conditions = [new("Dazed")] };

	private static TabletopGame Game(params TabletopToken[] tokens) => new("5", "Thursday") { Stages = [new TabletopStage("5", "1", "The Crypt", "#50:1", 0, "#2:1") { Tokens = [.. tokens] }] };

	private static TabletopGame With(TabletopGame game, params TabletopDoor[] doors) => game with { Stages = [game.Stages[0] with { Doors = [.. doors] }] };

	private static Result<TabletopGame> Undo(TabletopGame before, TabletopGame after, TabletopGame now) => TabletopUndo.Without(new TabletopUndo.Step("#2:1", null, false, [(before, after)]), now);

	private static TabletopStage Undone(TabletopGame before, TabletopGame after, TabletopGame now) => (Undo(before, after, now) is TabletopGame game ? game : throw new InvalidOperationException("It was refused.")).Stages[0];

	[Test]
	public async Task WhatOthersDidToTheSameTokenSinceStays()
	{
		var hurt = Ghoul with { Bars = [new("Stress", 2, 9), new("Armour", 2, 2)] };
		var since = hurt with { X = 4, Bars = [new("Stress", 2, 9), new("Armour", 1, 2)], Conditions = [new("Dazed"), new("Hexed")] };
		var token = Undone(Game(Ghoul), Game(hurt), Game(since)).Tokens.Single();
		await Assert.That(token.X).IsEqualTo(4);
		await Assert.That(token.Bars).IsEquivalentTo([new TabletopBar("Stress", 5, 9), new TabletopBar("Armour", 1, 2)]);
		await Assert.That(token.Conditions.Select(condition => condition.Name)).IsEquivalentTo(["Dazed", "Hexed"]);
	}

	[Test]
	public async Task ATokenThatMovedOnSinceIsNotDraggedBack()
	{
		var moved = Ghoul with { X = 1 };
		await Assert.That(Undo(Game(Ghoul), Game(moved), Game(moved with { X = 2 })) is Error<string> { Value: "Ghoul has moved since." }).IsTrue();
		await Assert.That(Undone(Game(Ghoul), Game(moved), Game(moved)).Tokens.Single().X).IsEqualTo(0);
	}

	[Test]
	public async Task ATokenTakenAwayComesBackUnderANameNobodyTookMeanwhile()
	{
		var other = new TabletopToken("2", "Ghoul", 3, 3);
		var tokens = Undone(Game(Ghoul), Game(), Game(other)).Tokens;
		await Assert.That(tokens.Select(token => (token.Id, token.Name))).IsEquivalentTo([("2", "Ghoul"), ("1", "Ghoul 2")]);
	}

	[Test]
	public async Task OneThatWasAddedIsTakenAwayAndNobodyAimsAtItAnyLonger()
	{
		var archer = new TabletopToken("2", "Archer", 3, 3);
		var tokens = Undone(Game(archer), Game(archer, Ghoul), Game(archer with { Targets = ["1"] }, Ghoul)).Tokens;
		await Assert.That(tokens.Single().Targets).IsEmpty();
	}

	[Test]
	public async Task ADoorIsAsItWasUnlessItWasChangedAgain()
	{
		TabletopDoor Door(TabletopDoorState state) => new(1, 1, 1, 0, state);
		var (before, after) = (With(Game(), Door(TabletopDoorState.Closed)), With(Game(), Door(TabletopDoorState.Locked)));
		await Assert.That(Undone(before, after, after).Doors.Single().State).IsEqualTo(TabletopDoorState.Closed);
		await Assert.That(Undo(before, after, With(Game(), Door(TabletopDoorState.Open))) is Error<string>).IsTrue();
	}

	[Test]
	public async Task EachStorytellerHasTheirOwnLastChange()
	{
		var undo = new TabletopUndo();
		var (one, two, three) = (Game(Ghoul), Game(Ghoul with { X = 1 }), Game(Ghoul with { X = 1, Name = "Ghast" }));
		undo.Add("#2:1", "first", false, one, two);
		undo.Add("#3:1", "second", false, two, three);
		await Assert.That(undo.Last("5", "1", "#2:1")!.Entry).IsEqualTo("first");
		await Assert.That(undo.Last("5", "1", "#3:1")!.Entry).IsEqualTo("second");
		await Assert.That(undo.Last("5", "2", "#3:1")).IsNull();
		undo.Drop("5");
		await Assert.That(undo.Last("5", "1", "#2:1")).IsNull();
	}

	[Test]
	public async Task WhatOneCommandDidIsOneStep()
	{
		var undo = new TabletopUndo();
		var (one, two, three) = (Game(Ghoul), Game(Ghoul with { X = 1 }), Game(Ghoul with { X = 1, Y = 1 }));
		undo.Add("#2:1", this, false, one, two);
		undo.Add("#2:1", this, false, two, three);
		await Assert.That(undo.Last("5", "1", "#2:1")!.Changes.Length).IsEqualTo(2);
		await Assert.That(TabletopUndo.Without(undo.Last("5", "1", "#2:1")!, three) is TabletopGame { Stages: [{ Tokens: [{ X: 0, Y: 0 }] }] }).IsTrue();
	}
}
