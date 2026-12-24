using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Setup;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The World map's reads (<c>GET api/maps</c>, <c>GET api/maps/{dbref}</c>, <c>GET api/maps/{dbref}/cells</c>, <c>GET api/maps/{dbref}/pictures</c>, <c>GET api/tile-maps</c>, <c>GET api/maps/route/{dbref}</c>, <c>GET api/maps/views</c>, <c>GET api/maps/here</c>, <c>GET api/maps/description/{dbref}</c>), as the acting character. Nothing is kept:
/// a builder's change shows on the next read.
/// </summary>
public class WorldMapService(IHttpClientFactory httpClientFactory, ServerInfoService? serverInfo = null)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	public async Task<ApiResult<IReadOnlyList<MapSummaryDto>>> ListAsync()
		=> await Client.GetFeatureApiAsync<List<MapSummaryDto>>(serverInfo, GameFeatures.WorldMap, "api/maps",
				"The server returned no map list.") switch
		{
			List<MapSummaryDto> maps => (IReadOnlyList<MapSummaryDto>)maps,
			ApiFailure failure => failure,
		};

	public Task<ApiResult<MapDto>> GetAsync(int dbref)
		=> Client.GetFeatureApiAsync<MapDto>(serverInfo, GameFeatures.WorldMap, $"api/maps/{dbref}", "The server returned no map.");

	/// <summary>The places of a stored map's window, <c>[left, right] × [bottom, top]</c> on <paramref name="level"/>.</summary>
	public Task<ApiResult<MapCellsDto>> CellsAsync(int dbref, int level, int left, int bottom, int right, int top)
		=> Client.GetFeatureApiAsync<MapCellsDto>(serverInfo, GameFeatures.WorldMap,
			$"api/maps/{dbref}/cells?level={level}&left={left}&bottom={bottom}&right={right}&top={top}", "The server returned no places.");

	/// <summary>
	/// The pictures a map's tile set draws a window of it with, counted in pictures; <paramref name="tiles"/> and
	/// <paramref name="seed"/> show it as a builder's plan would have it. A failure with status 404 means it is drawn plain.
	/// </summary>
	public Task<ApiResult<MapPicturesDto>> PicturesAsync(int dbref, int level, (int Left, int Top, int Right, int Bottom) window,
		string? tiles = null, int? seed = null)
		=> Client.GetFeatureApiAsync<MapPicturesDto>(serverInfo, GameFeatures.WorldMap,
			$"api/maps/{dbref}/pictures?level={level}&left={window.Left}&top={window.Top}&right={window.Right}&bottom={window.Bottom}"
			+ (tiles is null ? "" : $"&tiles={Uri.EscapeDataString(tiles)}") + (seed is null ? "" : $"&seed={seed}"), "The server returned no pictures.");

	/// <summary>The tile sets a map may be drawn with.</summary>
	public Task<ApiResult<TileMapsResponse>> TileSetsAsync()
		=> Client.GetFeatureApiAsync<TileMapsResponse>(serverInfo, GameFeatures.WorldMap, "api/tile-maps", "The server returned no tile sets.");

	/// <summary>The views plugins add to the page, beside the flat map.</summary>
	public async Task<ApiResult<IReadOnlyList<MapViewDto>>> ViewsAsync()
		=> await Client.GetFeatureApiAsync<List<MapViewDto>>(serverInfo, GameFeatures.WorldMap, "api/maps/views",
				"The server returned no map views.") switch
		{
			List<MapViewDto> views => (IReadOnlyList<MapViewDto>)views,
			ApiFailure failure => failure,
		};

	public Task<ApiResult<MapHereDto>> HereAsync()
		=> Client.GetFeatureApiAsync<MapHereDto>(serverInfo, GameFeatures.WorldMap, "api/maps/here", "The server returned no location.");

	public Task<ApiResult<MapRouteDto>> RouteAsync(string room)
		=> Client.GetFeatureApiAsync<MapRouteDto>(serverInfo, GameFeatures.WorldMap, $"api/maps/route/{room.TrimStart('#')}",
			"The server returned no route.");

	public Task<ApiResult<MapDescriptionDto>> DescriptionAsync(string room)
		=> Client.GetFeatureApiAsync<MapDescriptionDto>(serverInfo, GameFeatures.WorldMap,
			$"api/maps/description/{room.TrimStart('#')}", "The server returned no description.");
}
