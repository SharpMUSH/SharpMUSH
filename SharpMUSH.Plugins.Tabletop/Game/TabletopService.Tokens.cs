using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop.Game;

public sealed partial class TabletopService
{
	/// <summary>The most bars, conditions or targets the storyteller gives one token.</summary>
	private const int MostOfEach = 12;

	/// <summary><inheritdoc cref="TabletopSight.SizedAsync"/></summary>
	public ValueTask<TabletopToken> SizedAsync(TabletopGame game, TabletopToken token) => sight.SizedAsync(game, token);

	/// <summary>What a token may spend on moves in a turn: as the storyteller set it, as the rules say, or 6 squares.</summary>
	public async ValueTask<double> SpeedAsync(TabletopGame game, TabletopToken token) =>
		Math.Clamp(token.Speed ?? await rules.NumberAsync(TabletopQuestions.Speed, game, token) ?? 6, 0, TabletopBoard.FurthestWalk);

	/// <summary>What a token may still spend this turn; the furthest anybody walks while nobody takes turns.</summary>
	public async ValueTask<double> LeftAsync(TabletopGame game, TabletopToken token) =>
		game.InTurns ? Math.Max(0, await SpeedAsync(game, token) - token.Moved) : TabletopBoard.FurthestWalk;

	/// <summary>Adds a token: a character's, or one the storyteller plays. While tokens take turns it is given its place among them.</summary>
	public ValueTask<Result<TabletopGame>> AddAsync(AnySharpObject actor, string id, string name, AnySharpObject? character, int x, int y, bool hidden = false) =>
		ChangeAsync(actor, id, async change =>
		{
			if (!change.Runs) return change.Refuse(NotYours);
			var game = change.Game;
			if (game.Tokens.Length >= MostTokens) return change.Refuse($"A tabletop holds {MostTokens} tokens.");
			if (Name(character?.Object().Name ?? name) is not { } called) return change.Refuse("What is the token called?");
			if (character is null && Typed(called) != called) return change.Refuse(BadTokenName);
			if (character is not null && game.Tokens.FirstOrDefault(each => each.Character == character.Object().DBRef.ToString()) is { } there)
				return change.Refuse($"{there.Name} is already on this tabletop.");
			if (await grounds.AroundAsync(game, x, y) is not { } board || board.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));

			var token = new TabletopToken((game.Numbered + 1).ToString(CultureInfo.InvariantCulture), Numbered(game, called), x, y)
			{
				Character = character?.Object().DBRef.ToString(),
				Hidden = hidden,
			};
			change.Game = game with { Numbered = game.Numbered + 1, Tokens = game.Tokens.Add(token) };
			if (change.Game.InTurns) change.Game = change.Game.With(token = token with { Order = await OrderAsync(change.Game, token) });
			change.Secret = hidden;
			change.Happened.Add(change.Act(TabletopVerbs.Add, token, Text(x, y)));
			await change.TellAsync($"{token.Name} is at {Text(x, y)}.", token, drawn: true);
			return change.Game;
		});

	/// <summary>A name no other token has, so that everyone can tell two goblins apart: <c>Goblin</c>, <c>Goblin 2</c>.</summary>
	private static string Numbered(TabletopGame game, string name)
	{
		var taken = game.Tokens.Select(token => token.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		if (!taken.Contains(name)) return name;
		var number = 2;
		while (taken.Contains($"{name} {number}")) number++;
		return $"{name} {number}";
	}

	/// <summary>Takes a token off the tabletop.</summary>
	public ValueTask<Result<TabletopGame>> RemoveAsync(AnySharpObject actor, string id, string token) => WithTokenAsync(actor, id, token, true, async (change, found) =>
	{
		if (!change.Runs) return change.Refuse(NotYours);
		change.Happened.Add(change.Act(TabletopVerbs.Remove, found));
		await change.TellAsync($"{found.Name} is gone.", found, drawn: true);
		var game = change.Game;
		if (game.Turn == found.Id) game = Next(game);
		var turned = game.Turn is not null && game.Turn != change.Game.Turn;
		change.Game = game with
		{
			Tokens = [.. game.Tokens.Where(each => each.Id != found.Id).Select(each => each.Targets.Contains(found.Id) ? each with { Targets = each.Targets.Remove(found.Id) } : each)],
			Turn = game.Turn == found.Id ? null : game.Turn,
		};
		if (turned)
		{
			// Whoever sees the token whose turn begins hears of it, whether or not they saw the one that is gone.
			change.Secret &= change.Game.Token(change.Game.Turn)?.Hidden == true;
			await TurnAsync(change);
		}
		return change.Game;
	});

	/// <summary>
	/// Moves a token to a square. A player's walks there: round walls and shut doors, as far as it can still go this turn, unless a rule
	/// refuses. The storyteller's goes wherever they put it, and what the walk costs is counted when there is one.
	/// </summary>
	public ValueTask<Result<TabletopGame>> MoveAsync(AnySharpObject actor, string id, string token, int x, int y) => WithTokenAsync(actor, id, token, false, async (change, found) =>
	{
		var game = change.Game;
		if ((found.X, found.Y) == (x, y)) return change.Refuse($"{found.Name} is already there.");
		if (await grounds.AroundAsync(game, found.X, found.Y) is not { } board) return change.Refuse("The map of this tabletop is gone.");
		var sized = await SizedAsync(game, found);
		var mover = found.Character is { } character ? await rules.ObjectAsync(character) : null;
		var passes = await grounds.PassesAsync(game, board, mover);
		var reach = board.Reach(found.X, found.Y, sized.Size ?? 1, TabletopBoard.FurthestWalk, change.Runs, passes);
		double? cost = reach.TryGetValue((x, y), out var step) ? step.Cost : null;
		if (change.Runs)
		{
			if ((await grounds.AroundAsync(game, x, y))?.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));
		}
		else
		{
			if (cost is null) return change.Refuse(NoWay(board, sized, x, y, passes));
			var left = await LeftAsync(game, found);
			if (cost > left)
				return change.Refuse($"That is {Squares(cost.Value)} away, and {found.Name} {(left > 0 ? $"has {Squares(left)} left" : "can't move any further")}{(game.InTurns ? " this turn" : "")}.");
			if (await InTheWayAsync(game, found, sized.Squares(x, y).ToHashSet()) is { } other) return change.Refuse($"{other.Name} stands there.");
		}

		var act = change.Act(TabletopVerbs.Move, found, Text(found.X, found.Y), Text(x, y), TabletopBoard.Text(cost ?? 0), board.Ground.Place(x, y)?.Type ?? "");
		if (await change.RefusedAsync(act) is { } refused) return change.Refuse(refused);
		change.Happened.Add(act);
		change.Game = game.With(found with { X = x, Y = y, Moved = game.InTurns ? found.Moved + (cost ?? 0) : 0 });
		await change.TellAsync($"{found.Name} moves to {Text(x, y)}.", found, drawn: true);
		return change.Game;
	});

	/// <summary>Moves a token step by step, as directions say: <c>n</c>, <c>ne</c>. It stops nowhere on the way: one step that can't be taken, and it stays.</summary>
	public async ValueTask<Result<TabletopGame>> StepAsync(AnySharpObject actor, string id, string token, IReadOnlyList<(int Dx, int Dy)> steps)
	{
		if (store.Get(id) is not { } game || game.Token(token) is not { } found) return new Error<string>(Gone);
		var (x, y) = (found.X, found.Y);
		if (await grounds.AroundAsync(game, x, y) is { } board && !await RunsAsync(actor, game))
		{
			var size = (await SizedAsync(game, found)).Size ?? 1;
			var passes = await grounds.PassesAsync(game, board, found.Character is { } character ? await rules.ObjectAsync(character) : null);
			foreach (var (dx, dy) in steps)
			{
				if (board.Blocked(x, y, dx, dy, size, false, passes) is { } why) return new Error<string>(why);
				(x, y) = (x + dx, y + dy);
			}
		}
		else (x, y) = (x + steps.Sum(step => step.Dx), y + steps.Sum(step => step.Dy));
		return await MoveAsync(actor, id, token, x, y);
	}

	/// <summary>Why no walk leads to (x, y): what stops the one step there, for a square beside the token, or that there is no way.</summary>
	private static string NoWay(TabletopBoard board, TabletopToken token, int x, int y, Func<string, bool> passes)
	{
		var (dx, dy) = (x - token.X, y - token.Y);
		return board.Refuses(x, y, false)
			?? (Library.Maps.MapSight.Distance(board.Ground.Space, dx, dy) == 1 ? board.Blocked(token.X, token.Y, dx, dy, token.Size ?? 1, false, passes) : null)
			?? (TabletopBoard.TooFar(dx, dy) ? $"That is further than anyone walks at once: {TabletopBoard.FurthestWalk} squares." : null)
			?? $"There is no way there from where {token.Name} stands.";
	}

	/// <summary>The token a player's cannot end its walk on; one they don't know of is not told to be there.</summary>
	private async ValueTask<TabletopToken?> InTheWayAsync(TabletopGame game, TabletopToken mover, IReadOnlySet<(int X, int Y)> squares)
	{
		foreach (var other in game.Tokens.Where(each => each.Id != mover.Id && !each.Hidden))
		{
			if ((await SizedAsync(game, other)).Squares().Any(squares.Contains)) return other;
		}
		return null;
	}

	/// <summary>Takes targets for a token: these and no others.</summary>
	public ValueTask<Result<TabletopGame>> TargetAsync(AnySharpObject actor, string id, string token, IReadOnlyList<string> targets) =>
		WithTokenAsync(actor, id, token, true, async (change, found) =>
		{
			var seen = (await sight.SeenAsync(change.Game, actor.Object().DBRef, change.Runs)).Tokens;
			if (targets.FirstOrDefault(target => !seen.Contains(target)) is not null) return change.Refuse("You can't see that token.");
			var act = change.Act(TabletopVerbs.Target, found, string.Join(' ', targets));
			if (await change.RefusedAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
			return change.Game.With(found with { Targets = [.. targets.Distinct().Take(MostOfEach)] });
		});

	/// <summary>Sets a bar of a token, or takes it away when <paramref name="bar"/> has a most of 0. Its player may too.</summary>
	public ValueTask<Result<TabletopGame>> BarAsync(AnySharpObject actor, string id, string token, TabletopBar bar) =>
		WithTokenAsync(actor, id, token, true, (change, found) =>
		{
			var at = Array.FindIndex([.. found.Bars], each => each.Name.Equals(bar.Name, StringComparison.OrdinalIgnoreCase));
			if (at < 0 && found.Bars.Length >= MostOfEach) return ValueTask.FromResult<Result<TabletopGame>>(change.Refuse($"A token has {MostOfEach} bars at most."));
			var bars = (at, bar.Max) switch
			{
				( < 0, <= 0) => found.Bars,
				( < 0, _) => found.Bars.Add(bar),
				(_, <= 0) => found.Bars.RemoveAt(at),
				_ => found.Bars.SetItem(at, bar with { Tone = bar.Tone ?? found.Bars[at].Tone }),
			};
			return ValueTask.FromResult<Result<TabletopGame>>(change.Game.With(found with { Bars = bars }));
		});

	/// <summary>Gives a token a condition, or takes it away when it has it. Its player may too.</summary>
	public ValueTask<Result<TabletopGame>> ConditionAsync(AnySharpObject actor, string id, string token, TabletopCondition condition) =>
		WithTokenAsync(actor, id, token, true, (change, found) =>
		{
			var at = Array.FindIndex([.. found.Conditions], each => each.Name.Equals(condition.Name, StringComparison.OrdinalIgnoreCase));
			if (at < 0 && found.Conditions.Length >= MostOfEach) return ValueTask.FromResult<Result<TabletopGame>>(change.Refuse($"A token has {MostOfEach} conditions at most."));
			return ValueTask.FromResult<Result<TabletopGame>>(change.Game.With(found with { Conditions = at < 0 ? found.Conditions.Add(condition) : found.Conditions.RemoveAt(at) }));
		});

	/// <summary>What <see cref="SetTokenAsync"/> sets. Its player sets the first two, the storyteller all of them.</summary>
	public static readonly IReadOnlyList<string> TokenSettings = ["tone", "picture", "name", "hidden", "size", "speed", "sight", "order", "character"];

	/// <summary>Sets one thing about a token; an empty value goes back to what the rules or the character say.</summary>
	public ValueTask<Result<TabletopGame>> SetTokenAsync(AnySharpObject actor, string id, string token, string setting, string value, AnySharpObject? character = null) =>
		WithTokenAsync(actor, id, token, true, async (change, found) =>
		{
			if (!change.Runs && setting is not ("tone" or "picture")) return change.Refuse(NotYours);
			var none = value.Length == 0;
			double? number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var given) && double.IsFinite(given) ? given : null;
			switch (setting)
			{
				case "tone": found = found with { Tone = none ? null : value }; break;
				case "picture" when none || TabletopJson.Picture(value) is not null: found = found with { Picture = TabletopJson.Picture(value) }; break;
				case "picture": return change.Refuse("A picture is an address that begins with https:// or with /.");
				case "name" when Typed(value) != value: return change.Refuse(BadTokenName);
				case "name" when Name(value) is { } name:
					if (change.Game.Tokens.Any(each => each.Id != found.Id && each.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return change.Refuse($"Another token is called {name}.");
					found = found with { Name = name };
					break;
				case "hidden" when value is "1" or "0" or "yes" or "no" or "on" or "off":
					var hidden = value is "1" or "yes" or "on";
					change.Secret = found.Hidden && hidden;
					found = found with { Hidden = hidden };
					change.Game = change.Game.With(found);
					if (!hidden) await change.TellAsync($"{found.Name} is at {Text(found.X, found.Y)}.", found, drawn: true);
					break;
				case "hidden": return change.Refuse("A token is hidden, or it isn't: yes or no.");
				case "size" when none || number is >= 1 and <= TabletopJson.MostSize: found = found with { Size = (int?)number }; break;
				case "size": return change.Refuse($"A token is 1 to {TabletopJson.MostSize} squares wide.");
				case "speed" when none || number is >= 0: found = found with { Speed = number }; break;
				case "sight" when none || number is >= 0 and <= TabletopBoard.FurthestSight: found = found with { Range = (int?)number }; break;
				case "sight": return change.Refuse($"A token sees 0 to {TabletopBoard.FurthestSight} squares far.");
				case "order" when !change.Game.InTurns: return change.Refuse("Nobody takes turns yet: @tabletop/turns starts them.");
				case "order" when none && change.Game.Turn == found.Id: return change.Refuse($"It is {found.Name}'s turn. End it first.");
				case "order" when none || number is not null: found = found with { Order = number }; break;
				case "character" when none: found = found with { Character = null }; break;
				case "character" when character is not null && change.Game.Tokens.FirstOrDefault(each => each.Id != found.Id && each.Character == character.Object().DBRef.ToString()) is { } there:
					return change.Refuse($"{character.Object().Name} is already on this tabletop, as {there.Name}.");
				case "character" when character is not null: found = found with { Character = character.Object().DBRef.ToString() }; break;
				case "speed" or "order": return change.Refuse($"Give the {setting} as a number.");
				default: return change.Refuse($"A token has {string.Join(", ", TokenSettings.SkipLast(1))} and {TokenSettings[^1]} to set.");
			}
			rules.Forget(id, found.Id);
			return change.Game.With(found);
		});

	/// <summary>Whether <paramref name="actor"/> has a part in the tabletop: they run it, or have a token on it.</summary>
	public async ValueTask<bool> TakesPartAsync(AnySharpObject actor, TabletopGame game)
	{
		foreach (var token in game.Tokens)
		{
			if (await PlaysAsync(actor, token)) return true;
		}
		return await RunsAsync(actor, game);
	}

	/// <summary>Whether <paramref name="actor"/> may look at the tabletop: they have a part in it, or it is open to everyone.</summary>
	public async ValueTask<bool> MayLookAsync(AnySharpObject actor, TabletopGame game) => game.Open || await TakesPartAsync(actor, game);

	/// <summary>Points at a square, for everyone who looks at the tabletop.</summary>
	public async ValueTask<Result<TabletopGame>> PingAsync(AnySharpObject actor, string id, int x, int y)
	{
		if (store.Get(id) is not { } game) return new Error<string>(Gone);
		if (!await TakesPartAsync(actor, game)) return new Error<string>("You have no part in that tabletop.");
		var objid = actor.Object().DBRef.ToString();
		var looking = new HashSet<DBRef>();
		foreach (var who in live.Watching(game.Id))
		{
			if (await rules.ObjectAsync(who.ToString()) is { } reader && await MayLookAsync(reader, game)) looking.Add(who);
		}
		await live.PingAsync(game.Id, x, y, actor.Object().Name, game.Tokens.FirstOrDefault(token => token.Character == objid)?.Tone, looking);
		foreach (var who in game.Tokens.Select(token => token.Character).Append(game.Storyteller).OfType<string>().Distinct())
		{
			if (who != objid && DBRef.TryParse(who, out var dbref)) await live.TellAsync(game.Id, dbref!.Value, $"{actor.Object().Name} points at {Text(x, y)}.", true);
		}
		return game;
	}

	private static string Nowhere(int x, int y) => $"Nothing is painted at {Text(x, y)}.";

	private static string Text(int x, int y) => string.Create(CultureInfo.InvariantCulture, $"{x},{y}");

	private static string Squares(double number) => number == 1 ? "1 square" : $"{TabletopBoard.Text(number)} squares";
}
