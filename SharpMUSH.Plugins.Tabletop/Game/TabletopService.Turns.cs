using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

public sealed partial class TabletopService
{
	/// <summary>Turns begin: every token is given its place in the order, and the first may move.</summary>
	public ValueTask<Result<TabletopGame>> StartTurnsAsync(AnySharpObject actor, string id) => ChangeAsync(actor, id, async change =>
	{
		if (!change.Runs) return change.Refuse(NotYours);
		if (change.Game.InTurns) return change.Refuse("Turns have begun already.");
		if (change.Game.Tokens.IsEmpty) return change.Refuse("There are no tokens to take turns.");
		var game = change.Game;
		foreach (var token in game.Tokens) game = game.With(token with { Moved = 0, Order = await OrderAsync(game, token) });
		change.Game = game with { Round = 1, Turn = game.Order().First().Id };
		change.Happened.Add(change.Act(TabletopVerbs.Start, null));
		await TurnAsync(change);
		return change.Game;
	});

	/// <summary>A token's place in the turn order: what the rules roll, or a twenty-sided die.</summary>
	private async ValueTask<double> OrderAsync(TabletopGame game, TabletopToken token) =>
		await rules.NumberAsync(TabletopQuestions.Order, game, token) ?? Random.Shared.Next(1, 21);

	/// <summary>Turns are over: every token moves freely again.</summary>
	public ValueTask<Result<TabletopGame>> StopTurnsAsync(AnySharpObject actor, string id) => ChangeAsync(actor, id, async change =>
	{
		if (!change.Runs) return change.Refuse(NotYours);
		if (!change.Game.InTurns) return change.Refuse("Nobody takes turns.");
		change.Game = change.Game with { Round = 0, Turn = null, Tokens = [.. change.Game.Tokens.Select(token => token with { Order = null, Moved = 0 })] };
		change.Happened.Add(change.Act(TabletopVerbs.Stop, null));
		await change.TellAsync("Turns are over. Everyone moves freely.");
		return change.Game;
	});

