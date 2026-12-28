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
}

/// <summary>
/// Everyone who has a say in a tabletop's rules, asked in one order: an attribute on the map, the softcode packages in the
/// plugin's slots, and the C# plugins with an <see cref="ITabletopRules"/>. The tabletop itself knows no game system.
/// </summary>
/// <remarks>
/// <list type="table">
///   <item><term><c>tabletop/system</c></term><description>Answers questions (<see cref="TabletopQuestions"/>). One package does, the tabletop's own; a map's <c>TABLETOP`SYSTEM`&lt;question&gt;</c> answers before it.</description></item>
///   <item><term><c>tabletop/check</c></term><description>May refuse what someone does. Every package is asked, after the map's <c>TABLETOP`CHECK`&lt;verb&gt;</c>, until one refuses.</description></item>
///   <item><term><c>tabletop/event</c></term><description>Runs commands when something happened, after the map's <c>TABLETOP`EVENT`&lt;verb&gt;</c>.</description></item>
///   <item><term><c>tabletop/action</c></term><description>Gives the chosen token buttons, after the map's <c>TABLETOP`ACTION</c>.</description></item>
/// </list>
/// The C# plugins are asked for late, because their rules are free to read the tabletops, which are made with this.
/// </remarks>
public sealed class TabletopRuleBook(ISoftcodeSlots slots, IMediator mediator, IAttributeService attributes, Lazy<IEnumerable<ITabletopRules>> plugins, TimeProvider clock, ILogger<TabletopRuleBook> logger)
{
	public const string SystemSlot = "tabletop/system", CheckSlot = "tabletop/check", EventSlot = "tabletop/event", ActionSlot = "tabletop/action";

