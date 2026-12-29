using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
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
/// <c>@tabletop</c>: what softcode does with tabletops, for wizards alone, as <c>@scene</c> is for scenes. Each command names who does it and the
/// full address of what it is about, in numbers, and does it: whether that person may is for the softcode to know. Players type
/// <c>+tabletop</c>, softcode of the tabletop package, which works out both and checks.
/// </summary>
public static class TabletopCommand
{
	/// <summary>What a switch is about, and what it is given: for telling whoever got it wrong.</summary>
	private static readonly IReadOnlyDictionary<string, (Kind Kind, string Usage)> Usage = new Dictionary<string, (Kind, string)>
	{
		["CREATE"] = (Kind.Nothing, "<storyteller>,<name>"),
		["MEMBER"] = (Kind.Any, "<tabletop>/<storyteller, player or watcher>=<person>, or <stage>=<person>"),
		["UNMEMBER"] = (Kind.Any, "<tabletop or stage>=<person>"),
		["ADDSTAGE"] = (Kind.Game, "<tabletop>=<storyteller>,<map>,<level>,<name>"),
		["COPYSTAGE"] = (Kind.Stage, "<stage>=<storyteller>,<tabletop>,<name>"),
		["TURNS"] = (Kind.Stage, "<stage>=<who>,<start, next or stop>"),
		["DOOR"] = (Kind.Stage, "<stage>=<who>,<x>,<y>,<side>,<closed, open, locked, secret or none>"),
		["PING"] = (Kind.Stage, "<stage>=<who>,<x>,<y>"),
		["ADDTOKEN"] = (Kind.Stage, "<stage>=<who>,<character, or nothing>,<x>,<y>,<name>"),
		["MOVE"] = (Kind.Token, "<token>=<who>,<x>,<y>, or <token>=<who>,<directions>"),
		["PLACE"] = (Kind.Token, "<token>=<who>,<x>,<y>[,<stage>]"),
		["OPEN"] = (Kind.Token, "<token>=<who>,<x>,<y>,<side>"),
		["CLOSE"] = (Kind.Token, "<token>=<who>,<x>,<y>,<side>"),
		["TARGET"] = (Kind.Token, "<token>=<who>,<tokens>"),
		["TURN"] = (Kind.Token, "<token>=<who>"),
		["BAR"] = (Kind.Token, "<token>/<bar>=<who>,<value>"),
		["CONDITION"] = (Kind.Token, "<token>/<condition>=<who>,<1 or 0>"),
		["SHOW"] = (Kind.Any, "<address>=<person>[,<whose view>]"),
		["UNDO"] = (Kind.Stage, "<stage>=<who>"),
		["GET"] = (Kind.Any, "<address>[/<key>]"),
		["SET"] = (Kind.Any, "<address>/<key>=<value>"),
		["DELETE"] = (Kind.Any, "<address>"),
		["RULES"] = (Kind.Game, "<tabletop>"),
		["REFRESH"] = (Kind.Nothing, "<tabletop or character>"),
	};

	/// <summary>What an address has to name.</summary>
	private enum Kind { Nothing, Any, Game, Stage, Token }

