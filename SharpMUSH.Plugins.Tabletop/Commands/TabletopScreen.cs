using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.Tabletop.View;
using MarkupString.Layout;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>What <c>@tabletop</c> shows on a screen: the drawing, and what there is to know of each token.</summary>
public static class TabletopScreen
{
	private const int Width = 78;

	/// <summary>How far round a player's token the drawing reaches.</summary>
	private const int Radius = 8;

	/// <summary>What an address names, as <paramref name="reader"/> may see it; null for a wizard, who sees all of it.</summary>
	public static async ValueTask<MString> OfAsync(IServiceProvider services, TabletopNamed named, AnySharpObject? reader)
	{
		var shown = reader is null ? TabletopReader.All(services) : TabletopReader.Of(services, reader);
		return named switch
		{
			{ Stage: { } stage, Token: { } token } when await shown.MayLookAsync(stage) && (await shown.SeenAsync(stage)).Tokens.Contains(token.Id) => await TokenAsync(services, stage, token, shown),
			{ Stage: { } stage, Token: null } when await shown.MayLookAsync(stage) => await StageAsync(services, stage, shown),
			{ Game: { } game, Stage: null } when await shown.MayLookAsync(game) => await GameAsync(services, game, shown),
			_ => TabletopNotice.Of("You can't see that."),
		};
	}

	/// <summary>A stage, drawn round the reader's token. Whoever has none there gets all the tokens in it, as far as a line is wide.</summary>
	private static async ValueTask<MString> StageAsync(IServiceProvider services, TabletopStage stage, TabletopReader reader)
	{
		var view = await services.GetRequiredService<TabletopViews>().StageAsync(stage, reader);
		var who = reader.Who?.Object().DBRef.ToString();
		var own = view.Tokens.FirstOrDefault(token => who is not null && stage.Token(token.Id)?.Character == who);
		return await DrawnAsync(services, stage, reader, own is null ? RoundAll(view.Tokens) : new Frame(own.X, own.Y, Radius), Panel(view));
	}

	/// <summary>One token, drawn in the middle of what is round it.</summary>
	private static async ValueTask<MString> TokenAsync(IServiceProvider services, TabletopStage stage, TabletopToken token, TabletopReader reader)
	{
		var view = await services.GetRequiredService<TabletopViews>().StageAsync(stage, reader);
		var shown = view.Tokens.First(each => each.Id == token.Id);
		return await DrawnAsync(services, stage, reader, new Frame(shown.X, shown.Y, Radius), ServerLayout.Panel(MarkupText.Plain($"{shown.Name} ({stage.AddressOf(token)})"), ServerLayout.KeyValues(
		[
			("Stage", MarkupText.Plain(view.Name)),
			("Place", MarkupText.Plain($"{shown.X},{shown.Y}")),
			("State", MarkupText.Plain(State(shown) is { Length: > 0 } state ? state : "nothing to tell")),
			("Targets", MarkupText.Plain(shown.Targets.Count == 0 ? "none" : string.Join(", ", shown.Targets.Select(id => view.Tokens.First(each => each.Id == id).Name)))),
		])));
	}

	/// <summary>The part of a map a drawing shows: a square and how far round it.</summary>
	private readonly record struct Frame(int X, int Y, int Radius);

	private static Frame? RoundAll(IReadOnlyCollection<TokenView> tokens)
	{
		if (tokens.Count == 0) return null;
		var (left, right) = (tokens.Min(token => token.X), tokens.Max(token => token.X));
		var (bottom, top) = (tokens.Min(token => token.Y), tokens.Max(token => token.Y));
		var reach = (Math.Max(right - left, top - bottom) + 1) / 2 + 2;
		return new Frame((left + right) / 2, (bottom + top) / 2, Math.Clamp(reach, Radius, TabletopDrawing.MostRadius));
	}

	private static async ValueTask<MString> DrawnAsync(IServiceProvider services, TabletopStage stage, TabletopReader reader, Frame? frame, Block about)
	{
		var panel = ServerLayout.Build(about, Width, services.GetRequiredService<IHouseLookService>().Look);
		if (frame is not { } part || await DrawAsync(services, stage, reader, part.X, part.Y, part.Radius) is not { Length: > 0 } drawing) return panel;
		return MarkupText.Join(MarkupText.NewLine, [MarkupText.Preformatted(MarkupText.Plain(drawing)), panel]);
	}

