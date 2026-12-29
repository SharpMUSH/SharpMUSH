using SharpMUSH.Library.DiscriminatedUnions;
using System.Text.Json;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The ways this reader can arrange the Characters page, such as by theme, read from the packages that fill
/// profile-handler's <c>character-views</c> slot (<c>GET /http/characters/views</c> and <c>/view?key=</c>).
/// </summary>
/// <remarks>Answers depend on who asks, so none is kept here: the page holds them while its reader stays the same.</remarks>
public class CharacterViewsService(IHttpClientFactory httpClientFactory, ILogger<CharacterViewsService> logger)
{
	/// <summary>The words of the page's own address, which no view can be named.</summary>
	public static readonly IReadOnlySet<string> ReservedKeys =
		new HashSet<string>(["q", "online", "new", "by", "sort"], StringComparer.OrdinalIgnoreCase);

	/// <summary>The views offered, in order. A game whose handler has no such route offers none.</summary>
	public async Task<ApiResult<IReadOnlyList<CharacterView>>> ListAsync() =>
		await ReadAsync<CharacterView>("http/characters/views") switch
		{
			IReadOnlyList<CharacterView> views => new ApiResult<IReadOnlyList<CharacterView>>(views
				.Where(v => !string.IsNullOrWhiteSpace(v.Key) && !string.IsNullOrWhiteSpace(v.Label) && !ReservedKeys.Contains(v.Key))
				.DistinctBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
				.OrderBy(v => v.Order)
				.ThenBy(v => v.Label, StringComparer.CurrentCultureIgnoreCase)
				.ToList()),
			ApiFailure { Kind: ApiFailureKind.NotFound } => new ApiResult<IReadOnlyList<CharacterView>>([]),
			ApiFailure failure => failure,
		};

	/// <summary>One view's cards, in the order the package gives them.</summary>
	public async Task<ApiResult<IReadOnlyList<CharacterCard>>> CardsAsync(string viewKey) =>
		await ReadAsync<CharacterCard>($"http/characters/view?key={Uri.EscapeDataString(viewKey)}") switch
		{
			IReadOnlyList<CharacterCard> cards => new ApiResult<IReadOnlyList<CharacterCard>>(cards
				.Where(c => c is { Key: not null, Label: not null })
				.DistinctBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
				.ToList()),
			ApiFailure failure => failure,
		};

	private async Task<ApiResult<IReadOnlyList<T>>> ReadAsync<T>(string route) where T : class
	{
		var result = await httpClientFactory.CreateClient("api").GetTextApiAsync(route) switch
		{
			string body => Parse<T>(body),
			ApiFailure failure => failure
		};
		if (result is ApiFailure { Kind: not ApiFailureKind.NotFound } failed)
			logger.LogWarning("Failed to read {Route}. {Reason}", route, failed.Message);
		return result;
	}

	// A package writes these answers in softcode, so one that cannot be read is a failure to show, not an exception.
	private static ApiResult<IReadOnlyList<T>> Parse<T>(string body) where T : class
	{
		try
		{
			return new ApiResult<IReadOnlyList<T>>(
				(JsonSerializer.Deserialize<List<T?>>(body, JsonSerializerOptions.Web) ?? []).OfType<T>().ToList());
		}
		catch (JsonException ex)
		{
			return ApiFailure.Malformed(ex);
		}
	}
}

/// <summary>A way to arrange the Characters page. <paramref name="Note"/> names what a member's note is, such as Rank.</summary>
public record CharacterView(string Key, string Label, int Order = 0, string? Note = null);

/// <summary>
/// One card of a view, such as one theme. <paramref name="Members"/> is <c>[objid, note]</c> for each character, or null
/// when the reader may not see who is in it. The card with an empty <paramref name="Key"/> holds the characters with no value.
/// </summary>
public record CharacterCard(string Key, string Label, IReadOnlyList<IReadOnlyList<string?>>? Members = null,
	string? Heading = null, string? Parent = null, string? Text = null, string? Picture = null);