	[SharpCommand(Name = "@TABLETOP", Output = CommandOutput.Value, CommandLock = "FLAG^WIZARD",
		Switches = ["LIST", "CREATE", "MEMBER", "UNMEMBER", "ADDSTAGE", "COPYSTAGE", "ALL", "TURNS", "DOOR", "PING", "ADDTOKEN", "HIDDEN", "MOVE", "PLACE", "OPEN", "CLOSE",
			"TARGET", "TURN", "BAR", "CONDITION", "SHOW", "GET", "SET", "DELETE", "RULES", "REFRESH", "UNDO", "QUIET"],
		Behavior = CB.Default | CB.EqSplit, MinArgs = 0, MaxArgs = 2, ParameterNames = ["address", "value"])]
	public static async ValueTask<Option<CallState>> Tabletop(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var services = parser.ServiceProvider;
		var mediator = services.GetRequiredService<IMediator>();
		var service = services.GetRequiredService<TabletopService>();
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var enactor = await parser.CurrentState.KnownEnactorObject(mediator);
		var switches = parser.CurrentState.Switches.ToHashSet();
		// The lock guards the command as well: this says so in words.
		if (!await executor.IsWizard())
		{
			await services.GetRequiredService<INotifyService>().Notify(executor, "Permission denied. @tabletop is for wizards: type +tabletop.");
			return new CallState("#-1 PERMISSION DENIED");
		}
		var reply = new TabletopReply(services.GetRequiredService<INotifyService>(), enactor, switches.Contains("QUIET"));
		if (!await service.IsOnAsync()) return await reply.WarnAsync(TabletopParts.Off, TabletopParts.NoTabletop);

		var (left, right) = (Given("0") ?? "", Given("1"));
		// /all, /hidden and /quiet say how.
		var action = switches.FirstOrDefault(each => each is not ("ALL" or "HIDDEN" or "QUIET"));
		if (action is null && left.Length == 0) action = "LIST";
		var named = new TabletopNamed(null);
		if (action != "LIST" && (action is null || Usage[action].Kind != Kind.Nothing))
		{
			named = TabletopParts.Find(service, left);
			if (named.Why is { } why) return await reply.WarnAsync(why switch { TabletopParts.NoStage => $"There is no stage {left}.", TabletopParts.NoToken => $"There is no token {left}.", _ => $"There is no tabletop {left}." }, why);
			var kind = named.Token is not null ? Kind.Token : named.Stage is not null ? Kind.Stage : Kind.Game;
			if (action is not null && Usage[action].Kind is var wanted and not Kind.Any && wanted != kind) return await HowAsync();
			reply.About = named.Stage;
		}

		switch (action)
		{
			case "LIST":
				if (left.Length > 0 && await PersonAsync(left) is null) return await NobodyAsync(left);
				return await reply.ShowAsync(await TabletopScreen.ListAsync(services, left.Length > 0 ? await PersonAsync(left) : null));
			case null: return await reply.ShowAsync(await TabletopScreen.OfAsync(services, named, null));
			case "SHOW":
				var shown = Parts(right ?? "", 2);
				if (await PersonAsync(shown[0]) is not { } reader) return await NobodyAsync(shown[0]);
				if (shown.Length == 1) return await reply.ShowAsync(await TabletopScreen.OfAsync(services, named, reader), reader);
				return await PersonAsync(shown[1]) is { } other ? await reply.ShowAsync(await TabletopScreen.OfAsync(services, named, other), reader) : await NobodyAsync(shown[1]);
			case "GET": return await GetAsync();
			case "RULES": return await reply.ShowAsync(await TabletopScreen.RulesAsync(services, named.Game!));
			case "REFRESH": return await RefreshAsync();
			case "DELETE": return await DeleteAsync();
			case "SET": return await SetAsync();
			case "CREATE":
				{
					if (Parts(left, 2) is not [var storyteller, { Length: > 0 } name]) return await HowAsync();
					if (await PersonAsync(storyteller) is not { } person) return await NobodyAsync(storyteller);
					return await reply.DoneAsync(await service.CreateAsync(person, right is null ? name : $"{name}={right}"), made => ($"{made.Name} is tabletop {made.Id}.", made.Id));
				}
			case "MEMBER" or "UNMEMBER":
				{
					// A stage has members; a person of a tabletop has one of three parts.
					var part = action == "MEMBER" ? TabletopParts.Part(named.Rest) : null;
					var complete = named.Stage is null && action == "MEMBER" ? part is not null : named.Rest.Length == 0;
					if (right is not { Length: > 0 } || named.Token is not null || !complete) return await HowAsync();
					if (await PersonAsync(right) is not { } person) return await NobodyAsync(right);
					if (named.Stage is { } on)
					{
						return await reply.DoneAsync(await service.StageMemberAsync(enactor, on, person, action == "MEMBER"),
							_ => ($"{person.Object().Name} {(action == "MEMBER" ? "may open this stage" : "is no longer a member of this stage")}.", ""));
					}
					return await reply.DoneAsync(await service.MemberAsync(enactor, named.Game!.Id, person, part),
						game => (part is null ? $"{person.Object().Name} is no longer at {game.Name}." : $"{person.Object().Name} is a {TabletopService.Word(part)} at {game.Name}.", ""));
				}
		}

		// Everything else is done by somebody: <who>, and what each needs after that.
		var given = Parts(right ?? "", 2);
		if (given[0].Length == 0) return await HowAsync();
		if (await PersonAsync(given[0]) is not { } who) return await NobodyAsync(given[0]);
		reply.Who = who;
		var rest = given.Length > 1 ? given[1] : "";
		return await (action switch
		{
			"ADDSTAGE" => AddStageAsync(),
			"COPYSTAGE" => CopyStageAsync(),
			"TURNS" => TurnsAsync(),
			"DOOR" => DoorAsync(),
			"PING" => PingAsync(),
			"ADDTOKEN" => AddTokenAsync(),
			"MOVE" => MoveAsync(),
			"PLACE" => PlaceAsync(),
			"OPEN" or "CLOSE" => UseDoorAsync(action == "OPEN"),
			"TARGET" => TargetAsync(),
			"TURN" => TurnAsync(),
			"UNDO" => UndoAsync(),
			"BAR" => BarAsync(),
			_ => ConditionAsync(),
		});

		string? Given(string name) => parser.CurrentState.ArgumentList.TryGetValue(name, out var argument) ? argument.Message?.ToPlainText().Trim() ?? "" : null;

		// The last part keeps its commas.
		static string[] Parts(string text, int most) => text.Split(',', most, StringSplitOptions.TrimEntries);

		async ValueTask<AnySharpObject?> PersonAsync(string name) =>
			name.Length > 0 && await services.GetRequiredService<ILocateService>().LocatePlayer(parser, executor, executor, name) is AnySharpObject found ? found : null;

		ValueTask<Option<CallState>> NobodyAsync(string name) => reply.WarnAsync(name.Length == 0 ? "Which person?" : $"There is no character called {name}.", TabletopParts.NoPerson);

		ValueTask<Option<CallState>> HowAsync() => reply.WarnAsync($"@tabletop/{action!.ToLowerInvariant()} {Usage[action!].Usage}", "#-1 BAD ARGUMENTS");

		async ValueTask<AnySharpObject?> ObjectAsync(string name) =>
			name.Length > 0 && await services.GetRequiredService<ILocateService>().Locate(parser, executor, executor, name, LocateFlags.All) is AnySharpObject found ? found : null;

		// One value, or all there are
		async ValueTask<Option<CallState>> GetAsync()
		{
			var all = TabletopReader.All(services);
			if (named.Rest.Length > 0) return await reply.ShowAsync(MarkupText.Plain(await TabletopFunctions.ReadAsync(services, all, named, named.Rest)));
			var lines = new List<MString>();
			foreach (var key in named.Token is not null ? TabletopFunctions.TokenKeys : named.Stage is not null ? TabletopFunctions.StageKeys : TabletopFunctions.GameKeys)
			{
				// Whose it is, and whether one runs it, is about somebody.
				if (key is not ("runs" or "yours" or "json")) lines.Add(MarkupText.Plain($"{key}: {await TabletopFunctions.ReadAsync(services, all, named, key)}"));
			}
			return await reply.ShowAsync(MarkupText.Join(MarkupText.NewLine, lines));
		}

		async ValueTask<Option<CallState>> RefreshAsync()
		{
			if (TabletopParts.Find(service, left) is { Game: { } game, Why: null })
			{
				await service.RefreshAsync(game);
				return await reply.SayAsync($"The browsers of {game.Name} read it again, and its rules are asked again.");
			}
			if (await ObjectAsync(left) is not { } character) return await NobodyAsync(left);
			await service.RefreshAsync(character.Object().DBRef);
			return await reply.SayAsync($"The browsers of {character.Object().Name} read their stage again, and the rules are asked about them again.");
		}

		async ValueTask<Option<CallState>> DeleteAsync()
		{
			if (named.Rest.Length > 0) return await HowAsync();
			if (named is { Stage: { } stage, Token: { } token }) return await reply.DoneAsync(await service.RemoveAsync(enactor, stage, token.Id), _ => ($"{token.Name} is off the stage.", ""));
			if (named.Stage is { } on)
			{
				reply.About = null;
				return await reply.DoneAsync(await service.RemoveStageAsync(enactor, on), _ => ($"The stage {on.Name} is gone.", ""));
			}
			return await reply.DoneAsync(await service.EndAsync(enactor, named.Game!.Id));
		}

		async ValueTask<Option<CallState>> SetAsync()
		{
			if (named.Rest.Length == 0 || right is null) return await HowAsync();
			var key = named.Rest.ToLowerInvariant();
			AnySharpObject? about = null;
			if (key is "rules" or "storyteller" or "character" && right.Length > 0)
			{
				about = key == "rules" ? await ObjectAsync(right) : await PersonAsync(right);
				if (about is null) return await reply.WarnAsync($"There is no {(key == "rules" ? "object" : "character")} called {right}.", TabletopParts.NoPerson);
			}
			var value = about?.Object().Name ?? right;
			if (named is { Stage: { } stage, Token: { } token })
				return await reply.DoneAsync(await service.SetTokenAsync(enactor, stage, token.Id, key, right, about), _ => ($"{token.Name}: {key} is {(value.Length > 0 ? value : "what the rules say")}.", ""));
			if (named.Stage is { } on) return await reply.DoneAsync(await service.SetStageAsync(enactor, on, key, right, about), _ => ($"This stage: {key} is {(value.Length > 0 ? value : "not set")}.", ""));
			return await reply.DoneAsync(await service.SetGameAsync(enactor, named.Game!.Id, key, right, about), game => ($"{game.Name}: {key} is {(value.Length > 0 ? value : "not set")}.", ""));
		}

		// <map>,<level>[/<reality>],<name>
		async ValueTask<Option<CallState>> AddStageAsync()
		{
			if (Parts(rest, 3) is not [var map, var level, var name]) return await HowAsync();
			if (await ObjectAsync(map) is not { } found) return await reply.WarnAsync($"There is no map called {map}.", TabletopParts.NoPerson);
			if (TabletopParts.Level(level) is not { } on) return await reply.WarnAsync("The level of a map is a number.", "#-1 BAD LEVEL");
			return await reply.DoneAsync(await service.AddStageAsync(who, named.Game!.Id, name, found, on.Level, on.Reality), made => ($"This is stage {made.Address}. Players don't see it yet.", made.Address));
		}

		// [<tabletop>],[<name>]
		async ValueTask<Option<CallState>> CopyStageAsync()
		{
			var (from, to) = (named.Stage!, Parts(rest, 2));
			var id = to[0].Length > 0 ? to[0] : from.Tabletop;
			return await reply.DoneAsync(await service.CopyStageAsync(who, from, id, to.Length > 1 ? to[1] : "", switches.Contains("ALL")),
				made => ($"This is stage {made.Address}, a copy of {from.Name}. Players don't see it yet.", made.Address));
		}

		async ValueTask<Option<CallState>> TurnsAsync() => rest.ToLowerInvariant() switch
		{
			"start" => await reply.DoneAsync(await service.StartTurnsAsync(who, named.Stage!)),
			"next" => await reply.DoneAsync(await service.EndTurnAsync(who, named.Stage!)),
			"stop" => await reply.DoneAsync(await service.StopTurnsAsync(who, named.Stage!)),
			_ => await HowAsync(),
		};

		async ValueTask<Option<CallState>> TurnAsync() => await reply.DoneAsync(await service.GiveTurnAsync(who, named.Stage!, named.Token!.Id));

		async ValueTask<Option<CallState>> UndoAsync() => await service.UndoAsync(who, named.Stage!) switch
		{
			Error<string> error => await reply.WarnAsync(error.Value, $"#-1 {error.Value}"),
			string done => await reply.SayAsync(done, done),
		};

		// <x>,<y>,<side>[,<state>]
		async ValueTask<(int X, int Y, int Dx, int Dy)?> SideAsync(string[] at)
		{
			if (at.Length < 3 || TabletopParts.Place(at[0], at[1]) is not var (x, y)) return null;
			var space = (await services.GetRequiredService<TabletopGrounds>().AroundAsync(named.Stage!, x, y))?.Ground.Space ?? "";
			return TabletopSides.Parse(space, at[2]) is { } side && (Library.API.MapSpaces.IsHex(space) || side.Dx == 0 || side.Dy == 0) ? (x, y, side.Dx, side.Dy) : null;
		}

		async ValueTask<Option<CallState>> DoorAsync()
		{
			if (Parts(rest, 4) is not [_, _, _, var state] door || await SideAsync(door) is not var (x, y, dx, dy) || !TabletopParts.Door(state, out var stands)) return await HowAsync();
			return await reply.DoneAsync(await service.SetDoorAsync(who, named.Stage!, x, y, dx, dy, stands),
				_ => (stands is null ? "There is no door there but the map's own." : $"The door is {stands.ToString()!.ToLowerInvariant()}.", ""));
		}

		async ValueTask<Option<CallState>> UseDoorAsync(bool open)
		{
			if (await SideAsync(Parts(rest, 3)) is not var (x, y, dx, dy)) return await HowAsync();
			return await reply.DoneAsync(await service.UseDoorAsync(who, named.Stage!, named.Token!.Id, x, y, dx, dy, open), _ => ($"{named.Token!.Name} {(open ? "opens" : "closes")} the door.", ""));
		}

		async ValueTask<Option<CallState>> PingAsync() => Parts(rest, 2) is [var across, var up] && TabletopParts.Place(across, up) is var (x, y)
			? await reply.DoneAsync(await service.PingAsync(who, named.Stage!, x, y), _ => ($"{who.Object().Name} points at {x},{y}.", ""))
			: await HowAsync();

		// [<character>],<x>,<y>,<name>
		async ValueTask<Option<CallState>> AddTokenAsync()
		{
			if (Parts(rest, 4) is not [var played, var across, var up, ..] token || TabletopParts.Place(across, up) is not var (x, y)) return await HowAsync();
			var character = played.Length > 0 ? await PersonAsync(played) : null;
			if (character is null && played.Length > 0) return await NobodyAsync(played);
			return await reply.DoneAsync(await service.AddAsync(who, named.Stage!, token.Length > 3 ? token[3] : "", character, x, y, switches.Contains("HIDDEN")),
				made => ($"{made.Tokens[^1].Name} is at {x},{y}, token {made.AddressOf(made.Tokens[^1])}.", made.AddressOf(made.Tokens[^1])));
		}

		// <x>,<y>, or <directions>
		async ValueTask<Option<CallState>> MoveAsync()
		{
			var (stage, token) = (named.Stage!, named.Token!);
			if (Parts(rest, 2) is [var across, var up])
				return TabletopParts.Place(across, up) is var (x, y) ? await reply.DoneAsync(await service.MoveAsync(who, stage, token.Id, x, y), Moved) : await HowAsync();
			var space = (await services.GetRequiredService<TabletopGrounds>().AroundAsync(stage, token.X, token.Y))?.Ground.Space ?? "";
			var steps = new List<(int Dx, int Dy)>();
			foreach (var word in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				if (TabletopSides.Parse(space, word) is not { } step) return await reply.WarnAsync($"{word} is no direction here. There are {TabletopSides.All(space)}.", "#-1 BAD DIRECTION");
				steps.Add(step);
			}
			return steps.Count == 0 ? await HowAsync() : await reply.DoneAsync(await service.StepAsync(who, stage, token.Id, steps), Moved);

			(string, string) Moved(TabletopStage after) => after.Token(token.Id) is { } there ? ($"{there.Name} moves to {there.X},{there.Y}.", $"{there.X},{there.Y}") : ("", "");
		}

		// <x>,<y>[,<stage>]
		async ValueTask<Option<CallState>> PlaceAsync()
		{
			if (Parts(rest, 3) is not [var across, var up, ..] at || TabletopParts.Place(across, up) is not var (x, y)) return await HowAsync();
			var to = at.Length > 2 && at[2].Length > 0 ? TabletopParts.Find(service, at[2].Contains('/') ? at[2] : $"{named.Game!.Id}/{at[2]}") : null;
			if (to is not null && (to.Stage is null || to.Game?.Id != named.Game!.Id)) return await reply.WarnAsync("A token stays at its tabletop, and that is no stage of it.", TabletopParts.NoStage);
			return await reply.DoneAsync(await service.PlaceAsync(who, named.Stage!, named.Token!.Id, x, y, to?.Stage?.Id),
				after => after.Token(named.Token!.Id) is { } there ? ($"{there.Name} is at {there.X},{there.Y}.", after.AddressOf(there)) : ("", ""));
		}

		// Numbers or full addresses, with spaces between
		async ValueTask<Option<CallState>> TargetAsync()
		{
			var (stage, targets) = (named.Stage!, new List<TabletopToken>());
			foreach (var word in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				if (TabletopParts.Find(service, word.Contains('/') ? word : $"{stage.Address}/{word}") is not { Token: { } target } at || at.Stage?.Address != stage.Address)
					return await reply.WarnAsync($"There is no token {word} on this stage.", TabletopParts.NoToken);
				targets.Add(target);
			}
			return await reply.DoneAsync(await service.TargetAsync(who, stage, named.Token!.Id, [.. targets.Select(target => target.Id)]),
				_ => (targets.Count == 0 ? $"{named.Token!.Name} has no target." : $"{named.Token!.Name} targets {string.Join(", ", targets.Select(target => target.Name))}.", ""));
		}

		// A number, <number>/<most>, +<number> or -<number>; nothing takes the bar away
		async ValueTask<Option<CallState>> BarAsync()
		{
			var (stage, token, name) = (named.Stage!, named.Token!, named.Rest);
			if (name.Length is 0 or > TabletopParts.MostBarName) return await HowAsync();
			if (rest.Length == 0) return await reply.DoneAsync(await service.BarAsync(who, stage, token.Id, new TabletopBar(name, 0, 0)), _ => ($"{token.Name} has no {name} bar.", ""));
			var rules = services.GetRequiredService<TabletopRuleBook>();
			// A bar the token hasn't is counted from how it is offered.
			if (TabletopParts.Bar((await rules.BarsAsync(stage, token)).Concat((await rules.OfferedBarsAsync(stage)).Select(offered => offered.Bar)), name, rest) is not { } bar) return await reply.WarnAsync("Give a bar as numbers, such as 12/20.", "#-1 BAD BAR");
			return await reply.DoneAsync(await service.BarAsync(who, stage, token.Id, bar), _ => ($"{token.Name} has {bar.Name} {TabletopBoard.Text(bar.Value)}/{TabletopBoard.Text(bar.Max)}.", ""));
		}

		async ValueTask<Option<CallState>> ConditionAsync()
		{
			var (token, name) = (named.Token!, named.Rest);
			if (name.Length is 0 or > TabletopParts.MostConditionName || rest is not ("0" or "1")) return await HowAsync();
			return await reply.DoneAsync(await service.ConditionAsync(who, named.Stage!, token.Id, new TabletopCondition(name), rest == "1"), _ => ($"{token.Name} is {(rest == "1" ? "" : "no longer ")}{name}.", ""));
		}
	}
}