	/// <summary>How long an answer about a token or a kind of land is good for, when nothing says it changed.</summary>
	private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);

	private const int KeptProblems = 10;

	private readonly ConcurrentDictionary<(string Game, string Question, string? Token, string? Detail), (DateTimeOffset Until, string? Answer)> _answers = new();
	private readonly ConcurrentDictionary<string, ImmutableList<string>> _problems = new();

	/// <summary>What went wrong with the rules of a tabletop lately, the newest first.</summary>
	public IReadOnlyList<string> Problems(string game) => _problems.GetValueOrDefault(game) ?? [];

	/// <summary>
	/// The tabletop whose rules are being asked by the code that runs now. A rule that changed the tabletop it is asked about would wait
	/// for itself for ever, so the change is refused instead.
	/// </summary>
	private static readonly AsyncLocal<Asking?> Asked = new();

	/// <summary>A rule being asked, and the one whose code led to it. A check asks no question.</summary>
	private sealed record Asking(string Game, string? Question, string? Token, string? Detail, Asking? Outer)
	{
		public IEnumerable<Asking> All()
		{
			for (var each = this; each is not null; each = each.Outer) yield return each;
		}
	}

	private static IEnumerable<Asking> AskedNow => Asked.Value?.All() ?? [];

	/// <summary>Whether the code that runs now is a rule being asked about this tabletop.</summary>
	public bool IsAsked(string game) => AskedNow.Any(each => each.Game == game);

	/// <summary>
	/// Whether the code that runs now is a rule that says how large or how far-sighted a token of this tabletop is. What it sees of the
	/// tabletop is worked out without asking for either, or it would ask itself for ever.
	/// </summary>
	public bool IsAskedOfSight(string game) => AskedNow.Any(each => each.Game == game && each.Question is TabletopQuestions.Token or TabletopQuestions.Sight);

	/// <summary>The attributes on the tabletop's map that bring rules of its own, by name.</summary>
	public async ValueTask<IReadOnlyList<string>> OnMapAsync(TabletopGame game, CancellationToken cancellationToken = default) =>
		await ObjectAsync(game.Map, cancellationToken) is { } map
			&& await attributes.GetAttributePatternAsync(map, map, "TABLETOP`**", false, IAttributeService.AttributePatternMode.Wildcard) is SharpAttribute[] found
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
	public async ValueTask<string?> AskAsync(string question, TabletopGame game, TabletopToken? token = null, string? detail = null, CancellationToken cancellationToken = default)
	{
		var key = (game.Id, question, token?.Id, detail);
		var remembered = question != TabletopQuestions.Order;
		if (remembered && _answers.TryGetValue(key, out var known) && known.Until > clock.GetUtcNow()) return known.Answer;
		// A rule that asks for its own answer while it works it out has none yet.
		if (AskedNow.Any(each => (each.Game, each.Question, each.Token, each.Detail) == key)) return null;
		var answer = await FindAsync(question, game, token, detail, cancellationToken);
		if (remembered) _answers[key] = (clock.GetUtcNow() + Fresh, answer);
		return answer;
	}

	private async ValueTask<string?> FindAsync(string question, TabletopGame game, TabletopToken? token, string? detail, CancellationToken cancellationToken)
	{
		// What an async method sets is as it was again for whoever called it.
		Asked.Value = new Asking(game.Id, question, token?.Id, detail, Asked.Value);
		string[] arguments = [question, game.Id, token?.Id ?? "", detail ?? ""];
		if (await PlayerAsync(game, token, cancellationToken) is { } player)
		{
			if (question == TabletopQuestions.Cost && detail is not null && Kept(await MapAsync(game, $"MAP`LEGEND`{detail.ToUpperInvariant()}`COST", player, arguments, cancellationToken)) is { } painted) return painted;
			if (Kept(await MapAsync(game, $"TABLETOP`SYSTEM`{question.ToUpperInvariant()}", player, arguments, cancellationToken)) is { } own) return own;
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
			if (await rules.AnswerAsync(question, game, token, detail, cancellationToken) is { Length: > 0 } said) return said;
		}
		return null;

		string? Kept(SoftcodeAnswer answer)
		{
			switch (answer)
			{
				case string { Length: > 0 } text: return text;
				case Error<string> error: Problem(game, error.Value); break;
			}
			return null;
		}
	}

	/// <summary>Whose doing a question about a token is: its character's, or the storyteller's when it has none.</summary>
	private async ValueTask<AnySharpObject?> PlayerAsync(TabletopGame game, TabletopToken? token, CancellationToken cancellationToken) =>
		(token?.Character is { } character ? await ObjectAsync(character, cancellationToken) : null) ?? await ObjectAsync(game.Storyteller, cancellationToken)
		?? await ObjectAsync(game.Map, cancellationToken);

	/// <summary>The object an objid names; null when it is gone.</summary>
	public async ValueTask<AnySharpObject?> ObjectAsync(string objid, CancellationToken cancellationToken = default) =>
		DBRef.TryParse(objid, out var dbref) && await mediator.Send(new GetObjectNodeQuery(dbref!.Value), cancellationToken) is AnySharpObject found ? found : null;

	private async ValueTask<SoftcodeAnswer> MapAsync(TabletopGame game, string attribute, AnySharpObject enactor, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
		await ObjectAsync(game.Map, cancellationToken) is { } map ? await slots.RunAttributeAsync(map, attribute, enactor, arguments, cancellationToken) : new NotFound();

	/// <summary>A question whose answer is a number; null when nobody has one, or it is not one.</summary>
	public async ValueTask<double?> NumberAsync(string question, TabletopGame game, TabletopToken? token = null, string? detail = null, CancellationToken cancellationToken = default)
	{
		if (await AskAsync(question, game, token, detail, cancellationToken) is not { } answer) return null;
		if (double.TryParse(answer, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) return number;
		Problem(game, $"The rules answered the question {question} with \"{answer}\", which is no number.");
		return null;
	}

	public async ValueTask<TabletopDiagonal> DiagonalAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		switch (await AskAsync(TabletopQuestions.Diagonal, game, cancellationToken: cancellationToken))
		{
			case null or "one": return TabletopDiagonal.One;
			case "alternate": return TabletopDiagonal.Alternate;
			case "none": return TabletopDiagonal.None;
			case var other:
				Problem(game, $"The rules answered the question diagonal with \"{other}\", which is none of one, alternate and none.");
				return TabletopDiagonal.One;
		}
	}

	/// <summary>What the kinds of land in <paramref name="types"/> cost to enter, but for those that cost 1.</summary>
	public async ValueTask<IReadOnlyDictionary<string, double>> CostsAsync(TabletopGame game, IEnumerable<string> types, CancellationToken cancellationToken = default)
	{
		var costs = new Dictionary<string, double>();
		foreach (var type in types)
		{
			if (await NumberAsync(TabletopQuestions.Cost, game, detail: type, cancellationToken: cancellationToken) is { } cost and >= 0) costs[type] = cost;
		}
		return costs;
	}

	/// <summary>What the rules say of a token's bars, conditions, size and picture.</summary>
	public async ValueTask<TabletopSheet> SheetAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default)
	{
		if (await AskAsync(TabletopQuestions.Token, game, token, cancellationToken: cancellationToken) is not { } answer) return TabletopSheet.Empty;
		try
		{
			return TabletopJson.Sheet(answer);
		}
		catch (JsonException problem)
		{
			Problem(game, $"The rules answered the question token with JSON that can't be read: {problem.Message}");
			return TabletopSheet.Empty;
		}
	}

	/// <summary>A token's bars: what the rules say, with what the storyteller set in place of any of the same name, and after them.</summary>
	public async ValueTask<IEnumerable<TabletopBar>> BarsAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default) =>
		Merged((await SheetAsync(game, token, cancellationToken)).Bars, token.Bars, bar => bar.Name);

	/// <summary>A token's conditions, put together as its bars are.</summary>
	public async ValueTask<IEnumerable<TabletopCondition>> ConditionsAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default) =>
		Merged((await SheetAsync(game, token, cancellationToken)).Conditions, token.Conditions, condition => condition.Name);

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
	public async ValueTask<string?> PortraitAsync(TabletopToken token, CancellationToken cancellationToken = default) =>
		token.Character is { } character && DBRef.TryParse(character, out var dbref)
			&& await mediator.CreateStream(new GetAttributeQuery(dbref!.Value, ["IMAGE"]), cancellationToken).LastOrDefaultAsync(cancellationToken) is { } image
			&& image.IsVisual()
			? TabletopJson.Picture(image.Value.ToPlainText().Trim())
			: null;

	/// <summary>Why something may not happen; null when it may.</summary>
	public async ValueTask<string?> RefusalAsync(TabletopAct act, CancellationToken cancellationToken = default)
	{
		Asked.Value = new Asking(act.Game.Id, null, null, null, Asked.Value);
		var arguments = Arguments(act);
		if (Refusal(await MapAsync(act.Game, $"TABLETOP`CHECK`{act.Verb.ToUpperInvariant()}", act.Actor, arguments, cancellationToken)) is { } mapped) return mapped;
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
					Problem(act.Game, error.Value);
					return "A rule of this tabletop has an error, so nothing happened. The storyteller can see it with @tabletop/rules, and can still do this for you.";
				default: return null;
			}
		}
	}

	/// <summary>Tells everyone in <c>tabletop/event</c> what happened.</summary>
	public async ValueTask HappenedAsync(TabletopAct act, CancellationToken cancellationToken = default)
	{
		var arguments = Arguments(act);
		if (await ObjectAsync(act.Game.Map, cancellationToken) is { } map)
			await slots.QueueAttributeAsync(map, $"TABLETOP`EVENT`{act.Verb.ToUpperInvariant()}", act.Actor, arguments, cancellationToken);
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
	public async ValueTask<IReadOnlyList<TabletopAction>> ActionsAsync(TabletopGame game, TabletopToken token, AnySharpObject actor, CancellationToken cancellationToken = default)
	{
		var actions = new List<TabletopAction>();
		string[] arguments = [game.Id, token.Id];
		Read(await MapAsync(game, "TABLETOP`ACTION", actor, arguments, cancellationToken));
		await foreach (var answer in slots.RunAsync(ActionSlot, actor, arguments, cancellationToken: cancellationToken)) Read(answer.Answer);
		foreach (var rules in plugins.Value) actions.AddRange(await rules.ActionsAsync(game, token, cancellationToken));
		return actions;

		void Read(SoftcodeAnswer answer)
		{
			try
			{
				switch (answer)
				{
					case string { Length: > 0 } text: actions.AddRange(TabletopJson.Actions(text)); break;
					case Error<string> error: Problem(game, error.Value); break;
				}
			}
			catch (JsonException problem)
			{
				Problem(game, $"The buttons for a token are JSON that can't be read: {problem.Message}");
			}
		}
	}

	private static string[] Arguments(TabletopAct act) => [act.Verb, act.Game.Id, act.Token?.Id ?? "", .. act.Details];

	/// <summary>What was answered about a tabletop is out of date; about one token of it only, when that is named.</summary>
	public void Forget(string game, string? token = null)
	{
		foreach (var key in _answers.Keys.Where(key => key.Game == game && (token is null || key.Token == token))) _answers.TryRemove(key, out _);
	}

	/// <summary>A tabletop is over.</summary>
	public void Drop(string game)
	{
		Forget(game);
		_problems.TryRemove(game, out _);
	}

	private void Problem(TabletopGame game, string text)
	{
		logger.LogInformation("Tabletop {Tabletop}: {Problem}", game.Id, text);
		_problems.AddOrUpdate(game.Id, _ => [text], (_, kept) => kept.Contains(text) ? kept : [text, .. kept.Take(KeptProblems - 1)]);
	}
}
