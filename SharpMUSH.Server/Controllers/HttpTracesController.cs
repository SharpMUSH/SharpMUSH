using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Reads back the softcode trace of an HTTP request a portal application made while its traffic was being logged
/// (<see cref="HttpRequestTraces"/>). The request's response named it in its <c>X-SharpMUSH-Trace</c> header.
///
/// Routes:
///   GET /api/http-traces/{id} — { lines, outputs, truncated }, once, for the character the request was made as; 404 otherwise
/// </summary>
[ApiController]
[Route("api/http-traces")]
[Authorize(AuthenticationSchemes = AccountSessionAuthenticationHandler.SchemeName)]
public class HttpTracesController(HttpRequestTraces traces) : ControllerBase
{
	/// <summary>
	/// A request's trace: the lines it showed, how many characters at the end of each are the output it reports (0 for
	/// none), and whether the log filled before it ended.
	/// </summary>
	public sealed record HttpTraceResponse(IReadOnlyList<string> Lines, IReadOnlyList<int> Outputs, bool Truncated);

	[HttpGet("{id}")]
	public ActionResult<HttpTraceResponse> Get(string id)
		=> AccountSessionAuthenticationHandler.ActingCharacter(User) is { } viewer && traces.Take(id, viewer) is { } log
			? new HttpTraceResponse(log.Lines, log.Outputs, log.Truncated)
			: NotFound();
}
