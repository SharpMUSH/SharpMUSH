using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>Typed client for the directory listings page (<c>api/listings</c>).</summary>
public class ListingsService(IHttpClientFactory httpClientFactory)
{
	private const string NoStatus = "The server returned no listing status.";

	private HttpClient Client => httpClientFactory.CreateClient("api");

	public Task<ApiResult<ListingsResponse>> GetAsync() =>
		Client.GetApiAsync<ListingsResponse>("api/listings", NoStatus);

	public Task<ApiResult<ListingsResponse>> SubmitAsync() =>
		Client.PostApiAsync<object?, ListingsResponse>("api/listings/muindex/submit", null, NoStatus);

	public Task<ApiResult<ListingsResponse>> RefreshAsync() =>
		Client.PostApiAsync<object?, ListingsResponse>("api/listings/muindex/refresh", null, NoStatus);

	public Task<ApiResult<ListingsResponse>> SetOptOutAsync(bool optedOut) =>
		Client.PutApiAsync<MuIndexOptOutRequest, ListingsResponse>("api/listings/muindex/opt-out",
			new MuIndexOptOutRequest(optedOut), NoStatus);

	public Task<ApiResult<ListingsResponse>> SetIntermudAsync(bool enabled, string? mudName, string? router) =>
		Client.PutApiAsync<IntermudSettingsRequest, ListingsResponse>("api/listings/intermud",
			new IntermudSettingsRequest(enabled, mudName, router), NoStatus);
}
