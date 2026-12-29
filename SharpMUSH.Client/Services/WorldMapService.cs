using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal.Setup;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The World map's reads (<c>GET api/maps</c>, <c>GET api/maps/{dbref}</c>, <c>GET api/maps/{dbref}/cells</c>, <c>GET api/maps/{dbref}/seen</c>, <c>GET api/maps/{dbref}/pictures</c>, <c>GET api/tile-maps</c>, <c>GET api/maps/route/{dbref}</c>, <c>GET api/maps/views</c>, <c>GET api/maps/marker</c>, <c>GET api/maps/here</c>, <c>GET api/maps/description/{dbref}</c>), as the acting character. Every read asks
/// the game, so a builder's change shows on the next one. A read with <c>keep</c> set may answer from <see cref="KeptMaps"/> the first
/// time after the page was loaded; <see cref="Changed"/> then says when the game has something else, and what is on show is to be read again.
/// </summary>
public class WorldMapService(IHttpClientFactory httpClientFactory, ServerInfoService? serverInfo = null, KeptMaps? kept = null)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	/// <inheritdoc cref="KeptMaps.Changed"/>
	public event Action? Changed
	{
		add
		{
			if (kept is not null) kept.Changed += value;
		}
		remove
		{
			if (kept is not null) kept.Changed -= value;
		}
	}

	/// <inheritdoc cref="KeptMaps.CheckedAsync"/>
	public Task CheckedAsync() => kept?.CheckedAsync() ?? Task.CompletedTask;

	private Task<ApiResult<T>> ReadAsync<T>(bool keep, string address, string whenEmpty) => keep && kept is not null
		? kept.ReadAsync<T>(address, async () => serverInfo is null || await serverInfo.HasFeatureAsync(GameFeatures.WorldMap)
			? await Client.GetTextApiAsync(address)
			: ApiFailure.NotEnabled(GameFeatures.WorldMap), whenEmpty)
		: Client.GetFeatureApiAsync<T>(serverInfo, GameFeatures.WorldMap, address, whenEmpty);

	public async Task<ApiResult<IReadOnlyList<MapSummaryDto>>> ListAsync(bool keep = false)
		=> await ReadAsync<List<MapSummaryDto>>(keep, "api/maps",
				"The server returned no map list.") switch
		{
			List<MapSummaryDto> maps => (IReadOnlyList<MapSummaryDto>)maps,
			ApiFailure failure => failure,
		};

	/// <param name="reality">The reality to draw the map in; null for the one last chosen, or the first.</param>
	public Task<ApiResult<MapDto>> GetAsync(int dbref, string? reality = null, bool keep = false)
		=> ReadAsync<MapDto>(keep, $"api/maps/{dbref}" + (reality is null ? "" : $"?reality={Uri.EscapeDataString(reality)}"),
			"The server returned no map.");

	/// <summary>Who is where on a map, and what packages mark its rooms with, in <paramref name="reality"/>.</summary>
	public Task<ApiResult<MapNowDto>> NowAsync(int dbref, string? reality = null)
		=> Client.GetFeatureApiAsync<MapNowDto>(serverInfo, GameFeatures.WorldMap, $"api/maps/{dbref}/now" + (reality is null ? "" : $"?reality={Uri.EscapeDataString(reality)}"),
			"The server did not say who is where.");

	/// <summary>The places of a stored map's window, <c>[left, right] × [bottom, top]</c> on <paramref name="level"/>, in <paramref name="reality"/>.</summary>
	public Task<ApiResult<MapCellsDto>> CellsAsync(int dbref, int level, int left, int bottom, int right, int top, string? reality = null, bool keep = false)
		=> ReadAsync<MapCellsDto>(keep,
			$"api/maps/{dbref}/cells?level={level}&left={left}&bottom={bottom}&right={right}&top={top}" + (reality is null ? "" : $"&reality={Uri.EscapeDataString(reality)}"),
			"The server returned no places.");

	/// <summary>The places of a window that <paramref name="character"/> has seen, or that are marked as seen for everyone when it is empty. A failure with status 404 means there is no such character.</summary>
	public Task<ApiResult<MapMarksDto>> SeenAsync(int dbref, int level, (int Left, int Bottom, int Right, int Top) window, string character, string? reality)
		=> Client.GetFeatureApiAsync<MapMarksDto>(serverInfo, GameFeatures.WorldMap,
			$"api/maps/{dbref}/seen?level={level}&left={window.Left}&bottom={window.Bottom}&right={window.Right}&top={window.Top}"
			+ (character.Length == 0 ? "" : $"&character={Uri.EscapeDataString(character)}") + (reality is null ? "" : $"&reality={Uri.EscapeDataString(reality)}"),
			"The server returned no places.");

	/// <summary>
	/// The pictures a map's tile set draws a window of its places with, <paramref name="detail"/> pixels to a place or a little more.
	/// <paramref name="tiles"/>, <paramref name="seed"/> and <paramref name="edge"/>, an effect or <c>none</c>, show it as a builder's plan would have it, and with
	/// <paramref name="details"/> (<see cref="MapDetails"/>) with <paramref name="own"/>, the pictures the plan has the map bring as a JSON object of what is written by id, as the heights, pictures and other details the plan paints on places, and <paramref name="types"/>, an object of what the plan draws terrain types as, and <paramref name="spacing"/>, how many tiles apart it sets the rooms; with
	/// <paramref name="apart"/> what stands on the ground is listed instead of drawn. <paramref name="open"/> names rooms whose buildings are drawn without a roof, or <c>all</c>. A failure with status 404 means it is drawn plain.
	/// </summary>
	public Task<ApiResult<MapPicturesDto>> PicturesAsync(int dbref, int level, (int Left, int Bottom, int Right, int Top) window,
		int detail = 0, string? tiles = null, int? seed = null, bool apart = false, string? edge = null,
		string? details = null, string? own = null, string? types = null, string? reality = null, string? rooms = null, int? spacing = null, string? open = null, string? heights = null, bool keep = false)
		=> ReadAsync<MapPicturesDto>(keep,
			$"api/maps/{dbref}/pictures?level={level}&left={window.Left}&bottom={window.Bottom}&right={window.Right}&top={window.Top}&detail={detail}"
			+ (tiles is null ? "" : $"&tiles={Uri.EscapeDataString(tiles)}") + (seed is null ? "" : $"&seed={seed}") + (apart ? "&apart=true" : "") + (edge is null ? "" : $"&edge={Uri.EscapeDataString(edge)}")
			+ (string.IsNullOrEmpty(details) ? "" : $"&details={Uri.EscapeDataString(details)}") + (string.IsNullOrEmpty(own) ? "" : $"&own={Uri.EscapeDataString(own)}")
			+ (string.IsNullOrEmpty(types) ? "" : $"&types={Uri.EscapeDataString(types)}") + (string.IsNullOrEmpty(rooms) ? "" : $"&rooms={Uri.EscapeDataString(rooms)}")
			+ (string.IsNullOrEmpty(heights) ? "" : $"&heights={Uri.EscapeDataString(heights)}")
			+ (spacing is null ? "" : $"&spacing={spacing}") + (reality is null ? "" : $"&reality={Uri.EscapeDataString(reality)}") + (string.IsNullOrEmpty(open) ? "" : $"&open={Uri.EscapeDataString(open)}"), "The server returned no pictures.");

	/// <summary>The pictures of a window with the changes of a builder's plan.</summary>
	public Task<ApiResult<MapPicturesDto>> TryPicturesAsync(int dbref, MapPicturesRequest tried)
		=> Client.PostApiAsync<MapPicturesRequest, MapPicturesDto>($"api/maps/{dbref}/pictures", tried, "The server returned no pictures.");

	/// <summary>How effects a builder is trying lie over a window of a map's pictures.</summary>
	public Task<ApiResult<MapEffectsDto>> TryEffectsAsync(int dbref, MapEffectsRequest tried)
		=> Client.PostApiAsync<MapEffectsRequest, MapEffectsDto>($"api/maps/{dbref}/effects", tried, "The server returned no effects.");

	/// <summary>The tile sets a map may be drawn with.</summary>
	public Task<ApiResult<TileMapsResponse>> TileSetsAsync()
		=> Client.GetFeatureApiAsync<TileMapsResponse>(serverInfo, GameFeatures.WorldMap, "api/tile-maps", "The server returned no tile sets.");

	/// <summary>The pictures of a tile set that may stand on a place of any map.</summary>
	public Task<ApiResult<TilePicturesDto>> TilePicturesAsync(string set)
		=> Client.GetFeatureApiAsync<TilePicturesDto>(serverInfo, GameFeatures.WorldMap, $"api/tile-maps/{set}/pictures", "The server returned no pictures.");

	/// <summary>The views plugins add to the page, beside the flat map.</summary>
	public async Task<ApiResult<IReadOnlyList<MapViewDto>>> ViewsAsync()
		=> await Client.GetFeatureApiAsync<List<MapViewDto>>(serverInfo, GameFeatures.WorldMap, "api/maps/views",
				"The server returned no map views.") switch
		{
			List<MapViewDto> views => (IReadOnlyList<MapViewDto>)views,
			ApiFailure failure => failure,
		};

	/// <summary>What plugins draw on the flat map.</summary>
	public async Task<ApiResult<IReadOnlyList<MapOverlayDto>>> OverlaysAsync()
		=> await Client.GetFeatureApiAsync<List<MapOverlayDto>>(serverInfo, GameFeatures.WorldMap, "api/maps/overlays",
				"The server returned no map overlays.") switch
		{
			List<MapOverlayDto> overlays => (IReadOnlyList<MapOverlayDto>)overlays,
			ApiFailure failure => failure,
		};

	/// <summary>How a marker for the character's own room would look: a tile set's picture, or empty for the crystal.</summary>
	public Task<ApiResult<MapMarkerDto>> MarkerAsync(string picture, double size)
		=> Client.GetFeatureApiAsync<MapMarkerDto>(serverInfo, GameFeatures.WorldMap,
			string.Create(System.Globalization.CultureInfo.InvariantCulture, $"api/maps/marker?picture={Uri.EscapeDataString(picture)}&size={size}"), "The server returned no marker.");

	public Task<ApiResult<MapHereDto>> HereAsync(bool keep = false)
		=> ReadAsync<MapHereDto>(keep, "api/maps/here", "The server returned no location.");

	public Task<ApiResult<MapRouteDto>> RouteAsync(string room)
		=> Client.GetFeatureApiAsync<MapRouteDto>(serverInfo, GameFeatures.WorldMap, $"api/maps/route/{room.TrimStart('#')}",
			"The server returned no route.");

	public Task<ApiResult<MapDescriptionDto>> DescriptionAsync(string room)
		=> Client.GetFeatureApiAsync<MapDescriptionDto>(serverInfo, GameFeatures.WorldMap,
			$"api/maps/description/{room.TrimStart('#')}", "The server returned no description.");
}
