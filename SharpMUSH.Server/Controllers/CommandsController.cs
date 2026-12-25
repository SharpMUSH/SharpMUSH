using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The portal's one route for game commands: runs a line as the account session's character and
/// answers with what it produced.
///
/// Routes:
///   POST /api/commands        — { command, result?, character? } → { output, result, truncated }
///   POST /api/commands/batch  — { steps: [{ command, result, expect, keep? }], character?, id? } → { answers, refused, busy }
///   POST /api/commands/eval   — { expression, arguments?, object?, character? } → { output, result, truncated }
///
/// It acts as the character the session is bound to, whatever character a terminal in the same tab
/// is playing. A request that names a <c>character</c> runs only while the session is still bound to
/// it, and is answered 409 otherwise — so a flow of several commands cannot carry on as another
/// character when the tab switches mid-way. An account with too many commands pending is answered 429. It runs anything the character could type, softcode <c>$</c>-commands included, and
/// nothing more: the character's own permissions decide what the command may do.
///
/// <c>eval</c> is the Softcode Editor's console. It evaluates an expression with <c>%0</c>-<c>%9</c> set, as
/// the character or, for an object the character controls, as that object — how the editor runs an
/// attribute's unsaved text the way <c>u()</c> would run it once saved. Running code as an object needs
/// what writing that code onto the object needs, so control is the test.
///
/// An app the player allowed (<c>api/oauth</c>) may call both with its access token when it holds the <c>commands</c>
/// scope. It acts as the character the player allowed it, with that character's own permissions, and a command
/// restricted with <c>noapp</c> refuses it.
/// </summary>
[ApiController]
[Route("api/commands")]
[Authorize(Policy = DelegatedPolicies.Commands)]
public class CommandsController(
	IPortalCommandService commands,
	PortalBatchRuns batches,
	IVisibleWorldProjection projection,
	IMediator mediator,
	IPermissionService permissions,
	IRealityPolicy reality,
	IOptionsWrapper<SharpMUSHOptions> options) : ControllerBase
{
	/// <summary>The longest line accepted, the same 5 MiB as a line typed over telnet or in the portal terminal.</summary>
	public const int MaxCommandLength = 5 * 1024 * 1024;

	/// <summary>The longest expression <c>eval</c> accepts: an attribute's whole text, not one typed line.</summary>
	public const int MaxExpressionLength = 65536;

	/// <summary><c>%0</c> to <c>%9</c>.</summary>
	public const int MaxArguments = 10;

	/// <summary>
	/// The portal acts only as a character that could connect now, as PLAY and the terminal token ask: account
	/// sign-in while logins are off needs only one character that may, and the session starts on its primary.
	/// </summary>
	private const string MayNotConnect = "This character may not connect now, so the portal does not act as it.";

	[HttpPost]
	public async Task<ActionResult<PortalCommandResponse>> Run([FromBody] PortalCommandRequest request, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(request.Command)) return BadRequest("A command is required.");
		if (request.Command.Length > MaxCommandLength || request.Result?.Length > MaxCommandLength)
			return BadRequest($"A command or result expression may be at most {MaxCommandLength} characters.");
		// One line: a newline would make the second line part of the first command's argument, not a command.
		if (request.Command.AsSpan().ContainsAny('\r', '\n')) return BadRequest("A command is one line.");

		DBRef? pinned = null;
		if (request.Character is not null && !DBRef.TryParse(request.Character, out pinned))
			return BadRequest("The character must be an objid.");

		if (User.GetCapabilityActor() is not { } actor
			|| await User.ResolvePlayerAsync(projection, ct) is not { } character) return Unauthorized();
		if (pinned is { } expected && !character.Object.DBRef.Matches(expected))
			return Problem($"This session now acts as {character.Object.Name}, not {expected}; the command was not run.",
				statusCode: StatusCodes.Status409Conflict);
		if (!await new AnySharpObject(character).MayConnect(options.CurrentValue, ct))
			return Problem(MayNotConnect, statusCode: StatusCodes.Status403Forbidden);

		return Answer(await commands.RunAsync(actor.AccountId, character, OAuthBearerAuthenticationHandler.App(User), request, ct));
	}

	/// <summary>
	/// Runs commands one after another and stops after the first whose result is not as expected. The first refusal is answered as
	/// <see cref="Run"/> answers it; a later one is reported beside the answers of the commands that ran.
	/// A batch sent again under its id goes on after the last command that ran.
	/// </summary>
	[HttpPost("batch")]
	public async Task<ActionResult<PortalCommandBatchResponse>> RunBatch([FromBody] PortalCommandBatchRequest request, CancellationToken ct)
	{
		if (request.Steps is not { Count: > 0 and <= PortalCommandBatchRequest.MaxSteps } steps)
			return BadRequest($"A batch has 1 to {PortalCommandBatchRequest.MaxSteps} commands.");
		if (steps.Any(step => step is null || string.IsNullOrWhiteSpace(step.Command) || string.IsNullOrWhiteSpace(step.Result)))
			return BadRequest("Each command of a batch needs a result expression.");

		if (request.Id?.Length > PortalCommandBatchRequest.MaxIdLength)
			return BadRequest($"The id of a batch may be at most {PortalCommandBatchRequest.MaxIdLength} characters.");

		var run = batches.Of(User.GetCapabilityActor()?.AccountId, request);
		if (!run.Steps.SequenceEqual(steps)) return BadRequest("Another batch was sent under this id.");
		await run.Gate.WaitAsync(ct);
		try
		{
			while (!run.Ended)
			{
				ct.ThrowIfCancellationRequested();
				var step = steps[run.Answers.Count];
				// A command that has started is waited for even when the caller is gone: whether it ran must be known if the batch is sent again.
				var answered = await Run(new PortalCommandRequest(PortalCommandStep.Resolve(step.Command, run.Kept), PortalCommandStep.Resolve(step.Result, run.Kept), request.Character),
					CancellationToken.None);
				if (answered.Value is not { } answer)
				{
					if (run.Answers.Count == 0) return answered.Result!;
					var refusal = answered.Result as ObjectResult;
					return new PortalCommandBatchResponse([.. run.Answers], (refusal?.Value as ProblemDetails)?.Detail ?? refusal?.Value as string ?? "The command was not run.",
						refusal?.StatusCode == StatusCodes.Status429TooManyRequests);
				}
				run.Answers.Add(answer);
				if (step.Keep is { } name && step.Worked(answer.Result)) run.Kept[name] = answer.Result!.Trim();
			}
			return new PortalCommandBatchResponse([.. run.Answers]);
		}
		finally
		{
			run.Gate.Release();
		}
	}

	[HttpPost("eval")]
	public async Task<ActionResult<PortalCommandResponse>> Evaluate([FromBody] PortalEvalRequest request, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(request.Expression)) return BadRequest("An expression is required.");
		if (request.Expression.Length > MaxExpressionLength)
			return BadRequest($"An expression may be at most {MaxExpressionLength} characters.");
		if (request.Arguments is { Count: > MaxArguments }) return BadRequest($"At most {MaxArguments} arguments, %0 to %9.");
		if (request.Arguments?.Any(a => a is null || a.Length > MaxCommandLength) == true)
			return BadRequest($"An argument may be at most {MaxCommandLength} characters.");

		DBRef? pinned = null;
		if (request.Character is not null && !DBRef.TryParse(request.Character, out pinned))
			return BadRequest("The character must be an objid.");

		if (User.GetCapabilityActor() is not { } actor
			|| await User.ResolvePlayerAsync(projection, ct) is not { } character) return Unauthorized();
		if (pinned is { } expected && !character.Object.DBRef.Matches(expected))
			return Problem($"This session now acts as {character.Object.Name}, not {expected}; nothing was evaluated.",
				statusCode: StatusCodes.Status409Conflict);
		if (!await new AnySharpObject(character).MayConnect(options.CurrentValue, ct))
			return Problem(MayNotConnect, statusCode: StatusCodes.Status403Forbidden);

		DBRef? self = null;
		if (request.Object is { } number)
		{
			// Unknown and imperceptible read the same, as the object API answers them.
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is not AnySharpObject target
				|| !await reality.CanPerceiveAsync(character.Object.DBRef, target.Object().DBRef, ct))
				return NotFound();
			if (!await permissions.Controls(character, target))
				return Problem(ErrorMessages.Returns.PermissionDenied, statusCode: StatusCodes.Status403Forbidden);
			self = target.Object().DBRef;
		}

		return Answer(await commands.EvaluateAsync(actor.AccountId, character, OAuthBearerAuthenticationHandler.App(User), self, request, ct));
	}

	private ActionResult<PortalCommandResponse> Answer(PortalCommandOutcome outcome) => outcome switch
	{
		PortalCommandResponse response => response,
		TooManyCommands busy => Problem($"At most {busy.Limit} commands may be pending at once; try again when one has finished.",
			statusCode: StatusCodes.Status429TooManyRequests),
		InputThrottled throttled => Problem(ThrottleNoticeService.TextFor(throttled.Limit, throttled.Value),
			statusCode: throttled.Limit == ThrottleLimit.InputLimit
				? StatusCodes.Status413PayloadTooLarge
				: StatusCodes.Status429TooManyRequests),
		Error<string> error => Problem(error.Value, statusCode: StatusCodes.Status503ServiceUnavailable),
	};
}
