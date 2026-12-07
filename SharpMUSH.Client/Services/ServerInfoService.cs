using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Library.Models.Portal.Onboarding;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Reads the anonymous <c>api/server-info</c> facts the portal needs before a visitor
/// authenticates. An answer is kept for <see cref="MaxAge"/>; a newer one that differs raises <see cref="Changed"/>.
/// </summary>
/// <remarks>
/// Only an answer is memoized. A failed read is a fact about that moment, not about the game: caching
/// it would pin the brand to <c>"SharpMUSH"</c> and the guest button to the config default for the
/// whole session because the server was restarting when the page first loaded. A failure degrades
/// for the caller that saw it and the next caller asks again.
/// </remarks>
public class ServerInfoService(IHttpClientFactory httpClientFactory)
{
	public record ServerInfoResponse(bool GuestsEnabled, string MudName, IReadOnlyList<string>? Features = null,
		string? BuildId = null, string? ImageHosts = null, string? ImageHostList = null, string? Logo = null,
		OnboardingPresentation? Onboarding = null, string? Banner = null, string? Tagline = null, string? Description = null,
		string? SideArt = null, bool Sharpie = true, string? LogoFull = null, string? WikiTitle = null, string? WikiTagline = null,
		string? WikiImage = null);

	public virtual async Task<OnboardingPresentation?> OnboardingAsync() => (await FetchAsync()).Onboarding;

	private const string DefaultMudName = "SharpMUSH";

	// No optional application: one whose plugin is not running has nothing behind its pages, and a portal that cannot
	// ask cannot tell.
	private static readonly ServerInfoResponse Fallback = new(true, DefaultMudName, []);

	private Task<ServerInfoResponse?>? _info;

	/// <summary>
	/// How long an answer is kept before the next reader asks again. Whether a visitor can play as a guest
	/// follows the game's guest roster, so a tab kept open for long must not go on offering or hiding Play on
	/// the answer it had at boot. Settable for tests.
	/// </summary>
	public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(1);

	private DateTimeOffset _answeredAt;

	// The last answer readers were given, kept across a failed read: a newer answer is compared with it, so a
	// change is announced even when the read in between failed and fell back to the defaults.
	private ServerInfoResponse? _lastAnswer;

	// The build of the first answer this tab had. Refresh() does not forget it: it names the bundle running here.
	private string? _firstBuildId;

	/// <summary>
	/// Whether a visitor can play as a guest now (guest logins on and a guest character to hand out). On
	/// any fetch failure this degrades to <c>true</c> — the config default — since the server refuses guest
	/// connects authoritatively regardless of what the client offers.
	/// </summary>
	public virtual async Task<bool> GuestLoginsEnabledAsync() => (await FetchAsync()).GuestsEnabled;

	/// <summary>
	/// The configured game name (<c>Net.MudName</c>). On any fetch failure this degrades to the
	/// config default, <c>"SharpMUSH"</c>.
	/// </summary>
	public virtual async Task<string> GameNameAsync() => (await FetchAsync()).MudName;

	/// <summary>
	/// The game name from the last answer the server gave, without asking; <c>null</c> until it has answered.
	/// For text that is drawn at once and cannot wait for <see cref="GameNameAsync"/>: the page titles
	/// (<see cref="Resources.GameNamedLocalizer"/>). Kept across <see cref="Refresh"/>, so a page drawn before
	/// the next answer still names the game.
	/// </summary>
	public string? KnownGameName { get; private set; }

	/// <summary>
	/// The game's compact mark (<c>portal_logo</c>), or <c>null</c> when it has none and the portal draws the SharpMUSH
	/// logo. On any fetch failure this degrades to <c>null</c>.
	/// </summary>
	public virtual async Task<string?> LogoAsync() => NonEmpty((await FetchAsync()).Logo);

