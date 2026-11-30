using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Server.Services.Listings;

/// <summary>The game mu*index names for an address, with the links an admin is sent to.</summary>
public sealed record MuIndexGame(
	Guid Id,
	string Slug,
	string Name,
	bool Listed,
	bool Claimed,
	string Url,
	string ApiUrl,
	string ClaimUrl);

/// <summary>
/// mu*index's answer to a submission or a lookup: one of its result words (<c>accepted</c>,
/// <c>already-listed</c>, <c>already-queued</c>, <c>listed</c>, <c>queued</c>, <c>unknown</c>,
/// <c>malformed</c>, <c>undialable</c>, <c>too-many</c>) and the game, when one answers there.
/// </summary>
public sealed record MuIndexAnswer(string Result, string? Host, int? Port, MuIndexGame? Game);

/// <summary>What mu*index measured about a listed game.</summary>
/// <param name="PlayersNow">Its player count, when it has one.</param>
/// <param name="PlayersMeasured">True when mu*index counted the players itself, false when it read MSSP.</param>
/// <param name="LastReachableAt">When mu*index last reached the game.</param>
public sealed record MuIndexMeasurements(int? PlayersNow, bool PlayersMeasured, DateTimeOffset? LastReachableAt);

/// <summary>
/// mu*index's submission door for programs (<c>/submit.json</c>) and its public read API. Every
/// failure comes back as an <see cref="Error{T}"/> with the reason, never as an exception.
/// </summary>
public sealed class MuIndexClient(IHttpClientFactory clients)
{
	/// <summary>The named client, with mu*index's address and this server's User-Agent.</summary>
	public const string HttpClientName = "muindex";

	/// <summary>Where mu*index is, unless <c>SHARPMUSH_MUINDEX_URL</c> says otherwise.</summary>
	public const string DefaultBaseAddress = "https://mu-index.com/";

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	private static readonly HashSet<string> ResultWords =
	[
		"accepted", "already-listed", "already-queued", "listed", "queued", "unknown", "malformed", "undialable",
		"too-many"
	];

	private HttpClient Client => clients.CreateClient(HttpClientName);

	/// <summary>The site's base address, for turning a relative link into one an admin can follow.</summary>
	public Uri BaseAddress => Client.BaseAddress ?? new Uri(DefaultBaseAddress);

	/// <summary>Submits the address. mu*index allows five submissions an hour from one address.</summary>
	public Task<Result<MuIndexAnswer>> SubmitAsync(string host, int port, CancellationToken cancellationToken = default) =>
		AnswerAsync(() => Client.PostAsJsonAsync("submit.json", new { host, port }, cancellationToken), cancellationToken);

	/// <summary>Asks where the address stands without submitting it; costs no submission.</summary>
	public Task<Result<MuIndexAnswer>> LookupAsync(string host, int port, CancellationToken cancellationToken = default) =>
		AnswerAsync(() => Client.GetAsync(
			$"submit.json?host={Uri.EscapeDataString(host)}&port={port.ToString(CultureInfo.InvariantCulture)}",
			cancellationToken), cancellationToken);

	/// <summary>Reads the measurements on a game's full record (<c>/api/games/{id}</c>).</summary>
	public async Task<Result<MuIndexMeasurements>> MeasurementsAsync(string apiUrl, CancellationToken cancellationToken = default)
	{
		try
		{
			using var response = await Client.GetAsync(apiUrl.TrimStart('/'), cancellationToken);
			if (!response.IsSuccessStatusCode)
			{
				return new Error<string>($"mu*index answered {(int)response.StatusCode} for the game's record.");
			}

			var record = await response.Content.ReadFromJsonAsync<GameRecord>(Json, cancellationToken);
			return record is null
				? new Error<string>("mu*index sent an empty game record.")
				: Measurements(record);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
		{
			return new Error<string>($"mu*index could not be reached: {ex.Message}");
		}
	}

	public static MuIndexMeasurements Measurements(GameRecord record) =>
		new(record.PlayersNow, record.PlayersNowState == "measured", record.LastReachableAt);

	private static async Task<Result<MuIndexAnswer>> AnswerAsync(
		Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
	{
		try
		{
			using var response = await send();

			// Every answer from /submit.json carries a body, refusals included; anything else is a
			// mu*index without the door, or something in front of it.
			if (response.Content.Headers.ContentType?.MediaType != "application/json")
			{
				return new Error<string>(response.StatusCode == HttpStatusCode.NotFound
					? "mu*index does not take submissions from servers yet."
					: $"mu*index answered {(int)response.StatusCode} without a result.");
			}

			// A JSON body that carries none of the door's result words is an error page, not an answer.
			var answer = await response.Content.ReadFromJsonAsync<MuIndexAnswer>(Json, cancellationToken);
			return answer is { Result: { } result } && ResultWords.Contains(result)
				? answer
				: new Error<string>($"mu*index answered {(int)response.StatusCode} without a result.");
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
		{
			return new Error<string>($"mu*index could not be reached: {ex.Message}");
		}
	}

	/// <summary>The fields of mu*index's game record this server reads.</summary>
	public sealed record GameRecord(int? PlayersNow, string? PlayersNowState, DateTimeOffset? LastReachableAt);
}
