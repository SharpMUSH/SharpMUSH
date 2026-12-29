using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Plugins.Tabletop.Rules;

/// <summary>What the rules say of a token, beside what the storyteller gave it.</summary>
public sealed record TabletopSheet(ImmutableArray<TabletopBar> Bars, ImmutableArray<TabletopCondition> Conditions, int? Size, string? Picture)
{
	public static readonly TabletopSheet Empty = new([], [], null, null);

	/// <summary>Whether the picture stands out of the ring, and how large it is there, in percent.</summary>
	public bool? Cutout { get; init; }

	/// <inheritdoc cref="Cutout"/>
	public int? Scale { get; init; }
}

/// <summary>A bar tokens may be given.</summary>
/// <param name="Bar">The bar, as a token gets it.</param>
/// <param name="New">Whether every new token gets it that has no such bar from the rules.</param>
public sealed record TabletopOfferedBar(TabletopBar Bar, bool New);

/// <summary>
/// Everyone who has a say in a tabletop's rules, asked in one order: an attribute on the stage's map, one on the object with the
/// tabletop's house rules, the softcode packages in the plugin's slots, and the C# plugins with an <see cref="ITabletopRules"/>.
/// The tabletop itself knows no game system.
/// </summary>
/// <remarks>
/// Each is given the same values by name: <c>act</c> (the question asked or what is done), <c>who</c> (whose doing it is, an objid),
/// <c>tabletop</c>, <c>stage</c> and <c>token</c> (full addresses, empty when it is about none), <c>character</c> (the token's) and
/// <c>storyteller</c> (the stage's), as objids; and then the details, by the names <see cref="TabletopVerbs"/> has for them.
/// <list type="table">
///   <item><term><c>tabletop/system</c></term><description>Answers questions (<see cref="TabletopQuestions"/>). One package does, the tabletop's own; an attribute <c>TABLETOP`SYSTEM`&lt;question&gt;</c> answers before it.</description></item>
///   <item><term><c>tabletop/check</c></term><description>May refuse what someone does. Every package is asked, after the attributes <c>TABLETOP`CHECK`&lt;verb&gt;</c>, until one refuses.</description></item>
///   <item><term><c>tabletop/event</c></term><description>Runs commands when something happened, after the attributes <c>TABLETOP`EVENT`&lt;verb&gt;</c>.</description></item>
///   <item><term><c>tabletop/action</c></term><description>Gives the chosen token buttons, after the attributes <c>TABLETOP`ACTION</c>.</description></item>
///   <item><term><c>tabletop/bars</c>, <c>tabletop/conditions</c></term><description>Add to what tokens are offered. Every package is asked, after the question of the same name, and the first to bring a name says what it is.</description></item>
///   <item><term><c>tabletop/people</c></term><description>Says who is on which stage: the tabletop keeps nothing of it. It is given <c>act</c>, <c>who</c> and <c>tabletop</c> alone.</description></item>
/// </list>
/// The C# plugins are asked for late, because their rules are free to read the tabletops, which are made with this.
/// </remarks>
public sealed class TabletopRuleBook(TabletopStore store, ISoftcodeSlots slots, IMediator mediator, IAttributeService attributes, Lazy<IEnumerable<ITabletopRules>> plugins, TimeProvider clock, ILogger<TabletopRuleBook> logger)
{
	public const string SystemSlot = "tabletop/system", CheckSlot = "tabletop/check", EventSlot = "tabletop/event", ActionSlot = "tabletop/action", PeopleSlot = "tabletop/people",
		BarsSlot = "tabletop/bars", ConditionsSlot = "tabletop/conditions";