	/// <summary>
	/// The game's full logo (<c>portal_logo_full</c>, else <c>portal_logo</c>), or <c>null</c> when it has neither.
	/// On any fetch failure this degrades to <c>null</c>.
	/// </summary>
	public virtual async Task<string?> FullLogoAsync() => NonEmpty((await FetchAsync()).LogoFull);

	/// <summary>
	/// The logo from the last answer the server gave, or from the identity <c>index.html</c> carried until it has
	/// answered, without asking: what a logo draws before its own read comes back, so the first render is already the
	/// game's. <paramref name="full"/> picks the full logo. Null for the SharpMUSH logo.
	/// </summary>
	public string? KnownLogo(bool full) => full ? _knownFullLogo : _knownLogo;

	/// <summary>
	/// The guide's name (<c>onboarding_guide_name</c>) from the last answer, or from <c>index.html</c> until the
	/// server has answered; <c>null</c> while it is Sharpie. The guide's strings name it (<see cref="Resources.GameNamedLocalizer"/>).
	/// </summary>
	public string? KnownGuideName { get; private set; }

	/// <summary>The guide's picture (<c>onboarding_guide_art</c>), known as <see cref="KnownGuideName"/> is; null for Sharpie.</summary>
	public string? KnownGuideArt { get; private set; }

	private string? _knownLogo, _knownFullLogo;

	/// <summary>
	/// Takes what the server wrote into <c>index.html</c> (<see cref="PortalBootIdentity"/>) as known until it answers,
	/// so the shell's first render names and draws the game.
	/// </summary>
	public void Seed(PortalBootIdentity? identity)
	{
		if (identity is null || _lastAnswer is not null) return;
		KnownGameName = NonEmpty(identity.Name);
		_knownLogo = NonEmpty(identity.Logo);
		_knownFullLogo = NonEmpty(identity.LogoFull);
		KnownGuideName = NonEmpty(identity.GuideName);
		KnownGuideArt = NonEmpty(identity.GuideArt);
	}

	/// <summary>
	/// Whether the game has the optional application <paramref name="feature"/> (a <see cref="GameFeatures"/>
	/// id) on. On any fetch failure this degrades to <c>false</c>: an application may be off, or its plugin not
	/// running, and its pages would call into nothing.
	/// </summary>
	public virtual async Task<bool> HasFeatureAsync(string feature)
		=> (await FetchAsync()).Features?.Contains(feature, StringComparer.OrdinalIgnoreCase) ?? false;

	/// <summary>
	/// The portal build of the first answer this tab had, which is the build it is running; <c>null</c> until
	/// the server has answered once.
	/// </summary>
	public virtual async Task<string?> BuildIdAsync()
	{
		await FetchAsync();
		return _firstBuildId;
	}

	/// <summary>
	/// The portal build the server serves now, asked fresh and not remembered; <c>null</c> when the server did
	/// not answer. Differs from <see cref="BuildIdAsync"/> once the game was deployed under an open tab.
	/// </summary>
	public virtual async Task<string?> CurrentBuildIdAsync() => (await FetchCoreAsync())?.BuildId;

	/// <summary>
	/// The game's identity in the portal (<c>portal_banner</c>, <c>portal_tagline</c>, <c>portal_description</c>,
	/// <c>portal_side_art</c>, <c>portal_sharpie</c>): each picture or text null when it is empty. On a fetch failure
	/// they are all null and Sharpie is on.
	/// </summary>
	public virtual async Task<GameIdentity> IdentityAsync()
	{
		var info = await FetchAsync();
		return new(info.MudName, NonEmpty(info.Banner), NonEmpty(info.Tagline), NonEmpty(info.Description),
			NonEmpty(info.SideArt), info.Sharpie);
	}

	private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

	/// <summary>
	/// The wiki home banner's title, tagline and picture (<c>wiki_home_title</c>, <c>wiki_home_tagline</c>,
	/// <c>wiki_home_image</c>), each null when it is empty and the portal's own shows.
	/// </summary>
	public virtual async Task<(string? Title, string? Tagline, string? Image)> WikiHomeAsync()
	{
		var info = await FetchAsync();
		return (NonEmpty(info.WikiTitle), NonEmpty(info.WikiTagline), NonEmpty(info.WikiImage));
	}

