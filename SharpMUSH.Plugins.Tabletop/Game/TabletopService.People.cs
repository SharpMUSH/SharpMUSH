using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>The people of a tabletop, and the stage each of them is on.</summary>
public sealed partial class TabletopService
{
	/// <summary>Starts a tabletop with <paramref name="storyteller"/> as its storyteller, who plays at it from then on.</summary>
	public async ValueTask<Result<TabletopGame>> CreateAsync(AnySharpObject storyteller, string name)
	{
		if (Name(name) is not { } called) return new Error<string>("What is the tabletop called?");
		var who = storyteller.Object().DBRef.ToString();
		var game = new TabletopGame(store.NewId(), called) { Seats = [new TabletopSeat(who, TabletopPart.Storyteller)] };
		await store.PutAsync(game);
		await store.PlayAsync(who, game.Id);
		return game;
	}

	/// <summary>Ends a tabletop: it, its stages and their tokens are gone.</summary>
	public ValueTask<Result<TabletopGame>> EndAsync(AnySharpObject actor, string id) => OnGameAsync(actor, id, async change =>
	{
		foreach (var who in change.Game.Seats.Select(seat => seat.Character).Append(change.Doer).Distinct()) change.Tell(who, $"{change.Game.Name} is over.");
		await store.RemoveAsync(change.Game.Id);
		change.Over = true;
		return change.Game;
	});

	/// <summary>What <see cref="SetGameAsync"/> sets.</summary>
	public static readonly IReadOnlyList<string> GameSettings = ["name", "system", "rules", "open"];

	/// <summary>Sets one thing about a tabletop.</summary>
	/// <param name="actor">Who does it.</param>
	/// <param name="id">The tabletop.</param>
	/// <param name="setting">One of <see cref="GameSettings"/>.</param>
	/// <param name="value">What it is to be.</param>
	/// <param name="holder">The object with the house rules, for <c>rules</c>; null for none.</param>
	public ValueTask<Result<TabletopGame>> SetGameAsync(AnySharpObject actor, string id, string setting, string value, AnySharpObject? holder = null) => OnGameAsync(actor, id, change =>
	{
		if (setting is "system" or "rules") rules.Forget(change.Game.Id);
		return ValueTask.FromResult<Result<TabletopGame>>(setting switch
		{
			"name" when Name(value) is { } name => change.Game with { Name = name },
			"name" => change.Refuse("What is the tabletop called?"),
			"open" when Yes(value) is { } open => change.Game with { Open = open },
			"open" => change.Refuse("A tabletop is open for everyone to look at, 1, or it isn't, 0."),
			"system" => change.Game with { System = value.Length == 0 ? null : value },
			"rules" => change.Game with { Rules = holder?.Object().DBRef.ToString() },
			_ => change.Refuse($"A tabletop has {string.Join(", ", GameSettings.SkipLast(1))} and {GameSettings[^1]} to set."),
		});
	});

	/// <summary>A setting that is on or off; null when it is neither.</summary>
	private static bool? Yes(string value) => value.ToLowerInvariant() switch { "1" or "yes" or "on" => true, "0" or "no" or "off" or "" => false, _ => null };

	/// <summary>Gives someone their part in a tabletop, or with null takes them off it.</summary>
	public ValueTask<Result<TabletopGame>> MemberAsync(AnySharpObject actor, string id, AnySharpObject person, TabletopPart? part) => OnGameAsync(actor, id, change =>
	{
		var who = person.Object().DBRef.ToString();
		var was = change.Game.Part(who);
		if (was == TabletopPart.Storyteller && part != was && change.Game.Storytellers.Count() == 1)
			return ValueTask.FromResult<Result<TabletopGame>>(change.Refuse("A tabletop needs a storyteller. Make someone else one first, or end it."));
		if (was != part) Seat(change, who, part);
		return ValueTask.FromResult<Result<TabletopGame>>(change.Game);
	});

	/// <summary>The word for a part, as commands take it.</summary>
	public static string Word(TabletopPart? part) => part?.ToString().ToLowerInvariant() ?? "none";

