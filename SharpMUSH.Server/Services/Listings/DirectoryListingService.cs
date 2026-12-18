using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Server.Services.Listings;

/// <summary>The telnet address directories are given.</summary>
/// <param name="Host">MSSP HOSTNAME, else the host of <c>mud_url</c>; null when neither is set.</param>
/// <param name="Port">The telnet port the game advertises (<see cref="TelnetListeners"/>).</param>
/// <param name="FromWebsite">True when <paramref name="Host"/> came from <c>mud_url</c>.</param>
public sealed record ListingAddress(string? Host, int Port, bool FromWebsite);

/// <summary>
/// The game's directory listings: mu*index, which crawls the game once told its address, and
/// Intermud-3, which the game joins itself (<see cref="IntermudService"/>). What mu*index said is kept
/// as server data so the page reads the last answer between checks.
/// </summary>
public sealed class DirectoryListingService(
	IOptionsWrapper<SharpMUSHOptions> options,
	IConfigOptionWriter config,
	IExpandedObjectDataService serverData,
	MuIndexClient muIndex,
	IntermudService intermud,
	TelnetListeners listeners,
	TimeProvider clock)
{
	/// <summary>The MSSP variable mu*index reads as "stop crawling this port".</summary>
	public const string OptOutVariable = "MUINDEX OPT-OUT";

	/// <summary>The MSSP variable mu*index reads a claim token from.</summary>
	public const string ClaimVariable = "MUINDEX CLAIM";

	/// <summary>What mu*index mints: <c>muidx-</c> and 20 characters with the look-alikes left out.</summary>
	private static readonly System.Text.RegularExpressions.Regex ClaimTokenShape =
		new("^muidx-[23456789abcdefghjkmnpqrstwxyz]{20}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

	public ListingAddress Address()
	{
		var current = options.CurrentValue;
		var port = (int)listeners.Advertised(current.Net).Telnet;
		var settings = MsspCatalog.Normalize(current.Mssp.Variables, out _);

		if (settings.TryGetValue("HOSTNAME", out var hostnames) && hostnames is [.., var hostname]
				&& !string.IsNullOrWhiteSpace(hostname))
		{
			return new ListingAddress(hostname.Trim(), port, false);
		}

		return Uri.TryCreate(current.Net.MudUrl, UriKind.Absolute, out var website) && website.Host.Length > 0
			? new ListingAddress(website.Host, port, true)
			: new ListingAddress(null, port, false);
	}

	public bool OptedOut() =>
		MsspCatalog.Normalize(options.CurrentValue.Mssp.Variables, out _).TryGetValue(OptOutVariable, out var values)
		&& values is [.., "1"];

	/// <summary>The claim token MSSP publishes, or null.</summary>
	public string? ClaimToken() =>
		MsspCatalog.Normalize(options.CurrentValue.Mssp.Variables, out _).TryGetValue(ClaimVariable, out var values)
		&& values is [.., var token] && !string.IsNullOrWhiteSpace(token)
			? token.Trim()
			: null;

	/// <summary>
	/// A pasted token in the form mu*index mints it, or null. Surrounding space and upper case are
	/// forgiven, since the token is copied from a web page.
	/// </summary>
	public static string? ReadClaimToken(string? text) =>
		text?.Trim().ToLowerInvariant() is { } token && ClaimTokenShape.IsMatch(token) ? token : null;

	public async ValueTask<ListingsResponse> StatusAsync()
	{
		var address = Address();
		return new ListingsResponse(address.Host, address.Port, address.FromWebsite,
			await MuIndexStatusAsync(), await intermud.StatusAsync());
	}

	/// <summary>Submits the game's address to mu*index and records what it said.</summary>
	public async ValueTask<MuIndexListingStatus> SubmitAsync(CancellationToken cancellationToken = default)
	{
		if (Address() is not { Host: { } host, Port: var port })
		{
			return await SaveAsync(await MuIndexStatusAsync() with
			{
				Problem = "Set MSSP HOSTNAME to the address players connect to before submitting.",
				CheckedAt = clock.GetUtcNow()
			}, null);
		}

		return await RecordAsync(host, port, await muIndex.SubmitAsync(host, port, cancellationToken), cancellationToken);
	}

	/// <summary>Asks mu*index where the address stands, without submitting it.</summary>
	public async ValueTask<MuIndexListingStatus> RefreshAsync(CancellationToken cancellationToken = default)
	{
		if (Address() is not { Host: { } host, Port: var port })
		{
			return await MuIndexStatusAsync();
		}

		return await RecordAsync(host, port, await muIndex.LookupAsync(host, port, cancellationToken), cancellationToken);
	}

	/// <summary>Sets or clears <c>MUINDEX OPT-OUT 1</c> in MSSP. mu*index honours it within one crawl.</summary>
	public async ValueTask<MuIndexListingStatus> SetOptOutAsync(bool optedOut)
	{
		await SetMsspAsync(OptOutVariable, optedOut ? "1" : null);
		return await MuIndexStatusAsync();
	}

	/// <summary>
	/// Publishes the claim token from mu*index's claim page as <c>MUINDEX CLAIM</c> in MSSP, where
	/// mu*index looks for it on its next visit; an empty token takes it out.
	/// </summary>
	public async ValueTask<Result<MuIndexListingStatus>> SetClaimTokenAsync(string? token)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			await SetMsspAsync(ClaimVariable, null);
			return await MuIndexStatusAsync();
		}

		if (ReadClaimToken(token) is not { } claimToken)
		{
			return new Error<string>("That is not a mu*index claim token. Copy the token from the claim page: it starts with muidx- and has 20 letters and digits after it.");
		}

		await SetMsspAsync(ClaimVariable, claimToken);
		return await MuIndexStatusAsync();
	}

	/// <summary>Sets or removes one MSSP variable, reading the stored options inside the update.</summary>
	private async ValueTask SetMsspAsync(string variable, string? value) =>
		await config.UpdateAsync(current =>
		{
			var settings = MsspCatalog.Normalize(current.Mssp.Variables, out _);
			if (value is null)
			{
				settings.Remove(variable);
			}
			else
			{
				settings[variable] = [value];
			}

			return current with { Mssp = new MsspOptions(settings) };
		});

	public async ValueTask<MuIndexListingStatus> MuIndexStatusAsync()
	{
		var stored = await serverData.GetExpandedServerDataAsync<MuIndexListingData>();
		var status = stored?.Status ?? new MuIndexListingStatus(MuIndexListingState.NotSubmitted, null, null, null,
			null, null, false, null, null, null, false);
		return status with { OptedOut = OptedOut(), ClaimToken = ClaimToken() };
	}

	/// <summary>
	/// Turns mu*index's answer into the listing's state. A failed request keeps the last state and adds
	/// the reason, so an outage at mu*index never reads as the game falling off the listing.
	/// </summary>
	private async ValueTask<MuIndexListingStatus> RecordAsync(
		string host, int port, Result<MuIndexAnswer> answer, CancellationToken cancellationToken)
	{
		var previous = await serverData.GetExpandedServerDataAsync<MuIndexListingData>();
		var last = await MuIndexStatusAsync();
		var now = clock.GetUtcNow();
		var address = $"{host} {port}";

		return answer switch
		{
			Error<string> error => await SaveAsync(last with { Problem = error.Value, CheckedAt = now }, previous?.ApiUrl),
			MuIndexAnswer { Game: { } game } => await ListedAsync(address, game, now, cancellationToken),
			MuIndexAnswer reply => await SaveAsync(Unlisted(last, address, reply.Result, now), null)
		};
	}

	private async ValueTask<MuIndexListingStatus> ListedAsync(
		string address, MuIndexGame game, DateTimeOffset now, CancellationToken cancellationToken)
	{
		var state = game switch
		{
			{ Claimed: true } => MuIndexListingState.Claimed,
			{ Listed: true } => MuIndexListingState.Listed,
			_ => MuIndexListingState.AwaitingProbe
		};

		var measurements = await muIndex.MeasurementsAsync(game.ApiUrl, cancellationToken);
		var status = new MuIndexListingStatus(state, address, game.Name,
			Absolute(game.Url), Absolute(game.ClaimUrl), null, false, null, now, null, OptedOut());

		return await SaveAsync(measurements switch
		{
			MuIndexMeasurements found => status with
			{
				PlayersNow = found.PlayersNow,
				PlayersMeasured = found.PlayersMeasured,
				LastReachableAt = found.LastReachableAt
			},
			Error<string> error => status with { Problem = error.Value }
		}, game.ApiUrl);
	}

	private static MuIndexListingStatus Unlisted(MuIndexListingStatus last, string address, string result, DateTimeOffset now)
	{
		var unlisted = new MuIndexListingStatus(MuIndexListingState.NotSubmitted, address, null, null, null, null,
			false, null, now, null, last.OptedOut);

		return result switch
		{
			"accepted" or "already-queued" or "queued" => unlisted with { State = MuIndexListingState.Queued },
			"undialable" => unlisted with
			{
				State = MuIndexListingState.Refused,
				Problem = "mu*index will not dial this address: it does not resolve to a public address, or it has opted out."
			},
			"malformed" => unlisted with
			{
				State = MuIndexListingState.Refused,
				Problem = "mu*index did not read this as a host and port."
			},
			"too-many" => last with
			{
				CheckedAt = now,
				Problem = "mu*index takes five submissions an hour from one address. Try again within the hour."
			},
			// "unknown": mu*index has never been told. A refusal stays a refusal until the next submission.
			_ when last.State is MuIndexListingState.Refused => last with { CheckedAt = now },
			_ => unlisted
		};
	}

	private string? Absolute(string? link) =>
		link is null ? null : new Uri(muIndex.BaseAddress, link).ToString();

	private async ValueTask<MuIndexListingStatus> SaveAsync(MuIndexListingStatus status, string? apiUrl)
	{
		await serverData.SetExpandedServerDataAsync(new MuIndexListingData(status, apiUrl));
		return status with { OptedOut = OptedOut(), ClaimToken = ClaimToken() };
	}
}