	/// <summary>How long an answer about a token or a kind of land is good for, when nothing says it changed.</summary>
	private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);

	private const int KeptProblems = 10;

	private readonly ConcurrentDictionary<(string Game, string Stage, string Question, string? Token, string? Detail), (DateTimeOffset Until, string? Answer)> _answers = new();
	private readonly ConcurrentDictionary<string, ImmutableList<string>> _problems = new();

	/// <summary>What went wrong with the rules of a tabletop lately, the newest first.</summary>
	public IReadOnlyList<string> Problems(string stage) => _problems.GetValueOrDefault(stage) ?? [];

	/// <summary>
	/// The tabletop whose rules are being asked by the code that runs now. A rule that changed the tabletop it is asked about would wait
	/// for itself for ever, so the change is refused instead.
	/// </summary>
	private static readonly AsyncLocal<Asking?> Asked = new();

	/// <summary>A rule being asked, and the one whose code led to it. A check asks no question.</summary>
	private sealed record Asking(string Game, string? Stage, string? Question, string? Token, string? Detail, Asking? Outer)
	{
		public IEnumerable<Asking> All()
		{
			for (var each = this; each is not null; each = each.Outer) yield return each;
		}
	}

	private static IEnumerable<Asking> AskedNow => Asked.Value?.All() ?? [];

	/// <summary>What <see cref="PeopleSlot"/> is asked: who is on which stage of a tabletop, and where one person is.</summary>
	private const string People = "people", Person = "person";

	/// <summary>
	/// The people of a tabletop who are on a stage, and its address, as softcode has it: <c>#12:170/5/2</c>, with spaces between. When several
	/// packages know of one person, the first of them is right.
	/// </summary>
	public async ValueTask<IReadOnlyDictionary<string, string>> PeopleAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		var people = new Dictionary<string, string>();
		// Softcode that asks who is on a stage while it says so is not told.
		if (AskedNow.Any(each => each.Question == People) || await ObjectAsync(game.Storytellers.FirstOrDefault() ?? God, cancellationToken) is not { } asker) return people;
		Asked.Value = new Asking(game.Id, null, People, null, null, Asked.Value);
		await foreach (var answer in slots.RunAsync(PeopleSlot, asker, [new("act", People), new("who", ""), new("tabletop", game.Id)], cancellationToken: cancellationToken))
		{
			if (answer.Answer is Error<string> error) Problem(game.Id, error.Value);
			foreach (var each in answer.Answer is string text ? text.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [])
			{
				if (each.Split('/', 2) is [var who, var stage]) people.TryAdd(who, stage);
			}
		}
		return people;
	}

	private const string God = "#1";

	/// <summary>The address of the stage someone is on, or of the tabletop they play at without being on a stage, as softcode has it; null for none.</summary>
	public async ValueTask<string?> PlaceAsync(AnySharpObject person, CancellationToken cancellationToken = default)
	{
		await foreach (var answer in slots.RunAsync(PeopleSlot, person, [new("act", Person), new("who", person.Object().DBRef.ToString()), new("tabletop", "")], cancellationToken: cancellationToken))
		{
			switch (answer.Answer)
			{
				case string { Length: > 0 } text: return text;
				case Error<string> error: logger.LogInformation("Where {Person} plays: {Problem}", person.Object().DBRef, error.Value); break;
			}
		}
		return null;
	}

	/// <summary>Whether the code that runs now is a rule being asked about this tabletop.</summary>
	public bool IsAsked(string stage) => AskedNow.Any(each => each.Game == stage);

	/// <summary>
	/// Whether the code that runs now is a rule that says how large or how far-sighted a token of this tabletop is. What it sees of the
	/// tabletop is worked out without asking for either, or it would ask itself for ever.
	/// </summary>
	public bool IsAskedOfSight(string stage) => AskedNow.Any(each => each.Game == stage && each.Question is TabletopQuestions.Token or TabletopQuestions.Sight);

	/// <summary>The attributes on a map, or on the object with the house rules, that bring rules, by name.</summary>
	public async ValueTask<IReadOnlyList<string>> OnAsync(string objid, CancellationToken cancellationToken = default) =>
		await ObjectAsync(objid, cancellationToken) is { } holder
			&& await attributes.GetAttributePatternAsync(holder, holder, "TABLETOP`**", false, IAttributeService.AttributePatternMode.Wildcard) is SharpAttribute[] found
			? [.. found.Where(attribute => attribute.Value.Text.Length > 0).Select(attribute => attribute.LongName!).Order(StringComparer.Ordinal)]
			: [];

	/// <summary>The package that answers for a tabletop: its own choice, or the first in the slot; null when none does.</summary>
	public async ValueTask<string?> SystemAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		var packages = await slots.PackagesAsync(SystemSlot, cancellationToken);
		return packages.FirstOrDefault(package => package == game.System) ?? packages.FirstOrDefault();
	}

	/// <summary>
	/// The answer to a question of the rules, null when nobody has one. An answer is remembered for some seconds, but for
	/// <see cref="TabletopQuestions.Order"/>, which is rolled every time.
	/// </summary>
	public async ValueTask<string?> AskAsync(string question, TabletopStage stage, TabletopToken? token = null, string? detail = null, CancellationToken cancellationToken = default)
	{
		var key = (stage.Tabletop, stage.Id, question, token?.Id, detail);
		var remembered = question != TabletopQuestions.Order;
		if (remembered && _answers.TryGetValue(key, out var known) && known.Until > clock.GetUtcNow()) return known.Answer;
		// A rule that asks for its own answer while it works it out has none yet.
		if (AskedNow.Any(each => (each.Game, each.Stage, each.Question, each.Token, each.Detail) == key)) return null;
		var answer = await FindAsync(question, stage, token, detail, cancellationToken);
		if (remembered) _answers[key] = (clock.GetUtcNow() + Fresh, answer);
		return answer;
	}

	private async ValueTask<string?> FindAsync(string question, TabletopStage stage, TabletopToken? token, string? detail, CancellationToken cancellationToken)
	{
		// What an async method sets is as it was again for whoever called it.
		Asked.Value = new Asking(stage.Tabletop, stage.Id, question, token?.Id, detail, Asked.Value);
		var game = store.Get(stage.Tabletop) ?? new TabletopGame(stage.Tabletop, "");
		if (await PlayerAsync(stage, token, cancellationToken) is { } player)
		{
			var arguments = Arguments(question, player, game, stage, token, detail is null ? [] : [new("land", detail)]);
			if (question == TabletopQuestions.Cost && detail is not null && Kept(await RunAsync(stage.Map, $"MAP`LEGEND`{detail.ToUpperInvariant()}`COST", player, arguments, cancellationToken)) is { } painted) return painted;
			foreach (var holder in Holders(game, stage))
			{
				if (Kept(await RunAsync(holder, $"TABLETOP`SYSTEM`{question.ToUpperInvariant()}", player, arguments, cancellationToken)) is { } own) return own;
			}
			if (await SystemAsync(game, cancellationToken) is { } package)
			{
				await foreach (var answer in slots.RunAsync(SystemSlot, player, arguments, package, cancellationToken))
				{
					if (Kept(answer.Answer) is { } said) return said;
				}
			}
		}
		foreach (var rules in plugins.Value)
		{
			if (await rules.AnswerAsync(question, game, stage, token, detail, cancellationToken) is { Length: > 0 } said) return said;
		}
		return null;

		string? Kept(SoftcodeAnswer answer)
		{
			switch (answer)
			{
				case string { Length: > 0 } text: return text;
				case Error<string> error: Problem(stage.Tabletop, error.Value); break;
			}
			return null;
		}
	}

	/// <summary>Whose doing a question about a token is: its character's, or the storyteller's when it has none.</summary>
	private async ValueTask<AnySharpObject?> PlayerAsync(TabletopStage stage, TabletopToken? token, CancellationToken cancellationToken) =>
		(token?.Character is { } character ? await ObjectAsync(character, cancellationToken) : null) ?? await ObjectAsync(stage.Storyteller, cancellationToken)
		?? await ObjectAsync(stage.Map, cancellationToken);

	/// <summary>The object an objid names; null when it is gone.</summary>
	public async ValueTask<AnySharpObject?> ObjectAsync(string objid, CancellationToken cancellationToken = default) =>
		DBRef.TryParse(objid, out var dbref) && await mediator.Send(new GetObjectNodeQuery(dbref!.Value), cancellationToken) is AnySharpObject found ? found : null;

	/// <summary>The objects whose attributes are rules, in the order they are asked: the stage's map, and the one with the house rules.</summary>
	private static IEnumerable<string> Holders(TabletopGame game, TabletopStage? stage) => new[] { stage?.Map, game.Rules }.OfType<string>().Distinct();

	private async ValueTask<SoftcodeAnswer> RunAsync(string holder, string attribute, AnySharpObject enactor, IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken) =>
		await ObjectAsync(holder, cancellationToken) is { } found ? await slots.RunAttributeAsync(found, attribute, enactor, arguments, cancellationToken) : new NotFound();

	/// <summary>A question whose answer is a number; null when nobody has one, or it is not one.</summary>
	public async ValueTask<double?> NumberAsync(string question, TabletopStage stage, TabletopToken? token = null, string? detail = null, CancellationToken cancellationToken = default)
	{
		if (await AskAsync(question, stage, token, detail, cancellationToken) is not { } answer) return null;
		if (double.TryParse(answer, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) return number;
		Problem(stage.Tabletop, $"The rules answered the question {question} with \"{answer}\", which is no number.");
		return null;
	}

	public async ValueTask<TabletopDiagonal> DiagonalAsync(TabletopStage stage, CancellationToken cancellationToken = default)
	{
		switch (await AskAsync(TabletopQuestions.Diagonal, stage, cancellationToken: cancellationToken))
		{
			case null or "one": return TabletopDiagonal.One;
			case "alternate": return TabletopDiagonal.Alternate;
			case "none": return TabletopDiagonal.None;
			case var other:
				Problem(stage.Tabletop, $"The rules answered the question diagonal with \"{other}\", which is none of one, alternate and none.");
				return TabletopDiagonal.One;
		}
	}

	/// <summary>What the kinds of land in <paramref name="types"/> cost to enter, but for those that cost 1.</summary>
	public async ValueTask<IReadOnlyDictionary<string, double>> CostsAsync(TabletopStage stage, IEnumerable<string> types, CancellationToken cancellationToken = default)
	{
		var costs = new Dictionary<string, double>();
		foreach (var type in types)
		{
			if (await NumberAsync(TabletopQuestions.Cost, stage, detail: type, cancellationToken: cancellationToken) is { } cost and >= 0) costs[type] = cost;
		}
		return costs;
	}

	/// <summary>What the rules say of a token's bars, conditions, size and picture.</summary>
	public async ValueTask<TabletopSheet> SheetAsync(TabletopStage stage, TabletopToken token, CancellationToken cancellationToken = default)
	{
		if (await AskAsync(TabletopQuestions.Token, stage, token, cancellationToken: cancellationToken) is not { } answer) return TabletopSheet.Empty;
		try
		{
			return TabletopJson.Sheet(answer);
		}
		catch (JsonException problem)
		{
			Problem(stage.Tabletop, $"The rules answered the question token with JSON that can't be read: {problem.Message}");
			return TabletopSheet.Empty;
		}
	}

	/// <summary>A token's bars: what the rules say, with what the storyteller set in place of any of the same name, and after them.</summary>
	public async ValueTask<IEnumerable<TabletopBar>> BarsAsync(TabletopStage stage, TabletopToken token, CancellationToken cancellationToken = default) =>
		Merged((await SheetAsync(stage, token, cancellationToken)).Bars, token.Bars, bar => bar.Name);

	/// <summary>A token's conditions, put together as its bars are.</summary>
	public async ValueTask<IEnumerable<TabletopCondition>> ConditionsAsync(TabletopStage stage, TabletopToken token, CancellationToken cancellationToken = default) =>
		Merged((await SheetAsync(stage, token, cancellationToken)).Conditions, token.Conditions, condition => condition.Name);

	/// <summary>The conditions there are to give on a stage: those the rules and the packages offer, and any other that a token there has.</summary>
	public async ValueTask<IReadOnlyList<TabletopCondition>> OfferedAsync(TabletopStage stage, CancellationToken cancellationToken = default) =>
		[.. (await OffersAsync(TabletopQuestions.Conditions, ConditionsSlot, stage, TabletopJson.Conditions, cancellationToken)).Concat(stage.Tokens.SelectMany(token => token.Conditions))
			.DistinctBy(condition => condition.Name, StringComparer.OrdinalIgnoreCase)];

	/// <summary>The bars there are to give on a stage, as a token gets them.</summary>
	public async ValueTask<IReadOnlyList<TabletopOfferedBar>> OfferedBarsAsync(TabletopStage stage, CancellationToken cancellationToken = default) =>
		[.. (await OffersAsync(TabletopQuestions.Bars, BarsSlot, stage, TabletopJson.Bars, cancellationToken)).DistinctBy(offered => offered.Bar.Name, StringComparer.OrdinalIgnoreCase)];

	/// <summary>What everyone offers: the answer to the question, and after it what each package in the slot adds. The tabletop itself offers nothing.</summary>
	private async ValueTask<IReadOnlyList<T>> OffersAsync<T>(string question, string slot, TabletopStage stage, Func<string, IReadOnlyList<T>> read, CancellationToken cancellationToken)
	{
		var offered = new List<T>();
		var answer = await AskAsync(question, stage, cancellationToken: cancellationToken);
		foreach (var text in (answer is null ? [] : new[] { answer }).Concat(await AddedAsync(question, slot, stage, answer is not null, cancellationToken)))
		{
			try
			{
				offered.AddRange(read(text));
			}
			catch (JsonException problem)
			{
				Problem(stage.Tabletop, $"The {question} on offer are JSON that can't be read: {problem.Message}");
			}
		}
		return offered;
	}

	/// <summary>
	/// What the packages in a slot answer, kept for as long as any answer is. They read <c>%&lt;rules&gt;</c>: 1 when the tabletop has a
	/// game system, or a rule that answered the question already, which is when a list for every game stays out of the way.
	/// </summary>
	private async ValueTask<IReadOnlyList<string>> AddedAsync(string question, string slot, TabletopStage stage, bool answered, CancellationToken cancellationToken)
	{
		(string Game, string Stage, string Question, string? Token, string? Detail) key = (stage.Tabletop, stage.Id, slot, null, answered ? "answered" : null);
		if (_answers.TryGetValue(key, out var known) && known.Until > clock.GetUtcNow()) return JsonSerializer.Deserialize<string[]>(known.Answer!)!;
		if (AskedNow.Any(each => (each.Game, each.Stage, each.Question, each.Token, each.Detail) == key)) return [];
		Asked.Value = new Asking(stage.Tabletop, stage.Id, slot, null, key.Detail, Asked.Value);
		var game = store.Get(stage.Tabletop) ?? new TabletopGame(stage.Tabletop, "");
		var added = new List<string>();
		if (await PlayerAsync(stage, null, cancellationToken) is { } player)
		{
			var arguments = Arguments(question, player, game, stage, null, [new("rules", answered || await SystemAsync(game, cancellationToken) is not null ? "1" : "")]);
			await foreach (var answer in slots.RunAsync(slot, player, arguments, cancellationToken: cancellationToken))
			{
				switch (answer.Answer)
				{
					case string { Length: > 0 } text: added.Add(text); break;
					case Error<string> error: Problem(stage.Tabletop, error.Value); break;
				}
			}
		}
		_answers[key] = (clock.GetUtcNow() + Fresh, JsonSerializer.Serialize(added));
		return added;
	}

	private static IEnumerable<T> Merged<T>(IEnumerable<T> rules, IEnumerable<T> own, Func<T, string> name)
	{
		var set = own.ToDictionary(name, StringComparer.OrdinalIgnoreCase);
		foreach (var each in rules) yield return set.Remove(name(each), out var instead) ? instead : each;
		foreach (var each in set.Values) yield return each;
	}

	/// <summary>
	/// A character's portrait, the <c>IMAGE</c> attribute the portal's gallery keeps, when it is <c>visual</c>, as the portal's profiles
	/// show it; null when there is none.
	/// </summary>
	public async ValueTask<string?> PortraitAsync(string character, CancellationToken cancellationToken = default) =>
		DBRef.TryParse(character, out var dbref)
			&& await mediator.CreateStream(new GetAttributeQuery(dbref!.Value, ["IMAGE"]), cancellationToken).LastOrDefaultAsync(cancellationToken) is { } image
			&& image.IsVisual()
			? TabletopJson.Picture(image.Value.ToPlainText().Trim())
			: null;

	/// <summary>Why something may not happen; null when it may.</summary>
	public async ValueTask<string?> RefusalAsync(TabletopAct act, CancellationToken cancellationToken = default)
	{
		Asked.Value = new Asking(act.Game.Id, null, null, null, null, Asked.Value);
		var arguments = Arguments(act);
		foreach (var holder in Holders(act.Game, act.Stage))
		{
			if (Refusal(await RunAsync(holder, $"TABLETOP`CHECK`{act.Verb.ToUpperInvariant()}", act.Actor, arguments, cancellationToken)) is { } refused) return refused;
		}
		await foreach (var answer in slots.RunAsync(CheckSlot, act.Actor, arguments, cancellationToken: cancellationToken))
		{
			if (Refusal(answer.Answer) is { } refused) return refused;
		}
		foreach (var rules in plugins.Value)
		{
			if (await rules.CheckAsync(act, cancellationToken) is { Length: > 0 } refused) return refused;
		}
		return null;

		string? Refusal(SoftcodeAnswer answer)
		{
			switch (answer)
			{
				case string { Length: > 0 } text: return text;
				case Error<string> error:
					Problem(act.Game.Id, error.Value);
					return "A rule of this tabletop has an error, so nothing happened. The storyteller can see it with +tabletop/rules, and can still do this for you.";
				default: return null;
			}
		}
	}

	/// <summary>Tells everyone in <c>tabletop/event</c> what happened.</summary>
	public async ValueTask HappenedAsync(TabletopAct act, CancellationToken cancellationToken = default)
	{
		var arguments = Arguments(act);
		foreach (var holder in Holders(act.Game, act.Stage))
		{
			if (await ObjectAsync(holder, cancellationToken) is { } found) await slots.QueueAttributeAsync(found, $"TABLETOP`EVENT`{act.Verb.ToUpperInvariant()}", act.Actor, arguments, cancellationToken);
		}
		await slots.QueueAsync(EventSlot, act.Actor, arguments, cancellationToken);
		foreach (var rules in plugins.Value)
		{
			try
			{
				await rules.HappenedAsync(act, cancellationToken);
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				logger.LogWarning(exception, "{Rules} failed on {Verb}", rules.GetType().FullName, act.Verb);
			}
		}
	}

	/// <summary>The buttons of a chosen token, from everyone who has some.</summary>
	public async ValueTask<IReadOnlyList<TabletopAction>> ActionsAsync(TabletopStage stage, TabletopToken token, AnySharpObject actor, CancellationToken cancellationToken = default)
	{
		var actions = new List<TabletopAction>();
		var game = store.Get(stage.Tabletop) ?? new TabletopGame(stage.Tabletop, "");
		var arguments = Arguments("action", actor, game, stage, token, []);
		foreach (var holder in Holders(game, stage)) Read(await RunAsync(holder, "TABLETOP`ACTION", actor, arguments, cancellationToken));
		await foreach (var answer in slots.RunAsync(ActionSlot, actor, arguments, cancellationToken: cancellationToken)) Read(answer.Answer);
		foreach (var rules in plugins.Value) actions.AddRange(await rules.ActionsAsync(stage, token, cancellationToken));
		return actions;

		void Read(SoftcodeAnswer answer)
		{
			try
			{
				switch (answer)
				{
					case string { Length: > 0 } text: actions.AddRange(TabletopJson.Actions(text)); break;
					case Error<string> error: Problem(stage.Tabletop, error.Value); break;
				}
			}
			catch (JsonException problem)
			{
				Problem(stage.Tabletop, $"The buttons for a token are JSON that can't be read: {problem.Message}");
			}
		}
	}

	private static IReadOnlyList<SoftcodeArgument> Arguments(TabletopAct act) => Arguments(act.Verb, act.Actor, act.Game, act.Stage, act.Token, act.Details);

	private static IReadOnlyList<SoftcodeArgument> Arguments(string act, AnySharpObject who, TabletopGame game, TabletopStage? stage, TabletopToken? token, IReadOnlyList<TabletopDetail> details) =>
	[
		new("act", act), new("who", who.Object().DBRef.ToString()), new("tabletop", game.Id), new("stage", stage?.Address ?? ""), new("token", token is null ? "" : stage?.AddressOf(token) ?? ""),
		new("character", token?.Character ?? ""), new("storyteller", stage?.Storyteller ?? game.Storytellers.FirstOrDefault() ?? ""), .. details.Select(detail => new SoftcodeArgument(detail.Name, detail.Value)),
	];

	/// <summary>What was answered about a tabletop is out of date; about one token of it only, when that is named.</summary>
	public void Forget(string stage, string? token = null)
	{
		foreach (var key in _answers.Keys.Where(key => key.Game == stage && (token is null || key.Token == token))) _answers.TryRemove(key, out _);
	}

	/// <summary>A tabletop is over.</summary>
	public void Drop(string stage)
	{
		Forget(stage);
		_problems.TryRemove(stage, out _);
	}

	private void Problem(string game, string text)
	{
		logger.LogInformation("Tabletop {Tabletop}: {Problem}", game, text);
		_problems.AddOrUpdate(game, _ => [text], (_, kept) => kept.Contains(text) ? kept : [text, .. kept.Take(KeptProblems - 1)]);
	}
}
