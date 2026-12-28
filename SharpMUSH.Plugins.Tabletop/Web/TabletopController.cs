using System.Security.Claims;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Commands;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.Tabletop.View;

namespace SharpMUSH.Plugins.Tabletop.Web;

/// <summary>
/// What the World map's overlay asks and does, as the character its reader acts as. A refusal is a 409 whose body is the reason, in words for
/// the reader.
/// <list type="bullet">
///   <item><c>GET api/tabletop?map=#50</c>: the tabletops on a map, with <c>&amp;reality=</c> those in one of its realities too (<see cref="TabletopList"/>).</item>
///   <item><c>POST api/tabletop?map=#50&amp;level=0</c>: starts one, with its name as the ask's <c>name</c>.</item>
///   <item><c>GET api/tabletop/{id}</c>: one tabletop (<see cref="TabletopView"/>).</item>
///   <item><c>GET api/tabletop/{id}/tokens/{token}</c>: what a token can do (<see cref="ChoiceView"/>).</item>
///   <item><c>POST api/tabletop/{id}</c>: does something (<see cref="TabletopAsk"/>), and answers with the tabletop as it is then.</item>
/// </list>
/// </summary>
[ApiController, Route("api/tabletop"), Authorize]
public sealed class TabletopController(TabletopService service, TabletopViews views, TabletopRuleBook rules, TabletopLive live, IMediator mediator) : ControllerBase
{
	private const string CharacterClaim = "character_dbref";

	/// <summary>The character the reader acts as; null for a visitor, and while the game has no tabletop.</summary>
	private async ValueTask<AnySharpObject?> ReaderAsync(CancellationToken cancellationToken) =>
		await service.IsOnAsync() && DBRef.TryParse(User.FindFirstValue(CharacterClaim) ?? "", out var who) && await mediator.Send(new GetObjectNodeQuery(who!.Value), cancellationToken) is AnySharpObject reader ? reader : null;

	private async ValueTask<AnySharpObject?> MapAsync(string map, CancellationToken cancellationToken) =>
		DBRef.TryParse(map, out var dbref) && await mediator.Send(new GetObjectNodeQuery(dbref!.Value), cancellationToken) is AnySharpObject found ? found : null;

