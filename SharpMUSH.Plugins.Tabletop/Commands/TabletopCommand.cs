using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// <c>@tabletop[/&lt;switch&gt;] [&lt;tabletop&gt;][=&lt;value&gt;]</c>: starts, shows, sets and ends the games played with tokens on a map, and runs their turns and
/// doors. Without a number it is the reader's own tabletop.
/// </summary>
public static class TabletopCommand
{
	[SharpCommand(Name = "@TABLETOP", Switches = ["LIST", "NEW", "END", "SET", "TURNS", "NEXT", "STOP", "DOOR", "RULES", "REFRESH"], Behavior = CB.Default | CB.EqSplit,
		MinArgs = 0, MaxArgs = 2, ParameterNames = ["tabletop", "value"])]
	public static async ValueTask<Option<CallState>> Tabletop(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var services = parser.ServiceProvider;
		var service = services.GetRequiredService<TabletopService>();
		var executor = await TabletopParts.ExecutorAsync(parser);
		var reply = new TabletopReply(services.GetRequiredService<INotifyService>(), executor);
		if (!await service.IsOnAsync()) return await reply.WarnAsync(TabletopParts.Off, TabletopParts.NoTabletop);
		var (left, right) = TabletopReply.Arguments(parser);
		var switches = parser.CurrentState.Switches.ToHashSet();

		if (switches.Contains("LIST")) return await ListAsync();
		if (switches.Contains("NEW")) return await NewAsync();
		if (switches.Contains("REFRESH")) return await RefreshAsync();
		if (switches.Contains("DOOR")) return await DoorAsync();
		if (await TabletopParts.GameAsync(service, executor, left) is not { } game)
			return left.Length == 0 && switches.Count == 0 ? await ListAsync() : await reply.WarnAsync(left.Length == 0 ? "You are on no tabletop. @tabletop/list shows them." : $"There is no tabletop {left}.", TabletopParts.NoTabletop);

		return switches.FirstOrDefault() switch
		{
			"END" => await reply.DoneAsync(await service.EndAsync(executor, game.Id)),
			"TURNS" => await reply.DoneAsync(await service.StartTurnsAsync(executor, game.Id)),
			"NEXT" when right is { Length: > 0 } => await GiveTurnAsync(game, right),
			"NEXT" => await reply.DoneAsync(await service.EndTurnAsync(executor, game.Id)),
			"STOP" => await reply.DoneAsync(await service.StopTurnsAsync(executor, game.Id)),
			"SET" => await SetAsync(game),
			"RULES" when await service.RunsAsync(executor, game) => await reply.ShowAsync(await TabletopScreen.RulesAsync(services, game)),
			"RULES" => await reply.WarnAsync("Only the storyteller can see that.", "#-1 PERMISSION DENIED"),
			_ => await reply.ShowAsync(await TabletopScreen.ShowAsync(services, game, executor)),
		};

		async ValueTask<Option<CallState>> ListAsync()
		{
			var rules = services.GetRequiredService<TabletopRuleBook>();
			var shown = new List<(TabletopGame, string, string, int)>();
			foreach (var each in service.List())
			{
				if (!await service.MayLookAsync(executor, each)) continue;
				var seen = await services.GetRequiredService<TabletopSight>().SeenAsync(each, executor.Object().DBRef, await service.RunsAsync(executor, each));
				shown.Add((each, await NameAsync(each.Map), await NameAsync(each.Storyteller), seen.Tokens.Count));
			}
			return await reply.ShowAsync(TabletopScreen.List(services, shown));

			async ValueTask<string> NameAsync(string objid) => (await rules.ObjectAsync(objid))?.Object().Name ?? "-";
		}

		// <map>[/<level>][/<reality>]=<name>
		async ValueTask<Option<CallState>> NewAsync()
		{
			var parts = left.Split('/', 3, StringSplitOptions.TrimEntries);
			if (parts[0].Length == 0) return await reply.WarnAsync("Which map? @tabletop/new <map>[/<level>]=<name>", TabletopParts.NoTabletop);
			var level = 0;
			if (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out level)) return await reply.WarnAsync($"{parts[1]} is not a level.", "#-1 BAD LEVEL");
			if (await services.GetRequiredService<ILocateService>().LocateAndNotifyIfInvalid(parser, executor, executor, parts[0], LocateFlags.All) is not AnySharpObject map)
				return new CallState("#-1 NO MATCH");
			return await reply.DoneAsync(await service.StartAsync(executor, map, level, parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null, right ?? ""),
				made => ($"{made.Name} is tabletop {made.Id}. Put tokens down with @token/add <name>=<x>,<y>.", made.Id));
		}

		async ValueTask<Option<CallState>> SetAsync(TabletopGame game)
		{
			var (setting, value) = TabletopReply.Setting(right ?? "");
			AnySharpObject? storyteller = null;
			if (setting == "storyteller" && value.Length > 0)
			{
				if (await services.GetRequiredService<ILocateService>().LocatePlayerAndNotifyIfInvalid(parser, executor, executor, value) is not AnySharpObject found) return new CallState("#-1 NO MATCH");
				storyteller = found;
			}
			return await reply.DoneAsync(await service.SetAsync(executor, game.Id, setting, value, storyteller), _ => ($"Set the {setting} of {game.Name}.", ""));
		}

