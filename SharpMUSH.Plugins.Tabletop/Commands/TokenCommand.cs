using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// <c>@token/&lt;switch&gt; [[&lt;tabletop&gt;/]&lt;token&gt;=]&lt;value&gt;</c>: everything a token does, and what the storyteller does with one. Without a token it is the
/// player's own.
/// </summary>
public static class TokenCommand
{
	[SharpCommand(Name = "@TOKEN", Switches = ["ADD", "HIDDEN", "REMOVE", "MOVE", "OPEN", "CLOSE", "TARGET", "BAR", "CONDITION", "SET", "DONE", "PING"], Behavior = CB.Default | CB.EqSplit,
		MinArgs = 0, MaxArgs = 2, ParameterNames = ["token", "value"])]
	public static async ValueTask<Option<CallState>> Token(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var services = parser.ServiceProvider;
		var service = services.GetRequiredService<TabletopService>();
		var executor = await TabletopParts.ExecutorAsync(parser);
		var reply = new TabletopReply(services.GetRequiredService<INotifyService>(), executor);
		if (!await service.IsOnAsync()) return await reply.WarnAsync(TabletopParts.Off, TabletopParts.NoTabletop);
		var (left, right) = TabletopReply.Arguments(parser);
		var switches = parser.CurrentState.Switches.ToHashSet();
		if (switches.Contains("ADD")) return await AddAsync();

		// Without a =, what is given is the value, and the token is the player's own. Only these two take a token alone.
		var alone = switches.Contains("REMOVE") || switches.Contains("DONE") || switches.Count == 0;
		var (named, value) = right is null && !alone ? ("", left) : (left, right ?? "");
		// A ping is of a tabletop: [<tabletop>/]<x>,<y>.
		if (switches.Contains("PING") && right is null && value.Split('/', 2, StringSplitOptions.TrimEntries) is [var on, var where]) (named, value) = ($"{on}/", where);
		var (game, token) = await TabletopParts.TokenAsync(service, services.GetRequiredService<TabletopSight>(), executor, named);
		if (game is null)
			return await reply.WarnAsync(named.Contains('/') ? "You are on no such tabletop. @tabletop/list shows them." : "You have no token on a tabletop. Name the one you mean: @token/<switch> <tabletop>/<token>=<value>", TabletopParts.NoTabletop);
		if (switches.Contains("PING"))
			return TabletopParts.Place(value) is { } square ? await reply.DoneAsync(await service.PingAsync(executor, game.Id, square.X, square.Y), _ => ($"You point at {square.X},{square.Y}.", "")) : await reply.WarnAsync("Where? Give the place as <x>,<y>.", TabletopParts.BadPlace);
		if (token is null)
			return await reply.WarnAsync(named.Length == 0 || named.EndsWith('/') ? $"You have no token on {game.Name}. Name the one you mean: @token/<switch> <token>=<value>" : $"You see no token called {named.Split('/')[^1]} on {game.Name}.", TabletopParts.NoToken);

		return switches.FirstOrDefault() switch
		{
			"MOVE" => await MoveAsync(),
			"OPEN" or "CLOSE" => await DoorAsync(switches.Contains("OPEN")),
			"REMOVE" => await reply.DoneAsync(await service.RemoveAsync(executor, game.Id, token.Id), _ => ($"Took {token.Name} off {game.Name}.", "")),
			"DONE" when game.InTurns && game.Turn != token.Id => await reply.WarnAsync($"It isn't {token.Name}'s turn.", "#-1 NOT YOUR TURN"),
			"DONE" => await reply.DoneAsync(await service.EndTurnAsync(executor, game.Id)),
			"TARGET" => await TargetAsync(),
			"BAR" => await BarAsync(),
			"CONDITION" => await ConditionAsync(),
			"SET" => await SetAsync(),
			_ => await reply.ShowAsync(await TabletopScreen.ShowAsync(services, game, executor)),
		};

		// [<tabletop>/]<name>=<x>,<y>, the name of a character as *<name>.
		async ValueTask<Option<CallState>> AddAsync()
		{
			var parts = left.Split('/', 2, StringSplitOptions.TrimEntries);
			var (id, name) = parts is [var first, var second] ? (first, second) : ("", parts[0]);
			if (TabletopParts.Place(right ?? "") is not { } at) return await reply.WarnAsync("Where? @token/add <name>=<x>,<y>, with a * before the name of a character.", TabletopParts.BadPlace);
			if (await TabletopParts.GameAsync(service, executor, id) is not { } on) return await reply.WarnAsync("You are on no such tabletop. @tabletop/new starts one.", TabletopParts.NoTabletop);
			AnySharpObject? character = null;
			if (name.StartsWith('*'))
			{
				if (await services.GetRequiredService<ILocateService>().LocatePlayerAndNotifyIfInvalid(parser, executor, executor, name[1..]) is not AnySharpObject found) return new CallState("#-1 NO MATCH");
				character = found;
			}
			return await reply.DoneAsync(await service.AddAsync(executor, on.Id, name, character, at.X, at.Y, switches.Contains("HIDDEN")),
				made => ($"{made.Tokens[^1].Name} is token {made.Tokens[^1].Id} of {made.Name}.", made.Tokens[^1].Id));
		}

		async ValueTask<string> SpaceAsync() => (await services.GetRequiredService<TabletopGrounds>().AroundAsync(game, token.X, token.Y))?.Ground.Space ?? "";

		// To a place, or step by step: "3,4", or "n n e".
		async ValueTask<Option<CallState>> MoveAsync()
		{
			if (TabletopParts.Place(value) is { } at) return await reply.DoneAsync(await service.MoveAsync(executor, game.Id, token.Id, at.X, at.Y), Moved);
			var space = await SpaceAsync();
			var steps = new List<(int Dx, int Dy)>();
			foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				if (TabletopSides.Parse(space, word) is not { } step) return await reply.WarnAsync($"{word} is no direction here. Give a place as <x>,<y>, or some of {TabletopSides.All(space)}.", "#-1 BAD DIRECTION");
				steps.Add(step);
			}
			return steps.Count == 0 ? await reply.WarnAsync("Where to? @token/move <x>,<y>, or directions: @token/move n n e", TabletopParts.BadPlace) : await reply.DoneAsync(await service.StepAsync(executor, game.Id, token.Id, steps), Moved);

			(string, string) Moved(TabletopGame after) => after.Token(token.Id) is { } there ? ($"{there.Name} is at {there.X},{there.Y}.", $"{there.X},{there.Y}") : ("", "");
		}

