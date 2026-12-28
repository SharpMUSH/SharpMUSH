using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>The stages of a tabletop: setting up a map, copying one that is set up, and what is set about it.</summary>
public sealed partial class TabletopService
{
	/// <summary>The most characters the name of a stage has.</summary>
	public const int MostStageName = 30;

	private static string? BadStageName(TabletopGame game, string name, string? own = null) =>
		name.Length is 0 or > MostStageName ? $"A stage's name has 1 to {MostStageName} characters."
		: name.Contains(':') ? "A stage's name can't hold a colon."
		: Unusable(name) ?? (game.Stages.Any(stage => stage.Id != own && stage.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? $"There is a stage called {name} already." : null);

	/// <summary>The stage made with the next number of the tabletop, run by <paramref name="change"/>'s actor when they are a storyteller there.</summary>
	private static TabletopStage Add(Change change, TabletopStage stage)
	{
		var number = change.Game.Staged + 1;
		stage = stage with
		{
			Tabletop = change.Game.Id,
			Id = number.ToString(CultureInfo.InvariantCulture),
			Storyteller = change.Game.Part(change.Doer) == TabletopPart.Storyteller ? change.Doer : change.Game.Storytellers.FirstOrDefault() ?? change.Doer,
		};
		change.Game = change.Game with { Staged = number, Stages = change.Game.Stages.Add(stage) };
		// The first stage is where its storyteller begins.
		if (change.Game.Part(change.Doer) is not null && !change.Game.Places.ContainsKey(change.Doer))
			change.Game = change.Game with { Places = change.Game.Places.SetItem(change.Doer, stage.Id) };
		return stage;
	}

	private async ValueTask<Result<TabletopStage>> MadeAsync(AnySharpObject actor, string id, Func<Change, ValueTask<Result<TabletopStage>>> make)
	{
		string? made = null;
		return await ChangeAsync(actor, id, null, async change =>
		{
			switch (await make(change))
			{
				case Error<string> error: return error;
				case TabletopStage stage: made = stage.Id; break;
			}
			return null;
		}) switch
		{
			Error<string> error => error,
			TabletopGame game when game.Stage(made) is { } stage => stage,
			_ => new Error<string>(NoStage),
		};
	}

	/// <summary>Sets up a level of a stored map for play. Players don't see it until they are brought there, have a token on it, or it is opened.</summary>
	public ValueTask<Result<TabletopStage>> AddStageAsync(AnySharpObject actor, string id, string name, AnySharpObject map, int level, string? reality) => MadeAsync(actor, id, change => ValueTask.FromResult(Made(change, name, map, level, reality)));

	private Result<TabletopStage> Made(Change change, string name, AnySharpObject map, int level, string? reality)
	{
		if (change.Game.Stages.Length >= MostStages) return change.Refuse($"A tabletop has {MostStages} stages at most.");
		if (BadStageName(change.Game, name) is { } why) return change.Refuse(why);
		if (maps.Map(map.Object().DBRef) is not { } record || record.Space == Library.API.MapSpaces.Graph) return change.Refuse("A stage needs a map painted on a grid, and that one isn't.");
		if (!record.Levels.Contains(level) && record.Realities?.Any(own => own.Layer == reality && own.Levels.Contains(level)) != true)
			return change.Refuse($"Nothing is painted on level {level} of that map.");
		return Add(change, new TabletopStage(change.Game.Id, "", name, map.Object().DBRef.ToString(), level, change.Doer) { Reality = reality });
	}

	/// <summary>
	/// Copies a stage as it is set up, for a session to be played on the copy: its doors, settings and tokens, and with
	/// <paramref name="characters"/> the characters' tokens too. Nobody has had a turn on the copy, nobody was brought to it, and it isn't
	/// open.
	/// </summary>
	/// <param name="actor">Who does it, and runs the copy when they are a storyteller of its tabletop.</param>
	/// <param name="source">The stage.</param>
	/// <param name="id">The tabletop the copy belongs to, the stage's own or another.</param>
	/// <param name="name">What the copy is called; empty for the next free name like the stage's own.</param>
	/// <param name="characters">Whether the characters' tokens are copied.</param>
	public ValueTask<Result<TabletopStage>> CopyStageAsync(AnySharpObject actor, TabletopStage source, string id, string name, bool characters) => MadeAsync(actor, id, change =>
	{
		if (change.Game.Stages.Length >= MostStages) return Refused($"A tabletop has {MostStages} stages at most.");
		if (name.Length == 0) name = Free(change.Game, source.Name);
		if (BadStageName(change.Game, name) is { } why) return Refused(why);

		var numbers = new Dictionary<string, string>();
		var tokens = new List<TabletopToken>();
		foreach (var token in source.Tokens.Where(token => characters || token.Character is null))
		{
			var copy = NewToken(change, token with { Moved = 0, Order = null });
			numbers[token.Id] = copy.Id;
			tokens.Add(copy);
		}
		var made = Add(change, source with
		{
			Name = name,
			Round = 0,
			Turn = null,
			Open = false,
			Scene = null,
			Called = [],
			Tokens = [.. tokens.Select(token => token with { Targets = [.. token.Targets.Where(numbers.ContainsKey).Select(target => numbers[target])] })],
		});
		foreach (var who in made.Tokens.Select(token => token.Character).OfType<string>().Where(who => change.Game.Part(who) is null).Distinct()) Seat(change, who, TabletopPart.Player);
		return ValueTask.FromResult<Result<TabletopStage>>(made);

		ValueTask<Result<TabletopStage>> Refused(string why) => ValueTask.FromResult<Result<TabletopStage>>(change.Refuse(why));
	});

	/// <summary>A name like <paramref name="name"/> that no stage has: <c>crypt 2</c>.</summary>
	private static string Free(TabletopGame game, string name)
	{
		var number = 2;
		while (game.Stages.Any(stage => stage.Name.Equals(Numbered(), StringComparison.OrdinalIgnoreCase))) number++;
		return Numbered();

		string Numbered()
		{
			var after = $" {number}";
			return name[..Math.Min(name.Length, MostStageName - after.Length)].TrimEnd() + after;
		}
	}

	/// <summary>Takes a stage off the tabletop, with its tokens and doors. The map stays as it is.</summary>
	public ValueTask<Result<TabletopGame>> RemoveStageAsync(AnySharpObject actor, TabletopStage at) => ChangeAsync(actor, at.Tabletop, at.Id, change =>
	{
		var stage = change.Stage;
		foreach (var who in On(change.Game, stage).Where(who => who != change.Doer)) change.Tell(who, "This stage is gone.", stage);
		change.Game = change.Game with
		{
			Stages = change.Game.Stages.RemoveAll(each => each.Id == stage.Id),
			Places = change.Game.Places.RemoveRange(change.Game.Places.Where(place => place.Value == stage.Id).Select(place => place.Key)),
		};
		return ValueTask.FromResult<Error<string>?>(null);
	});

	/// <summary>What <see cref="SetStageAsync"/> sets.</summary>
	public static readonly IReadOnlyList<string> StageSettings = ["name", "storyteller", "sight", "range", "open", "scene"];

	/// <summary>Sets one thing about a stage.</summary>
	public ValueTask<Result<TabletopStage>> SetStageAsync(AnySharpObject actor, TabletopStage at, string setting, string value, AnySharpObject? storyteller = null) => OnStageAsync(actor, at, change =>
		ValueTask.FromResult(Set(change, setting, value, storyteller)));

	private static Result<TabletopStage> Set(Change change, string setting, string value, AnySharpObject? storyteller)
	{
		var stage = change.Stage;
		switch (setting)
		{
			case "name" when BadStageName(change.Game, value, stage.Id) is { } why: return change.Refuse(why);
			case "name": return stage with { Name = value };
			case "storyteller" when storyteller?.Object().DBRef.ToString() is { } who:
				return change.Game.Part(who) == TabletopPart.Storyteller ? stage with { Storyteller = who }
					: change.Refuse($"{storyteller.Object().Name} isn't a storyteller of this tabletop.");
			case "storyteller": return change.Refuse("Who runs the stage?");
			case "sight" when Yes(value) is { } sees: return stage with { Sight = sees };
			case "sight": return change.Refuse("Players see only what their tokens see, 1, or everything, 0.");
			case "range" when int.TryParse(value, out var range) && range is >= 0 and <= TabletopBoard.FurthestSight: return stage with { Range = range };
			case "range": return change.Refuse($"Tokens see 0 to {TabletopBoard.FurthestSight} squares far.");
			case "open" when Yes(value) is { } open: return stage with { Open = open };
			case "open": return change.Refuse("A stage is open for everyone at the tabletop to go to, 1, or it isn't, 0.");
			case "scene" when value.Length == 0: return stage with { Scene = null };
			case "scene" when value.Length <= 12 && value.All(char.IsAsciiDigit): return stage with { Scene = value };
			case "scene": return change.Refuse("Give the number of the scene, as +scene lists it.");
			default: return change.Refuse($"A stage has {string.Join(", ", StageSettings.SkipLast(1))} and {StageSettings[^1]} to set.");
		}
	}
}
