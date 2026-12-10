using System.Text.Json.Serialization;
using SharpMUSH.Client.Models;
using SharpMUSH.Library.Models.Portal.Setup;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The buttons packages put beside each pose of a scene's story, such as the highlights package's favourite star. The
/// scene package's <c>scene/pose-actions</c> slot lists them (<c>GET api/scenes/pose-actions</c>, read once per page
/// load); each names two routes of its own package, one answering a scene's state for the viewer and one turning the
/// action on or off for a pose. The portal knows no package by name: a game whose packages fill the slot with nothing
/// shows no buttons.
/// </summary>
public sealed class PoseActionsService(IHttpClientFactory httpClientFactory, ServerInfoService? serverInfo = null)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	private Task<(IReadOnlyList<PoseAction> Actions, bool Keep)>? _actions;

	private sealed record ActionsDto([property: JsonPropertyName("actions")] IReadOnlyList<PoseAction> Actions);

	/// <summary>What an action's package says of the viewer and one scene.</summary>
	/// <param name="May">The viewer may use the action at all.</param>
	/// <param name="Own">The action is offered on the viewer's own poses too.</param>
	/// <param name="On">The scene's poses the action is on for the viewer.</param>
	public sealed record SceneState(
		[property: JsonPropertyName("may")] bool May,
		[property: JsonPropertyName("own")] bool Own,
		[property: JsonPropertyName("on")] IReadOnlyList<string> On);

	/// <summary>The answer to a press: the pose's state now, or the package's reason for refusing.</summary>
	public sealed record Toggled(
		[property: JsonPropertyName("ok")] bool Ok,
		[property: JsonPropertyName("on")] bool On,
		[property: JsonPropertyName("message")] string? Message,
		[property: JsonPropertyName("errors")] Dictionary<string, string>? Errors)
	{
		/// <summary>Why it was refused, as the package put it.</summary>
		public string? Refusal => Ok ? null : Errors?.GetValueOrDefault("_global") ?? Message;
	}

	private sealed record ToggleRequest(
		[property: JsonPropertyName("pose")] string Pose,
		[property: JsonPropertyName("on")] bool On);

	/// <summary>
	/// The pose actions the game's packages add, in the slot's order. The list, or a game without scenes, is kept for the
	/// page load; a failed request gives none and is asked again next time.
	/// </summary>
	public async Task<IReadOnlyList<PoseAction>> ActionsAsync()
	{
		var load = _actions ??= LoadActionsAsync();
		var (actions, keep) = await load;
		if (!keep && ReferenceEquals(_actions, load)) _actions = null;
		return actions;
	}

	private async Task<(IReadOnlyList<PoseAction> Actions, bool Keep)> LoadActionsAsync() =>
		await Client.GetFeatureApiAsync<ActionsDto>(serverInfo, GameFeatures.Scenes, "api/scenes/pose-actions",
			"The server listed no pose actions.") switch
		{
			ActionsDto { Actions: { } actions } => (actions, true),
			ApiFailure { Kind: ApiFailureKind.NotFound } => ([], true),
			_ => ([], false),
		};

	/// <summary>
	/// Every action's state for the viewer in <paramref name="sceneId"/>, as one set the story cascades, or null when no
	/// action answers. An action whose route fails is left out of the set.
	/// </summary>
	public async Task<PoseActionStates?> ForSceneAsync(string sceneId)
	{
		var actions = await ActionsAsync();
		if (actions.Count == 0) return null;

		var answers = await Task.WhenAll(actions.Select(async action => (action, state: await LoadAsync(action, sceneId))));
		var states = answers
			.Select(answer => answer.state is SceneState state ? new PoseActionState(this, answer.action, state) : null)
			.OfType<PoseActionState>()
			.ToList();
		return states.Count == 0 ? null : new PoseActionStates(states);
	}

	/// <summary>What <paramref name="action"/>'s package says of the viewer and <paramref name="sceneId"/>.</summary>
	public Task<ApiResult<SceneState>> LoadAsync(PoseAction action, string sceneId) =>
		Client.GetApiAsync<SceneState>($"{action.State}?scene={Uri.EscapeDataString(sceneId)}",
			$"The game said nothing about {action.Label}.");

	/// <summary>Turns <paramref name="action"/> on or off for pose <paramref name="poseId"/>.</summary>
	public Task<ApiResult<Toggled>> SetAsync(PoseAction action, string poseId, bool on) =>
		Client.PostApiAsync<ToggleRequest, Toggled>(action.Toggle, new ToggleRequest(poseId, on),
			$"The game did not answer {action.Label}.");
}
