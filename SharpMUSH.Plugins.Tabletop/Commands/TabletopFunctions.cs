using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// What softcode reads of the tabletops. Each function answers for the object that asks, as the commands do: it sees what that object may look at,
/// and a token hidden from it is not there.
/// </summary>
public static class TabletopFunctions
{
	private const string BadField = "#-1 BAD FIELD";

	private sealed record Reading(IServiceProvider Services, TabletopService Service, AnySharpObject Reader, TabletopGame Game, TabletopSeen Seen, bool Runs)
	{
		public TabletopToken? Token(string name) => TabletopParts.Token(Game, Seen, Reader, name);

		public ValueTask<TabletopBoard?> AroundAsync(TabletopToken token) => Services.GetRequiredService<TabletopGrounds>().AroundAsync(Game, token.X, token.Y);
	}

	private static string Arg(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(CultureInfo.InvariantCulture), out var given) ? given.Message?.ToPlainText().Trim() ?? "" : "";

	private static async ValueTask<CallState> ReadAsync(IMUSHCodeParser parser, string id, Func<Reading, ValueTask<string>> read)
	{
		var services = parser.ServiceProvider;
		var service = services.GetRequiredService<TabletopService>();
		var reader = await TabletopParts.ExecutorAsync(parser);
		if (!await service.IsOnAsync() || await TabletopParts.GameAsync(service, reader, id) is not { } game) return new CallState(TabletopParts.NoTabletop);
		var runs = await service.RunsAsync(reader, game);
		var seen = await services.GetRequiredService<TabletopSight>().SeenAsync(game, reader.Object().DBRef, runs);
		return new CallState(await read(new Reading(services, service, reader, game, seen, runs)));
	}

	/// <summary>tabletops([&lt;object&gt;]): the numbers of the tabletops on a map, or of those a character has a part in; without one, of every tabletop you may look at.</summary>
	[SharpFunction(Name = "tabletops", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["object"])]
	public static async ValueTask<CallState> Tabletops(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var service = parser.ServiceProvider.GetRequiredService<TabletopService>();
		if (!await service.IsOnAsync()) return new CallState("");
		var reader = await TabletopParts.ExecutorAsync(parser);
		DBRef? about = null;
		if (Arg(parser, 0) is { Length: > 0 } name)
		{
			if (await parser.ServiceProvider.GetRequiredService<ILocateService>().LocateAndNotifyIfInvalid(parser, reader, reader, name, LocateFlags.All) is not AnySharpObject found) return new CallState("#-1 NO MATCH");
			about = found.Object().DBRef;
		}
		var sight = parser.ServiceProvider.GetRequiredService<TabletopSight>();
		var ids = new List<string>();
		foreach (var game in service.List())
		{
			if (!await service.MayLookAsync(reader, game)) continue;
			if (about?.ToString() is not { } objid || game.Map == objid || game.Storyteller == objid) ids.Add(game.Id);
			else if (game.Tokens.FirstOrDefault(token => token.Character == objid) is { } token
				&& (await sight.SeenAsync(game, reader.Object().DBRef, await service.RunsAsync(reader, game))).Tokens.Contains(token.Id)) ids.Add(game.Id);
		}
		return new CallState(string.Join(' ', ids));
	}

