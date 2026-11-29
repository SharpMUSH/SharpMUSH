using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.DebugCapture;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The portal's debug capture guide (<see cref="IDebugCaptureService"/>): staff with the packages permission turn on
/// DEBUG, VERBOSE and forwarding for a package's objects, run the command that fails, read what the objects said,
/// and everything is put back.
///
/// Routes:
///   GET  /api/packages/{id}/debug-objects          — the package's objects and what each has set
///   POST /api/packages/debug-captures              — start one; output goes to the character this session plays
///   GET  /api/packages/debug-captures/{id}?from=N  — lines from N on; asking keeps the capture running
///   POST /api/packages/debug-captures/{id}/finish  — put everything back, answer with every line
/// </summary>
[ApiController]
[Route("api/packages")]
[Authorize(Policy = PortalPermission.PackagesAdmin)]
public class PackageDebugCaptureController(IDebugCaptureService captures, IVisibleWorldProjection projection) : ControllerBase
{
	private const string NoCharacter = "The output goes to the character this tab plays. Choose a character first.";

	[HttpGet("{id}/debug-objects")]
	public async Task<ActionResult<IReadOnlyList<DebugCaptureObjectDto>>> Objects(string id, CancellationToken ct)
		=> await User.ResolvePlayerAsync(projection, ct) is not { } character
			? Problem(NoCharacter, statusCode: StatusCodes.Status409Conflict)
			: await captures.ListObjectsAsync(character, id, ct) switch
			{
				IReadOnlyList<DebugCaptureObjectDto> objects => Ok(objects),
				NotFound _ => NotFound(),
			};

	[HttpPost("debug-captures")]
	public async Task<ActionResult<DebugCaptureDto>> Start([FromBody] StartDebugCaptureRequest request, CancellationToken ct)
		=> await User.ResolvePlayerAsync(projection, ct) is not { } character
			? Problem(NoCharacter, statusCode: StatusCodes.Status409Conflict)
			: await captures.StartAsync(character, request, ct) switch
			{
				DebugCaptureDto started => Ok(started),
				NotFound _ => NotFound(),
				Error<string> error => Problem(error.Value, statusCode: StatusCodes.Status400BadRequest),
				DebugCaptureBusy busy => Problem(busy.Reason, statusCode: StatusCodes.Status409Conflict),
			};

	[HttpGet("debug-captures/{captureId}")]
	public async Task<ActionResult<DebugCaptureDto>> Get(string captureId, [FromQuery] int from, CancellationToken ct)
		=> await Answer(ct, (character, token) => captures.GetAsync(character, captureId, from, token));

	[HttpPost("debug-captures/{captureId}/finish")]
	public async Task<ActionResult<DebugCaptureDto>> Finish(string captureId, CancellationToken ct)
		=> await Answer(ct, (character, token) => captures.FinishAsync(character, captureId, token));

	private async Task<ActionResult<DebugCaptureDto>> Answer(CancellationToken ct,
		Func<SharpPlayer, CancellationToken, ValueTask<Found<DebugCaptureDto>>> act)
		=> await User.ResolvePlayerAsync(projection, ct) is not { } character
			? Problem(NoCharacter, statusCode: StatusCodes.Status409Conflict)
			: await act(character, ct) switch
			{
				DebugCaptureDto capture => Ok(capture),
				NotFound _ => NotFound(),
			};
}
