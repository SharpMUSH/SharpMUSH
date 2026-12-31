using SharpMUSH.Client.Models;
using SharpMUSH.Library.Models.Portal.Setup;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The scene details the game defines (<c>GET api/scenes/details</c>), kept between reads: what each is called, what
/// goes in it and whether scene cards show it. Cards read the kept copy; a scene's page reads it again. A scene's values are in its <c>Meta</c>; owners set them with
/// <c>+scene/set</c>, and staff change the catalogue with <c>+scene/detail/add|set|remove</c>.
/// </summary>
/// <remarks>A game without the scene package answers empty lists, and a scene's details then show by their keys.</remarks>
public class SceneDetailService(IHttpClientFactory httpClientFactory, ServerInfoService? serverInfo = null)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	private readonly SingleFlight<string, ApiResult<SceneDetailCatalogue>> _flight = new(StringComparer.Ordinal);

	/// <summary>The details in display order; empty until <see cref="LoadAsync"/> has answered.</summary>
	public SceneDetailCatalogue Catalogue { get; private set; } = SceneDetailCatalogue.Empty;

	private bool _loaded;

	/// <summary>
	/// The catalogue, read from the server the first time and kept after; <paramref name="refresh"/> reads it again, so
	/// staff changes made with <c>+scene/detail</c> show without reloading the portal. A failed read keeps what was there.
	/// </summary>
	public async Task<SceneDetailCatalogue> LoadAsync(bool refresh = false)
	{
		if (_loaded && !refresh) return Catalogue;

		if (await _flight.RunAsync("", FetchAsync) is SceneDetailCatalogue catalogue)
		{
			Catalogue = catalogue;
			_loaded = true;
		}
		return Catalogue;
	}

	/// <summary>
	/// When players are free, from <paramref name="route"/> (<see cref="SceneDetailCatalogue.FreeTimes"/>): the players
	/// <paramref name="names"/> lists and the one asking, or everyone who set times when it lists none, for a week from
	/// <paramref name="from"/>.
	/// </summary>
	public Task<ApiResult<FreeTimes>> FreeTimesAsync(string route, IReadOnlyList<string> names, DateTimeOffset from) =>
		Client.GetApiAsync<FreeTimes>($"{route}?names={Uri.EscapeDataString(string.Join('|', names))}&from={from.ToUnixTimeSeconds()}",
			"The game did not say when players are free.");

	private async Task<ApiResult<SceneDetailCatalogue>> FetchAsync()
	{
		var result = await Client.GetFeatureApiAsync<SceneDetailCatalogue>(serverInfo, GameFeatures.Scenes, "api/scenes/details", "The server returned no scene details.");
		return result switch
		{
			SceneDetailCatalogue catalogue => catalogue with
			{
				Details = [.. (catalogue.Details ?? []).Select(d => d with { Choices = d.Choices ?? [], Tone = d.Tone ?? "" })],
				Problems = catalogue.Problems ?? [],
			},
			ApiFailure failure => failure,
		};
	}
}
