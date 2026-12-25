using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Runs game commands as the tab's acting character through <c>POST api/commands</c>, and hands back
/// what the command answered.
/// </summary>
/// <remarks>
/// This is the portal's route for a command it issues itself, as opposed to one the player types into
/// the terminal: it acts as the character the account session is bound to whatever the terminal is
/// playing, needs no terminal at all, and its answer belongs to this call alone.
/// </remarks>
public class GameCommandService(IHttpClientFactory httpClientFactory)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	/// <summary>
	/// Runs <paramref name="command"/> as one typed line. <paramref name="result"/>, when given, is an
	/// expression evaluated as the character straight after it, with nothing else in the game running in
	/// between; its value comes back as <see cref="PortalCommandResponse.Result"/>.
	/// <paramref name="character"/>, an objid, pins the command to that character: if the session has
	/// moved on to another, the server refuses it rather than running it as the other one.
	/// </summary>
	public Task<ApiResult<PortalCommandResponse>> RunAsync(string command, string? result = null, string? character = null) =>
		Client.PostApiAsync<PortalCommandRequest, PortalCommandResponse>(
			"api/commands", new PortalCommandRequest(command, result, character), "The server returned no command result.");

	/// <summary>
	/// Runs <paramref name="steps"/> one after another in one request, up to the first whose result is not as expected.
	/// <paramref name="character"/> pins them to that character, as in <see cref="RunAsync"/>. When no answer comes, the same steps can be
	/// sent again under the same <paramref name="id"/>: none of them runs twice.
	/// </summary>
	public Task<ApiResult<PortalCommandBatchResponse>> RunBatchAsync(IReadOnlyList<PortalCommandStep> steps, string? character = null, string? id = null) =>
		Client.PostApiAsync<PortalCommandBatchRequest, PortalCommandBatchResponse>(
			"api/commands/batch", new PortalCommandBatchRequest(steps, character, id), "The server returned no command results.");

	/// <summary>
	/// Evaluates <paramref name="expression"/> with <paramref name="arguments"/> as <c>%0</c>-<c>%9</c>, as the
	/// tab's character or, given <paramref name="objectDbref"/>, as that object (which the character must
	/// control): <c>%!</c> and <c>me</c> are then the object and <c>%#</c> the character, as under <c>u()</c>.
	/// The value comes back as <see cref="PortalCommandResponse.Result"/>, and anything the character was
	/// told meanwhile as <see cref="PortalCommandResponse.Output"/>.
	/// </summary>
	public Task<ApiResult<PortalCommandResponse>> EvaluateAsync(string expression, IReadOnlyList<string>? arguments = null,
		int? objectDbref = null, string? character = null) =>
		Client.PostApiAsync<PortalEvalRequest, PortalCommandResponse>(
			"api/commands/eval", new PortalEvalRequest(expression, arguments, objectDbref, character),
			"The server returned no evaluation result.");

	/// <summary>
	/// Whether the tab's character holds <paramref name="permission"/> (<c>permission(%#,%0)</c>), such as the
	/// <c>scene.join</c> a scene asks of whoever joins it; null when the server did not say, so a page leaves its
	/// controls as they were rather than closing them on a failed request.
	/// </summary>
	public async Task<bool?> HoldsPermissionAsync(string permission) =>
		await EvaluateAsync("permission(%#,%0)", [permission]) switch
		{
			PortalCommandResponse { Result: "1" } => true,
			PortalCommandResponse { Result: "0" } => false,
			_ => null,
		};

	/// <summary>
	/// Whether typing <paramref name="line"/> as the tab's character reaches a $-command held in an attribute whose
	/// name matches <paramref name="attribute"/> (<c>scan()</c>); null when the server did not say. How a page finds
	/// that a package adding a command is installed, such as scene-rooms' <c>+scene/create/copy</c>.
	/// </summary>
	public async Task<bool?> TakesCommandAsync(string line, string attribute) =>
		await EvaluateAsync("t(match(scan(%#,%0),*/%1))", [line, attribute]) switch
		{
			PortalCommandResponse { Result: "1" } => true,
			PortalCommandResponse { Result: "0" } => false,
			_ => null,
		};
}
