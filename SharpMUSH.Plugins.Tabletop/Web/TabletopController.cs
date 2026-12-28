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
using SharpMUSH.Plugins.Tabletop.View;

namespace SharpMUSH.Plugins.Tabletop.Web;

/// <summary>
/// What the World map's overlay reads, as the character its reader acts as. It changes nothing: that is what <c>+tabletop</c> is for, in the browser as
/// well.
/// <list type="bullet">
///   <item><c>GET api/tabletops</c>: the tabletops the reader may look at, and with <c>?map=#50</c> whether they may set up that map (<see cref="TabletopList"/>).</item>
///   <item><c>GET api/tabletops/5</c>: a tabletop, its people and its stages (<see cref="TabletopGameView"/>).</item>
///   <item><c>GET api/tabletops/5/stages/2</c>: a stage (<see cref="StageView"/>).</item>
///   <item><c>GET api/tabletops/5/stages/2/tokens/7</c>: what a token of the reader's can do (<see cref="ChoiceView"/>).</item>
/// </list>
/// </summary>
[ApiController, Route("api/tabletops"), Authorize]
public sealed class TabletopController(TabletopService service, TabletopSight sight, TabletopViews views, TabletopLive live, IPermissionService permissions, ILockService locks, IMediator mediator) : ControllerBase
{
	private const string CharacterClaim = "character_dbref";

	/// <summary>The lock on a map that says who else may set it up as a stage, which <c>+tabletop</c> checks: <c>@lock/user:TABLETOP &lt;map&gt;=&lt;key&gt;</c>.</summary>
	private const string UseLock = "TABLETOP";

	/// <summary>The character the reader acts as; null for a visitor, and while the game has no tabletop.</summary>
	private async ValueTask<TabletopReader?> ReaderAsync(CancellationToken cancellationToken) =>
		await service.IsOnAsync() && await ObjectAsync(User.FindFirstValue(CharacterClaim) ?? "", cancellationToken) is { } reader ? new TabletopReader(service, sight, reader) : null;

	private async ValueTask<AnySharpObject?> ObjectAsync(string objid, CancellationToken cancellationToken) =>
		DBRef.TryParse(objid, out var dbref) && await mediator.Send(new GetObjectNodeQuery(dbref!.Value), cancellationToken) is AnySharpObject found ? found : null;

	private async ValueTask<bool> MayUseAsync(AnySharpObject reader, AnySharpObject map) =>
		await permissions.Controls(reader, map) || (await locks.LookupAsync(map, UseLock) is ResolvedLock && await locks.EvaluateType(UseLock, map, reader));

	[HttpGet]
	public async Task<IActionResult> List([FromQuery] string? map, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who } reader) return NotFound();
		var entries = new List<TabletopEntry>();
		foreach (var game in service.List())
		{
			if (await reader.MayLookAsync(game)) entries.Add(new TabletopEntry(game.Id, game.Name, await reader.RunsAsync(game)));
		}
		return Ok(new TabletopList(entries, (await service.WhereAsync(who, cancellationToken)).Game?.Id, map is not null && await ObjectAsync(map, cancellationToken) is { } on && await MayUseAsync(who, on)));
	}

	[HttpGet("{id}")]
	public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who } reader || service.Get(id) is not { } game || !await reader.MayLookAsync(game)) return NotFound();
		live.Watches(game.Id, who.Object().DBRef);
		return Ok(await views.GameAsync(game, reader, cancellationToken));
	}

	[HttpGet("{id}/stages/{stage}")]
	public async Task<IActionResult> Stage(string id, string stage, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who } reader || TabletopParts.Find(service, $"{id}/{stage}") is not { Stage: { } found } || !await reader.MayLookAsync(found)) return NotFound();
		live.Watches(found.Address, who.Object().DBRef);
		return Ok(await views.StageAsync(found, reader, cancellationToken));
	}

	[HttpGet("{id}/stages/{stage}/tokens/{token}")]
	public async Task<IActionResult> Choice(string id, string stage, string token, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || TabletopParts.Find(service, $"{id}/{stage}/{token}") is not { Stage: { } at, Token: { } found }
			|| !await reader.MayLookAsync(at) || (!await reader.RunsAsync(at) && !await reader.PlaysAsync(found))) return NotFound();
		return await views.ChoiceAsync(at, found, reader, cancellationToken) is { } choice ? Ok(choice) : NotFound();
	}
}
