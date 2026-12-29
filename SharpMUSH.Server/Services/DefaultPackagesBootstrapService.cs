using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Installs the bundled packages flagged <see cref="BundledPackages.Descriptor.InstallAtFirstBoot"/>
/// at first boot, in dependency order, through the package manager — proving the package manager can
/// own a core system's softcode (decision 20.3). The rest of the catalogue ships in the image without
/// being installed; an admin installs those from the reserved <c>bundled</c> source, and this service
/// then keeps them upgraded like any other bundled package. Attach-mode packages land on a
/// configured handler object —
/// the HTTP verb routers / profile API on <c>http_handler</c>, the room.contents OOB pushes on
/// <c>event_handler</c> — and are skipped when that handler is not configured; create-mode
/// packages (e.g. <c>plus-help</c>, <c>scene</c>) always install.
///
/// Idempotent per package: an already-installed package is left to the package manager (so admins
/// can upgrade/customize/uninstall independently) unless it came from the bundled source and this build
/// ships a strictly newer version, in which case it is upgraded in place. Either way pre-existing
/// differing attributes resolve in favor of the existing values (three-way merge protects local edits,
/// nothing is clobbered).
/// </summary>
public class DefaultPackagesBootstrapService(
	IPackageManifestService manifests,
	IPackageRegistryService registry,
	IPackageInstallService installer,
	IOptionsWrapper<SharpMUSHOptions> options,
	IExpandedObjectDataService serverData,
	PluginCatalog plugins,
	IPackageOperationGate gate,
	ILogger<DefaultPackagesBootstrapService> logger) : IHostedService, IBundledPackageBootstrap
{
	/// <summary>Finds the pictures a bundled README names; the pipeline is immutable.</summary>
	private static readonly WikiMarkdigPipeline Readmes = new();

	public async Task StartAsync(CancellationToken cancellationToken)
	{
		// Not gated by SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES either: a remote installs nothing.
		await OfficialPackageRemoteDefault.RunAsync(registry, serverData, logger);

		// Not gated by SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES: it installs nothing, and a package that left the image
		// must reach its new home whether or not this boot installs the bundled ones.
		await BundledPackageHandOver.RunAsync(registry, BundledPackages.Moved, logger);

		// Bundled packages can be turned off (SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES=false) so a host can run
		// the bare engine without the bundled softcode — notably generic unit tests, which must not inherit
		// a package's server-global @hook/override capture (e.g. scene's @EMIT hook). Unset/anything-else
		// installs as normal, so production is unaffected; package- and plugin-dependent tests opt back in.
		if (string.Equals(Environment.GetEnvironmentVariable("SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES"), "false",
					StringComparison.OrdinalIgnoreCase))
		{
			logger.LogInformation("Bundled package bootstrap disabled via SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES=false.");
			return;
		}

		await InstallOrUpgradeAllAsync(BundledPackages.All, cancellationToken);
	}

	/// <summary>
	/// Installs or upgrades each of <paramref name="packages"/> that this game should have: one installed already, one
	/// installed at first boot, or a bridge, unless the administrator removed it, its handler or plugin is missing, or
	/// a package it depends on is not installed.
	/// </summary>
	private async Task InstallOrUpgradeAllAsync(IEnumerable<BundledPackages.Descriptor> packages, CancellationToken cancellationToken)
	{
		var declined = (await serverData.GetExpandedServerDataAsync<DeclinedBundledPackages>())?.PackageIds ?? [];

		foreach (var package in packages.Where(HasHandler))
		{
			// A package over a plugin that is turned off or failed to load would install commands that call into nothing.
			if (BundledPackages.RequiredPlugins(package.PackageId, manifests).FirstOrDefault(p => !PluginRunning(p)) is { } plugin)
			{
				logger.LogInformation("Bundled {PackageId} needs the {Plugin} plugin, which is not running; not installing it.",
					package.PackageId, plugin);
				continue;
			}

			// A first-boot package the administrator removed stays removed: the setup wizard and the
			// package manager record the choice, and installing it again on every restart would undo it.
			if (declined.Contains(package.PackageId, StringComparer.OrdinalIgnoreCase)
					&& await registry.GetInstalledPackageAsync(package.PackageId) is NotFound)
			{
				logger.LogDebug("Bundled {PackageId} was turned off by the administrator; not installing it.",
					package.PackageId);
				continue;
			}

			// An available-not-installed package is the admin's call to make, so bootstrap never
			// creates it. It still maintains one the admin has installed: the flag decides whether
			// a package arrives, not whether it is kept current once it is here. Skipping the
			// upgrade instead would leave an opted-in package frozen at the version that shipped
			// the day it was installed, with no upgrade path short of a manual reinstall. A bridge
			// is not a choice of its own: it follows the packages it joins.
			if (package is { InstallAtFirstBoot: false, Bridge: false }
					&& await registry.GetInstalledPackageAsync(package.PackageId) is NotFound)
			{
				logger.LogDebug("Bundled {PackageId} is available but not installed; leaving it to the admin.",
					package.PackageId);
				continue;
			}

			// Bootstrap walks dependencies first, so one that is not here by now was declined or could not install.
			// A bridge such as scene-help then has nothing to join: it waits for both halves instead of failing its plan.
			var missing = await BundledPackages.Dependencies(package.PackageId, manifests).ToAsyncEnumerable()
				.Where(async (dependency, _) => await registry.GetInstalledPackageAsync(dependency) is NotFound)
				.ToListAsync(cancellationToken);
			if (missing.Count > 0)
			{
				logger.LogDebug("Bundled {PackageId} needs {Missing}, which this game does not have; not installing it.",
					package.PackageId, string.Join(", ", missing));
				continue;
			}

			// A bridge names the objects of this build's packages. Under the same id from a remote or a fork, a package
			// is the admin's own, and may not have them.
			if (package.Bridge && await registry.GetInstalledPackageAsync(package.PackageId) is NotFound
					&& await BundledPackages.Dependencies(package.PackageId, manifests).ToAsyncEnumerable()
						.AnyAsync(async (dependency, _) => await registry.GetInstalledPackageAsync(dependency)
							is InstalledPackageRecord { SourceRepo: var repo } && !BundledPackages.IsCatalogueSource(repo), cancellationToken))
			{
				logger.LogDebug("Bundled bridge {PackageId} joins a package installed from elsewhere; not installing it.",
					package.PackageId);
				continue;
			}

			await InstallOrUpgradeAsync(package.PackageId, cancellationToken);
		}
	}

	/// <inheritdoc />
	/// <remarks>
	/// Not gated by <c>SHARPMUSH_BOOTSTRAP_BUNDLED_PACKAGES</c>: that decides what a boot installs, and a
	/// caller asking for these packages by name is putting back what the game already had.
	/// </remarks>
	public async Task<IReadOnlyList<string>> InstallBundledAsync(IReadOnlyCollection<string> packageIds,
		CancellationToken cancellationToken)
	{
		foreach (var package in BundledPackages.All.Where(p => packageIds.Contains(p.PackageId) && HasHandler(p)))
		{
			await InstallOrUpgradeAsync(package.PackageId, cancellationToken);
		}

		await InstallBridgesAsync(cancellationToken);

		var installed = new List<string>();
		foreach (var packageId in packageIds)
		{
			if (await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord)
			{
				installed.Add(packageId);
			}
		}

		return installed;
	}

	/// <inheritdoc />
	/// <remarks>
	/// Holds the package gate throughout, so a package uninstalled by another operation cannot leave between the check that
	/// both halves are here and the bridge's install.
	/// </remarks>
	public async Task InstallBridgesAsync(CancellationToken cancellationToken)
		=> await gate.RunAsync(async () =>
		{
			await InstallOrUpgradeAllAsync(BundledPackages.All.Where(p => p.Bridge), cancellationToken);
			return new Success();
		}, cancellationToken);

	/// <inheritdoc />
	public Task<Result<Success>> UninstallBridgesOverAsync(string packageId, CancellationToken cancellationToken)
		=> gate.RunAsync(() => UninstallBridgesOverHeldAsync(packageId, cancellationToken), cancellationToken);

	private async Task<Result<Success>> UninstallBridgesOverHeldAsync(string packageId, CancellationToken cancellationToken)
	{
		var bridges = BundledPackages.All.Where(p => p.Bridge
			&& BundledPackages.Dependencies(p.PackageId, manifests).Contains(packageId, StringComparer.OrdinalIgnoreCase));
		foreach (var bridge in bridges)
		{
			if (await registry.GetInstalledPackageAsync(bridge.PackageId) is NotFound)
			{
				continue;
			}

			if (await installer.UninstallAsync(bridge.PackageId, cancellationToken: cancellationToken) is Error<string> error)
			{
				return error;
			}
		}

		return new Success();
	}

	private bool PluginRunning(string pluginId)
		=> plugins.Plugins.Any(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

	/// <inheritdoc />
	public string? RequiredHandlerOption(string packageId)
		=> BundledPackages.All.FirstOrDefault(p => p.PackageId == packageId).Requires switch
		{
			BundledPackageHandler.Http => "http_handler",
			BundledPackageHandler.Event => "event_handler",
			_ => null
		};

	/// <summary>
	/// Whether the handler object an attach-mode package lands on is configured; a create-mode package
	/// needs none.
	/// </summary>
	private bool HasHandler(BundledPackages.Descriptor package)
	{
		var database = options.CurrentValue.Database;
		var handler = package.Requires switch
		{
			BundledPackageHandler.Http => database.HttpHandler,
			BundledPackageHandler.Event => database.EventHandler,
			_ => null
		};

		if (package.Requires is BundledPackageHandler.None || handler is not (null or 0))
		{
			return true;
		}

		logger.LogDebug("No {Handler} configured; skipping attach-mode package {PackageId}.",
			package.Requires is BundledPackageHandler.Http ? "http_handler" : "event_handler",
			package.PackageId);
		return false;
	}

	private async Task InstallOrUpgradeAsync(string packageId, CancellationToken cancellationToken)
	{
		// Parse first and bail loudly on a bad manifest: an invalid embedded manifest is a build
		// defect, and it must be reported whether or not the package happens to be installed
		// already. Deciding the version gate first would swallow it on every game that has the
		// package, because an unparsed manifest has no version to compare.
		switch (manifests.ParseManifest(BundledPackages.ManifestYaml(packageId)))
		{
			case ParsedPackageManifest parsed:
				await InstallOrUpgradeManifestAsync(packageId, parsed.Manifest, cancellationToken);
				break;
			case PackageManifestFailure failure:
				logger.LogError("Bundled {PackageId} manifest is invalid: {Issues}",
					packageId, string.Join("; ", failure.Issues.Select(i => i.ToString())));
				break;
		}
	}

	/// <summary>
	/// Installs a parsed bundled manifest, or upgrades the installed package when this build ships a newer version.
	/// </summary>
	private async Task InstallOrUpgradeManifestAsync(string packageId, PackageManifest manifest, CancellationToken cancellationToken)
	{
		if (await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord already)
		{
			// Installed from a configured remote or a fork: the admin's package under the same id, not this
			// build's. Upgrading it would record the bundled source over theirs and move its baselines to the
			// bundled values, whatever its version.
			if (!BundledPackages.IsCatalogueSource(already.SourceRepo))
			{
				logger.LogDebug("Package {PackageId} was installed from {Source}; bundled bootstrap leaves it alone.",
					packageId, already.SourceRepo);
				return;
			}

			// Already installed: only step in when this build ships a NEWER version than the
			// game has. Without this a game that installed an older bundled package never sees
			// later additions to it, with no upgrade path short of a manual reinstall.
			// Same-or-newer installed (an admin upgrade, a local fork) is left alone, and the
			// apply below still resolves conflicts in favour of local edits.
			if (!IsNewer(manifest.Version, already.Version))
			{
				// A package installed before installs recorded who made it: the same version's manifest says.
				if (already.Credits is null && already.Version == manifest.Version.ToString()
						&& PackageCredits.Of(manifest) is { } credits)
				{
					await registry.UpsertInstalledPackageAsync(already with { Credits = credits });
				}


				logger.LogDebug("Package {PackageId} already installed (v{Version}); leaving it to the package manager.",
					packageId, already.Version);
				return;
			}

			logger.LogInformation("Upgrading bundled {PackageId} v{Installed} → v{Bundled}.",
				packageId, already.Version, manifest.Version);
		}

		if (PackageWikiBodies.NeedsFiles(manifest))
		{
			switch (await PackageWikiBodies.LoadAsync(manifest, BundledPackages.Files(packageId), cancellationToken))
			{
				case PackageWikiLoad loaded:
					manifest = loaded.Manifest;
					break;
				case Error<string> error:
					logger.LogError("Bundled {PackageId} cannot be read: {Problem}", packageId, error.Value);
					return;
			}
		}

		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			switch (await PackageThemeFiles.LoadAsync(manifest, BundledPackages.Files(packageId), cancellationToken))
			{
				case PackageManifest loaded:
					manifest = loaded;
					break;
				case Error<string> error:
					logger.LogError("Bundled {PackageId} cannot be read: {Problem}", packageId, error.Value);
					return;
			}
		}

		// Resolve any pre-existing conflicts in favor of what is already present (a game migrating
		// off old hardcoded seeding) so the install never clobbers an admin's customizations.
		var plan = await installer.PlanAsync(manifest, cancellationToken: cancellationToken);
		if (plan.IsBlocked)
		{
			logger.LogWarning("Cannot install {PackageId} (unresolved target, unmet dependency or missing plugin): {Issues}",
				packageId, string.Join("; ", plan.DependencyIssues.Select(i => i.PackageId)
					.Concat((plan.TileMaps ?? []).Where(t => t.Action is PackageThemeAction.Blocked).Select(t => $"{t.Id}: {t.Detail}"))
					.Concat((plan.Wiki ?? []).Where(w => w.Action is PackageWikiAction.Blocked).Select(w => $"{w.TargetRef}.{w.Page}: {w.Detail}"))));
			return;
		}

		var decisions = plan.Attributes
			.Where(a => a.Action == PackageAttributeAction.Conflict)
			.Select(a => new PackageConflictDecision(a.TargetRef, a.Attribute, PackageConflictResolution.KeepMine))
			.Concat((plan.Wiki ?? [])
				.Where(w => w.Action == PackageWikiAction.Conflict)
				.Select(w => new PackageConflictDecision(w.TargetRef, w.Page, PackageConflictResolution.KeepMine)))
			.ToList();

		var source = new PackageApplySource(
			BundledPackages.SourceRepo, packageId, BundledPackages.SourceCommit, null);
		var readme = BundledPackages.Find(packageId) switch
		{
			BundledPackages.Descriptor descriptor => BundledPackages.Readme(descriptor, manifest),
			NotFound => null
		};
		// A bundled UI package is this build's own HTML and JavaScript, so the trust confirmation an administrator gives a
		// UI package from elsewhere is not asked for; the catalogue never carries a compiled plugin.
		var files = BundledPackages.Files(packageId);
		var pictures = readme is null
			? []
			: (await PackageReadmePictures.ReadAsync(Readmes.ReadmePictureUrls(readme), files, cancellationToken)).Pictures;
		var result = await installer.ApplyAsync(manifest, new PackageApplyRequest(
				source, new Dictionary<string, string>(), decisions, AllowPluginCode: manifest.Kind is PackageKind.Ui, Readme: readme)
		{ ReadmePictures = pictures },
			cancellationToken, files);

		switch (result)
		{
			case PackageApplyResult ok:
				logger.LogInformation("Installed bundled {PackageId} v{Version} (revision {Revision}).",
					packageId, manifest.Version, ok.Revision);
				break;
			case Error<string> error:
				logger.LogError("Failed to install {PackageId}: {Error}", packageId, error.Value);
				break;
		}
	}

	/// <summary>
	/// True when the bundled version is strictly newer than the installed one. An absent or
	/// unparseable version on either side answers false: bootstrap only ever moves a game
	/// forward on a comparison it is sure of, and leaves anything else to the package manager.
	/// </summary>
	public static bool IsNewer(PackageVersion? bundled, string? installed) =>
		bundled is not null
		&& PackageVersion.TryParse(installed, out var installedVersion)
		&& bundled.CompareTo(installedVersion) > 0;

	public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
