using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>The people of a tabletop, and who may open which stage.</summary>
public sealed partial class TabletopService
{
	/// <summary>Starts a tabletop with <paramref name="storyteller"/> as its storyteller.</summary>
	public async ValueTask<Result<TabletopGame>> CreateAsync(AnySharpObject storyteller, string name)
	{
		if (Name(name) is not { } called) return new Error<string>("What is the tabletop called?");
		var who = storyteller.Object().DBRef.ToString();
		var game = new TabletopGame(store.NewId(), called) { Seats = [new TabletopSeat(who, TabletopPart.Storyteller)] };
		await store.PutAsync(game);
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

	/// <summary>Lets someone at the tabletop open a stage whether or not they have a token there, or no longer.</summary>
	public ValueTask<Result<TabletopStage>> StageMemberAsync(AnySharpObject actor, TabletopStage at, AnySharpObject person, bool may) => OnStageAsync(actor, at, change =>
	{
		var who = person.Object().DBRef.ToString();
		if (may && change.Game.Part(who) is null) return ValueTask.FromResult<Result<TabletopStage>>(change.Refuse($"{person.Object().Name} has no part in {change.Game.Name}."));
		var stage = change.Stage with { Members = may ? change.Stage.Members.Add(who) : change.Stage.Members.Remove(who) };
		if (stage.Members.Count != change.Stage.Members.Count) change.Happened.Add(change.Act(TabletopVerbs.Member, null, ("person", who), ("part", may ? "member" : "none")));
		return ValueTask.FromResult<Result<TabletopStage>>(stage);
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
			_ => game with { Seats = game.Seats.RemoveAll(seat => seat.Character == who) },
		};
		foreach (var stage in game.Stages)
		{
			var after = stage;
			if (part != TabletopPart.Storyteller && stage.Storyteller == who && game.Storytellers.FirstOrDefault() is { } next) after = after with { Storyteller = next };
			if (part is null) after = after with { Members = after.Members.Remove(who) };
			if (after != stage) game = game.With(after);
		}
		change.Game = game;
		change.Happened.Add(new TabletopAct(TabletopVerbs.Member, game, null, null, change.Actor, [new("person", who), new("part", Word(part))]));
		if (who != change.Doer) change.Tell(who, part is null ? $"You are no longer at {game.Name}." : $"You are a {Word(part)} at {game.Name}.");
	}
}
