using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>Typed client for the settings that rename stored data (<c>@dbconfig</c>).</summary>
public class DatabaseSettingsService(IHttpClientFactory httpClientFactory)
{
	private HttpClient Client => httpClientFactory.CreateClient("api");

	public Task<ApiResult<DatabaseSettingsDto>> GetAsync() =>
		Client.GetApiAsync<DatabaseSettingsDto>("api/admin/database-settings", "The server returned no database settings.");

	public Task<ApiResult<TreeSeparatorPreviewDto>> PreviewTreeSeparatorsAsync(string separators) =>
		Client.PostApiAsync<TreeSeparatorsRequest, TreeSeparatorPreviewDto>("api/admin/database-settings/tree-separators/preview",
			new TreeSeparatorsRequest(separators), "The server returned no preview.");

	public Task<ApiResult<TreeSeparatorChangeDto>> SetTreeSeparatorsAsync(string separators) =>
		Client.PostApiAsync<TreeSeparatorsRequest, TreeSeparatorChangeDto>("api/admin/database-settings/tree-separators",
			new TreeSeparatorsRequest(separators), "The server returned no change.");
}
