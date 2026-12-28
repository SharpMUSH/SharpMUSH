using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

public sealed partial class TabletopService
{
	/// <summary>Turns begin: every token is given its place in the order, and the first may move.</summary>
	public ValueTask<Result<TabletopStage>> StartTurnsAsync(AnySharpObject actor, TabletopStage at) => OnStageAsync(actor, at, async change =>
	{
		if (change.Stage.InTurns) return change.Refuse("Turns have begun already.");
		if (change.Stage.Tokens.IsEmpty) return change.Refuse("There are no tokens to take turns.");
		var stage = change.Stage;
		foreach (var token in stage.Tokens) stage = stage.With(token with { Moved = 0, Order = await OrderAsync(stage, token) });
		change.Stage = stage with { Round = 1, Turn = stage.Order().First().Id };
		change.Happened.Add(change.Act(TabletopVerbs.Start, null));
		await TurnAsync(change);
		return change.Stage;
	});

	/// <summary>A token's place in the turn order: what the rules roll, or a twenty-sided die.</summary>
	private async ValueTask<double> OrderAsync(TabletopStage stage, TabletopToken token) =>
		await rules.NumberAsync(TabletopQuestions.Order, stage, token) ?? Random.Shared.Next(1, 21);

	/// <summary>Turns are over: every token moves freely again.</summary>
	public ValueTask<Result<TabletopStage>> StopTurnsAsync(AnySharpObject actor, TabletopStage at) => OnStageAsync(actor, at, async change =>
	{
		if (!change.Stage.InTurns) return change.Refuse("Nobody takes turns.");
		change.Stage = change.Stage with { Round = 0, Turn = null, Tokens = [.. change.Stage.Tokens.Select(token => token with { Order = null, Moved = 0 })] };
		change.Happened.Add(change.Act(TabletopVerbs.Stop, null));
		await change.TellAsync("Turns are over. Everyone moves freely.");
		return change.Stage;
	});