	/// <summary>Raised after <see cref="Refresh"/>: what a reader asked before may have changed.</summary>
	public event Action? Changed;

	/// <summary>
	/// Forgets the remembered answer and tells readers to ask again — after the setup wizard switched an
	/// application on or off, so the navigation follows without a reload.
	/// </summary>
	public void Refresh()
	{
		_info = null;
		// Announced here: the readers this wakes are given the newer answer, not told about it twice.
		_lastAnswer = null;
		Changed?.Invoke();
	}

	private async Task<ServerInfoResponse> FetchAsync()
	{
		if (_info is { IsCompletedSuccessfully: true, Result: not null } && DateTimeOffset.UtcNow - _answeredAt > MaxAge)
			_info = null;

		var pending = _info ??= FetchCoreAsync();
		if (await pending is { } info)
		{
			// A newer answer that says something else: readers that asked once (the shell's Play links,
			// FeatureGate) ask again. Every reader of one fetch gets the same instance, so it is announced once.
			var previous = _lastAnswer;
			if (ReferenceEquals(previous, info)) return info;
			_lastAnswer = info;
			KnownGameName = info.MudName;
			_knownLogo = NonEmpty(info.Logo);
			_knownFullLogo = NonEmpty(info.LogoFull);
			KnownGuideName = NonEmpty(info.Onboarding?.GuideName);
			KnownGuideArt = NonEmpty(info.Onboarding?.GuideArt);
			if (previous is not null && Differs(previous, info)) Changed?.Invoke();
			return info;
		}

		// Forget the failure only if nobody has started a newer fetch in the meantime.
		_ = Interlocked.CompareExchange(ref _info, null, pending);
		// A first read that failed gave its readers the defaults (no application on), so the answer that follows
		// is compared with those: FeatureGate shows the Scene System's links once the server is back.
		_lastAnswer ??= Fallback;
		return Fallback;
	}

	private async Task<ServerInfoResponse?> FetchCoreAsync() =>
		await httpClientFactory.CreateClient("api")
				.GetApiAsync<ServerInfoResponse>("api/server-info", "The server returned no server info.") switch
		{
			ServerInfoResponse info => Answered(info),
			ApiFailure => null
		};

	private static bool Differs(ServerInfoResponse before, ServerInfoResponse now) =>
		before.GuestsEnabled != now.GuestsEnabled
		|| before.MudName != now.MudName
		|| before.Logo != now.Logo
		|| before.LogoFull != now.LogoFull
		|| before.Banner != now.Banner
		|| before.Tagline != now.Tagline
		|| before.Description != now.Description
		|| before.SideArt != now.SideArt
		|| before.Sharpie != now.Sharpie
		|| before.WikiTitle != now.WikiTitle
		|| before.WikiTagline != now.WikiTagline
		|| before.WikiImage != now.WikiImage
		|| before.Onboarding != now.Onboarding
		|| !(before.Features ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(now.Features ?? []);

	private ServerInfoResponse Answered(ServerInfoResponse info)
	{
		_answeredAt = DateTimeOffset.UtcNow;
		_firstBuildId ??= info.BuildId;
		PortalImagePolicy.Set(info.ImageHosts, info.ImageHostList);
		return info with { MudName = string.IsNullOrWhiteSpace(info.MudName) ? DefaultMudName : info.MudName };
	}
}

/// <summary>
/// What the portal shows as the game's own face: its name, and its banner, tagline, description and side picture when
/// set, and whether Home may show Sharpie when there is no side picture.
/// </summary>
public sealed record GameIdentity(string Name, string? Banner, string? Tagline, string? Description,
	string? SideArt = null, bool Sharpie = true);
