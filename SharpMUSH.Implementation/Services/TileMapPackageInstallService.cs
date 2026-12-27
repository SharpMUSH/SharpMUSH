using System.Text.Json;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Installs, upgrades and removes tile map packages (<c>kind: tile_map</c>, format 1.33) and hands every other kind to
/// <paramref name="inner"/>. A tile map package's sets become the game's (<see cref="TileMapService"/>), stored with their
/// pictures in one write. Each operation holds the package-operation gate, as every other package operation does.
/// </summary>
public sealed class TileMapPackageInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IPackageOperationGate gate,
	TileMapService tiles,
	EngineVersion engine) : IPackageInstallService
{
	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		if (manifest.Kind != PackageKind.TileMap)
		{
			return await inner.PlanAsync(manifest, configureAnswers, cancellationToken);
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var issues = new List<PackageManifestIssue>();
		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			issues.Add(PackageManifestIssue.Error("tile_maps", "The package's pictures have not been read."));
		}

		var changes = TileMapPlan.Compute(await tiles.GetStoredAsync(), manifest.Name, Identities(manifest))
			.Select(change => change with { Scale = manifest.PackagedTileMaps.FirstOrDefault(set => set.Id == change.Id)?.Scale }).ToList();
		foreach (var set in manifest.PackagedTileMaps.Where(set => set.Loaded))
		{
			switch (tiles.Compile(set))
			{
				case TileSet compiled:
					var preview = $"data:image/webp;base64,{Convert.ToBase64String(tiles.Preview(compiled))}";
					changes = [.. changes.Select(change => change.Id == set.Id ? change with { Preview = preview } : change)];
					break;
				case Error<string> error:
					issues.Add(PackageManifestIssue.Error("tile_maps", $"{set.Id}: {error.Value}"));
					break;
			}
		}

		if (installed is not null && installed.Kind != PackageKind.TileMap)
		{
			issues.Add(PackageManifestIssue.Error("kind", "A package upgrade cannot change kind. Uninstall the old package first."));
		}

		return new PackageChangeset(manifest.Name, installed?.Version, manifest.Version.ToString(),
			installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			[], [], [],
			PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(), new HashSet<string>()),
			[], [])
		{
			ManifestIssues = issues,
			TileMaps = changes,
			MapEffects = PackageMapEffectChange.Compute(PackageMapEffectsJson.FromJson(installed?.MapEffects), manifest.PackagedMapEffects) is { Count: > 0 } effects ? effects : null,
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current)
		};
	}

	/// <inheritdoc />
	public Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
		=> manifest.Kind != PackageKind.TileMap
			? inner.ApplyAsync(manifest, request, cancellationToken, fileSource)
			: gate.RunAsync(() => ApplySetsAsync(manifest, request, fileSource, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
		// The kind is read inside the gate, so another operation cannot change the package between the read and the uninstall.
		// The gate is reentrant: the inner installer takes it again without waiting.
		=> gate.RunAsync(async () => await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.TileMap }
			? await UninstallSetsAsync(packageId, force)
			: await inner.UninstallAsync(packageId, force, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.TileMap }
			? new Error<string>($"Cannot roll back '{packageId}': a tile map package's revisions do not keep its pictures. "
				+ "Install the version you want instead.")
			: await inner.RollbackAsync(packageId, revision, cancellationToken);

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	private async Task<Result<PackageApplyResult>> ApplySetsAsync(PackageManifest manifest, PackageApplyRequest request,
		IPackageFileSource? fileSource, CancellationToken cancellationToken)
	{
		var compatibility = PackageServerCompatibility.Check(manifest, engine.Current);
		if (compatibility.Fit == PackageServerFit.BelowMinimum)
		{
			return new Error<string>($"Plan is blocked: requires SharpMUSH {compatibility.Minimum}; this server is {compatibility.Server}.");
		}

		if (compatibility.Fit == PackageServerFit.AboveMaximum && !request.AllowPastMaximum)
		{
			return new Error<string>($"This package runs on SharpMUSH up to {compatibility.Maximum}; this server is {compatibility.Server}. "
				+ "Confirm that you want to apply it anyway.");
		}

		switch (await PackageThemeFiles.LoadAsync(manifest, fileSource, cancellationToken))
		{
			case PackageManifest loaded:
				manifest = loaded;
				break;
			case Error<string> error:
				return error;
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		if (installed is not null && installed.Kind != PackageKind.TileMap)
		{
			return new Error<string>("A package upgrade cannot change kind. Uninstall the old package first.");
		}

		var dependencyIssues = PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(),
			new HashSet<string>());
		if (dependencyIssues.Count > 0)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", dependencyIssues.Select(Describe))}");
		}

		var dependencies = manifest.Dependencies
			.Select(d => new PackageDependencyRecord(manifest.Name, d.PackageId, d.Constraint.ToString()))
			.ToList();
		if (await PackageDependencyLoop.RefuseAsync(registry, manifest.Name, dependencies) is { } dependencyLoop)
		{
			return dependencyLoop;
		}

		var stored = await tiles.GetStoredAsync();
		var plan = TileMapPlan.Compute(stored, manifest.Name, Identities(manifest));
		var problems = plan.Where(change => change.Action == PackageThemeAction.Blocked).Select(change => $"tile set {change.Id}: {change.Detail}")
			.Concat(manifest.PackagedTileMaps.Select(set => tiles.Compile(set) is Error<string> error ? $"tile set {set.Id}: {error.Value}" : null).OfType<string>())
			.ToList();
		if (problems.Count > 0)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", problems)}");
		}

		// Read everything the compensation needs before the first write, so a failed read leaves nothing changed.
		var previousDependencies = await registry.GetPackageDependenciesAsync(manifest.Name);
		var previous = stored.Sets.Where(set => set.Package == manifest.Name).ToList();
		var credits = PackageCredits.Of(manifest);
		if (await tiles.ReplacePackageSetsAsync(manifest.Name,
			[.. manifest.PackagedTileMaps.Select(set => new StoredTileMap { Package = manifest.Name, Set = set, Credits = credits })]) is Error<string> refused)
		{
			return new Error<string>($"Plan is blocked: {refused.Value}");
		}

		PackageApplyResult result;
		try
		{
			result = await RecordAsync(manifest, request, installed, plan, dependencies);
		}
		catch (Exception failure)
		{
			var undo = await UndoApplyAsync(manifest.Name, installed, previousDependencies, previous);
			if (undo.Count == 0) throw;
			throw new AggregateException("The tile map package was not recorded, and putting back what came before failed too.",
				[failure, .. undo]);
		}

		// Old revisions go once the new one is recorded. The install stands without that, so a failed prune is a note on
		// the result, never a failure of the apply.
		try
		{
			await registry.PrunePackageRevisionsAsync(manifest.Name, request.KeepRevisions);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return result with { Notes = [.. result.Notes, $"Installed, but older revisions could not be removed: {ex.Message}"] };
		}

		return result;
	}

	/// <summary>Puts back the install row, the dependencies and the sets that came before, each tried whatever the others do.</summary>
	private async Task<List<Exception>> UndoApplyAsync(string packageId, InstalledPackageRecord? installed,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, IReadOnlyList<StoredTileMap> previous)
	{
		var failures = new List<Exception>();
		foreach (var step in new Func<Task>[]
		{
			async () =>
			{
				if (installed is null) await registry.RemoveInstalledPackageAsync(packageId);
				else await registry.UpsertInstalledPackageAsync(installed);
			},
			async () => await registry.SetPackageDependenciesAsync(packageId, previousDependencies),
			async () =>
			{
				if (await tiles.ReplacePackageSetsAsync(packageId, previous) is Error<string> error)
					throw new InvalidOperationException($"The previous tile sets could not be put back: {error.Value}");
			},
		})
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
	private async Task<PackageApplyResult> RecordAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageTileMapChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies)
	{
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var notes = plan.Select(change => change.Action switch
		{
			PackageThemeAction.Add => $"Added tile set {change.Name}. A map's settings offer it now.",
			PackageThemeAction.Update => $"Updated tile set {change.Name}.",
			_ => $"Removed tile set {change.Name}. {change.Detail}"
		}).ToList();
		var pastMaximum = manifest.MaximumServer is { } maximum && maximum.IsExceededBy(engine.Current)
			? new PackageMaximumOverride(engine.Current.ToString(), maximum.ToString(), DateTimeOffset.UtcNow)
			: null;
		if (pastMaximum is not null)
		{
			notes.Add($"Applied past maximum_server {pastMaximum.Maximum}: this server is {engine.Current}. The choice is recorded on the package.");
		}

		await registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(
			manifest.Name, manifest.Version.ToString(), request.Source.Repo, request.Source.Path,
			request.Source.Commit, request.Source.Branch, DateTimeOffset.UtcNow, revision,
			Kind: PackageKind.TileMap, PastMaximum: pastMaximum)
		{
			Credits = PackageCredits.Of(manifest),
			MapEffects = PackageMapEffectsJson.ToJson(manifest.MapEffects)
		});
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

	private async Task<Result<Success>> UninstallSetsAsync(string packageId, bool force)
	{
		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && !force)
		{
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. Uninstall them first or force-remove.");
		}

		var previous = (await tiles.GetStoredAsync()).Sets.Where(set => set.Package == packageId).ToList();
		if (await tiles.ReplacePackageSetsAsync(packageId, []) is Error<string> error)
		{
			return new Error<string>($"Cannot uninstall '{packageId}': {error.Value}");
		}

		try
		{
			await registry.RemoveInstalledPackageAsync(packageId);
		}
		catch
		{
			await tiles.ReplacePackageSetsAsync(packageId, previous);
			throw;
		}

		return new Success();
	}

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PackagedTileMaps.Select(set => (set.Id, set.Name)).ToList();

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};
}
