using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>Typed client for the layout style editor's API (<c>api/layout-styles</c>).</summary>
public class LayoutStylesAdminService(IHttpClientFactory httpClientFactory)
{
	private const string WhenEmpty = "The server described no layout styles.";

	private HttpClient Client => httpClientFactory.CreateClient("api");

	public Task<ApiResult<PortalLayoutStylesResponse>> GetAsync() =>
		Client.GetApiAsync<PortalLayoutStylesResponse>("api/layout-styles", WhenEmpty);

	public Task<ApiResult<PortalLayoutStyle>> CreateAsync(PortalLayoutStyleRequest request) =>
		Client.PostApiAsync<PortalLayoutStyleRequest, PortalLayoutStyle>("api/layout-styles", request, WhenEmpty);

	public Task<ApiResult<PortalLayoutStyle>> SaveAsync(string id, PortalLayoutStyleRequest request) =>
		Client.PutApiAsync<PortalLayoutStyleRequest, PortalLayoutStyle>($"api/layout-styles/{Uri.EscapeDataString(id)}", request, WhenEmpty);

	public Task<ApiResult<PortalLayoutStylesResponse>> DeleteAsync(string id) =>
		Client.DeleteApiAsync<PortalLayoutStylesResponse>($"api/layout-styles/{Uri.EscapeDataString(id)}", WhenEmpty);

	public Task<ApiResult<PortalLayoutStylesResponse>> SetDefaultAsync(string id) =>
		Client.PutApiAsync<DefaultLayoutStyleRequest, PortalLayoutStylesResponse>("api/layout-styles/default", new DefaultLayoutStyleRequest(id), WhenEmpty);

	public Task<ApiResult<PortalLayoutStylesResponse>> SetChoosableAsync(IReadOnlyList<string> ids) =>
		Client.PutApiAsync<ChoosableLayoutStylesRequest, PortalLayoutStylesResponse>("api/layout-styles/choosable", new ChoosableLayoutStylesRequest(ids), WhenEmpty);
}
