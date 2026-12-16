using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The portal's layout styles. Reading is anonymous, since a visitor's portal has a layout too. Editing, the default
/// and the list players may choose from take <see cref="PortalPermission.LayoutAdmin"/>, as themes and widget layouts
/// do. A signed-in account reads and sets its own choice under <c>mine</c>.
/// </summary>
[ApiController]
[Route("api/layout-styles")]
public class LayoutStylesController(
	IPortalLayoutStyleService layouts,
	BearerAccountResolver bearer,
	IAuditLog audit) : ControllerBase
{
	[HttpGet]
	[AllowAnonymous]
	public async Task<ActionResult<PortalLayoutStylesResponse>> Get() => Ok(await layouts.GetLayoutsAsync());

	[HttpPost]
	[Authorize(Policy = PortalPermission.LayoutAdmin)]
	public async Task<ActionResult<PortalLayoutStyle>> Create([FromBody] PortalLayoutStyleRequest request)
		=> await layouts.CreateAsync(request) switch
		{
			PortalLayoutStyle layout => await SavedAsync(layout, "created"),
			Error<string> error => BadRequest(new { error = error.Value }),
		};

	[HttpPut("{id}")]
	[Authorize(Policy = PortalPermission.LayoutAdmin)]
	public async Task<ActionResult<PortalLayoutStyle>> Update(string id, [FromBody] PortalLayoutStyleRequest request)
		=> await layouts.UpdateAsync(id, request) switch
		{
			PortalLayoutStyle layout => await SavedAsync(layout, "saved"),
			Library.DiscriminatedUnions.NotFound => NotFound(),
			Error<string> error => BadRequest(new { error = error.Value }),
		};

	[HttpDelete("{id}")]
	[Authorize(Policy = PortalPermission.LayoutAdmin)]
	public async Task<ActionResult<PortalLayoutStylesResponse>> Delete(string id)
		=> await layouts.DeleteAsync(id) switch
		{
			PortalLayoutStylesResponse left => await ChangedAsync(id, "deleted", left),
			Library.DiscriminatedUnions.NotFound => NotFound(),
			Error<string> error => BadRequest(new { error = error.Value }),
		};

	[HttpPut("default")]
	[Authorize(Policy = PortalPermission.LayoutAdmin)]
	public async Task<ActionResult<PortalLayoutStylesResponse>> SetDefault([FromBody] DefaultLayoutStyleRequest request)
		=> await layouts.SetDefaultAsync(request.LayoutId) switch
		{
			PortalLayoutStylesResponse all => await ChangedAsync(request.LayoutId, "made default", all),
			Library.DiscriminatedUnions.NotFound => NotFound(),
			Error<string> error => BadRequest(new { error = error.Value }),
		};

	[HttpPut("choosable")]
	[Authorize(Policy = PortalPermission.LayoutAdmin)]
	public async Task<ActionResult<PortalLayoutStylesResponse>> SetChoosable([FromBody] ChoosableLayoutStylesRequest request)
		=> await layouts.SetChoosableAsync(request.LayoutIds ?? []) switch
		{
			PortalLayoutStylesResponse all => await ChangedAsync("choosable", string.Join(", ", all.Choosable), all),
			Error<string> error => BadRequest(new { error = error.Value }),
		};

	/// <summary>The signed-in account's own layout style; null when it chose none.</summary>
	[HttpGet("mine")]
	[AllowAnonymous]
	public async Task<IActionResult> GetMine()
		=> await bearer.ResolveAsync(this) switch
		{
			SignedInAccount account => Ok(await layouts.GetAccountChoiceAsync(account.Id)),
			ActionResult refused => refused,
		};

	/// <summary>Sets the signed-in account's own layout style, for every device; null goes back to the game default.</summary>
	[HttpPut("mine")]
	[AllowAnonymous]
	public async Task<IActionResult> SetMine([FromBody] AccountLayoutStyle request)
		=> await bearer.ResolveAsync(this) switch
		{
			SignedInAccount account => await layouts.SetAccountChoiceAsync(account.Id, request.LayoutId) switch
			{
				AccountLayoutStyle stored => Ok(stored),
				Error<string> error => BadRequest(new { error = error.Value }),
			},
			ActionResult refused => refused,
		};

	private async Task<ActionResult<PortalLayoutStyle>> SavedAsync(PortalLayoutStyle layout, string what)
	{
		await RecordAsync(layout.Id, what);
		return Ok(layout);
	}

	private async Task<ActionResult<PortalLayoutStylesResponse>> ChangedAsync(string id, string what, PortalLayoutStylesResponse all)
	{
		await RecordAsync(id, what);
		return Ok(all);
	}

	private ValueTask RecordAsync(string id, string what)
		=> audit.RecordPortalAsync(User, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, $"layout-style:{id}"), what);
}
