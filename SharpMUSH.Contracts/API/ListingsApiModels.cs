namespace SharpMUSH.Library.API;

/// <summary>Where the game stands on mu*index, as mu*index itself reports it.</summary>
public enum MuIndexListingState
{
	/// <summary>Nothing has been submitted, and mu*index does not know the address.</summary>
	NotSubmitted,

	/// <summary>mu*index holds the address and has not reached the game yet.</summary>
	Queued,

	/// <summary>mu*index reached the game and has a page for it, which it shows once its probe sees a MU*.</summary>
	AwaitingProbe,

	/// <summary>The game is in the listing.</summary>
	Listed,

	/// <summary>The game is in the listing and its owner has claimed it.</summary>
	Claimed,

	/// <summary>mu*index refused the address: private, unresolvable, or opted out.</summary>
	Refused
}

/// <summary>What mu*index last said about the game.</summary>
/// <param name="State">The listing state.</param>
/// <param name="Address">The telnet address mu*index was given or asked about, as <c>host port</c>.</param>
/// <param name="GameName">The name mu*index lists the game under.</param>
/// <param name="PageUrl">The game's page on mu*index.</param>
/// <param name="ClaimUrl">Where the game's owner claims it on mu*index.</param>
/// <param name="PlayersNow">The player count mu*index shows, when it has one.</param>
/// <param name="PlayersMeasured">Whether mu*index counted <paramref name="PlayersNow"/> itself rather than reading the game's MSSP.</param>
/// <param name="LastReachableAt">When mu*index last reached the game.</param>
/// <param name="CheckedAt">When the server last asked mu*index.</param>
/// <param name="Problem">Why the last request to mu*index failed, when it did.</param>
/// <param name="OptedOut">Whether MSSP asks mu*index to stop crawling (<c>MUINDEX OPT-OUT 1</c>).</param>
/// <param name="ClaimToken">The mu*index claim token the game publishes in MSSP (<c>MUINDEX CLAIM</c>), when it publishes one.</param>
public sealed record MuIndexListingStatus(
	MuIndexListingState State,
	string? Address,
	string? GameName,
	string? PageUrl,
	string? ClaimUrl,
	int? PlayersNow,
	bool PlayersMeasured,
	DateTimeOffset? LastReachableAt,
	DateTimeOffset? CheckedAt,
	string? Problem,
	bool OptedOut,
	string? ClaimToken = null);

/// <summary>The Intermud-3 connection's state.</summary>
public enum IntermudConnectionState
{
	/// <summary>The game is not on Intermud-3.</summary>
	Off,

	/// <summary>The server is opening the connection or waiting for the router's reply.</summary>
	Connecting,

	/// <summary>The router accepted the game and sent its mud list.</summary>
	Connected,

	/// <summary>The router refused the game, usually because the name belongs to another password.</summary>
	Refused,

	/// <summary>The router could not be reached; the server keeps trying.</summary>
	RouterDown
}

/// <summary>The game's Intermud-3 listing.</summary>
/// <param name="Enabled">Whether the admin has joined the network. Joining is for good.</param>
/// <param name="State">The connection's state.</param>
/// <param name="MudName">The name the game joined under, or would join under: its <c>mud_name</c> at the time.</param>
/// <param name="GameName">The game's <c>mud_name</c> now. When it differs from <paramref name="MudName"/>, joining again registers it.</param>
/// <param name="NameIsDefault">Whether <paramref name="GameName"/> is still a name every new game starts with, which is not joined.</param>
/// <param name="Registered">Whether the router has issued this game a password.</param>
/// <param name="Since">When <paramref name="State"/> began.</param>
/// <param name="LastMudlistAt">When the router last sent a mud list.</param>
/// <param name="MudsOnNetwork">How many muds the router's list names as up.</param>
/// <param name="WhoRequestsAnswered">How many <c>who</c> requests the game has answered since it connected.</param>
/// <param name="Problem">The router's last error, or why it could not be reached.</param>
public sealed record IntermudStatus(
	bool Enabled,
	IntermudConnectionState State,
	string MudName,
	string GameName,
	bool NameIsDefault,
	bool Registered,
	DateTimeOffset? Since,
	DateTimeOffset? LastMudlistAt,
	int? MudsOnNetwork,
	int WhoRequestsAnswered,
	string? Problem);

/// <summary><c>GET api/listings</c>: the address directories reach the game at, and both listings.</summary>
/// <param name="Host">The telnet host directories are given: MSSP <c>HOSTNAME</c>, else the host of <c>mud_url</c>.</param>
/// <param name="Port">The telnet port.</param>
/// <param name="HostFromWebsite">True when <paramref name="Host"/> came from <c>mud_url</c> because MSSP sets no HOSTNAME.</param>
/// <param name="MuIndex">The mu*index listing.</param>
/// <param name="Intermud">The Intermud-3 listing.</param>
public sealed record ListingsResponse(
	string? Host,
	int Port,
	bool HostFromWebsite,
	MuIndexListingStatus MuIndex,
	IntermudStatus Intermud);

/// <summary><c>PUT api/listings/muindex/opt-out</c>.</summary>
public sealed record MuIndexOptOutRequest(bool OptedOut);

/// <summary><c>PUT api/listings/muindex/claim-token</c>: publish a claim token in MSSP, or take it out (empty).</summary>
public sealed record MuIndexClaimTokenRequest(string? Token);