	[HttpGet]
	public async Task<IActionResult> List([FromQuery] string map, [FromQuery] string? reality, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || await MapAsync(map, cancellationToken) is not { } on) return NotFound();
		var entries = new List<TabletopEntry>();
		foreach (var game in service.List(on.Object().DBRef).Where(each => each.Reality is null || each.Reality == reality))
		{
			var part = await service.TakesPartAsync(reader, game);
			if (part || game.Open) entries.Add(new TabletopEntry(game.Id, game.Name, game.Level, part));
		}
		return Ok(new TabletopList(entries, await service.MayStartAsync(reader, on)));
	}

	[HttpPost]
	public async Task<IActionResult> Start([FromQuery] string map, [FromQuery] int level, [FromQuery] string? reality, TabletopAsk ask, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || await MapAsync(map, cancellationToken) is not { } on) return NotFound();
		return await AnswerAsync(await service.StartAsync(reader, on, level, reality, ask.Name ?? ""), reader, cancellationToken);
	}

	[HttpGet("{id}")]
	public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || service.Get(id) is not { } game || !await service.MayLookAsync(reader, game)) return NotFound();
		live.Watches(game.Id, reader.Object().DBRef);
		return Ok(await views.ViewAsync(game, reader, cancellationToken));
	}

	[HttpGet("{id}/tokens/{token}")]
	public async Task<IActionResult> Choice(string id, string token, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || service.Get(id) is not { } game || game.Token(token) is not { } found
			|| (!await service.RunsAsync(reader, game) && !await service.PlaysAsync(reader, found))) return NotFound();
		return await views.ChoiceAsync(game, found, reader, cancellationToken) is { } choice ? Ok(choice) : NotFound();
	}

	[HttpPost("{id}")]
	public async Task<IActionResult> Do(string id, TabletopAsk ask, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || service.Get(id) is not { } game || !await service.MayLookAsync(reader, game)) return NotFound();
		var token = ask.Token ?? "";
		var (x, y) = (ask.X ?? 0, ask.Y ?? 0);
		var value = ask.Value?.Trim() ?? "";
		return await AnswerAsync(ask.Verb switch
		{
			"move" => await service.MoveAsync(reader, id, token, x, y),
			"door" when Side(ask) is var (dx, dy) => await service.DoorAsync(reader, id, token, x, y, dx, dy, value == "open"),
			"set-door" when Side(ask) is var (dx, dy) && value.Length == 0 => await service.SetDoorAsync(reader, id, x, y, dx, dy, null),
			"set-door" when Side(ask) is var (dx, dy) && !char.IsAsciiDigit(value.FirstOrDefault()) && Enum.TryParse<TabletopDoorState>(value, true, out var state) && Enum.IsDefined(state) =>
				await service.SetDoorAsync(reader, id, x, y, dx, dy, state),
			"target" => await service.TargetAsync(reader, id, token, value.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
			"ping" => await service.PingAsync(reader, id, x, y),
			"end-turn" => await service.EndTurnAsync(reader, id),
			"turns" => await service.StartTurnsAsync(reader, id),
			"stop" => await service.StopTurnsAsync(reader, id),
			"add" => await AddAsync(reader, id, ask.Name ?? "", x, y, value == "hidden", cancellationToken),
			"remove" => await service.RemoveAsync(reader, id, token),
			"set" when ask.Name is not "character" => await service.SetTokenAsync(reader, id, token, ask.Name ?? "", value),
			"bar" => await BarAsync(reader, game, token, ask.Name?.Trim() ?? "", value),
			"condition" when ask.Name?.Trim() is { Length: > 0 and <= TabletopService.MostName } condition => await service.ConditionAsync(reader, id, token, new TabletopCondition(condition)),
			"end" => await service.EndAsync(reader, id),
			_ => new Error<string>("There is no such thing to do."),
		}, reader, cancellationToken);
	}

	/// <summary>The side a door is asked for on: one step to a neighbour, and no corner of a square.</summary>
	private static (int Dx, int Dy)? Side(TabletopAsk ask) =>
		(ask.Dx, ask.Dy) is ({ } dx, { } dy) && (dx, dy) is (0, 1) or (1, 0) or (0, -1) or (-1, 0) or (1, -1) or (-1, 1) ? (ask.Dx!.Value, ask.Dy!.Value) : null;

	/// <summary>A name that is a player's puts down that character; any other is a token the storyteller plays.</summary>
	private async ValueTask<Result<TabletopGame>> AddAsync(AnySharpObject reader, string id, string name, int x, int y, bool hidden, CancellationToken cancellationToken)
	{
		AnySharpObject? character = null;
		if (name.StartsWith('*'))
		{
			if (await mediator.CreateStream(new GetPlayerQuery(name[1..].Trim()), cancellationToken).FirstOrDefaultAsync(cancellationToken) is not { } player) return new Error<string>($"There is no character called {name[1..].Trim()}.");
			character = player;
		}
		return await service.AddAsync(reader, id, name, character, x, y, hidden);
	}

	/// <summary>A bar at <c>12/20</c>, or without an amount no such bar any more.</summary>
	private async ValueTask<Result<TabletopGame>> BarAsync(AnySharpObject reader, TabletopGame game, string token, string name, string amount)
	{
		if (game.Token(token) is not { } found || name.Length is 0 or > TabletopParts.MostBarName) return new Error<string>("Give the bar a short name, such as HP.");
		var bar = amount.Length == 0 ? new TabletopBar(name, 0, 0) : TabletopParts.Bar(await rules.BarsAsync(game, found), name, amount);
		return bar is null ? new Error<string>("Give a bar as numbers, such as 12/20.") : await service.BarAsync(reader, game.Id, token, bar);
	}

	private async Task<IActionResult> AnswerAsync(Result<TabletopGame> result, AnySharpObject reader, CancellationToken cancellationToken)
	{
		switch (result)
		{
			case Error<string> error: return Conflict(error.Value);
			case TabletopGame game when service.Get(game.Id) is { } now:
				live.Watches(now.Id, reader.Object().DBRef);
				return Ok(await views.ViewAsync(now, reader, cancellationToken));
			default: return NoContent();
		}
	}
}