	/// <summary>The drawing alone; empty when the map is gone.</summary>
	public static async ValueTask<string> DrawAsync(IServiceProvider services, TabletopStage stage, TabletopReader reader, int x, int y, int radius)
	{
		var service = services.GetRequiredService<TabletopService>();
		if (await services.GetRequiredService<TabletopGrounds>().AroundAsync(stage, x, y) is not { } board) return "";
		var runs = await reader.RunsAsync(stage);
		var seen = await reader.SeenAsync(stage);
		var tokens = new List<TabletopToken>();
		foreach (var token in stage.Tokens.Where(token => seen.Tokens.Contains(token.Id))) tokens.Add(await service.SizedAsync(stage, token));
		return TabletopDrawing.Text(board, tokens, seen.Squares, x, y, radius, runs);
	}

	private static Block Panel(StageView view)
	{
		var turns = view.Round > 0;
		var tokens = turns ? view.Order.Select(id => view.Tokens.First(token => token.Id == id)).Concat(view.Tokens.Where(token => !view.Order.Contains(token.Id))) : view.Tokens;
		Block listing = view.Tokens.Count == 0
			? ServerLayout.Body(MarkupText.Plain(view.Runs ? $"There are no tokens yet: +tabletop/add <name>=<x>,<y> puts one down." : "You see no tokens."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("No.")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Token")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Place")) { Wrap = false },
					new TableColumn(MarkupText.Plain(turns ? "Turn" : "Moves")) { Wrap = false },
					new TableColumn(MarkupText.Plain("State")) { Min = 10, Priority = 2 },
				],
				tokens.Select(token => ImmutableArray.Create(token.Id, token.Hidden ? $"{token.Name} (hidden)" : token.Name, $"{token.X},{token.Y}", Turn(token), State(token)).AsEnumerable()));
		var about = ServerLayout.KeyValues(
		[
			("Storyteller", MarkupText.Plain(view.Storyteller)),
			("People", MarkupText.Plain(view.People.Count == 0 ? "nobody" : string.Join(", ", view.People))),
			("Turns", MarkupText.Plain(turns ? $"round {view.Round}{(view.Turn is { } id && view.Tokens.FirstOrDefault(token => token.Id == id) is { } now ? $", {now.Name} moves" : "")}" : "nobody takes turns")),
		]);
		return ServerLayout.Panel(MarkupText.Plain($"{view.Name} (stage {view.Id})"), about, listing);

		string Turn(TokenView token) => !turns ? "freely" : token.Id == view.Turn ? token.Left is { } left ? $"now, {TabletopBoard.Text(left)} left" : "now" : view.Order.Contains(token.Id) ? "waits" : "none";
	}

	private static string State(TokenView token) => string.Join(", ", token.Bars.Select(bar => $"{bar.Name} {TabletopBoard.Text(bar.Value)}/{TabletopBoard.Text(bar.Max)}").Concat(token.Conditions.Select(condition => condition.Name)));

	/// <summary>Every tabletop, or those <paramref name="person"/> belongs to.</summary>
	public static async ValueTask<MString> ListAsync(IServiceProvider services, AnySharpObject? person)
	{
		var service = services.GetRequiredService<TabletopService>();
		var rows = new List<IEnumerable<string>>();
		foreach (var game in service.List().Where(game => person is null || game.Part(person.Object().DBRef.ToString()) is not null))
			rows.Add([game.Id, game.Name, string.Join(", ", await NamesAsync(services, game.Storytellers)), game.Seats.Count(seat => seat.Part == TabletopPart.Player).ToString(CultureInfo.InvariantCulture),
				string.Join(", ", game.Stages.Select(stage => stage.Name))]);
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain(person is null ? "Tabletops" : $"Tabletops of {person.Object().Name}"), rows.Count == 0
			? ServerLayout.Body(MarkupText.Plain("There are none."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("No.")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Tabletop")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Storytellers")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Players")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Stages")) { Min = 10, Priority = 2 },
				], rows)), Width, services.GetRequiredService<IHouseLookService>().Look);
	}

	/// <summary>A tabletop: everyone who belongs to it, with their stage and their token there, and the stages the reader may open.</summary>
	private static async ValueTask<MString> GameAsync(IServiceProvider services, TabletopGame game, TabletopReader reader)
	{
		var view = await services.GetRequiredService<TabletopViews>().GameAsync(game, reader);
		var people = new List<IEnumerable<string>>();
		foreach (var person in view.People)
		{
			var stage = game.Stages.FirstOrDefault(each => each.Address == person.Stage);
			var token = stage?.Tokens.FirstOrDefault(each => each.Character == person.Id);
			var shown = token is not null && (await reader.SeenAsync(stage!)).Tokens.Contains(token.Id);
			people.Add([person.Name, person.Part == "none" ? "looks on" : person.Part, stage is null ? "-" : $"{stage.Address} {stage.Name}", shown ? stage!.AddressOf(token!) : "-"]);
		}
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain($"{game.Name} (tabletop {game.Id})"),
			ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Person")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Part")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Stage")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Token")) { Wrap = false },
				], people),
			view.Stages.Count == 0
				? ServerLayout.Body(MarkupText.Plain(view.Runs ? "There are no stages yet: +tabletop/stage <map>=<name> sets one up." : "There is no stage you may go to yet."))
				: ServerLayout.Listing(
					[
						new TableColumn(MarkupText.Plain("No.")) { Wrap = false },
						new TableColumn(MarkupText.Plain("Stage")) { Min = 8 },
						new TableColumn(MarkupText.Plain("Map")) { Min = 8, Priority = 2 },
						new TableColumn(MarkupText.Plain("Run by")) { Min = 8 },
						new TableColumn(MarkupText.Plain("Turns")) { Wrap = false },
					], await RowsAsync())), Width, services.GetRequiredService<IHouseLookService>().Look);

		async ValueTask<List<IEnumerable<string>>> RowsAsync()
		{
			var rows = new List<IEnumerable<string>>();
			foreach (var stage in view.Stages) rows.Add([stage.Id, stage.Name, await NameAsync(services, stage.Map), stage.Storyteller, stage.Round > 0 ? $"round {stage.Round}" : "none"]);
			return rows;
		}
	}

	private static async ValueTask<string> NameAsync(IServiceProvider services, string objid) => (await services.GetRequiredService<TabletopRuleBook>().ObjectAsync(objid))?.Object().Name ?? "-";

	private static async ValueTask<IReadOnlyList<string>> NamesAsync(IServiceProvider services, IEnumerable<string> objids)
	{
		var names = new List<string>();
		foreach (var objid in objids) names.Add(await NameAsync(services, objid));
		names.Sort(StringComparer.OrdinalIgnoreCase);
		return names;
	}

	/// <summary>Whose rules a tabletop is played with, and what went wrong with them lately.</summary>
	public static async ValueTask<MString> RulesAsync(IServiceProvider services, TabletopGame game)
	{
		var rules = services.GetRequiredService<TabletopRuleBook>();
		var slots = services.GetRequiredService<ISoftcodeSlots>();
		var maps = new List<string>();
		foreach (var map in game.Stages.Select(stage => stage.Map).Distinct())
		{
			if (await rules.OnAsync(map) is { Count: > 0 } found) maps.Add($"{await NameAsync(services, map)}: {string.Join(", ", found)}");
		}
		var own = game.Rules is { } holder ? await rules.OnAsync(holder) : [];
		var about = ServerLayout.KeyValues(
		[
			("On the maps", MarkupText.Plain(maps.Count == 0 ? "none" : string.Join("; ", maps))),
			("House rules", MarkupText.Plain(game.Rules is null ? "none" : $"{await NameAsync(services, game.Rules)}: {(own.Count == 0 ? "none" : string.Join(", ", own))}")),
			("Game system", MarkupText.Plain(await rules.SystemAsync(game) ?? "none")),
			("Checks", MarkupText.Plain(await FilledAsync(TabletopRuleBook.CheckSlot))),
			("Events", MarkupText.Plain(await FilledAsync(TabletopRuleBook.EventSlot))),
			("Buttons", MarkupText.Plain(await FilledAsync(TabletopRuleBook.ActionSlot))),
		]);
		var problems = rules.Problems(game.Id);
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain($"The rules of {game.Name}"), about, problems.Count == 0
			? ServerLayout.Body(MarkupText.Plain("Nothing went wrong lately."))
			: new Bullets([.. problems.Select(problem => (Block)ServerLayout.Body(MarkupText.Plain(problem)))])), Width, services.GetRequiredService<IHouseLookService>().Look);

		async ValueTask<string> FilledAsync(string slot) => await slots.PackagesAsync(slot) is { Count: > 0 } packages ? string.Join(", ", packages) : "none";
	}
}
