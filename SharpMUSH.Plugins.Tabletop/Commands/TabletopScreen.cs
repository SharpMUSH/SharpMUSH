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

	/// <summary>A tabletop round the reader's token, or round the first one there is.</summary>
	public static async ValueTask<MString> ShowAsync(IServiceProvider services, TabletopGame game, AnySharpObject reader)
	{
		var view = await services.GetRequiredService<TabletopViews>().ViewAsync(game, reader);
		var who = reader.Object().DBRef.ToString();
		var middle = view.Tokens.FirstOrDefault(token => game.Token(token.Id)?.Character == who) ?? view.Tokens.FirstOrDefault(token => token.Id == view.Turn) ?? view.Tokens.FirstOrDefault();
		var panel = ServerLayout.Build(Panel(view), Width, services.GetRequiredService<IHouseLookService>().Look);
		if (middle is null || await DrawAsync(services, game, reader, middle.X, middle.Y, Radius) is not { Length: > 0 } drawing) return panel;
		return MarkupText.Join(MarkupText.NewLine, [MarkupText.Preformatted(MarkupText.Plain(drawing)), panel]);
	}

	/// <summary>The drawing alone; empty when the map is gone.</summary>
	public static async ValueTask<string> DrawAsync(IServiceProvider services, TabletopGame game, AnySharpObject reader, int x, int y, int radius)
	{
		var service = services.GetRequiredService<TabletopService>();
		if (await services.GetRequiredService<TabletopGrounds>().AroundAsync(game, x, y) is not { } board) return "";
		var runs = await service.RunsAsync(reader, game);
		var seen = await services.GetRequiredService<TabletopSight>().SeenAsync(game, reader.Object().DBRef, runs);
		var tokens = new List<TabletopToken>();
		foreach (var token in game.Tokens.Where(token => seen.Tokens.Contains(token.Id))) tokens.Add(await service.SizedAsync(game, token));
		return TabletopDrawing.Text(board, tokens, seen.Squares, x, y, radius, runs);
	}

	private static Block Panel(TabletopView view)
	{
		var turns = view.Round > 0;
		var tokens = turns ? view.Order.Select(id => view.Tokens.First(token => token.Id == id)).Concat(view.Tokens.Where(token => !view.Order.Contains(token.Id))) : view.Tokens;
		Block listing = view.Tokens.Count == 0
			? ServerLayout.Body(MarkupText.Plain(view.Runs ? "There are no tokens yet: @token/add <name>=<x>,<y> puts one down." : "You see no tokens."))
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
			("Turns", MarkupText.Plain(turns ? $"round {view.Round}{(view.Turn is { } id && view.Tokens.FirstOrDefault(token => token.Id == id) is { } now ? $", {now.Name} moves" : "")}" : "nobody takes turns")),
		]);
		return ServerLayout.Panel(MarkupText.Plain($"{view.Name} (tabletop {view.Id})"), about, listing);

		string Turn(TokenView token) => !turns ? "freely" : token.Id == view.Turn ? token.Left is { } left ? $"now, {TabletopBoard.Text(left)} left" : "now" : view.Order.Contains(token.Id) ? "waits" : "none";

		static string State(TokenView token) => string.Join(", ", token.Bars.Select(bar => $"{bar.Name} {TabletopBoard.Text(bar.Value)}/{TabletopBoard.Text(bar.Max)}").Concat(token.Conditions.Select(condition => condition.Name)));
	}

	/// <summary>The tabletops a reader may look at.</summary>
	public static MString List(IServiceProvider services, IReadOnlyList<(TabletopGame Game, string Map, string Storyteller, int Tokens)> games) => ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Tabletops"),
		games.Count == 0
			? ServerLayout.Body(MarkupText.Plain("There are none. @tabletop/new <map>=<name> starts one on a map painted on a grid."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("No.")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Tabletop")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Map")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Storyteller")),
					new TableColumn(MarkupText.Plain("Tokens")) { Wrap = false, Priority = 2 },
				],
				games.Select(entry => ImmutableArray.Create(entry.Game.Id, entry.Game.Name, entry.Map, entry.Storyteller, entry.Tokens.ToString(CultureInfo.InvariantCulture)).AsEnumerable()))),
		Width, services.GetRequiredService<IHouseLookService>().Look);

	/// <summary>Whose rules a tabletop is played with, and what went wrong with them lately.</summary>
	public static async ValueTask<MString> RulesAsync(IServiceProvider services, TabletopGame game)
	{
		var rules = services.GetRequiredService<TabletopRuleBook>();
		var slots = services.GetRequiredService<ISoftcodeSlots>();
		var own = await rules.OnMapAsync(game);
		var about = ServerLayout.KeyValues(
		[
			("On the map", MarkupText.Plain(own.Count == 0 ? "none" : string.Join(", ", own))),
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