	private static void Seat(Change change, string who, TabletopPart? part)
	{
		var game = change.Game;
		var was = game.Part(who);
		game = (was, part) switch
		{
			(null, { } now) => game with { Seats = game.Seats.Add(new TabletopSeat(who, now)) },
			(_, { } now) => game with { Seats = [.. game.Seats.Select(seat => seat.Character == who ? seat with { Part = now } : seat)] },
			_ => game with { Seats = game.Seats.RemoveAll(seat => seat.Character == who), Places = game.Places.Remove(who) },
		};
		foreach (var stage in game.Stages)
		{
			var after = stage;
			if (part != TabletopPart.Storyteller && stage.Storyteller == who && game.Storytellers.FirstOrDefault() is { } next) after = after with { Storyteller = next };
			if (part is null) after = after with { Called = after.Called.Remove(who) };
			if (after != stage) game = game.With(after);
		}
		change.Game = game;
		change.Happened.Add(new TabletopAct(TabletopVerbs.Member, game, null, null, change.Actor, [new("person", who), new("part", Word(part))]));
		if (part is null) change.Leaving.Add(who);
		else if (was is null) change.Joining.Add(who);
		if (who != change.Doer) change.Tell(who, part is null ? $"You are no longer at {game.Name}." : $"You are a {Word(part)} at {game.Name}.");
	}

	/// <summary>The tabletop someone plays at; null for none.</summary>
	public TabletopGame? PlayingAt(DBRef character) => store.Playing(character.ToString()) is { } id ? store.Get(id) : null;

	public TabletopStage? PlaceOf(DBRef character) => PlayingAt(character) is { } game ? PlaceOf(character, game) : null;

	/// <summary>The stage someone is on at one tabletop; null for none.</summary>
	public static TabletopStage? PlaceOf(DBRef character, TabletopGame game) => game.Stage(game.Places.GetValueOrDefault(character.ToString()));

	/// <summary>
	/// Puts someone on a stage, and has them play at its tabletop. With <paramref name="later"/>, someone who plays at another tabletop at the
	/// moment stays there, and finds the stage when they come back to this one. Someone else's doing lets them come back to the stage later.
	/// </summary>
	public ValueTask<Result<TabletopStage>> FocusAsync(AnySharpObject actor, AnySharpObject person, TabletopStage at, bool later = false) => OnStageAsync(actor, at, async change =>
	{
		await FocusAsync(change, person.Object().DBRef.ToString(), change.Stage, later);
		return change.Stage;
	});

	/// <summary>Has someone play at a tabletop, on the stage they were on when they left it.</summary>
	public ValueTask<Result<TabletopGame>> FocusAsync(AnySharpObject actor, AnySharpObject person, TabletopGame game) => OnGameAsync(actor, game.Id, change =>
	{
		var who = person.Object().DBRef.ToString();
		change.Playing.Add(who);
		if (change.Game.Places.GetValueOrDefault(who) is { } stage) change.Shown.Add((who, stage));
		return ValueTask.FromResult<Result<TabletopGame>>(change.Game);
	});

	/// <summary>Takes someone off the stage they are on at the tabletop they play at. They still play there.</summary>
	public ValueTask<Result<TabletopGame>> UnfocusAsync(AnySharpObject actor, AnySharpObject person)
	{
		if (PlayingAt(person.Object().DBRef) is not { } game) return ValueTask.FromResult<Result<TabletopGame>>(new Error<string>($"{person.Object().Name} plays at no tabletop."));
		return OnGameAsync(actor, game.Id, change =>
		{
			var who = person.Object().DBRef.ToString();
			if (change.Game.Stage(change.Game.Places.GetValueOrDefault(who)) is not { } left) return ValueTask.FromResult<Result<TabletopGame>>(change.Game);
			change.Game = change.Game with { Places = change.Game.Places.Remove(who) };
			change.Happened.Add(new TabletopAct(TabletopVerbs.Focus, change.Game, null, null, actor, [new("person", who), new("left", left.Address)]));
			return ValueTask.FromResult<Result<TabletopGame>>(change.Game);
		});
	}

	private async ValueTask FocusAsync(Change change, string who, TabletopStage stage, bool later)
	{
		var from = change.Game.Places.GetValueOrDefault(who);
		var elsewhere = later && store.Playing(who) is { } playing && playing != change.Game.Id && store.Get(playing) is not null;
		if (!elsewhere) change.Playing.Add(who);
		if (!elsewhere) change.Shown.Add((who, stage.Id));
		if (who != change.Doer && change.Game.Part(who) != TabletopPart.Storyteller && change.Game.Stage(stage.Id) is { } now && !now.Called.Contains(who))
			change.Game = change.Game.With(now with { Called = now.Called.Add(who) });
		if (from == stage.Id) return;
		if (!elsewhere) await change.TellAsync($"{(await rules.ObjectAsync(who))?.Object().Name ?? "Someone"} is here.", drawn: true, at: stage);
		change.Game = change.Game with { Places = change.Game.Places.SetItem(who, stage.Id) };
		change.Happened.Add(new TabletopAct(TabletopVerbs.Focus, change.Game, stage, null, change.Actor, [new("person", who), new("left", change.Game.Stage(from)?.Address ?? "")]));
	}
}