		async ValueTask<Option<CallState>> DoorAsync(bool open)
		{
			var space = await SpaceAsync();
			if (TabletopSides.Parse(space, value) is not { } side) return await reply.WarnAsync($"Which side is the door on? One of {TabletopSides.All(space)}.", "#-1 BAD DIRECTION");
			// A token of several squares has several places a door on that side can be beside.
			var board = await services.GetRequiredService<TabletopGrounds>().AroundAsync(game, token.X, token.Y);
			var from = (await service.SizedAsync(game, token)).Squares().FirstOrDefault(square => board?.Door(square.X, square.Y, side.Dx, side.Dy) is not null, (token.X, token.Y));
			return await reply.DoneAsync(await service.DoorAsync(executor, game.Id, token.Id, from.Item1, from.Item2, side.Dx, side.Dy, open), _ => ($"{token.Name} {(open ? "opens" : "closes")} the door.", ""));
		}

		async ValueTask<Option<CallState>> TargetAsync()
		{
			var seen = await services.GetRequiredService<TabletopSight>().SeenAsync(game, executor.Object().DBRef, await service.RunsAsync(executor, game));
			var targets = new List<TabletopToken>();
			foreach (var name in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				if (TabletopParts.Token(game, seen, executor, name) is not { } found) return await reply.WarnAsync($"You see no token called {name}.", TabletopParts.NoToken);
				targets.Add(found);
			}
			return await reply.DoneAsync(await service.TargetAsync(executor, game.Id, token.Id, [.. targets.Select(target => target.Id)]),
				_ => (targets.Count == 0 ? $"{token.Name} has no target." : $"{token.Name} targets {string.Join(", ", targets.Select(target => target.Name))}.", ""));
		}

		// <name>:<value>[/<most>], or <name>: to take it away.
		async ValueTask<Option<CallState>> BarAsync()
		{
			var (name, amount) = value.Split(':', 2, StringSplitOptions.TrimEntries) is [var given, var rest] ? (given, rest) : (value, "");
			if (name.Length is 0 or > TabletopParts.MostBarName) return await reply.WarnAsync("Which bar? @token/bar <token>=HP:12/20", "#-1 BAD BAR");
			if (amount.Length == 0) return await reply.DoneAsync(await service.BarAsync(executor, game.Id, token.Id, new TabletopBar(name, 0, 0)), _ => ($"{token.Name} has no {name} bar.", ""));
			if (TabletopParts.Bar(await services.GetRequiredService<TabletopRuleBook>().BarsAsync(game, token), name, amount) is not { } bar) return await reply.WarnAsync("Give a bar as numbers: @token/bar <token>=HP:12/20", "#-1 BAD BAR");
			return await reply.DoneAsync(await service.BarAsync(executor, game.Id, token.Id, bar), _ => ($"{token.Name} has {bar.Name} {TabletopBoard.Text(bar.Value)}/{TabletopBoard.Text(bar.Max)}.", ""));
		}

		async ValueTask<Option<CallState>> ConditionAsync()
		{
			if (value.Length is 0 or > 30) return await reply.WarnAsync("Which condition? @token/condition <token>=prone", "#-1 BAD CONDITION");
			var had = token.Conditions.Any(condition => condition.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
			return await reply.DoneAsync(await service.ConditionAsync(executor, game.Id, token.Id, new TabletopCondition(value)), _ => ($"{token.Name} is {(had ? "no longer " : "")}{value}.", ""));
		}

		async ValueTask<Option<CallState>> SetAsync()
		{
			var (setting, to) = TabletopReply.Setting(value);
			AnySharpObject? character = null;
			if (setting == "character" && to.Length > 0)
			{
				if (await services.GetRequiredService<ILocateService>().LocatePlayerAndNotifyIfInvalid(parser, executor, executor, to) is not AnySharpObject found) return new CallState("#-1 NO MATCH");
				character = found;
			}
			return await reply.DoneAsync(await service.SetTokenAsync(executor, game.Id, token.Id, setting, to, character), _ => ($"Set the {setting} of {token.Name}.", ""));
		}
	}
}
