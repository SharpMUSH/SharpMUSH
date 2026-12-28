using System.Security.Claims;
using System.Text.RegularExpressions;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Commands;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.View;

namespace SharpMUSH.Plugins.Tabletop.Web;

/// <summary>
/// What the World map's overlay reads, as the character its reader acts as. It changes no tabletop: that is what <c>+tabletop</c> is for, in the browser
/// as well.
/// <list type="bullet">
///   <item><c>GET api/tabletops</c>: the tabletops the reader may look at, and with <c>?map=#50</c> whether they may set up that map (<see cref="TabletopList"/>).</item>
///   <item><c>GET api/tabletops/5</c>: a tabletop, its people and its stages (<see cref="TabletopGameView"/>).</item>
///   <item><c>GET api/tabletops/5/stages/2</c>: a stage (<see cref="StageView"/>), and with <c>?as=#7:123</c>, for its storytellers, as that person sees it.</item>
///   <item><c>GET api/tabletops/5/stages/2/tokens/7</c>: what a token of the reader's can do (<see cref="ChoiceView"/>).</item>
///   <item><c>POST api/tabletops/pictures</c>: adds a picture to the game's image library (<see cref="PictureUpload"/>), and answers its address.</item>
/// </list>
/// </summary>
[ApiController, Route("api/tabletops"), Authorize]
public sealed partial class TabletopController(TabletopService service, TabletopSight sight, TabletopViews views, TabletopLive live, IPermissionService permissions, ILockService locks, IMediator mediator,
	IAuthorizationService authorization, IWikiAssetService library) : ControllerBase
{
	private const string CharacterClaim = "character_dbref";

	/// <summary>The lock on a map that says who else may set it up as a stage, which <c>+tabletop</c> checks: <c>@lock/user:TABLETOP &lt;map&gt;=&lt;key&gt;</c>.</summary>
	private const string UseLock = "TABLETOP";

	/// <summary>The largest picture that is taken, in bytes. The page sends far smaller ones.</summary>
	private const int MostBytes = 4 * 1024 * 1024;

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
		return Ok(new TabletopList(entries, (await service.WhereAsync(who, cancellationToken)).Game?.Id, map is not null && await ObjectAsync(map, cancellationToken) is { } on && await MayUseAsync(who, on),
			(await authorization.AuthorizeAsync(User, PortalPermission.MediaUpload)).Succeeded));
	}

	[HttpPost("pictures"), Authorize(Policy = PortalPermission.MediaUpload), RequestSizeLimit(2 * MostBytes)]
	public async Task<IActionResult> Upload([FromBody] PictureUpload picture, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who }) return NotFound();
		var file = new byte[picture.Data.Length / 4 * 3 + 3];
		if (!Convert.TryFromBase64String(picture.Data, file, out var length) || Kind(file.AsSpan(0, length)) is not { } kind) return BadRequest("That is no PNG, JPEG, GIF or WebP picture.");
		if (length > MostBytes) return BadRequest($"A picture is at most {MostBytes / 1024 / 1024} MB.");
		var name = Path.GetFileNameWithoutExtension(picture.Name) is { Length: > 0 } given ? given : "token";
		using var content = new MemoryStream(file, 0, length);
		return await library.SaveAsync($"{NotInAddress().Replace(name, "-")}.{kind}", $"image/{kind}", content, who.Object().DBRef.ToString(), ct: cancellationToken) switch
		{
			WikiAsset asset => Ok(new PictureView($"/api/wiki-assets/{asset.Id}/{asset.FileName}")),
			Error<string> error => Problem(error.Value),
		};
	}

	/// <summary>What kind of picture a file is, by how it begins; null for anything else.</summary>
	private static string? Kind(ReadOnlySpan<byte> file) => file switch
	{
		[0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "png",
		[0xFF, 0xD8, 0xFF, ..] => "jpeg",
		[(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "gif",
		[(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "webp",
		_ => null,
	};

	/// <summary>What the name of a file leaves out, so that its address can be typed in a command.</summary>
	[GeneratedRegex("[^A-Za-z0-9_-]+")]
	private static partial Regex NotInAddress();

	[HttpGet("{id}")]
	public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who } reader || service.Get(id) is not { } game || !await reader.MayLookAsync(game)) return NotFound();
		live.Watches(game.Id, who.Object().DBRef);
		return Ok(await views.GameAsync(game, reader, cancellationToken));
	}

	[HttpGet("{id}/stages/{stage}")]
	public async Task<IActionResult> Stage(string id, string stage, [FromQuery(Name = "as")] string? other, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { Who: { } who } reader || TabletopParts.Find(service, $"{id}/{stage}") is not { Stage: { } found } || !await reader.MayLookAsync(found)) return NotFound();
		live.Watches(found.Address, who.Object().DBRef);
		if (other is null) return Ok(await views.StageAsync(found, reader, cancellationToken));
		if (!await reader.RunsAsync(found) || await ObjectAsync(other, cancellationToken) is not { } person) return NotFound();
		var theirs = new TabletopReader(service, sight, person);
		return await theirs.MayLookAsync(found) ? Ok(await views.StageAsync(found, theirs, cancellationToken)) : NotFound();
	}

	[HttpGet("{id}/stages/{stage}/tokens/{token}")]
	public async Task<IActionResult> Choice(string id, string stage, string token, CancellationToken cancellationToken)
	{
		if (await ReaderAsync(cancellationToken) is not { } reader || TabletopParts.Find(service, $"{id}/{stage}/{token}") is not { Stage: { } at, Token: { } found }
			|| !await reader.MayLookAsync(at) || (!await reader.RunsAsync(at) && !await reader.PlaysAsync(found))) return NotFound();
		return await views.ChoiceAsync(at, found, reader, cancellationToken) is { } choice ? Ok(choice) : NotFound();
	}
}