	/// <summary>The token whose turn it is ends it. The rules are asked, unless a storyteller does it.</summary>
	public ValueTask<Result<TabletopStage>> EndTurnAsync(AnySharpObject actor, TabletopStage at) => OnStageAsync(actor, at, async change =>
	{
		if (!change.Stage.InTurns) return change.Refuse("Nobody takes turns.");
		var ending = change.Stage.Token(change.Stage.Turn);
		if (ending is not null)
		{
			var act = change.Act(TabletopVerbs.EndTurn, ending, ("round", change.Stage.Round.ToString()));
			if (!change.Runs && await rules.RefusalAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
		}
		change.Stage = Next(change.Stage);
		await TurnAsync(change);
		return change.Stage;
	});

	/// <summary>
	/// The turn goes to a token out of order, as when a game system's own turn order moves on. At or before the place of the one whose
	/// turn it is, that is a new round. The rules of ending a turn are not asked.
	/// </summary>
	public ValueTask<Result<TabletopStage>> GiveTurnAsync(AnySharpObject actor, TabletopStage at, string token) => OnStageAsync(actor, at, async change =>
	{
		if (!change.Stage.InTurns) return change.Refuse("Nobody takes turns.");
		if (change.Stage.Token(token) is not { } next) return change.Refuse(NoToken);
		if (next.Id == change.Stage.Turn) return change.Stage;
		var order = change.Stage.Order().Select(each => each.Id).ToList();
		var round = change.Stage.Round + (order.IndexOf(next.Id) <= order.IndexOf(change.Stage.Turn ?? "") ? 1 : 0);
		change.Stage = (change.Stage with { Turn = next.Id, Round = round }).With(next with { Moved = 0 });
		await TurnAsync(change);
		return change.Stage;
	});

	/// <summary>Whose turn it is now is told to everyone on the stage who sees them, and to their player wherever they are.</summary>
	private static async ValueTask TurnAsync(Change change)
	{
		if (change.Stage.Token(change.Stage.Turn) is not { } token) return;
		change.Happened.Add(change.Act(TabletopVerbs.Turn, token, ("round", change.Stage.Round.ToString())));
		await change.TellAsync($"Round {change.Stage.Round}. It is {token.Name}'s turn.", token, also: token.Character);
	}

	/// <summary>The turn goes to the next token, and after the last one a new round begins.</summary>
	private static TabletopStage Next(TabletopStage stage)
	{
		var order = stage.Order().ToList();
		if (order.Count == 0) return stage with { Turn = null };
		var at = order.FindIndex(token => token.Id == stage.Turn);
		var next = order[(at + 1) % order.Count];
		return (stage with { Turn = next.Id, Round = stage.Round + (at == order.Count - 1 ? 1 : 0) }).With(next with { Moved = 0 });
	}

	/// <summary>
	/// A token opens or closes the door on the side of a square it stands beside, by the rules. A door the map locks opens for a character
	/// who passes that lock; one the storyteller locked opens for nobody.
	/// </summary>
	public ValueTask<Result<TabletopStage>> UseDoorAsync(AnySharpObject actor, TabletopStage at, string token, int x, int y, int dx, int dy, bool open) =>
		WithTokenAsync(actor, at, token, true, async (change, found) =>
		{
			var stage = change.Stage;
			if (await grounds.AroundAsync(stage, x, y) is not { } board) return change.Refuse("The map of this stage is gone.");
			var side = TabletopDoor.Key(x, y, dx, dy);
			var state = board.Door(x, y, dx, dy);
			if (state is null or TabletopDoorState.Secret) return change.Refuse("There is no door there.");
			if (open == (state == TabletopDoorState.Open)) return change.Refuse($"The door is {(open ? "open" : "closed")} already.");
			var beside = new HashSet<(int, int)> { (side.X, side.Y), (side.X + side.Dx, side.Y + side.Dy) };
			if (!(await SizedAsync(stage, found)).Squares().Any(beside.Contains)) return change.Refuse($"{found.Name} isn't beside that door.");
			var opener = found.Character is { } character ? await rules.ObjectAsync(character) ?? actor : actor;
			if (state == TabletopDoorState.Locked && !await grounds.UnlocksAsync(stage, board.Ground.Side(x, y, dx, dy), opener))
				return change.Refuse(board.Ground.Side(x, y, dx, dy).Reason ?? "The door is locked.");
			var act = change.Act(TabletopVerbs.Door, found, ("state", open ? "open" : "closed"), ("at", Text(x, y)), ("side", TabletopSides.Letter(board.Ground.Space, dx, dy)));
			if (await rules.RefusalAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
			// The door is there for everyone who sees it, whoever opened it.
			change.Secret = false;
			// A door the map locks is locked again once it is shut.
			change.Stage = With(stage, side, open ? TabletopDoorState.Open : board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Lock ? null : TabletopDoorState.Closed);
			await change.TellAsync($"{found.Name} {(open ? "opens" : "closes")} a door at {Text(x, y)}.", found, drawn: true);
			return change.Stage;
		});

	/// <summary>Puts a door on a side, sets how it stands, or with null takes it away: a side is as the map has it again.</summary>
	public ValueTask<Result<TabletopStage>> SetDoorAsync(AnySharpObject actor, TabletopStage at, int x, int y, int dx, int dy, TabletopDoorState? state) =>
		OnStageAsync(actor, at, async change =>
		{
			if (await grounds.AroundAsync(change.Stage, x, y) is not { } board || board.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));
			// Only a wall turned into a secret door, or a secret door that stays one, looks the same to the players.
			change.Secret = state == TabletopDoorState.Secret
				&& (board.Door(x, y, dx, dy) ?? (board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Wall ? TabletopDoorState.Secret : null)) == TabletopDoorState.Secret;
			return With(change.Stage, TabletopDoor.Key(x, y, dx, dy), state);
		});

	private static TabletopStage With(TabletopStage stage, (int X, int Y, int Dx, int Dy) side, TabletopDoorState? state)
	{
		var others = stage.Doors.RemoveAll(door => (door.X, door.Y, door.Dx, door.Dy) == side);
		return stage with { Doors = state is { } stands ? others.Add(new TabletopDoor(side.X, side.Y, side.Dx, side.Dy, stands)) : others };
	}
}
