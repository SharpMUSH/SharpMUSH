using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Portal.Onboarding;
using SharpMUSH.Library.Models.Portal.Setup;

namespace SharpMUSH.Tests.BUnit;

/// <summary>
/// A <see cref="ServerInfoService"/> that returns fixed server facts without any HTTP, so component
/// tests can pin whether the "play as guest" affordance is offered, what game name the brand shows,
/// which optional applications the game has on (a new game's, unless given), the game's portal_logo and
/// portal_logo_full (none, unless given), its onboarding presentation (none, unless given), its banner, tagline and description (none,
/// unless given in <see cref="Identity"/>), and one portal build that
/// never changes. Passes a null factory to the base since the overridden methods never touch it.
/// </summary>
public sealed class StubServerInfoService(bool guestsEnabled, string gameName = "SharpMUSH",
	IReadOnlyList<string>? features = null, string? logo = null, OnboardingPresentation? onboarding = null) : ServerInfoService(null!)
{
	public override Task<OnboardingPresentation?> OnboardingAsync() => Task.FromResult(onboarding);

	public override Task<string?> LogoAsync() => Task.FromResult(logo);

	/// <summary>The full logo <see cref="FullLogoAsync"/> answers with; the compact logo unless set.</summary>
	public string? FullLogo { get; set; }

	public override Task<string?> FullLogoAsync() => Task.FromResult(FullLogo ?? logo);

	/// <summary>The banner, tagline and description <see cref="IdentityAsync"/> answers with; settable per test.</summary>
	public (string? Banner, string? Tagline, string? Description) Identity { get; set; }

	/// <summary>The side picture and Sharpie switch <see cref="IdentityAsync"/> answers with; settable per test.</summary>
	public (string? SideArt, bool Sharpie) Side { get; set; } = (null, true);

	public override Task<GameIdentity> IdentityAsync() =>
		Task.FromResult(new GameIdentity(gameName, Identity.Banner, Identity.Tagline, Identity.Description, Side.SideArt, Side.Sharpie));

	/// <summary>The wiki home title, tagline and picture <see cref="WikiHomeAsync"/> answers with; settable per test.</summary>
	public (string? Title, string? Tagline, string? Image) WikiHome { get; set; }

	public override Task<(string? Title, string? Tagline, string? Image)> WikiHomeAsync() => Task.FromResult(WikiHome);

	public override Task<bool> GuestLoginsEnabledAsync() => Task.FromResult(guestsEnabled);

	public override Task<string> GameNameAsync() => Task.FromResult(gameName);

	public override Task<bool> HasFeatureAsync(string feature) =>
		Task.FromResult((features ?? GameFeatures.Defaults).Contains(feature, StringComparer.OrdinalIgnoreCase));

	public override Task<string?> BuildIdAsync() => Task.FromResult<string?>("stub-build");

	public override Task<string?> CurrentBuildIdAsync() => Task.FromResult<string?>("stub-build");
}
