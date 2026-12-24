using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Client.Services;

/// <summary>Typed client for the admin characters API (<c>api/admin/characters</c>).</summary>
public class AdminCharactersService(IHttpClientFactory httpClientFactory)
{
	/// <summary>The list's filters; a null or empty one matches every character.</summary>
	public sealed record Filter(string? Search = null, bool? Online = null, string? Flag = null, string? Account = null);

	private HttpClient Client => httpClientFactory.CreateClient("api");

	public Task<ApiResult<AdminCharacterPage>> ListAsync(Filter filter, int page, int pageSize) =>
		Client.GetApiAsync<AdminCharacterPage>(
			ApiQuery.Build("api/admin/characters",
				("search", filter.Search),
				("online", filter.Online is { } online ? (online ? "true" : "false") : null),
				("flag", filter.Flag),
				("account", filter.Account),
				("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture)),
				("pageSize", pageSize.ToString(System.Globalization.CultureInfo.InvariantCulture))),
			"The server returned no character list.");

	public Task<ApiResult<AdminCharacterDetail>> GetAsync(int dbrefNumber) =>
		Client.GetApiAsync<AdminCharacterDetail>($"api/admin/characters/{dbrefNumber}",
			"The server returned no character.");

	/// <param name="created">The creation time the page was showing, so a recycled number is refused.</param>
	/// <param name="reason">Why, when the staff member gave a reason; kept in the audit log.</param>
	public Task<ApiResult<Success>> BootAsync(int dbrefNumber, long created, string? reason = null) =>
		Client.PostApiAsync(ApiQuery.Build($"api/admin/characters/{dbrefNumber}/boot",
			("created", created.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("reason", reason)));

	/// <summary>Fires the game's <c>PLAYER`WARN</c> event for the character, with the reason.</summary>
	public Task<ApiResult<Success>> WarnAsync(int dbrefNumber, long created, string reason) =>
		Client.PostApiAsync($"api/admin/characters/{dbrefNumber}/warn?created={created}", new AdminWarnRequest(reason));

	/// <summary>The input and output limits on the character, and what sets each.</summary>
	public Task<ApiResult<AdminThrottlesResponse>> ThrottlesAsync(int dbrefNumber) =>
		Client.GetApiAsync<AdminThrottlesResponse>($"api/admin/characters/{dbrefNumber}/throttle", "The server returned no limits.");

	/// <summary>Sets the character's own limits: a value, 0 for no limit, or null to take one off.</summary>
	public Task<ApiResult<AdminThrottlesResponse>> SetThrottlesAsync(int dbrefNumber, long created, IReadOnlyDictionary<string, uint?> limits) =>
		Client.PutApiAsync<AdminThrottleRequest, AdminThrottlesResponse>($"api/admin/characters/{dbrefNumber}/throttle?created={created}",
			new AdminThrottleRequest(limits), "The server returned no limits.");

	/// <summary>Who went over a limit in the last day, latest first.</summary>
	public Task<ApiResult<List<AdminThrottledRow>>> ThrottledAsync() =>
		Client.GetApiAsync<List<AdminThrottledRow>>("api/admin/characters/throttled", "The server returned no list.");

	/// <summary>Links the character to the account named <paramref name="account"/>, without its password.</summary>
	public Task<ApiResult<Success>> LinkAsync(int dbrefNumber, long created, string account) =>
		Client.PostApiAsync($"api/admin/characters/{dbrefNumber}/link?created={created}", new AdminLinkCharacterRequest(account));
}