		// [<tabletop>/]<x>,<y>/<side>=<state>
		async ValueTask<Option<CallState>> DoorAsync()
		{
			var parts = left.Split('/', StringSplitOptions.TrimEntries).ToList();
			if (parts.Count == 2) parts.Insert(0, "");
			if (parts.Count != 3 || TabletopParts.Place(parts[1]) is not { } at) return await reply.WarnAsync("Which door? @tabletop/door <x>,<y>/<side>=closed, open, locked, secret or none", TabletopParts.BadPlace);
			if (await TabletopParts.GameAsync(service, executor, parts[0]) is not { } game) return await reply.WarnAsync("There is no such tabletop.", TabletopParts.NoTabletop);
			var space = (await services.GetRequiredService<TabletopGrounds>().AroundAsync(game, at.X, at.Y))?.Ground.Space ?? "";
			if (TabletopSides.Parse(space, parts[2]) is not { } side || Library.Maps.MapSight.Distance(space, side.Dx, side.Dy) != 1 || (!Library.API.MapSpaces.IsHex(space) && side.Dx != 0 && side.Dy != 0))
				return await reply.WarnAsync($"{parts[2]} is not a side of a square there.", "#-1 NO SIDE");
			TabletopDoorState? state = null;
			switch (right?.Trim().ToLowerInvariant())
			{
				case "none": break;
				case { } word when Enum.TryParse<TabletopDoorState>(word, true, out var named) && Enum.IsDefined(named) && !char.IsAsciiDigit(word.FirstOrDefault()): state = named; break;
				default: return await reply.WarnAsync("A door is closed, open, locked, secret or none.", "#-1 BAD STATE");
			}
			return await reply.DoneAsync(await service.SetDoorAsync(executor, game.Id, at.X, at.Y, side.Dx, side.Dy, state),
				_ => (state is null ? "There is no door there but the map's own." : $"The door is {state.ToString()!.ToLowerInvariant()}.", ""));
		}

		async ValueTask<Option<CallState>> GiveTurnAsync(TabletopGame game, string named) =>
			(await TabletopParts.TokenAsync(service, services.GetRequiredService<TabletopSight>(), executor, $"{game.Id}/{named}")).Token is { } token
				? await reply.DoneAsync(await service.GiveTurnAsync(executor, game.Id, token.Id))
				: await reply.WarnAsync($"You see no token called {named} on {game.Name}.", TabletopParts.NoToken);

		// What a sheet says changed: a tabletop's tokens show it, or those of one character.
		async ValueTask<Option<CallState>> RefreshAsync()
		{
			if (left.Length > 0 && left.All(char.IsAsciiDigit))
			{
				if (await TabletopParts.GameAsync(service, executor, left) is not { } game) return await reply.WarnAsync($"There is no tabletop {left}.", TabletopParts.NoTabletop);
				await service.RefreshAsync(game);
				return await RefreshedAsync(game.Name);
			}
			if (await services.GetRequiredService<ILocateService>().LocateAndNotifyIfInvalid(parser, executor, executor, left.Length == 0 ? "me" : left, LocateFlags.All) is not AnySharpObject character)
				return new CallState("#-1 NO MATCH");
			await service.RefreshAsync(character.Object().DBRef);
			return await RefreshedAsync(character.Object().Name);

			ValueTask<Option<CallState>> RefreshedAsync(string name) =>
				reply.ShowAsync(TabletopNotice.Of($"The rules about {name} are asked again.", NoticeKind.Ok));
		}
	}
}

/// <summary>Answers whoever typed a command: with a line, and with what the command gives softcode.</summary>
public sealed class TabletopReply(INotifyService notify, AnySharpObject executor)
{
	public async ValueTask<Option<CallState>> ShowAsync(MString text)
	{
		await notify.Notify(executor, text);
		return new CallState("");
	}

	public async ValueTask<Option<CallState>> WarnAsync(string text, string result)
	{
		await notify.Notify(executor, TabletopNotice.Of(text, NoticeKind.Warn));
		return new CallState(result);
	}

	/// <summary>Says why it was refused, or what <paramref name="said"/> makes of it; without that, the lines everyone in the game reads are enough.</summary>
	public async ValueTask<Option<CallState>> DoneAsync(Result<TabletopGame> result, Func<TabletopGame, (string Text, string Result)>? said = null)
	{
		switch (result)
		{
			case Error<string> error: return await WarnAsync(error.Value, $"#-1 {error.Value}");
			case TabletopGame game when said?.Invoke(game) is var (text, given):
				await notify.Notify(executor, TabletopNotice.Of(text, NoticeKind.Ok));
				return new CallState(given);
			default: return new CallState("");
		}
	}

	/// <summary>The two sides of a command; the right one null when there is no <c>=</c>.</summary>
	public static (string Left, string? Right) Arguments(IMUSHCodeParser parser)
	{
		var arguments = parser.CurrentState.ArgumentList;
		return (Text("0") ?? "", Text("1"));

		string? Text(string name) => arguments.TryGetValue(name, out var given) ? given.Message?.ToPlainText().Trim() ?? "" : null;
	}

	/// <summary><c>&lt;setting&gt;:&lt;value&gt;</c>.</summary>
	public static (string Setting, string Value) Setting(string text) =>
		text.Split(':', 2, StringSplitOptions.TrimEntries) is [var name, var value] ? (name.ToLowerInvariant(), value) : (text.Trim().ToLowerInvariant(), "");
}