	/// <summary>The token whose turn it is ends it: its player does, or the storyteller.</summary>
	public ValueTask<Result<TabletopGame>> EndTurnAsync(AnySharpObject actor, string id) => ChangeAsync(actor, id, async change =>
	{
		if (!change.Game.InTurns) return change.Refuse("Nobody takes turns.");
		var ending = change.Game.Token(change.Game.Turn);
		if (!change.Runs && (ending is null || !await PlaysAsync(actor, ending))) return change.Refuse("It isn't your turn.");
		if (ending is not null)
		{
			var act = change.Act(TabletopVerbs.EndTurn, ending, change.Game.Round.ToString());
			if (await change.RefusedAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
		}
		change.Game = Next(change.Game);
		await TurnAsync(change);
		return change.Game;
	});

	/// <summary>
	/// The turn goes to a token out of order, as when a game system's own turn order moves on. At or before the place of the one whose
	/// turn it is, that is a new round. The rules of ending a turn are not asked.
	/// </summary>
	public ValueTask<Result<TabletopGame>> GiveTurnAsync(AnySharpObject actor, string id, string token) => ChangeAsync(actor, id, async change =>
	{
		if (!change.Runs) return change.Refuse(NotYours);
		if (!change.Game.InTurns) return change.Refuse("Nobody takes turns.");
		if (change.Game.Token(token) is not { } next) return change.Refuse("There is no such token on this tabletop.");
		if (next.Id == change.Game.Turn) return change.Game;
		var order = change.Game.Order().Select(each => each.Id).ToList();
		var round = change.Game.Round + (order.IndexOf(next.Id) <= order.IndexOf(change.Game.Turn ?? "") ? 1 : 0);
		change.Game = (change.Game with { Turn = next.Id, Round = round }).With(next with { Moved = 0 });
		await TurnAsync(change);
		return change.Game;
	});

	/// <summary>Whose turn it is now is told to everyone who sees them.</summary>
	private static async ValueTask TurnAsync(Change change)
	{
		if (change.Game.Token(change.Game.Turn) is not { } token) return;
		change.Happened.Add(change.Act(TabletopVerbs.Turn, token, change.Game.Round.ToString()));
		await change.TellAsync($"Round {change.Game.Round}. It is {token.Name}'s turn.", token);
	}

	/// <summary>The turn goes to the next token, and after the last one a new round begins.</summary>
	private static TabletopGame Next(TabletopGame game)
	{
		var order = game.Order().ToList();
		if (order.Count == 0) return game with { Turn = null };
		var at = order.FindIndex(token => token.Id == game.Turn);
		var next = order[(at + 1) % order.Count];
		return (game with { Turn = next.Id, Round = game.Round + (at == order.Count - 1 ? 1 : 0) }).With(next with { Moved = 0 });
	}

	/// <summary>
	/// A player's token opens or closes the door on the side of a square it stands beside. The map's own lock opens for a character
	/// who passes it; a door the storyteller locked opens for the storyteller alone.
	/// </summary>
	public ValueTask<Result<TabletopGame>> DoorAsync(AnySharpObject actor, string id, string token, int x, int y, int dx, int dy, bool open) =>
		WithTokenAsync(actor, id, token, false, async (change, found) =>
		{
			var game = change.Game;
			if (await grounds.AroundAsync(game, x, y) is not { } board) return change.Refuse("The map of this tabletop is gone.");
			var side = TabletopDoor.Key(x, y, dx, dy);
			var state = board.Door(x, y, dx, dy);
			if (state is null || (state == TabletopDoorState.Secret && !change.Runs)) return change.Refuse("There is no door there.");
			if (open == (state == TabletopDoorState.Open)) return change.Refuse($"The door is {(open ? "open" : "closed")} already.");
			if (!change.Runs)
			{
				var beside = new HashSet<(int, int)> { (side.X, side.Y), (side.X + side.Dx, side.Y + side.Dy) };
				if (!(await SizedAsync(game, found)).Squares().Any(beside.Contains)) return change.Refuse($"{found.Name} isn't beside that door.");
				if (state == TabletopDoorState.Locked && !await grounds.UnlocksAsync(game, board.Ground.Side(x, y, dx, dy), actor))
					return change.Refuse(board.Ground.Side(x, y, dx, dy).Reason ?? "The door is locked.");
			}
			var act = change.Act(TabletopVerbs.Door, found, open ? "open" : "closed", Text(x, y), TabletopSides.Letter(board.Ground.Space, dx, dy));
			if (await change.RefusedAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
			// The door is there for everyone who sees it, whoever opened it.
			change.Secret = false;
			// A door the map locks is locked again once it is shut.
			change.Game = With(game, side, open ? TabletopDoorState.Open : board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Lock ? null : TabletopDoorState.Closed);
			await change.TellAsync($"{found.Name} {(open ? "opens" : "closes")} a door at {Text(x, y)}.", found, drawn: true);
			return change.Game;
		});

	/// <summary>Puts a door on a side, sets how it stands, or with null takes it away: a side is as the map has it again.</summary>
	public ValueTask<Result<TabletopGame>> SetDoorAsync(AnySharpObject actor, string id, int x, int y, int dx, int dy, TabletopDoorState? state) =>
		ChangeAsync(actor, id, async change =>
		{
			if (!change.Runs) return change.Refuse(NotYours);
			if (await grounds.AroundAsync(change.Game, x, y) is not { } board || board.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));
			// Only a wall turned into a secret door, or a secret door that stays one, looks the same to the players.
			change.Secret = state == TabletopDoorState.Secret
				&& (board.Door(x, y, dx, dy) ?? (board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Wall ? TabletopDoorState.Secret : null)) == TabletopDoorState.Secret;
			return With(change.Game, TabletopDoor.Key(x, y, dx, dy), state);
		});

	private static TabletopGame With(TabletopGame game, (int X, int Y, int Dx, int Dy) side, TabletopDoorState? state)
	{
		var others = game.Doors.RemoveAll(door => (door.X, door.Y, door.Dx, door.Dy) == side);
		return game with { Doors = state is { } stands ? others.Add(new TabletopDoor(side.X, side.Y, side.Dx, side.Dy, stands)) : others };
	}

	/// <summary>What <see cref="SetAsync"/> sets.</summary>
	public static readonly IReadOnlyList<string> Settings = ["name", "sight", "range", "open", "system", "storyteller"];

	/// <summary>Sets one thing about a tabletop.</summary>
	public ValueTask<Result<TabletopGame>> SetAsync(AnySharpObject actor, string id, string setting, string value, AnySharpObject? storyteller = null) =>
		ChangeAsync(actor, id, change => ValueTask.FromResult(change.Runs ? Set(change.Game, setting, value, storyteller) : change.Refuse(NotYours)));

	private Result<TabletopGame> Set(TabletopGame game, string setting, string value, AnySharpObject? storyteller)
	{
		switch (setting)
		{
			case "name" when Name(value) is { } name: return game with { Name = name };
			case "sight" when value is "on" or "off": return game with { Sight = value == "on" };
			case "sight": return new Error<string>("Sight is on or off.");
			case "range" when int.TryParse(value, out var range) && range is >= 0 and <= TabletopBoard.FurthestSight: return game with { Range = range };
			case "range": return new Error<string>($"Tokens see 0 to {TabletopBoard.FurthestSight} squares far.");
			case "open" when value is "on" or "off": return game with { Open = value == "on" };
			case "open": return new Error<string>("A tabletop is open for everyone to look at, on, or it isn't, off.");
			case "system":
				rules.Forget(game.Id);
				return game with { System = value.Length == 0 ? null : value };
			case "storyteller" when storyteller is not null: return game with { Storyteller = storyteller.Object().DBRef.ToString() };
			default: return new Error<string>($"A tabletop has {string.Join(", ", Settings.SkipLast(1))} and {Settings[^1]} to set.");
		}
	}
}
