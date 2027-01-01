using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Installs, upgrades and removes every kind of package that has an <see cref="IPackageKindHandler"/>, and hands every
/// other kind to <paramref name="inner"/>. Each operation holds the package-operation gate, as every other package
/// operation does. The content is written first and recorded second; if it cannot be recorded, the previous version's
/// content and record go back, so the game and the registry agree.
/// </summary>
public sealed class PackageKindInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IPackageOperationGate gate,
	EngineVersion engine,
	IEnumerable<IPackageKindHandler> handlers) : IPackageInstallService
{
	private const string KindChanged = "A package upgrade cannot change kind. Uninstall the old package first.";

	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	private readonly Dictionary<PackageKind, IPackageKindHandler> _handlers = handlers.ToDictionary(handler => handler.Kind);

	/// <inheritdoc />
	public Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
		=> _handlers.TryGetValue(manifest.Kind, out var handler)
			? PlanAsync(handler, manifest)
			: inner.PlanAsync(manifest, configureAnswers, cancellationToken);

	/// <inheritdoc />
	public Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
		=> _handlers.TryGetValue(manifest.Kind, out var handler)
			? gate.RunAsync(() => ApplyAsync(handler, manifest, request, fileSource, cancellationToken), cancellationToken)
			: inner.ApplyAsync(manifest, request, cancellationToken, fileSource);

	/// <inheritdoc />
	public Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
		// The kind is read inside the gate, so another operation cannot change the package between the read and the uninstall.
		// The gate is reentrant: the inner installer takes it again without waiting.
		=> gate.RunAsync(async () => await InstalledHandlerAsync(packageId) is { } handler
			? await UninstallAsync(handler, packageId, force)
			: await inner.UninstallAsync(packageId, force, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
		=> await InstalledHandlerAsync(packageId) is { } handler
			? new Error<string>($"Cannot roll back '{packageId}': {handler.Wording.NotKept}. Install the version you want instead.")
			: await inner.RollbackAsync(packageId, revision, cancellationToken);

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	private async Task<InstalledPackageRecord?> InstalledAsync(string packageId)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord found ? found : null;

	private async Task<IPackageKindHandler?> InstalledHandlerAsync(string packageId)
		=> await InstalledAsync(packageId) is { } installed ? _handlers.GetValueOrDefault(installed.Kind) : null;

	private async Task<PackageChangeset> PlanAsync(IPackageKindHandler handler, PackageManifest manifest)
	{
		var installed = await InstalledAsync(manifest.Name);
		var problems = PackageThemeFiles.NeedsFiles(manifest) ? [handler.Wording.FilesNotRead] : handler.FileProblems(manifest);
		var changeset = await handler.PlanAsync(new PackageChangeset(manifest.Name, installed?.Version, manifest.Version.ToString(),
			installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			[], [], [],
			PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(), new HashSet<string>()),
			[], [])
		{
			ManifestIssues = problems.Select(problem => PackageManifestIssue.Error(handler.Wording.Block, problem)).ToList(),
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current)
		}, manifest, installed);

		return installed is null || installed.Kind == handler.Kind
			? changeset
			: changeset with { ManifestIssues = [.. changeset.ManifestIssues, PackageManifestIssue.Error("kind", KindChanged)] };
	}

	private async Task<Result<PackageApplyResult>> ApplyAsync(IPackageKindHandler handler, PackageManifest manifest,
		PackageApplyRequest request, IPackageFileSource? fileSource, CancellationToken cancellationToken)
	{
		if (ServerRefusal(manifest, request) is { } wrongServer)
		{
			return wrongServer;
		}

		return await PackageThemeFiles.LoadAsync(manifest, fileSource, cancellationToken) switch
		{
			PackageManifest loaded => await ApplyLoadedAsync(handler, loaded, request, cancellationToken),
			Error<string> error => error,
		};
	}

	private async Task<Result<PackageApplyResult>> ApplyLoadedAsync(IPackageKindHandler handler, PackageManifest manifest,
		PackageApplyRequest request, CancellationToken cancellationToken)
	{
		if (handler.FileProblems(manifest) is [_, ..] problems)
		{
			return new Error<string>($"{handler.Wording.Files} cannot be used: {string.Join("; ", problems)}");
		}

		var installed = await InstalledAsync(manifest.Name);
		if (installed is not null && installed.Kind != handler.Kind)
		{
			return new Error<string>(KindChanged);
		}

		var dependencies = manifest.Dependencies
			.Select(d => new PackageDependencyRecord(manifest.Name, d.PackageId, d.Constraint.ToString()))
			.ToList();
		if (await DependencyRefusalAsync(manifest, dependencies) is { } unmet)
		{
			return unmet;
		}

		// Read before the first write, so a failed read leaves nothing changed.
		var previousDependencies = await registry.GetPackageDependenciesAsync(manifest.Name);
		return await handler.ApplyAsync(manifest, cancellationToken) switch
		{
			PackageKindChange change => await RecordOrRestoreAsync(handler, manifest, request, installed, dependencies,
				previousDependencies, change),
			Error<string> error => error,
		};
	}

	/// <summary>Why this server's version may not run <paramref name="manifest"/>; null when it may.</summary>
	private Error<string>? ServerRefusal(PackageManifest manifest, PackageApplyRequest request)
	{
		var compatibility = PackageServerCompatibility.Check(manifest, engine.Current);
		return compatibility.Fit switch
		{
			PackageServerFit.BelowMinimum => new Error<string>(
				$"Plan is blocked: requires SharpMUSH {compatibility.Minimum}; this server is {compatibility.Server}."),
			PackageServerFit.AboveMaximum when !request.AllowPastMaximum => new Error<string>(
				$"This package runs on SharpMUSH up to {compatibility.Maximum}; this server is {compatibility.Server}. "
				+ "Confirm that you want to apply it anyway."),
			_ => null
		};
	}

	/// <summary>Which dependency or conflict keeps <paramref name="manifest"/> from being installed; null when none does.</summary>
	private async Task<Error<string>?> DependencyRefusalAsync(PackageManifest manifest, IReadOnlyList<PackageDependencyRecord> dependencies)
	{
		var issues = PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(),
			new HashSet<string>());
		return issues.Count > 0
			? new Error<string>($"Plan is blocked: {string.Join("; ", issues.Select(Describe))}")
			: await PackageDependencyLoop.RefuseAsync(registry, manifest.Name, dependencies);
	}

	/// <summary>
	/// The registry rows for a version whose content is written; if they cannot be written, what came before goes back.
	/// What the new version no longer uses is deleted only once both are written.
	/// </summary>
	private async Task<Result<PackageApplyResult>> RecordOrRestoreAsync(IPackageKindHandler handler, PackageManifest manifest,
		PackageApplyRequest request, InstalledPackageRecord? installed, IReadOnlyList<PackageDependencyRecord> dependencies,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, PackageKindChange change)
	{
		PackageApplyResult result;
		try
		{
			result = await RecordAsync(handler, manifest, request, installed, dependencies, change.Notes);
		}
		catch (Exception failure)
		{
			var undo = await UndoApplyAsync(manifest.Name, installed, previousDependencies, change);
			if (undo.Count == 0) throw;
			throw new AggregateException($"The {handler.Wording.Package} was not recorded, and putting back what came before failed too.",
				[failure, .. undo]);
		}

		await change.FinishAsync();

		// Old revisions go once the new one is recorded. The install stands without that, so a failed prune is a note on
		// the result, never a failure of the apply.
		try
		{
			await registry.PrunePackageRevisionsAsync(manifest.Name, Math.Max(1, request.KeepRevisions));
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return result with { Notes = [.. result.Notes, $"Installed, but older revisions could not be removed: {ex.Message}"] };
		}

		return result;
	}

	/// <summary>
	/// Puts back the install row, the dependencies and the content that came before, each tried whatever the others do;
	/// what failed is returned.
	/// </summary>
	private async Task<List<Exception>> UndoApplyAsync(string packageId, InstalledPackageRecord? installed,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, PackageKindChange change)
	{
		var failures = new List<Exception>();
		Func<Task>[] steps =
		[
			() => installed is null ? registry.RemoveInstalledPackageAsync(packageId) : registry.UpsertInstalledPackageAsync(installed),
			() => registry.SetPackageDependenciesAsync(packageId, previousDependencies),
			change.PutBackAsync
		];
		foreach (var step in steps)
		{
			try
			{
				await step();
			}
			catch (Exception ex)
			{
				failures.Add(ex);
			}
		}

		return failures;
	}

	/// <summary>The install row, its dependencies and a revision, as a managed package records them.</summary>
	private async Task<PackageApplyResult> RecordAsync(IPackageKindHandler handler, PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageDependencyRecord> dependencies, IReadOnlyList<string> notes)
	{
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var pastMaximum = manifest.MaximumServer is { } maximum && maximum.IsExceededBy(engine.Current)
			? new PackageMaximumOverride(engine.Current.ToString(), maximum.ToString(), DateTimeOffset.UtcNow)
			: null;
		if (pastMaximum is not null)
		{
			notes = [.. notes, $"Applied past maximum_server {pastMaximum.Maximum}: this server is {engine.Current}. The choice is recorded on the package."];
		}

		await registry.UpsertInstalledPackageAsync(handler.Record(new InstalledPackageRecord(
			manifest.Name, manifest.Version.ToString(), request.Source.Repo, request.Source.Path,
			request.Source.Commit, request.Source.Branch, DateTimeOffset.UtcNow, revision,
			Kind: handler.Kind, PastMaximum: pastMaximum)
		{ Credits = PackageCredits.Of(manifest) }, manifest));
		await registry.SetPackageDependenciesAsync(manifest.Name, dependencies);
		var snapshot = new PackageRevisionSnapshot(manifest.Version.ToString(), [], [], [], Readme: request.Readme)
		{
			ReadmePictures = request.ReadmePictures is { Count: > 0 } pictures ? pictures : null
		};
		await registry.AddPackageRevisionAsync(new PackageRevisionRecord(
			manifest.Name, revision,
			installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			manifest.Version.ToString(), request.Source.Commit,
			JsonSerializer.Serialize(snapshot, SnapshotJson),
			JsonSerializer.Serialize(request.ConfigureAnswers, SnapshotJson),
			"[]",
			DateTimeOffset.UtcNow));
		return new PackageApplyResult(revision, new Dictionary<string, string>(StringComparer.Ordinal), notes);
	}

	private async Task<Result<Success>> UninstallAsync(IPackageKindHandler handler, string packageId, bool force)
	{
		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && !force)
		{
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. Uninstall them first or force-remove.");
		}

		return await handler.RemoveAsync(packageId, force) switch
		{
			PackageKindChange change => await ForgetOrRestoreAsync(handler, packageId, change),
			Error<string> error => new Error<string>($"Cannot uninstall '{packageId}': {error.Value}"),
		};
	}

	/// <summary>Removes the record of a package whose content is gone; if it cannot be removed, the content goes back.</summary>
	private async Task<Result<Success>> ForgetOrRestoreAsync(IPackageKindHandler handler, string packageId, PackageKindChange change)
	{
		try
		{
			await registry.RemoveInstalledPackageAsync(packageId);
		}
		catch (Exception failure)
		{
			try
			{
				await change.PutBackAsync();
			}
			catch (Exception restore)
			{
				throw new AggregateException($"The {handler.Wording.Package} was not uninstalled, and putting back what it added failed too.",
					failure, restore);
			}

			throw;
		}

		await change.FinishAsync();
		return new Success();
	}

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};
}
