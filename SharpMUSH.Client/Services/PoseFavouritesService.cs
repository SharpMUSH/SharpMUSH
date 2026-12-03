using System.Text.Json.Serialization;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The viewer's favourite poses in one scene, from the highlights package's routes: <c>GET /http/highlights/scene</c>
/// says which of the scene's poses the viewer favourited and whether they may favourite at all, and
/// <c>POST /http/highlights/toggle</c> favourites a pose or takes it back. The package keeps the favourites and decides
/// who may have them; a game without it answers 404, and a story then shows no star.
/// </summary>
public sealed class PoseFavouritesService(IHttpClientFactory httpClientFactory)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	/// <summary>What the package says of the viewer and one scene.</summary>
	/// <param name="May">The viewer may favourite poses at all (a character holding <c>scene.join</c>).</param>
	/// <param name="Own">A player's own poses may be favourites on this game.</param>
	/// <param name="Favourites">The scene's poses the viewer favourited.</param>
	public sealed record SceneFavourites(
		[property: JsonPropertyName("may")] bool May,
		[property: JsonPropertyName("own")] bool Own,
		[property: JsonPropertyName("favourites")] IReadOnlyList<string> Favourites);

	/// <summary>The answer to a press: the pose's state now, or the package's reason for refusing.</summary>
	public sealed record Toggled(
		[property: JsonPropertyName("ok")] bool Ok,
		[property: JsonPropertyName("favourite")] bool Favourite,
		[property: JsonPropertyName("message")] string? Message,
		[property: JsonPropertyName("errors")] Dictionary<string, string>? Errors)
	{
		/// <summary>Why it was refused, as the package put it.</summary>
		public string? Refusal => Ok ? null : Errors?.GetValueOrDefault("_global") ?? Message;
	}

	/// <summary>The viewer's favourites in <paramref name="sceneId"/>, or the failure (404 on a game without the package).</summary>
	public Task<ApiResult<SceneFavourites>> LoadAsync(string sceneId) =>
		Client.GetApiAsync<SceneFavourites>($"http/highlights/scene?scene={Uri.EscapeDataString(sceneId)}",
			"The game said nothing about favourites.");

	/// <summary>Makes pose <paramref name="poseId"/> one of the viewer's favourites, or takes it back.</summary>
	public Task<ApiResult<Toggled>> SetAsync(string poseId, bool favourite) =>
		Client.PostApiAsync<ToggleRequest, Toggled>("http/highlights/toggle", new ToggleRequest(poseId, favourite),
			"The game did not answer the favourite.");

	private sealed record ToggleRequest(
		[property: JsonPropertyName("pose")] string Pose,
		[property: JsonPropertyName("favourite")] bool Favourite);
}