	/// <summary>tabletop(&lt;tabletop&gt;, &lt;field&gt;): one thing about a tabletop.</summary>
	[SharpFunction(Name = "tabletop", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "field"])]
	public static ValueTask<CallState> Tabletop(IMUSHCodeParser parser, SharpFunctionAttribute _2) => ReadAsync(parser, Arg(parser, 0), async reading =>
	{
		var game = reading.Game;
		return Arg(parser, 1).ToLowerInvariant() switch
		{
			"" or "name" => game.Name,
			"id" => game.Id,
			"map" => game.Map,
			"level" => game.Level.ToString(CultureInfo.InvariantCulture),
			"reality" => game.Reality ?? "",
			"storyteller" => game.Storyteller,
			"round" => game.Round.ToString(CultureInfo.InvariantCulture),
			"turn" => reading.Seen.Tokens.Contains(game.Turn ?? "") ? game.Turn! : "",
			"order" => string.Join(' ', game.Order().Where(token => reading.Seen.Tokens.Contains(token.Id)).Select(token => token.Id)),
			"tokens" => string.Join(' ', game.Tokens.Where(token => reading.Seen.Tokens.Contains(token.Id)).Select(token => token.Id)),
			"system" => await reading.Services.GetRequiredService<TabletopRuleBook>().SystemAsync(game) ?? "",
			"runs" => reading.Runs ? "1" : "0",
			_ => BadField,
		};
	});

	/// <summary>tabletoken(&lt;tabletop&gt;, &lt;token&gt;[, &lt;field&gt;]): one thing about a token, or without a field all of it as JSON.</summary>
	[SharpFunction(Name = "tabletoken", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "token", "field"])]
	public static ValueTask<CallState> Token(IMUSHCodeParser parser, SharpFunctionAttribute _2) => ReadAsync(parser, Arg(parser, 0), async reading =>
	{
		if (reading.Token(Arg(parser, 1)) is not { } token) return TabletopParts.NoToken;
		var game = reading.Game;
		return Arg(parser, 2).ToLowerInvariant() switch
		{
			"" => JsonSerializer.Serialize((await reading.Services.GetRequiredService<TabletopViews>().ViewAsync(game, reading.Reader)).Tokens.First(each => each.Id == token.Id), Json),
			"id" => token.Id,
			"name" => token.Name,
			"character" => token.Character ?? "",
			"place" => $"{token.X},{token.Y}",
			"x" => token.X.ToString(CultureInfo.InvariantCulture),
			"y" => token.Y.ToString(CultureInfo.InvariantCulture),
			"land" => (await reading.AroundAsync(token))?.Ground.Place(token.X, token.Y)?.Type ?? "",
			"size" => ((await reading.Service.SizedAsync(game, token)).Size ?? 1).ToString(CultureInfo.InvariantCulture),
			"speed" => TabletopBoard.Text(await reading.Service.SpeedAsync(game, token)),
			"moved" => TabletopBoard.Text(token.Moved),
			"left" => TabletopBoard.Text(await reading.Service.LeftAsync(game, token)),
			"order" => token.Order is { } order ? TabletopBoard.Text(order) : "",
			"targets" => string.Join(' ', token.Targets.Where(reading.Seen.Tokens.Contains)),
			"conditions" => string.Join('|', (await reading.Services.GetRequiredService<TabletopRuleBook>().ConditionsAsync(game, token)).Select(condition => condition.Name)),
			"hidden" => token.Hidden ? "1" : "0",
			_ => BadField,
		};
	});

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	/// <summary>tabletopdistance(&lt;tabletop&gt;, &lt;token&gt;, &lt;token&gt;): how many squares apart two tokens are, counted as the rules count corner steps.</summary>
	[SharpFunction(Name = "tabletopdistance", MinArgs = 3, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "token", "token"])]
	public static ValueTask<CallState> Distance(IMUSHCodeParser parser, SharpFunctionAttribute _2) => BetweenAsync(parser, async (reading, one, other) =>
		await reading.AroundAsync(one) is { } board
			? TabletopBoard.Text(TabletopBoard.Distance(board.Ground.Space, await reading.Services.GetRequiredService<TabletopRuleBook>().DiagonalAsync(reading.Game), one, other))
			: TabletopParts.BadPlace);

	/// <summary>tabletopsees(&lt;tabletop&gt;, &lt;token&gt;, &lt;token&gt;): whether the first token sees the second: past walls and shut doors, and as far as it sees.</summary>
	[SharpFunction(Name = "tabletopsees", MinArgs = 3, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "token", "token"])]
	public static ValueTask<CallState> Sees(IMUSHCodeParser parser, SharpFunctionAttribute _2) => BetweenAsync(parser, async (reading, one, other) =>
	{
		var from = await reading.Services.GetRequiredService<TabletopSight>().FromAsync(reading.Game, one);
		return other.Squares().Any(from.Contains) ? "1" : "0";
	});

	private static ValueTask<CallState> BetweenAsync(IMUSHCodeParser parser, Func<Reading, TabletopToken, TabletopToken, ValueTask<string>> read) => ReadAsync(parser, Arg(parser, 0), async reading =>
		reading.Token(Arg(parser, 1)) is { } one && reading.Token(Arg(parser, 2)) is { } other
			? await read(reading, await reading.Service.SizedAsync(reading.Game, one), await reading.Service.SizedAsync(reading.Game, other))
			: TabletopParts.NoToken);

	/// <summary>
	/// tabletopnear(&lt;tabletop&gt;, &lt;token&gt;, &lt;squares&gt;): the numbers of the other tokens within that many squares, the nearest first.
	/// </summary>
	[SharpFunction(Name = "tabletopnear", MinArgs = 3, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "token", "squares"])]
	public static ValueTask<CallState> Near(IMUSHCodeParser parser, SharpFunctionAttribute _2) => ReadAsync(parser, Arg(parser, 0), async reading =>
	{
		if (reading.Token(Arg(parser, 1)) is not { } token) return TabletopParts.NoToken;
		if (!double.TryParse(Arg(parser, 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var squares) || squares < 0) return "#-1 ARGUMENT MUST BE NUMBER";
		if (await reading.AroundAsync(token) is not { } board) return TabletopParts.BadPlace;
		var diagonal = await reading.Services.GetRequiredService<TabletopRuleBook>().DiagonalAsync(reading.Game);
		var from = await reading.Service.SizedAsync(reading.Game, token);
		var near = new List<(string Id, double Distance)>();
		foreach (var other in reading.Game.Tokens.Where(each => each.Id != token.Id && reading.Seen.Tokens.Contains(each.Id)))
		{
			near.Add((other.Id, TabletopBoard.Distance(board.Ground.Space, diagonal, from, await reading.Service.SizedAsync(reading.Game, other))));
		}
		return string.Join(' ', near.Where(each => each.Distance <= squares).OrderBy(each => each.Distance).Select(each => each.Id));
	});

	/// <summary>tabletopdraw(&lt;tabletop&gt;[, &lt;token or place&gt;[, &lt;radius&gt;]]): the tabletop drawn with letters round a token or a place, as you see it.</summary>
	[SharpFunction(Name = "tabletopdraw", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "centre", "radius"])]
	public static ValueTask<CallState> Draw(IMUSHCodeParser parser, SharpFunctionAttribute _2) => ReadAsync(parser, Arg(parser, 0), async reading =>
	{
		var radius = 8;
		if (Arg(parser, 2) is { Length: > 0 } given && (!int.TryParse(given, out radius) || radius is < 0 or > TabletopDrawing.MostRadius)) return "#-1 BAD RADIUS";
		var centre = Arg(parser, 1);
		if ((TabletopParts.Place(centre) ?? (reading.Token(centre) is { } token ? (token.X, token.Y) : null)) is not var (x, y)) return TabletopParts.NoToken;
		return await TabletopScreen.DrawAsync(reading.Services, reading.Game, reading.Reader, x, y, radius);
	});
}
