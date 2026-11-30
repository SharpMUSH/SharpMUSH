using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services.Listings;
using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The directory listings page: where the game stands on mu*index and Intermud-3, and the actions
/// that change it. Each change is audited.
/// </summary>
[ApiController]
[Route("api/listings")]
[Authorize(Policy = PortalPermission.ConfigAdmin)]
public class ListingsController(
	DirectoryListingService listings,
	IntermudService intermud,
	IAuditLog audit) : ControllerBase
{
	[HttpGet]
	public async Task<ActionResult<ListingsResponse>> Get() => Ok(await listings.StatusAsync());

	/// <summary>Submits the game's telnet address to mu*index.</summary>
	[HttpPost("muindex/submit")]
	public async Task<ActionResult<ListingsResponse>> Submit(CancellationToken cancellationToken)
	{
		var status = await listings.SubmitAsync(cancellationToken);
		await audit.RecordPortalAsync(User, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, "listings.muindex"),
			JsonSerializer.Serialize(new { submitted = status.Address, state = status.State.ToString() }));
		return Ok(await listings.StatusAsync());
	}

	/// <summary>Asks mu*index where the game stands now.</summary>
	[HttpPost("muindex/refresh")]
	public async Task<ActionResult<ListingsResponse>> Refresh(CancellationToken cancellationToken)
	{
		await listings.RefreshAsync(cancellationToken);
		return Ok(await listings.StatusAsync());
	}

	/// <summary>Asks mu*index to stop crawling the game, or to start again.</summary>
	[HttpPut("muindex/opt-out")]
	public async Task<ActionResult<ListingsResponse>> OptOut([FromBody] MuIndexOptOutRequest request)
	{
		await listings.SetOptOutAsync(request.OptedOut);
		await audit.RecordPortalAsync(User, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, "mssp"),
			JsonSerializer.Serialize(new { variable = DirectoryListingService.OptOutVariable, set = request.OptedOut }));
		return Ok(await listings.StatusAsync());
	}

	/// <summary>Joins or leaves Intermud-3, or changes the name or router.</summary>
	[HttpPut("intermud")]
	public async Task<ActionResult<ListingsResponse>> Intermud([FromBody] IntermudSettingsRequest request) =>
		await intermud.ApplyAsync(request) switch
		{
			IntermudStatus status => await AppliedAsync(status),
			Error<string> error => BadRequest(new { error = error.Value })
		};

	private async Task<ActionResult<ListingsResponse>> AppliedAsync(IntermudStatus status)
	{
		await audit.RecordPortalAsync(User, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, "listings.intermud"),
			JsonSerializer.Serialize(new { enabled = status.Enabled, name = status.MudName, router = status.Router }));
		return Ok(await listings.StatusAsync());
	}
}
