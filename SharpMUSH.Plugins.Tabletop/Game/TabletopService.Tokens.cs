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
	public ValueTask<TabletopToken> SizedAsync(TabletopStage stage, TabletopToken token) => sight.SizedAsync(stage, token);

	/// <summary>What a token may spend on moves in a turn: as the storyteller set it, as the rules say, or 6 squares.</summary>
	public async ValueTask<double> SpeedAsync(TabletopStage stage, TabletopToken token) =>
		Math.Clamp(token.Speed ?? await rules.NumberAsync(TabletopQuestions.Speed, stage, token) ?? 6, 0, TabletopBoard.FurthestWalk);

	/// <summary>What a token may still spend this turn; the furthest anybody walks while nobody takes turns.</summary>
	public async ValueTask<double> LeftAsync(TabletopStage stage, TabletopToken token) =>
		stage.InTurns ? Math.Max(0, await SpeedAsync(stage, token) - token.Moved) : TabletopBoard.FurthestWalk;

	/// <summary>
	/// Adds a token: a character's, or one the storyteller plays, which looks like the last one of its kind and is unhurt. While tokens take turns it is given its place among them. A character who
	/// has no part in the tabletop becomes a player of it.
	/// </summary>
	public ValueTask<Result<TabletopStage>> AddAsync(AnySharpObject actor, TabletopStage at, string name, AnySharpObject? character, int x, int y, bool hidden = false) =>
		OnStageAsync(actor, at, async change =>
		{
			if (change.Stage.Tokens.Length >= MostTokens) return change.Refuse($"A stage holds {MostTokens} tokens.");
			if (Name(character?.Object().Name ?? name) is not { } called) return change.Refuse("What is the token called?");
			if (character is null && Unusable(called) is { } why) return change.Refuse(why);
			var who = character?.Object().DBRef.ToString();
			if (who is not null && change.Stage.Tokens.FirstOrDefault(each => each.Character == who) is { } there) return change.Refuse($"{there.Name} is already on this stage.");
			if (await grounds.AroundAsync(change.Stage, x, y) is not { } board || board.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));

			var token = NewToken(change, new TabletopToken("", who is null ? Next(change.Stage, called) : Numbered(change.Stage.Tokens, called), x, y) { Character = who, Hidden = hidden });
			if (who is null && change.Stage.Tokens.LastOrDefault(each => each.Character is null && Family(each.Name).Name.Equals(Family(called).Name, StringComparison.OrdinalIgnoreCase)) is { } like)
				token = token with { Size = like.Size, Speed = like.Speed, Range = like.Range, Picture = like.Picture, Cutout = like.Cutout, Scale = like.Scale, Tone = like.Tone, Bars = [.. like.Bars.Select(bar => bar with { Value = bar.Max })] };
			else token = token with { Bars = await FirstBarsAsync(change.Stage, token) };
			change.Stage = change.Stage with { Tokens = change.Stage.Tokens.Add(token) };
			if (change.Stage.InTurns) change.Stage = change.Stage.With(token = token with { Order = await OrderAsync(change.Stage, token) });
			change.Secret = hidden;
			change.Happened.Add(change.Act(TabletopVerbs.Add, token, ("to", Text(x, y))));
			if (who is not null && change.Game.Part(who) is null) Seat(change, who, TabletopPart.Player);
			await change.TellAsync($"{token.Name} is at {Text(x, y)}.", token, drawn: true, also: who);
			return change.Stage;
		});

	/// <summary>The bars a new token starts with: those on offer for every one, but for what the rules have a bar for.</summary>
	private async ValueTask<ImmutableArray<TabletopBar>> FirstBarsAsync(TabletopStage stage, TabletopToken token)
	{
		var given = (await rules.OfferedBarsAsync(stage)).Where(offered => offered.New).Select(offered => offered.Bar).ToList();
		if (given.Count == 0) return [];
		var ruled = (await rules.SheetAsync(stage with { Tokens = stage.Tokens.Add(token) }, token)).Bars.Select(bar => bar.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		// How a bar is changed is asked of whoever offers it, and isn't kept.
		return [.. given.Where(bar => !ruled.Contains(bar.Name)).Take(MostOfEach).Select(bar => bar with { Steps = null, Command = null })];
	}

	/// <summary>The token with the next number of the tabletop.</summary>
	private static TabletopToken NewToken(Change change, TabletopToken token)
	{
		change.Game = change.Game with { Numbered = change.Game.Numbered + 1 };
		return token with { Id = change.Game.Numbered.ToString(CultureInfo.InvariantCulture) };
	}

	/// <summary>A name no other token has, so that everyone can tell two goblins apart: <c>Goblin</c>, <c>Goblin 2</c>.</summary>
	public static string Numbered(IEnumerable<TabletopToken> tokens, string name)
	{
		var taken = tokens.Select(token => token.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		if (!taken.Contains(name)) return name;
		var number = 2;
		while (taken.Contains($"{name} {number}")) number++;
		return $"{name} {number}";
	}

	/// <summary>A name without the number after it, and that number: <c>Goblin 2</c> is the second Goblin.</summary>
	private static (string Name, int? Number) Family(string name) =>
		name.LastIndexOf(' ') is > 0 and var space && int.TryParse(name.AsSpan(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? (name[..space], number) : (name, null);

	/// <summary>
	/// The name of a new foe. After <c>Goblin</c>, or <c>Goblin 1</c>, comes <c>Goblin 2</c>, and a number that was given to one of them is
	/// not given again while a later one is there. A name that is typed with a number keeps it when it is free.
	/// </summary>
	private static string Next(TabletopStage stage, string name)
	{
		if (Family(name).Number is not null) return Numbered(stage.Tokens, name);
		var numbers = stage.Tokens.Select(token => Family(token.Name)).Where(token => token.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(token => token.Number ?? 1).ToList();
		return numbers.Count == 0 ? name : Numbered(stage.Tokens, $"{name} {numbers.Max() + 1}");
	}

	/// <summary>Takes a token off its stage.</summary>
	public ValueTask<Result<TabletopStage>> RemoveAsync(AnySharpObject actor, TabletopStage at, string token) => WithTokenAsync(actor, at, token, false, async (change, found) =>
	{
		change.Happened.Add(change.Act(TabletopVerbs.Remove, found));
		await change.TellAsync($"{found.Name} is gone.", found, drawn: true);
		await TakeOffAsync(change, found);
		return change.Stage;
	});

	/// <summary>Takes a token off the stage of a change. The turn passes on when it was its own.</summary>
	private static async ValueTask TakeOffAsync(Change change, TabletopToken found)
	{
		var before = change.Stage;
		var stage = before.Turn == found.Id ? Next(before) : before;
		var turned = stage.Turn is not null && stage.Turn != before.Turn;
		change.Stage = stage with
		{
			Tokens = [.. stage.Tokens.Where(each => each.Id != found.Id).Select(each => each.Targets.Contains(found.Id) ? each with { Targets = each.Targets.Remove(found.Id) } : each)],
			Turn = stage.Turn == found.Id ? null : stage.Turn,
		};
		if (!turned) return;
		// Whoever sees the token whose turn begins hears of it, whether or not they saw the one that is gone.
		change.Secret &= change.Stage.Token(change.Stage.Turn)?.Hidden == true;
		await TurnAsync(change);
	}

	/// <summary>
	/// Puts a token on a square, whatever the rules say: past walls, out of turn and beside others. While tokens take turns, what a walk
	/// there costs is counted when there is one. On another stage of the tabletop it keeps its number, and its player is told
	/// where it is.
	/// </summary>
	/// <returns>The stage it is on then.</returns>
	public async ValueTask<Result<TabletopStage>> PlaceAsync(AnySharpObject actor, TabletopStage at, string token, int x, int y, string? to = null) =>
		await WithTokenAsync(actor, at, token, false, (change, found) => to is null || to == at.Id ? PutAsync(change, found, x, y) : SendAsync(change, found, to, x, y)) switch
		{
			Error<string> error => error,
			_ => store.Get(at.Tabletop)?.Stage(to ?? at.Id) is { } after ? after : new Error<string>(NoStage),
		};

	private async ValueTask<Result<TabletopStage>> PutAsync(Change change, TabletopToken found, int x, int y)
	{
		var stage = change.Stage;
		if ((await grounds.AroundAsync(stage, x, y))?.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));
		var cost = 0.0;
		if (stage.InTurns && await grounds.AroundAsync(stage, found.X, found.Y) is { } board)
		{
			var passes = await grounds.PassesAsync(stage, board, found.Character is { } character ? await rules.ObjectAsync(character) : null);
			if (board.Reach(found.X, found.Y, (await SizedAsync(stage, found)).Size ?? 1, TabletopBoard.FurthestWalk, true, passes).TryGetValue((x, y), out var step)) cost = step.Cost;
		}
		change.Happened.Add(change.Act(TabletopVerbs.Place, found, ("from", Text(found.X, found.Y)), ("to", Text(x, y)), ("left", "")));
		change.Stage = stage.With(found with { X = x, Y = y, Moved = stage.InTurns ? found.Moved + cost : 0 });
		await change.TellAsync($"{found.Name} is at {Text(x, y)}.", found, drawn: true);
		return change.Stage;
	}

	private async ValueTask<Result<TabletopStage>> SendAsync(Change change, TabletopToken found, string to, int x, int y)
	{
		var from = change.Stage;
		if (change.Game.Stage(to) is not { } there) return change.Refuse(NoStage);
		if (there.Tokens.Length >= MostTokens) return change.Refuse($"A stage holds {MostTokens} tokens.");
		if (found.Character is { } own && there.Tokens.FirstOrDefault(each => each.Character == own) is { } other) return change.Refuse($"{other.Name} is already on {there.Name}.");
		if ((await grounds.AroundAsync(there, x, y))?.Ground.Place(x, y) is null) return change.Refuse(Nowhere(x, y));

		await change.TellAsync($"{found.Name} leaves.", found, drawn: true);
		await TakeOffAsync(change, found);
		var sent = found with { Name = Numbered(there.Tokens, found.Name), X = x, Y = y, Moved = 0, Order = null, Targets = [] };
		if (there.InTurns) sent = sent with { Order = await OrderAsync(there with { Tokens = there.Tokens.Add(sent) }, sent) };
		there = there with { Tokens = there.Tokens.Add(sent) };
		change.Game = change.Game.With(there);
		change.Happened.Add(new TabletopAct(TabletopVerbs.Place, change.Game, there, sent, change.Actor, [new("from", Text(found.X, found.Y)), new("to", Text(x, y)), new("left", from.Address)]));
		await change.TellAsync($"{sent.Name} is at {Text(x, y)}.", sent, drawn: true, also: sent.Character, at: change.Game.Stage(to));
		return change.Stage;
	}

	/// <summary>Walks a token to a square by the rules: round walls and shut doors, on its turn, as far as it can still go, unless a rule refuses.</summary>
	public ValueTask<Result<TabletopStage>> MoveAsync(AnySharpObject actor, TabletopStage at, string token, int x, int y) => WithTokenAsync(actor, at, token, true, async (change, found) =>
	{
		var stage = change.Stage;
		if ((found.X, found.Y) == (x, y)) return change.Refuse($"{found.Name} is already there.");
		if (await grounds.AroundAsync(stage, found.X, found.Y) is not { } board) return change.Refuse("The map of this stage is gone.");
		var sized = await SizedAsync(stage, found);
		var passes = await grounds.PassesAsync(stage, board, found.Character is { } character ? await rules.ObjectAsync(character) : null);
		if (!board.Reach(found.X, found.Y, sized.Size ?? 1, TabletopBoard.FurthestWalk, false, passes).TryGetValue((x, y), out var step)) return change.Refuse(NoWay(board, sized, x, y, passes));
		var left = await LeftAsync(stage, found);
		if (step.Cost > left)
			return change.Refuse($"That is {Squares(step.Cost)} away, and {found.Name} {(left > 0 ? $"has {Squares(left)} left" : "can't move any further")}{(stage.InTurns ? " this turn" : "")}.");
		if (await InTheWayAsync(stage, found, sized.Squares(x, y).ToHashSet()) is { } other) return change.Refuse($"{other.Name} stands there.");

		var act = change.Act(TabletopVerbs.Move, found, ("from", Text(found.X, found.Y)), ("to", Text(x, y)), ("cost", TabletopBoard.Text(step.Cost)), ("land", board.Ground.Place(x, y)?.Type ?? ""));
		if (await rules.RefusalAsync(act) is { } refused) return change.Refuse(refused);
		change.Happened.Add(act);
		change.Stage = stage.With(found with { X = x, Y = y, Moved = stage.InTurns ? found.Moved + step.Cost : 0 });
		await change.TellAsync($"{found.Name} moves to {Text(x, y)}.", found, drawn: true);
		return change.Stage;
	});

	/// <summary>Moves a token step by step, as directions say: <c>n</c>, <c>ne</c>. It stops nowhere on the way: one step that can't be taken, and it stays.</summary>
	public async ValueTask<Result<TabletopStage>> StepAsync(AnySharpObject actor, TabletopStage at, string token, IReadOnlyList<(int Dx, int Dy)> steps)
	{
		if (store.Get(at.Tabletop)?.Stage(at.Id) is not { } stage || stage.Token(token) is not { } found) return new Error<string>(NoStage);
		var (x, y) = (found.X, found.Y);
		if (await grounds.AroundAsync(stage, x, y) is not { } board) return new Error<string>("The map of this stage is gone.");
		var size = (await SizedAsync(stage, found)).Size ?? 1;
		var passes = await grounds.PassesAsync(stage, board, found.Character is { } character ? await rules.ObjectAsync(character) : null);
		foreach (var (dx, dy) in steps)
		{
			if (board.Blocked(x, y, dx, dy, size, false, passes) is { } why) return new Error<string>(why);
			(x, y) = (x + dx, y + dy);
		}
		return await MoveAsync(actor, at, token, x, y);
	}

	/// <summary>Why no walk leads to (x, y): what stops the one step there, for a square beside the token, or that there is no way.</summary>
	private static string NoWay(TabletopBoard board, TabletopToken token, int x, int y, Func<string, bool> passes)
	{
		var (dx, dy) = (x - token.X, y - token.Y);
		return (TabletopBoard.TooFar(dx, dy) ? $"That is further than anyone walks at once: {TabletopBoard.FurthestWalk} squares." : null)
			?? board.Refuses(x, y, false)
			?? (Library.Maps.MapSight.Distance(board.Ground.Space, dx, dy) == 1 ? board.Blocked(token.X, token.Y, dx, dy, token.Size ?? 1, false, passes) : null)
			?? $"There is no way there from where {token.Name} stands.";
	}

	/// <summary>The token another cannot end its walk on. A hidden one is not told to be there.</summary>
	private async ValueTask<TabletopToken?> InTheWayAsync(TabletopStage stage, TabletopToken mover, IReadOnlySet<(int X, int Y)> squares)
	{
		foreach (var other in stage.Tokens.Where(each => each.Id != mover.Id && !each.Hidden))
		{
			if ((await SizedAsync(stage, other)).Squares().Any(squares.Contains)) return other;
		}
		return null;
	}

	/// <summary>Takes targets for a token: these and no others. The rules are asked, unless a storyteller does it.</summary>
	public ValueTask<Result<TabletopStage>> TargetAsync(AnySharpObject actor, TabletopStage at, string token, IReadOnlyList<string> targets) =>
		WithTokenAsync(actor, at, token, false, async (change, found) =>
		{
			if (targets.Any(target => change.Stage.Token(target) is null)) return change.Refuse(NoToken);
			var act = change.Act(TabletopVerbs.Target, found, ("targets", string.Join(' ', targets.Select(target => $"{change.Stage.Address}/{target}"))));
			if (!change.Runs && await rules.RefusalAsync(act) is { } refused) return change.Refuse(refused);
			change.Happened.Add(act);
			return change.Stage.With(found with { Targets = [.. targets.Distinct().Take(MostOfEach)] });
		});

	/// <summary>Sets a bar of a token, or takes it away when <paramref name="bar"/> has a most of 0.</summary>
	public ValueTask<Result<TabletopStage>> BarAsync(AnySharpObject actor, TabletopStage at, string token, TabletopBar bar) =>
		WithTokenAsync(actor, at, token, false, async (change, found) =>
		{
			var at = Array.FindIndex([.. found.Bars], each => each.Name.Equals(bar.Name, StringComparison.OrdinalIgnoreCase));
			// A new one is written, and coloured, as whoever offers it has it.
			if (at < 0 && (await rules.OfferedBarsAsync(change.Stage)).FirstOrDefault(each => each.Bar.Name.Equals(bar.Name, StringComparison.OrdinalIgnoreCase)) is { } offered)
				bar = bar with { Name = offered.Bar.Name, Tone = bar.Tone ?? offered.Bar.Tone };
			if (at < 0 && found.Bars.Length >= MostOfEach) return change.Refuse($"A token has {MostOfEach} bars at most.");
			var bars = (at, bar.Max) switch
			{
				( < 0, <= 0) => found.Bars,
				( < 0, _) => found.Bars.Add(bar),
				(_, <= 0) => found.Bars.RemoveAt(at),
				_ => found.Bars.SetItem(at, bar with { Tone = bar.Tone ?? found.Bars[at].Tone }),
			};
			return change.Stage.With(found with { Bars = bars });
		});

	/// <summary>Gives a token a condition, or with <paramref name="has"/> false takes it away.</summary>
	public ValueTask<Result<TabletopStage>> ConditionAsync(AnySharpObject actor, TabletopStage at, string token, TabletopCondition condition, bool has) =>
		WithTokenAsync(actor, at, token, false, async (change, found) =>
		{
			var at = Array.FindIndex([.. found.Conditions], each => each.Name.Equals(condition.Name, StringComparison.OrdinalIgnoreCase));
			if (has == at >= 0) return change.Stage;
			if (has && found.Conditions.Length >= MostOfEach) return change.Refuse($"A token has {MostOfEach} conditions at most.");
			// It is written, and drawn, as the rules have it.
			if (has && (await rules.OfferedAsync(change.Stage)).FirstOrDefault(each => each.Name.Equals(condition.Name, StringComparison.OrdinalIgnoreCase)) is { } offered)
				condition = offered with { Hint = null, Command = null };
			return change.Stage.With(found with { Conditions = has ? found.Conditions.Add(condition) : found.Conditions.RemoveAt(at) });
		});

	/// <summary>What <see cref="SetTokenAsync"/> sets.</summary>
	public static readonly IReadOnlyList<string> TokenSettings = ["tone", "picture", "cutout", "scale", "name", "hidden", "size", "speed", "sight", "order", "character"];

	/// <summary>Sets one thing about a token; an empty value goes back to what the rules or the character say.</summary>
	public ValueTask<Result<TabletopStage>> SetTokenAsync(AnySharpObject actor, TabletopStage at, string token, string setting, string value, AnySharpObject? character = null) =>
		WithTokenAsync(actor, at, token, false, async (change, found) =>
		{
			var none = value.Length == 0;
			double? number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var given) && double.IsFinite(given) ? given : null;
			switch (setting)
			{
				case "tone": found = found with { Tone = none ? null : value }; break;
				case "picture" when none || TabletopJson.Picture(value) is not null: found = found with { Picture = TabletopJson.Picture(value) }; break;
				case "picture": return change.Refuse("A picture is an address that begins with https:// or with /.");
				case "cutout" when none: found = found with { Cutout = null }; break;
				case "cutout" when Yes(value) is { } cutout: found = found with { Cutout = cutout }; break;
				case "cutout": return change.Refuse("A picture stands out of the ring, 1, or it doesn't, 0.");
				case "scale" when none || number is >= TabletopJson.LeastScale and <= TabletopJson.MostScale: found = found with { Scale = (int?)number }; break;
				case "scale": return change.Refuse($"A picture is {TabletopJson.LeastScale} to {TabletopJson.MostScale} percent of its size.");
				case "name" when Unusable(value) is { } why: return change.Refuse(why);
				case "name" when Name(value) is { } name:
					if (change.Stage.Tokens.Any(each => each.Id != found.Id && each.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return change.Refuse($"Another token is called {name}.");
					found = found with { Name = name };
					break;
				case "name": return change.Refuse("What is the token called?");
				case "hidden" when Yes(value) is { } hidden:
					change.Secret = found.Hidden && hidden;
					found = found with { Hidden = hidden };
					change.Stage = change.Stage.With(found);
					if (!hidden) await change.TellAsync($"{found.Name} is at {Text(found.X, found.Y)}.", found, drawn: true);
					break;
				case "hidden": return change.Refuse("A token is hidden, 1, or it isn't, 0.");
				case "size" when none || number is >= 1 and <= TabletopJson.MostSize: found = found with { Size = (int?)number }; break;
				case "size": return change.Refuse($"A token is 1 to {TabletopJson.MostSize} squares wide.");
				case "speed" when none || number is >= 0: found = found with { Speed = number }; break;
				case "sight" when none || number is >= 0 and <= TabletopBoard.FurthestSight: found = found with { Range = (int?)number }; break;
				case "sight": return change.Refuse($"A token sees 0 to {TabletopBoard.FurthestSight} squares far.");
				case "order" when !change.Stage.InTurns: return change.Refuse("Nobody takes turns yet.");
				case "order" when none && change.Stage.Turn == found.Id: return change.Refuse($"It is {found.Name}'s turn. End it first.");
				case "order" when none || number is not null: found = found with { Order = number }; break;
				case "character" when none: found = found with { Character = null }; break;
				case "character" when character is not null && change.Stage.Tokens.FirstOrDefault(each => each.Id != found.Id && each.Character == character.Object().DBRef.ToString()) is { } there:
					return change.Refuse($"{character.Object().Name} is already on this stage, as {there.Name}.");
				case "character" when character is null: return change.Refuse("Which character?");
				case "character": found = found with { Character = character.Object().DBRef.ToString() }; break;
				case "speed" or "order": return change.Refuse($"Give the {setting} as a number.");
				default: return change.Refuse($"A token has {string.Join(", ", TokenSettings.SkipLast(1))} and {TokenSettings[^1]} to set.");
			}
			rules.Forget(at.Tabletop, found.Id);
			return change.Stage.With(found);
		});

	/// <summary>Points at a square, for everyone on the stage and everyone who looks at it.</summary>
	public async ValueTask<Result<TabletopStage>> PingAsync(AnySharpObject actor, TabletopStage at, int x, int y)
	{
		var who = actor.Object().DBRef.ToString();
		if (store.Get(at.Tabletop) is not { } game || game.Stage(at.Id) is not { } stage) return new Error<string>(NoStage);
		var looking = new HashSet<DBRef>();
		foreach (var each in live.Watching(stage.Address))
		{
			if (await rules.ObjectAsync(each.ToString()) is { } reader && await MayLookAsync(reader, stage)) looking.Add(each);
		}
		await live.PingAsync(stage.Address, x, y, actor.Object().Name, stage.Tokens.FirstOrDefault(token => token.Character == who)?.Tone, looking);
		foreach (var each in await OnAsync(stage))
		{
			if (each != who && DBRef.TryParse(each, out var dbref)) await live.TellAsync(stage.Address, dbref!.Value, TabletopNotice.Source(stage), $"{actor.Object().Name} points at {Text(x, y)}.", true);
		}
		return stage;
	}

	private static string Nowhere(int x, int y) => $"Nothing is painted at {Text(x, y)}.";

	private static string Text(int x, int y) => string.Create(CultureInfo.InvariantCulture, $"{x},{y}");

	private static string Squares(double number) => number == 1 ? "1 square" : $"{TabletopBoard.Text(number)} squares";
}
