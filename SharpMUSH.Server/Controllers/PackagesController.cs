using Mediator;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Admin API for the softcode package manager (decision 20.9 — all package
/// operations are web-only). This first slice covers the community-repo
/// directory ("ping the official repo for accepted community repos") and
/// README rendering; browse/plan/apply endpoints follow with the admin UI.
/// </summary>
[ApiController]
[Route("api/packages")]
[Authorize(Policy = PortalPermission.PackagesAdmin)]
public class PackagesController(
	IPackageRegistryService registry,
	IPackageSourceService source,
	IPackageManifestService manifests,
	IPackageInstallService installer,
	IPackageAuthoringService authoring,
	IPackageOperationRunner operations,
	PluginUploadStore uploads,
	PackageManifestResolver manifestResolver,
	IAuditLog audit,
	EngineVersion engine,
	IBundledPackageBootstrap bundled) : ControllerBase
{
	private static readonly WikiMarkdigPipeline Markdown = new();

	/// <summary>
	/// The catalogue of packages embedded in this build, presented as a remote that is always
	/// present and cannot be edited or removed. Everything else here treats it like any other
	/// remote — browse, plan, apply, review, roll back — except that its manifests come from
	/// embedded resources instead of a clone, so a game with no remotes configured and no network
	/// can still install what its own image ships.
	/// </summary>
	private static readonly PackageRemoteRecord CatalogueRemote = new(
		BundledPackages.RemoteName, BundledPackages.SourceRepo, PackageRemoteTrust.Official, null);

	/// <summary>
	/// Lists accepted community repos: aggregates the <c>community/</c>
	/// listing folders of every configured official remote (falling back to
	/// the SharpMUSH.Packages library when none is configured).
	/// </summary>
	[HttpGet("community")]
	public async Task<ActionResult<CommunityReposResponse>> GetCommunityRepos(CancellationToken cancellationToken) =>
		Ok(await BuildCommunityDirectoryAsync(cancellationToken));

	private async Task<CommunityReposResponse> BuildCommunityDirectoryAsync(CancellationToken cancellationToken)
	{
		var remotes = await registry.GetPackageRemotesAsync();
		var officials = remotes.Where(r => r.Trust == PackageRemoteTrust.Official).ToList();
		if (officials.Count == 0)
		{
			officials.Add(new PackageRemoteRecord(
				OfficialPackageRemote.Name, OfficialPackageRemote.Url, PackageRemoteTrust.Official, null));
		}

		var configuredUrls = remotes.Select(r => r.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var listings = new List<CommunityRepoListingDto>();
		var errors = new List<string>();
		var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var official in officials)
		{
			var result = await source.GetCommunityListingsAsync(official, cancellationToken);
			switch (result)
			{
				case CommunityRepoDirectory directory:
					errors.AddRange(directory.Errors.Select(e => $"{official.Name}: {e}"));
					foreach (var listing in directory.Listings.Where(l => seenUrls.Add(l.Url)))
					{
						listings.Add(new CommunityRepoListingDto(
							listing, official.Name, configuredUrls.Contains(listing.Url)));
					}

					break;
				case Error<string> error:
					errors.Add($"{official.Name}: {error.Value}");
					break;
			}
		}

		return new CommunityReposResponse(listings, errors);
	}

	/// <summary>
	/// Renders the root README of an ACCEPTED community repo. The URL must
	/// appear in the community directory (or be a configured remote) — this
	/// endpoint never clones arbitrary URLs.
	/// </summary>
	[HttpGet("community/readme")]
	public async Task<ActionResult<ReadmeResponse>> GetCommunityRepoReadme(
		[FromQuery] string url, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return BadRequest("'url' is required.");
		}

		var remotes = await registry.GetPackageRemotesAsync();
		var configured = remotes.FirstOrDefault(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase));

		CommunityRepoListing? accepted = null;
		if (configured is null)
		{
			var directory = await BuildCommunityDirectoryAsync(cancellationToken);
			accepted = directory.Listings
				.FirstOrDefault(l => string.Equals(l.Listing.Url, url, StringComparison.OrdinalIgnoreCase))
				?.Listing;

			if (accepted is null)
			{
				return NotFound("That repo is neither a configured remote nor an accepted community listing.");
			}
		}

		var remote = configured ?? new PackageRemoteRecord(
			accepted!.Name, accepted.Url, PackageRemoteTrust.Community, accepted.Branch);

		return await RemoteReadmeAsync(remote, "", null, cancellationToken);
	}

	/// <summary>Scans selected live objects: attrs, flags, parents, and external dbrefs needing classification.</summary>
	[HttpPost("author/scan")]
	public async Task<ActionResult<PackageAuthoringScan>> AuthorScan(
		[FromBody] List<string> objids, CancellationToken cancellationToken)
	{
		return await authoring.ScanAsync(objids, cancellationToken) switch
		{
			PackageAuthoringScan scan => Ok(scan),
			Error<string> error => BadRequest(error.Value)
		};
	}

	/// <summary>Exports a classified selection as a validated package.yaml document.</summary>
	[HttpPost("author/export")]
	public async Task<IActionResult> AuthorExport(
		[FromBody] PackageAuthoringRequest request, CancellationToken cancellationToken)
	{
		return await authoring.ExportAsync(request, cancellationToken) switch
		{
			string yaml => File(System.Text.Encoding.UTF8.GetBytes(yaml), "application/yaml", "package.yaml"),
			Error<string> error => BadRequest(error.Value)
		};
	}

	/// <summary>Lists installed packages with dashboard context.</summary>
	[HttpGet]
	public async Task<ActionResult<IReadOnlyList<InstalledPackageDto>>> GetInstalled()
	{
		var installed = await registry.GetInstalledPackagesAsync();
		// One read of every edge, grouped once, rather than a whole-table scan per package.
		var dependents = (await registry.GetAllPackageDependenciesAsync())
			.OrderBy(d => d.PackageId, StringComparer.Ordinal)
			.ToLookup(d => d.DependsOnId, d => d.PackageId);
		var wikiPages = (await registry.GetAllPackageWikiPagesAsync()).CountBy(p => p.PackageId)
			.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
		var result = new List<InstalledPackageDto>();
		foreach (var package in installed)
		{
			var (title, bridge, description) = BundledListing(package);
			result.Add(new InstalledPackageDto(
				package,
				await registry.CountManagedAttributesAsync(package.Id),
				await registry.CountPackageObjectsAsync(package.Id),
				dependents[package.Id].ToList(),
				title,
				wikiPages.GetValueOrDefault(package.Id),
				bridge)
			{ Description = description, MapEffectCount = PackageMapEffectsJson.FromJson(package.MapEffects).Count });
		}

		return Ok(result);
	}

	/// <summary>
	/// How a package installed from the bundled catalogue is listed: the title and description in its embedded manifest,
	/// and whether it calls itself a bridge there. A package from elsewhere has none of them.
	/// </summary>
	private (string? Title, bool Bridge, string? Description) BundledListing(InstalledPackageRecord package) =>
		BundledPackages.IsCatalogueSource(package.SourceRepo) && BundledPackages.Contains(package.Id)
			? BundledListings.GetOrAdd(package.Id, id => manifests.ParseManifest(BundledPackages.ManifestYaml(id)) switch
			{
				ParsedPackageManifest parsed => (parsed.Manifest.Title, parsed.Manifest.Bridge, parsed.Manifest.Description),
				_ => (null, false, null),
			})
			: (null, false, null);

	/// <summary>Bundled manifests are compiled into the server, so how each is listed is read once.</summary>
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string? Title, bool Bridge, string? Description)> BundledListings =
		new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Revision history for an installed package (snapshot payloads omitted).</summary>
	[HttpGet("{id}/revisions")]
	public async Task<ActionResult<IReadOnlyList<RevisionDto>>> GetRevisions(string id)
	{
		var revisions = await registry.GetPackageRevisionsAsync(id);
		return Ok(revisions
			.Select(r => new RevisionDto(r.Revision, r.Kind.ToString().ToLowerInvariant(), r.Version, r.Commit, r.AppliedAt))
			.ToList());
	}

	/// <summary>Every slot, the server's and the installed packages', with who fills each in the order they run.</summary>
	[HttpGet("slots")]
	public async Task<ActionResult<IReadOnlyList<PackageSlotView>>> GetSlots([FromServices] IMediator mediator,
		CancellationToken cancellationToken)
		=> Ok(await PackageSlotListing.ReadAsync(registry, mediator, cancellationToken));

	/// <summary>
	/// Sets the order a slot's fillers run in: the packages named first, in that order, each still after the fillers it
	/// needs, then the rest as they were.
	/// </summary>
	[HttpPut("slots/{host}/{name}/order")]
	public async Task<ActionResult<PackageSlotOrderResult>> OrderSlot(string host, string name,
		[FromBody] IReadOnlyList<string> packages, [FromServices] IPackageSlotOrderService order,
		CancellationToken cancellationToken)
		=> await order.OrderSlotAsync(PackageSlotNames.Full(host, name), packages, cancellationToken) switch
		{
			PackageSlotOrderResult done => Ok(done),
			Error<string> error => BadRequest(error.Value)
		};

	/// <summary>
	/// Renders the README an installed package was applied with: what its current revision kept, so it
	/// matches the installed version and needs no remote.
	/// </summary>
	[HttpGet("{id}/readme")]
	public async Task<ActionResult<ReadmeResponse>> GetInstalledReadme(string id)
		=> await InstalledPackageReadme.ReadAsync(registry, id) switch
		{
			PackageReadmeContent readme => Ok(RenderReadme(readme.Markdown, readme.Pictures)),
			Library.DiscriminatedUnions.NotFound => NotFound($"'{id}' is not installed with a README.")
		};

	/// <summary>
	/// Rolls back to a prior revision (recorded as a NEW revision, decision 20.13), as a queue entry
	/// after a pre-operation backup; see <see cref="IPackageOperationRunner"/>.
	/// </summary>
	[HttpPost("{id}/rollback/{revision:int}")]
	public async Task<ActionResult<PackageRollbackResult>> Rollback(string id, int revision, CancellationToken cancellationToken)
		=> await operations.RunAsync("rollback", token => installer.RollbackAsync(id, revision, token), cancellationToken,
			_ => Task.FromResult(new BackupProvenance("pre-package", User?.FindFirstValue(ClaimTypes.NameIdentifier), "rollback", $"{id} revision {revision}"))) switch
		{
			PackageOperationRan<Result<PackageRollbackResult>> ran => RolledBack(ran.Result, ran.Backup),
			PackageOperationRefused refused => Unavailable(refused)
		};

	private ActionResult<PackageRollbackResult> RolledBack(Result<PackageRollbackResult> result, WorldBackup? backup) => result switch
	{
		PackageRollbackResult ok => Ok(ok with { Notes = WithBackupNote(ok.Notes, backup) }),
		Error<string> error => BadRequest(error.Value)
	};

	/// <summary>A package operation that never ran: the queue refused it, or its backup failed.</summary>
	private ObjectResult Unavailable(PackageOperationRefused refused) =>
		StatusCode(StatusCodes.Status503ServiceUnavailable, refused.Reason);

	/// <summary>Puts the pre-operation backup first among an operation's notes, so the admin knows where it is.</summary>
	private static IReadOnlyList<string> WithBackupNote(IReadOnlyList<string> notes, WorldBackup? backup) =>
		backup is null ? notes : [$"The world was backed up to {backup.Path} first.", .. notes];

	/// <summary>
	/// Uninstalls a package, and first the bundled bridges over it to +help and +config; 409 when other dependents exist
	/// and force is not set. A bundled package that installs at first boot is recorded as turned off, so the next restart
	/// does not put it back.
	/// </summary>
	[HttpDelete("{id}")]
	public async Task<IActionResult> Uninstall(string id, [FromQuery] bool force, [FromServices] GameFeatureService features,
		CancellationToken cancellationToken)
	{
		return await operations.RunAsync("uninstall", UninstallWithBridgesAsync, cancellationToken,
			_ => Task.FromResult(new BackupProvenance("pre-package", User?.FindFirstValue(ClaimTypes.NameIdentifier), "uninstall", id))) switch
		{
			PackageOperationRan<Result<Success>> { Result: var result } => result switch
			{
				Success => await UninstalledAsync(),
				Error<string> error => Conflict(error.Value)
			},
			PackageOperationRefused refused => Unavailable(refused)
		};

		async Task<IActionResult> UninstalledAsync()
		{
			await features.SetDeclinedAsync(id, declined: true);
			return NoContent();
		}

		async Task<Result<Success>> UninstallWithBridgesAsync(CancellationToken token)
			=> await bundled.UninstallBridgesOverAsync(id, token) switch
			{
				Success => await installer.UninstallAsync(id, force, token),
				Error<string> error => error
			};
	}

	/// <summary>
	/// Update check for an installed package: newest release tag, dev-channel
	/// path changes, and the moved-tag trust warning (decision 20.14).
	/// </summary>
	[HttpGet("{id}/update")]
	public async Task<ActionResult<PackageUpdateInfo>> CheckForUpdate(string id, CancellationToken cancellationToken)
	{
		if (await registry.GetInstalledPackageAsync(id) is not InstalledPackageRecord installed)
		{
			return NotFound($"'{id}' is not installed.");
		}

		// A package that came out of the image has no git remote to ask: the fallback below would
		// synthesize a remote whose URL is "bundled:sharpmush", and the source service would try to
		// clone that as a repo and answer with a 502.
		if (BundledPackages.IsCatalogueSource(installed.SourceRepo))
		{
			return Ok(await CatalogueUpdateInfoAsync(installed, cancellationToken));
		}

		// An uploaded package has nowhere to look for a newer version; the next one is another upload.
		if (string.Equals(installed.SourceRepo, PluginUploadStore.SourceRepo, StringComparison.Ordinal))
		{
			return Ok(new PackageUpdateInfo(installed.Version, null, null, false, false, false));
		}

		var remotes = await registry.GetPackageRemotesAsync();
		var remote = remotes.FirstOrDefault(r =>
				string.Equals(r.Url, installed.SourceRepo, StringComparison.OrdinalIgnoreCase))
			?? new PackageRemoteRecord(
				installed.SourceRepo, installed.SourceRepo,
				PackageRemoteTrust.Unknown, installed.PinnedBranch);

		return await source.CheckForUpdateAsync(remote, installed, cancellationToken) switch
		{
			PackageUpdateInfo info => Ok(info),
			Error<string> error => StatusCode(StatusCodes.Status502BadGateway, error.Value)
		};
	}

	/// <summary>
	/// Lists remotes: the built-in catalogue first, then the configured ones. A stored remote that
	/// shadows the reserved name is dropped rather than listed twice — it can only predate the
	/// reservation, since <see cref="UpsertRemote"/> now refuses that name.
	/// </summary>
	[HttpGet("remotes")]
	public async Task<ActionResult<IReadOnlyList<PackageRemoteRecord>>> GetRemotes()
	{
		var configured = await registry.GetPackageRemotesAsync();
		return Ok(configured
			.Where(r => !BundledPackages.IsCatalogueRemote(r.Name))
			.Prepend(CatalogueRemote)
			.ToList());
	}

	/// <summary>
	/// Adds or updates a configured remote, with its access token when the request carries one. A URL holding a user
	/// name or password is refused, since every remote's URL is shown; the token has a field of its own. Moving a
	/// remote to another URL removes its stored token, so a token is never sent anywhere but where it was given for.
	/// </summary>
	[HttpPost("remotes")]
	public async Task<IActionResult> UpsertRemote([FromBody] RemoteRequest request, [FromServices] IPackageOperationGate packageGate,
		[FromServices] ISecretStore secrets, [FromServices] SecretStoreOptions secretOptions, CancellationToken cancellationToken)
	{
		var name = request.Name?.Trim() ?? "";
		if (BundledPackages.IsCatalogueRemote(name))
		{
			return Conflict($"'{BundledPackages.RemoteName}' is reserved for the packages shipped with this server.");
		}

		if (PluginUploadStore.IsUploadRemote(name))
		{
			return Conflict($"'{PluginUploadStore.RemoteName}' is reserved for uploaded plugin packages.");
		}

		if (name.Length == 0 || !Uri.TryCreate(request.Url, UriKind.Absolute, out _))
		{
			return BadRequest("A remote requires a name and a valid URL.");
		}

		if (PackageRemoteTokens.HasUserInfo(request.Url))
		{
			return BadRequest("Take the user name and token out of the URL: put the token in the access token field, where it is stored encrypted.");
		}

		if (!Enum.TryParse<PackageRemoteTrust>(request.Trust, ignoreCase: true, out var trust))
		{
			return BadRequest("Trust must be official, community, or unknown.");
		}

		var url = request.Url.Trim();
		var token = request.Token?.Trim();
		if (!string.IsNullOrEmpty(token) && TokenRefusal(url, token) is { } refusal)
		{
			return BadRequest(refusal);
		}

		var record = new PackageRemoteRecord(name, url, trust, string.IsNullOrWhiteSpace(request.Branch) ? null : request.Branch.Trim());
		return await packageGate.RunAsync(() => AdmitRemoteAsync(record, token, secrets, secretOptions, cancellationToken), cancellationToken)
			?? NoContent();
	}

	/// <summary>
	/// Writes <paramref name="remote"/>, and <paramref name="token"/> when given, holding the package gate, so two remotes
	/// whose tokens would share a name cannot both be admitted and no other token write falls between. A remote moving to
	/// another URL loses its stored token, and a reader takes the remote and its token under the same gate
	/// (<see cref="GitPackageSourceService"/>), so no read pairs a URL with another URL's token. Null when the remote was
	/// written; otherwise why it was refused.
	/// </summary>
	private async Task<IActionResult?> AdmitRemoteAsync(PackageRemoteRecord remote, string? token, ISecretStore secrets,
		SecretStoreOptions secretOptions, CancellationToken cancellationToken)
	{
		var remotes = await registry.GetPackageRemotesAsync();
		if (TokenNameTakenBy(remotes, remote.Name) is { } other)
		{
			return Conflict($"'{remote.Name}' is too like the remote '{other.Name}': their access tokens would share a name. Pick a name that differs by more than case or punctuation.");
		}

		var previous = remotes.FirstOrDefault(configured => configured.Name == remote.Name);
		var secretName = PackageRemoteTokens.SecretName(remote.Name);
		var moved = previous is not null && !string.Equals(previous.Url, remote.Url, StringComparison.Ordinal);
		if (moved && PackageRemoteTokens.Status(await secrets.ListAsync(cancellationToken), secretOptions, secretName) is var given
			&& PackageRemoteTokens.IsGivenFromOutside(given))
		{
			return Conflict($"Remote '{remote.Name}' signs in with a token from {given.Override}. Remove it there before moving the remote to another URL, or the token would be sent to the new host.");
		}

		// The old token is cleared before the new URL is written, so a failure or a stop between the two leaves the
		// remote at its old URL with no token, never the old token at the new URL. It is cleared again after, for a token
		// set in between from outside this gate (@secret); one set after that is set for the remote as it now is.
		// Readers take the URL and token under this gate, so they see none of these steps alone.
		var cleared = moved && await secrets.ClearAsync(secretName, cancellationToken) is SecretStatus;
		await registry.UpsertPackageRemoteAsync(remote);
		cleared |= moved && await secrets.ClearAsync(secretName, cancellationToken) is SecretStatus;
		if (cleared)
		{
			await audit.RecordPortalAsync(User, AuditActions.SecretClear, AuditTargets.Of(AuditTargetKinds.Secret, secretName),
				$"remote '{remote.Name}' moved to {remote.Url}");
		}

		if (string.IsNullOrEmpty(token))
		{
			return null;
		}

		return await StoreTokenAsync(secrets, remote.Name, token, cancellationToken) switch
		{
			RemoteTokenStatus => null,
			Error<string> error => BadRequest(error.Value)
		};
	}

	/// <summary>
	/// Removes a configured remote, and its stored access token. A remote whose token comes from outside the game stays
	/// until that token is removed there: removing it and adding the name again at another URL would send the token there.
	/// </summary>
	[HttpDelete("remotes/{name}")]
	public async Task<IActionResult> DeleteRemote(string name, [FromServices] IPackageOperationGate packageGate,
		[FromServices] ISecretStore secrets, [FromServices] SecretStoreOptions secretOptions, CancellationToken cancellationToken)
	{
		if (BundledPackages.IsCatalogueRemote(name))
		{
			return Conflict(
				$"'{BundledPackages.RemoteName}' is the catalogue shipped with this server and cannot be removed.");
		}

		var refused = await packageGate.RunAsync(async () =>
		{
			var secretName = PackageRemoteTokens.SecretName(name);
			var remotes = await registry.GetPackageRemotesAsync();
			if (remotes.Any(remote => remote.Name == name)
				&& PackageRemoteTokens.Status(await secrets.ListAsync(cancellationToken), secretOptions, secretName) is var given
				&& PackageRemoteTokens.IsGivenFromOutside(given))
			{
				return Conflict($"Remote '{name}' signs in with a token from {given.Override}. Remove it there before removing the remote.");
			}

			await registry.RemovePackageRemoteAsync(name);

			// Another remote whose name gives the same token name would be signing in with it.
			if (TokenNameTakenBy(await registry.GetPackageRemotesAsync(), name) is null
				&& await secrets.ClearAsync(secretName, cancellationToken) is SecretStatus)
			{
				await audit.RecordPortalAsync(User, AuditActions.SecretClear, AuditTargets.Of(AuditTargetKinds.Secret, secretName),
					$"remote '{name}' removed");
			}

			return (IActionResult?)null;
		}, cancellationToken);

		return refused ?? NoContent();
	}

	/// <summary>Which remotes sign in with an access token, and where each token comes from. Never a token.</summary>
	[HttpGet("remotes/tokens")]
	public async Task<ActionResult<IReadOnlyList<RemoteTokenStatus>>> GetRemoteTokens([FromServices] ISecretStore secrets,
		[FromServices] SecretStoreOptions secretOptions, CancellationToken cancellationToken)
	{
		var listed = await secrets.ListAsync(cancellationToken);
		return Ok((await registry.GetPackageRemotesAsync())
			.Where(remote => !BundledPackages.IsCatalogueRemote(remote.Name))
			.Select(remote => TokenStatus(remote.Name, PackageRemoteTokens.Status(listed, secretOptions, PackageRemoteTokens.SecretName(remote.Name))))
			.ToList());
	}

	/// <summary>Stores a remote's access token, replacing the one stored. The token is never sent back.</summary>
	[HttpPut("remotes/{name}/token")]
	public async Task<ActionResult<RemoteTokenStatus>> SetRemoteToken(string name, [FromBody] RemoteTokenRequest request,
		[FromServices] IPackageOperationGate packageGate, [FromServices] ISecretStore secrets, CancellationToken cancellationToken)
	{
		var token = request.Value?.Trim() ?? "";

		// Under the package gate, so the URL read here is still the remote's when the token is written.
		return await packageGate.RunAsync<ActionResult<RemoteTokenStatus>>(async () =>
		{
			if (await registry.GetPackageRemoteAsync(name) is not PackageRemoteRecord remote)
			{
				return NotFound($"No configured remote named '{name}'.");
			}

			if (TokenRefusal(remote.Url, token) is { } refusal)
			{
				return BadRequest(refusal);
			}

			return await StoreTokenAsync(secrets, remote.Name, token, cancellationToken) switch
			{
				RemoteTokenStatus status => Ok(status),
				Error<string> error => BadRequest(error.Value)
			};
		}, cancellationToken);
	}

	/// <summary>Removes a remote's stored access token; the remote is read without one afterwards.</summary>
	[HttpDelete("remotes/{name}/token")]
	public async Task<ActionResult<RemoteTokenStatus>> ClearRemoteToken(string name, [FromServices] ISecretStore secrets, CancellationToken cancellationToken)
	{
		if (await registry.GetPackageRemoteAsync(name) is not PackageRemoteRecord remote)
		{
			return NotFound($"No configured remote named '{name}'.");
		}

		var secretName = PackageRemoteTokens.SecretName(remote.Name);
		if (await secrets.ClearAsync(secretName, cancellationToken) is not SecretStatus status)
		{
			return NotFound($"Remote '{remote.Name}' has no stored access token.");
		}

		await audit.RecordPortalAsync(User, AuditActions.SecretClear, AuditTargets.Of(AuditTargetKinds.Secret, secretName));
		return Ok(TokenStatus(remote.Name, status));
	}

	private async Task<Result<RemoteTokenStatus>> StoreTokenAsync(ISecretStore secrets, string remote, string token,
		CancellationToken cancellationToken)
	{
		var secretName = PackageRemoteTokens.SecretName(remote);
		switch (await secrets.SetAsync(secretName, token, PortalSecretAuthor.Of(User), cancellationToken))
		{
			case SecretStatus status:
				await audit.RecordPortalAsync(User, AuditActions.SecretSet, AuditTargets.Of(AuditTargetKinds.Secret, secretName),
					$"access token of remote '{remote}'");
				return TokenStatus(remote, status);
			case Error<string> error:
				return error;
		}

		return new Error<string>("The token was not stored.");
	}

	private static RemoteTokenStatus TokenStatus(string remote, SecretStatus? status)
		=> new(remote, PackageRemoteTokens.SecretName(remote), status?.Source ?? SecretSource.Unset, status?.Override, status?.SetAt);

	/// <summary>Why <paramref name="token"/> may not be given for <paramref name="url"/>; null when it may.</summary>
	private static string? TokenRefusal(string url, string token)
		=> !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || !PackageRemoteTokens.MayCarryToken(parsed)
			? "An access token is sent only over HTTPS: use the https:// address of the repository."
			: token.Length > SecretStore.MaxValueLength
				? $"An access token holds at most {SecretStore.MaxValueLength} characters."
				: null;

	/// <summary>Another configured remote whose token would be stored under the same name as <paramref name="name"/>'s.</summary>
	private static PackageRemoteRecord? TokenNameTakenBy(IEnumerable<PackageRemoteRecord> remotes, string name)
	{
		var secretName = PackageRemoteTokens.SecretName(name);
		return remotes.FirstOrDefault(remote => remote.Name != name && PackageRemoteTokens.SecretName(remote.Name) == secretName);
	}

	/// <summary>Refreshes a remote's cache and returns its discovered packages with version tags.</summary>
	[HttpGet("remotes/{name}/browse")]
	public async Task<ActionResult<PackageRepoSnapshot>> Browse(string name, CancellationToken cancellationToken)
	{
		if (BundledPackages.IsCatalogueRemote(name))
		{
			return Ok(await BrowseCatalogueAsync(cancellationToken));
		}

		if (await registry.GetPackageRemoteAsync(name) is not PackageRemoteRecord remote)
		{
			return NotFound($"No configured remote named '{name}'.");
		}

		return await source.RefreshAsync(remote, cancellationToken) switch
		{
			PackageRepoSnapshot ok => Ok(ok),
			Error<string> error => StatusCode(StatusCodes.Status502BadGateway, error.Value)
		};
	}

	/// <summary>
	/// Computes the review-screen payload for an install/upgrade: fetches the
	/// manifest at the requested version (or branch tip), plans against the
	/// live game, and renders highlighted Base/Live/New panes with dangerous-
	/// pattern flags. Read-only; re-run as configure answers arrive.
	/// </summary>
	[HttpPost("plan")]
	public async Task<ActionResult<PlanResponse>> Plan([FromBody] PlanRequest request,
		CancellationToken cancellationToken)
		=> await manifestResolver.ResolveAsync(new(request.Remote, request.Path, request.Version), false, cancellationToken) switch
		{
			ResolvedPackageManifest fetched => Ok(PackageReviewPresenter.For(fetched.Manifest, fetched.Source.Commit,
				await installer.PlanAsync(fetched.Manifest, request.ConfigureAnswers, cancellationToken),
				request.ConfigureAnswers ?? new Dictionary<string, string>(), fetched.Warnings)),
			PackageManifestResolutionFailure failure => ResolutionFailed(failure)
		};

	/// <summary>Applies a reviewed plan (decision 20.8: never automatic — this is the explicit confirmation).</summary>
	[HttpPost("apply")]
	public async Task<ActionResult<ApplyResponse>> Apply([FromBody] ApplyRequest request,
		CancellationToken cancellationToken)
		=> await manifestResolver.ResolveAsync(new(request.Remote, request.Path, request.Version), false, cancellationToken) switch
		{
			ResolvedPackageManifest fetched => await ApplyManifestAsync(request, fetched, cancellationToken),
			PackageManifestResolutionFailure failure => ResolutionFailed(failure)
		};

	private async Task<ActionResult<ApplyResponse>> ApplyManifestAsync(ApplyRequest request,
		ResolvedPackageManifest fetched, CancellationToken cancellationToken)
	{
		var manifest = fetched.Manifest;
		var remote = fetched.Remote;
		var applyRequest = new PackageApplyRequest(new(remote.Url, fetched.ApplyPath, fetched.Source.Commit, remote.Branch),
			request.ConfigureAnswers ?? new Dictionary<string, string>(), request.Decisions ?? [], request.KeepRevisions,
			request.AllowPluginCode, request.AllowPastMaximum, fetched.Readme)
		{ ReadmePictures = fetched.ReadmePictures };
		var outcome = await operations.RunAsync("apply", token => installer.ApplyAsync(manifest, applyRequest, token, fetched.Files),
			cancellationToken, async _ => new BackupProvenance("pre-package", User?.FindFirstValue(ClaimTypes.NameIdentifier),
				await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord ? "update" : "install",
				$"{manifest.Name} v{manifest.Version}"));
		// A bridge to +help or +config arrives with the package it joins.
		if (outcome is PackageOperationRan<Result<PackageApplyResult>> { Result: PackageApplyResult })
			await bundled.InstallBridgesAsync(cancellationToken);
		if (outcome is PackageOperationRan<Result<PackageApplyResult>> { Result: PackageApplyResult }
			&& manifest.Kind is PackageKind.Plugin or PackageKind.Ui)
		{
			if (PluginUploadStore.IsUploadRemote(request.Remote)) uploads.Discard(request.Path);
			if (User?.FindFirstValue(ClaimTypes.NameIdentifier) is { } accountId)
				await audit.RecordPortalAsync(accountId, AuditActions.PluginInstall,
					new AuditTarget(AuditTargetKinds.Plugin, manifest.Name, manifest.Name),
					$"v{manifest.Version} from {(PluginUploadStore.IsUploadRemote(request.Remote) ? "an upload" : remote.Url)}", cancellationToken);
		}
		if (outcome is PackageOperationRan<Result<PackageApplyResult>> { Result: PackageApplyResult }
			&& PackageServerCompatibility.Check(manifest, engine.Current) is { Fit: PackageServerFit.AboveMaximum } past
			&& User?.FindFirstValue(ClaimTypes.NameIdentifier) is { } confirmedBy)
			await audit.RecordPortalAsync(confirmedBy, AuditActions.PackagePastMaximum,
				new AuditTarget(AuditTargetKinds.Package, manifest.Name, manifest.Name),
				$"v{manifest.Version} applied on SharpMUSH {past.Server}, past maximum_server {past.Maximum}", cancellationToken);
		return outcome switch
		{
			PackageOperationRan<Result<PackageApplyResult>> ran => Applied(ran.Result, ran.Backup),
			PackageOperationRefused refused => Unavailable(refused)
		};
	}

	private ObjectResult ResolutionFailed(PackageManifestResolutionFailure failure)
	{
		object body = failure.Issues is null ? failure.Message : new { failure.Message, failure.Issues };
		return failure.StatusCode switch
		{
			StatusCodes.Status404NotFound => NotFound(body),
			StatusCodes.Status422UnprocessableEntity => UnprocessableEntity(body),
			_ => StatusCode(failure.StatusCode, body)
		};
	}

	private ActionResult<ApplyResponse> Applied(Result<PackageApplyResult> result, WorldBackup? backup) => result switch
	{
		PackageApplyResult ok => Ok(new ApplyResponse(ok.Revision, ok.CreatedObjects, WithBackupNote(ok.Notes, backup))),
		Error<string> error => BadRequest(error.Value)
	};

	/// <summary>
	/// The catalogue as a browse snapshot. An entry whose manifest does not parse is still listed,
	/// with null metadata, exactly as an unparsable package in a git remote would be — the browse
	/// screen should show that something is wrong rather than silently drop it.
	/// </summary>
	private async Task<PackageRepoSnapshot> BrowseCatalogueAsync(CancellationToken cancellationToken)
	{
		var entries = new List<PackageRepoEntry>(BundledPackages.All.Count);
		foreach (var id in BundledPackages.All.Select(descriptor => descriptor.PackageId))
		{
			var copy = await manifestResolver.Bundled.NewestAsync(id, BundledPackageUpdates.BrowseAge, cancellationToken);
			entries.Add(manifests.ParseManifest(copy.ManifestYaml) switch
			{
				ParsedPackageManifest { Manifest: var manifest } => PackageRepoEntry.From(id, manifest, []),
				PackageManifestFailure => new PackageRepoEntry(id, null, null, null, [])
			});
		}

		return new PackageRepoSnapshot(
			BundledPackages.RemoteName, BundledPackages.SourceRepo, BundledPackages.SourceCommit, entries);
	}

	/// <summary>
	/// A catalogue package's README: the one it ships, or one written from its manifest
	/// (<see cref="BundledPackages.Readme"/>). Null when <paramref name="path"/> names something
	/// this build does not ship. An empty path asks for the "repo root" README — the catalogue's
	/// own index.
	/// </summary>
	private async Task<(string Markdown, IPackageFileSource? Files)?> CatalogueReadmeAsync(string? path, CancellationToken cancellationToken)
	{
		var packageId = (path ?? "").Trim().Trim('/');
		if (packageId.Length == 0)
		{
			return (string.Join('\n',
				"# Bundled with this server",
				"",
				"Packages embedded in this build. They install without a network connection or a",
				"configured remote. Those marked *installed at first boot* are already in every new",
				"game; the rest are available for you to install when you want them.",
				"",
				string.Join('\n', BundledPackages.All.Select(d =>
					$"- **{d.PackageId}**{(d.InstallAtFirstBoot ? " — installed at first boot" : "")}"))), null);
		}

		if (BundledPackages.Find(packageId) is not BundledPackages.Descriptor descriptor)
		{
			return null;
		}

		var copy = await manifestResolver.Bundled.NewestAsync(descriptor.PackageId, BundledPackageUpdates.BrowseAge, cancellationToken);
		var markdown = manifests.ParseManifest(copy.ManifestYaml) switch
		{
			ParsedPackageManifest { Manifest: var manifest } => BundledPackages.Readme(descriptor, manifest, copy),
			PackageManifestFailure => $"# {packageId}\n\nThis build's manifest for `{packageId}` could not be read."
		};
		return (markdown, copy.Files);
	}

	/// <summary>
	/// Update status for a package installed from the image. "An update is available" means that this build, or the
	/// newer versions published for its release (<see cref="BundledPackageUpdates"/>), have a strictly newer version.
	/// There are no tags to move and no branch to diverge, so the dev-channel and moved-tag signals are always false.
	/// </summary>
	private async Task<PackageUpdateInfo> CatalogueUpdateInfoAsync(InstalledPackageRecord installed, CancellationToken cancellationToken)
	{
		// Installed from an older build's catalogue and no longer shipped, without having moved to the official
		// remote (bootstrap hands a moved one over, see BundledPackages.Moved): nothing to compare against.
		if (!BundledPackages.Contains(installed.Id))
		{
			return new PackageUpdateInfo(installed.Version, null, null, false, false, false);
		}

		// An unparsable embedded manifest is a build defect that BundledPackagesTests catches; here
		// it must not turn an update check into a 500.
		var newest = await manifestResolver.Bundled.NewestAsync(installed.Id, BundledPackageUpdates.CheckAge, cancellationToken);
		if (manifests.ParseManifest(newest.ManifestYaml) is not ParsedPackageManifest parsed)
		{
			return new PackageUpdateInfo(installed.Version, null, null, false, false, false);
		}

		return new PackageUpdateInfo(
			installed.Version,
			parsed.Manifest.Version.ToString(),
			newest.Commit,
			DefaultPackagesBootstrapService.IsNewer(parsed.Manifest.Version, installed.Version),
			PathChangedAtHead: false,
			InstalledTagMoved: false)
		{ SourceProblem = manifestResolver.Bundled.Problem };
	}

	/// <summary>
	/// Renders a README from a configured remote: the repo root, or a package
	/// directory (optionally at a release version).
	/// </summary>
	[HttpGet("remotes/{name}/readme")]
	public async Task<ActionResult<ReadmeResponse>> GetRemoteReadme(
		string name, [FromQuery] string? path, [FromQuery] string? version, CancellationToken cancellationToken)
	{
		// A bundled package without a README of its own gets one written from its manifest, rather
		// than a 404 in the browse screen's description pane.
		if (BundledPackages.IsCatalogueRemote(name))
		{
			return await CatalogueReadmeAsync(path, cancellationToken) is { } readme
				? Ok(await RenderReadmeAsync(readme.Markdown, readme.Files, cancellationToken))
				: NotFound($"'{path}' is not shipped with this server.");
		}

		if (await registry.GetPackageRemoteAsync(name) is not PackageRemoteRecord remote)
		{
			return NotFound($"No configured remote named '{name}'.");
		}

		return await RemoteReadmeAsync(remote, path ?? "", version, cancellationToken);
	}

	/// <summary>
	/// A README from <paramref name="remote"/> with the pictures it shows from the folder it is in, read at the same
	/// commit; a source that cannot read the folder's files gives the README with each picture's description.
	/// </summary>
	private async Task<ActionResult<ReadmeResponse>> RemoteReadmeAsync(PackageRemoteRecord remote, string path, string? version,
		CancellationToken cancellationToken)
	{
		if (source is IPackageReadmeSource pictured)
		{
			return await pictured.GetReadmeFilesAsync(remote, path, version, cancellationToken) switch
			{
				PackageReadmeFiles found => Ok(await RenderReadmeAsync(found.Markdown, found.Files, cancellationToken)),
				Error<string> error => NotFound(error.Value)
			};
		}

		return await source.GetReadmeAsync(remote, path, version, cancellationToken) switch
		{
			string markdown => Ok(RenderReadme(markdown, [])),
			Error<string> error => NotFound(error.Value)
		};
	}

	/// <summary><paramref name="markdown"/> rendered with the pictures it names that <paramref name="files"/> holds.</summary>
	private static async Task<ReadmeResponse> RenderReadmeAsync(string markdown, IPackageFileSource? files,
		CancellationToken cancellationToken)
		=> RenderReadme(markdown,
			(await PackageReadmePictures.ReadAsync(Markdown.ReadmePictureUrls(markdown), files, cancellationToken)).Pictures);

	/// <summary><paramref name="markdown"/> rendered with <paramref name="pictures"/> in place of the images that name them.</summary>
	private static ReadmeResponse RenderReadme(string markdown, IReadOnlyList<PackageReadmePicture> pictures)
		=> new(markdown, Markdown.RenderReadmeToHtml(markdown, PackageReadmePictures.Addresses(pictures)));
}
