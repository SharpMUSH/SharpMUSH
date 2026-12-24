using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.API;

/// <summary>
/// API response for the curated community-repo directory: listings aggregated
/// from every official remote's <c>community/</c> folder.
/// </summary>
/// <param name="Listings">Accepted community repos with their providing official source.</param>
/// <param name="Errors">Per-file parse errors found while reading listing directories.</param>
public sealed record CommunityReposResponse(
	IReadOnlyList<CommunityRepoListingDto> Listings,
	IReadOnlyList<string> Errors);

/// <summary>One community repo listing plus where it was accepted.</summary>
/// <param name="Listing">The listing itself.</param>
/// <param name="AcceptedBy">Name of the official remote whose community/ folder lists it.</param>
/// <param name="AlreadyConfigured">True when a configured remote already points at this URL.</param>
public sealed record CommunityRepoListingDto(
	CommunityRepoListing Listing,
	string AcceptedBy,
	bool AlreadyConfigured);

/// <summary>A README fetched from a remote, raw and rendered.</summary>
/// <param name="Markdown">Raw markdown source.</param>
/// <param name="Html">Sanitized HTML (raw HTML in the source is stripped).</param>
public sealed record ReadmeResponse(string Markdown, string Html);

/// <summary>Request body for adding/updating a configured remote.</summary>
public sealed record RemoteRequest(string Name, string Url, string Trust, string? Branch)
{
	/// <summary>
	/// An access token for a private repository, stored as the remote's token secret; null or empty leaves the stored
	/// one as it is. It is never sent back.
	/// </summary>
	public string? Token { get; init; }
}

/// <summary><c>PUT api/packages/remotes/{name}/token</c>: the remote's new access token. It is never sent back.</summary>
public sealed record RemoteTokenRequest(string Value);

/// <summary>Whether a remote signs in with an access token, and where the token comes from. Never the token.</summary>
/// <param name="Remote">The remote's name.</param>
/// <param name="SecretName">The secret that holds it, which <c>@secret</c> and <c>SHARPMUSH_SECRET_&lt;NAME&gt;</c> also set.</param>
/// <param name="Source">Where the token comes from; <see cref="SecretSource.Unset"/> for a remote read without one.</param>
/// <param name="Override">The environment variable or file that supplies it, when one does.</param>
/// <param name="SetAt">When the stored token was set.</param>
public sealed record RemoteTokenStatus(string Remote, string SecretName, SecretSource Source, string? Override, DateTimeOffset? SetAt);

/// <summary>One installed package with dashboard context.</summary>
/// <param name="Package">The registry record.</param>
/// <param name="ManagedAttributeCount">How many attributes the package manages.</param>
/// <param name="ObjectCount">How many objects it created.</param>
/// <param name="Dependents">Installed packages that depend on it (uninstall blocking).</param>
/// <param name="Title">The name the package is listed under, when the server knows it (a bundled package); else null.</param>
/// <param name="WikiPageCount">How many wiki pages it installed.</param>
/// <param name="Bridge">Whether it is a bridge the server knows (a bundled one, by the catalogue or its manifest).</param>
public sealed record InstalledPackageDto(
	InstalledPackageRecord Package,
	int ManagedAttributeCount,
	int ObjectCount,
	IReadOnlyList<string> Dependents,
	string? Title = null,
	int WikiPageCount = 0,
	bool Bridge = false)
{
	/// <summary>What the package does, from its manifest, when the server knows it (a bundled package); else null.</summary>
	public string? Description { get; init; }

	/// <summary>How many kinds of map effect it brings.</summary>
	public int MapEffectCount { get; init; }
}

/// <summary>One revision in a package's history (snapshot payloads omitted).</summary>
public sealed record RevisionDto(int Revision, string Kind, string Version, string Commit, DateTimeOffset AppliedAt);

/// <summary>Request body for planning an install/upgrade from a remote.</summary>
/// <param name="Remote">Configured remote name.</param>
/// <param name="Path">Package directory in the repo (empty = root).</param>
/// <param name="Version">Release version, or null for the branch tip (dev channel).</param>
/// <param name="ConfigureAnswers">Configure answers gathered so far (may be partial).</param>
public sealed record PlanRequest(
	string Remote,
	string Path,
	string? Version,
	Dictionary<string, string>? ConfigureAnswers);

/// <summary>Request body for applying a reviewed plan.</summary>
/// <param name="AllowPluginCode">
/// For a <c>kind: plugin</c> package, the administrator's confirmation that they trust its author: a plugin runs
/// compiled C# in full server trust. A plugin install is refused without it; softcode and application packages
/// ignore it.
/// </param>
/// <param name="AllowPastMaximum">The administrator's confirmation to apply a package on a server newer than its <c>maximum_server</c>.</param>
public sealed record ApplyRequest(
	string Remote,
	string Path,
	string? Version,
	Dictionary<string, string>? ConfigureAnswers,
	List<PackageConflictDecision>? Decisions,
	int KeepRevisions = 10,
	bool AllowPluginCode = false,
	bool AllowPastMaximum = false);

/// <summary>A configure prompt for the review screen.</summary>
public sealed record ConfigurePromptDto(string Key, string Label, string Type, string? Default, bool Answered);

/// <summary>
/// Highlighted HTML for one attribute change's review panes, plus advisory
/// dangerous-pattern flags (decision 20.8 — visual alerts, never blockers).
/// </summary>
public sealed record AttributeRenderDto(
	string TargetRef,
	string Attribute,
	string? BaseHtml,
	string? LiveHtml,
	string? NewHtml,
	IReadOnlyList<string> DangerousPatterns,
	string? MergedHtml = null);

/// <summary>The review screen payload: changeset plus rendering aids.</summary>
/// <param name="PackageId">Package being planned.</param>
/// <param name="Version">Resolved version (or manifest version at the tip).</param>
/// <param name="Commit">Commit the manifest was read from (becomes installed_commit on apply).</param>
/// <param name="Changeset">The plan engine's classification.</param>
/// <param name="Configure">Configure prompts with answered-state.</param>
/// <param name="Renders">Per-attribute highlighted Base/Live/New panes + danger flags.</param>
/// <param name="ManifestWarnings">Non-blocking manifest parse warnings.</param>
/// <param name="Kind">The package's kind; a plugin package's review asks the administrator to trust its author.</param>
/// <param name="Binary">The files a plugin package carries and their SHA-256s, or null.</param>
public sealed record PlanResponse(
	string PackageId,
	string Version,
	string Commit,
	PackageChangeset Changeset,
	IReadOnlyList<ConfigurePromptDto> Configure,
	IReadOnlyList<AttributeRenderDto> Renders,
	IReadOnlyList<string> ManifestWarnings,
	PackageKind Kind = PackageKind.Softcode,
	PackageBinarySpec? Binary = null)
{
	/// <summary>Who made the package and on what terms, as its manifest says; null when it names none.</summary>
	public PackageCredits? Credits { get; init; }
}

/// <summary>Result of a successful apply, for the UI.</summary>
public sealed record ApplyResponse(
	int Revision,
	IReadOnlyDictionary<string, string> CreatedObjects,
	IReadOnlyList<string> Notes);
