using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Installs, upgrades and removes sound pack packages (<c>kind: sound_pack</c>, format 1.30) and hands every other kind
/// to <paramref name="inner"/>. A sound pack package's packs become the game's (<see cref="SoundPackService"/>), marked
/// with the package, and their audio files are stored with the game's media (<see cref="IWikiAssetService"/>) and
/// served from there. Each operation holds the package-operation gate, as every other package operation does.
/// </summary>
public sealed class SoundPackPackageInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IPackageOperationGate gate,
	SoundPackService packs,
	IWikiAssetService assets,
	EngineVersion engine,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	ILogger<SoundPackPackageInstallService>? logger = null) : IPackageInstallService
{
	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		if (manifest.Kind != PackageKind.SoundPack)
		{
			return await inner.PlanAsync(manifest, configureAnswers, cancellationToken);
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var issues = new List<PackageManifestIssue>();
		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			issues.Add(PackageManifestIssue.Error("sound_packs", "The package's sounds have not been read."));
		}

		if (installed is not null && installed.Kind != PackageKind.SoundPack)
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
			SoundPacks = Describe(manifest, SoundPackPlan.Compute(await packs.GetStoredAsync(), manifest.Name, Identities(manifest))),
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current)
		};
	}

	/// <inheritdoc />
	public Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
		=> manifest.Kind != PackageKind.SoundPack
			? inner.ApplyAsync(manifest, request, cancellationToken, fileSource)
			: gate.RunAsync(() => ApplyPacksAsync(manifest, request, fileSource, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
		// The kind is read inside the gate, so another operation cannot change the package between the read and the uninstall.
		// The gate is reentrant: the inner installer takes it again without waiting.
		=> gate.RunAsync(async () => await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.SoundPack }
			? await UninstallPacksAsync(packageId, force)
			: await inner.UninstallAsync(packageId, force, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.SoundPack }
			? new Error<string>($"Cannot roll back '{packageId}': a sound pack package's revisions do not keep its sounds. "
				+ "Install the version you want instead.")
			: await inner.RollbackAsync(packageId, revision, cancellationToken);

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	private async Task<Result<PackageApplyResult>> ApplyPacksAsync(PackageManifest manifest, PackageApplyRequest request,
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
		if (installed is not null && installed.Kind != PackageKind.SoundPack)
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

		var plan = SoundPackPlan.Compute(await packs.GetStoredAsync(), manifest.Name, Identities(manifest));
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"sound pack {b.Id}: {b.Detail}"))}");
		}

		// Read everything the compensation needs before the first write, so a failed read leaves nothing changed.
		var previousDependencies = await registry.GetPackageDependenciesAsync(manifest.Name);
		var previous = await packs.GetPackagePacksAsync(manifest.Name);
		var saved = new List<string>();
		var built = new List<StoredSoundPack>();
		foreach (var pack in manifest.PackedSounds)
		{
			switch (await StoreAsync(manifest, pack, saved, cancellationToken))
			{
				case StoredSoundPack stored:
					built.Add(stored);
					break;
				case Error<string> error:
					await DeleteAsync(saved);
					return error;
			}
		}

		switch (await packs.ReplacePackagePacksAsync(manifest.Name, built))
		{
			case IReadOnlyList<string> released:
				return await RecordOrRestoreAsync(manifest, request, installed, plan, dependencies, previous, previousDependencies, saved,
					released);
			case Error<string> error:
				await DeleteAsync(saved);
				return new Error<string>($"Plan is blocked: {error.Value}");
			default:
				throw new InvalidOperationException("Unknown sound pack write result.");
		}
	}

	/// <summary>
	/// The registry rows for a version whose packs are written; if they cannot be written, the previous version's packs
	/// and rows go back, so the game and the registry agree. The sounds the new version no longer uses are deleted only
	/// once both are written.
	/// </summary>
	private async Task<Result<PackageApplyResult>> RecordOrRestoreAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageSoundPackChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies,
		IReadOnlyList<StoredSoundPack> previous, IReadOnlyList<PackageDependencyRecord> previousDependencies,
		IReadOnlyList<string> saved, IReadOnlyList<string> released)
	{
		PackageApplyResult result;
		try
		{
			result = await RecordAsync(manifest, request, installed, plan, dependencies);
		}
		catch (Exception failure)
		{
			var undo = await UndoApplyAsync(manifest.Name, installed, previousDependencies, previous, saved);
			if (undo.Count == 0) throw;
			throw new AggregateException("The sound pack package was not recorded, and putting back what came before failed too.",
				[failure, .. undo]);
		}

		await DeleteAsync(released);

		// Old revisions go once the new one is recorded. The install stands without that, so a failed prune is a note on
		// the result, never a failure of the apply.
		try
		{
			await registry.PrunePackageRevisionsAsync(manifest.Name, request.KeepRevisions);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return result with
			{
				Notes = [.. result.Notes, $"Installed, but older revisions could not be removed: {ex.Message}"]
			};
		}

		return result;
	}

	/// <summary>
	/// Puts back the install row, the dependencies and the packs that came before, each tried whatever the others do. The
	/// new version's sounds are deleted only once its packs are no longer stored.
	/// </summary>
	private async Task<List<Exception>> UndoApplyAsync(string packageId, InstalledPackageRecord? installed,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, IReadOnlyList<StoredSoundPack> previous, IReadOnlyList<string> saved)
	{
		var failures = new List<Exception>();
		async Task StepAsync(Func<Task> step)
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

		await StepAsync(async () =>
		{
			if (installed is null)
			{
				await registry.RemoveInstalledPackageAsync(packageId);
			}
			else
			{
				await registry.UpsertInstalledPackageAsync(installed);
			}
		});
		await StepAsync(async () => await registry.SetPackageDependenciesAsync(packageId, previousDependencies));
		await StepAsync(async () =>
		{
			switch (await packs.ReplacePackagePacksAsync(packageId, previous))
			{
				case IReadOnlyList<string>:
					await DeleteAsync(saved);
					break;
				case Error<string> error:
					throw new InvalidOperationException($"The previous sound packs could not be put back: {error.Value}");
			}
		});
		return failures;
	}

	/// <summary><paramref name="pack"/> as the game stores it: its sounds saved with the game's media, under the Package Manager.</summary>
	private async Task<Result<StoredSoundPack>> StoreAsync(PackageManifest manifest, PackageSoundPackSpec pack, List<string> saved,
		CancellationToken cancellationToken)
	{
		var owner = $"#{DatabaseOptions.PackageManagerOrSeeded(configuration.CurrentValue.Database.PackageManager)}";
		var sounds = new List<StoredSound>();
		var ids = new List<string>();
		foreach (var sound in pack.Sounds)
		{
			if (sound.Content is not { } bytes)
			{
				return new Error<string>($"Sound pack {pack.Id}: {sound.File} has not been read.");
			}

			await using var content = new MemoryStream(bytes, writable: false);
			switch (await assets.SaveAsync(Path.GetFileName(sound.File), sound.ContentType, content, owner, isPrivate: true, cancellationToken))
			{
				case WikiAsset asset:
					saved.Add(asset.Id);
					ids.Add(asset.Id);
					sounds.Add(new StoredSound
					{
						Id = sound.Id,
						Name = sound.Name,
						Address = $"/api/wiki-assets/{asset.Id}/{asset.FileName}",
						Emoji = sound.Emoji,
						Tags = sound.Tags is [] ? null : [.. sound.Tags]
					});
					break;
				case Error<string> error:
					return new Error<string>($"Sound pack {pack.Id}: {sound.File} could not be stored: {error.Value}");
			}
		}

		var credits = PackageCredits.Of(manifest);
		return new StoredSoundPack
		{
			Id = pack.Id,
			Name = pack.Name,
			Package = manifest.Name,
			PackageVersion = manifest.Version.ToString(),
			PackageAuthors = credits is { Authors.Count: > 0 } ? [.. credits.Authors] : null,
			PackageLicense = credits?.License,
			PackageHomepage = credits?.Homepage,
			Sounds = sounds,
			Assets = ids
		};
	}

	/// <summary>The install row, its dependencies and a revision, as a managed package records them.</summary>
	private async Task<PackageApplyResult> RecordAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageSoundPackChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies)
	{
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var notes = plan.Select(change => change.Action switch
		{
			PackageThemeAction.Add => $"Added sound pack {change.Name}. Players can choose its sounds now.",
			PackageThemeAction.Update => $"Updated sound pack {change.Name}.",
			_ => $"Removed sound pack {change.Name}. {change.Detail}"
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
			Kind: PackageKind.SoundPack, PastMaximum: pastMaximum)
		{ Credits = PackageCredits.Of(manifest) });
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

	private async Task<Result<Success>> UninstallPacksAsync(string packageId, bool force)
	{
		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && !force)
		{
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. Uninstall them first or force-remove.");
		}

		var previous = await packs.GetPackagePacksAsync(packageId);
		switch (await packs.ReplacePackagePacksAsync(packageId, []))
		{
			case IReadOnlyList<string> released:
				try
				{
					await registry.RemoveInstalledPackageAsync(packageId);
				}
				catch
				{
					await packs.ReplacePackagePacksAsync(packageId, previous);
					throw;
				}

				await DeleteAsync(released);
				return new Success();
			case Error<string> error:
				return new Error<string>($"Cannot uninstall '{packageId}': {error.Value}");
			default:
				throw new InvalidOperationException("Unknown sound pack write result.");
		}
	}

	private async Task DeleteAsync(IEnumerable<string> ids)
	{
		// Best effort: a sound that cannot be deleted stays on disk, private and unused, rather than failing a write
		// that has already happened.
		foreach (var id in ids)
		{
			try
			{
				await assets.DeleteAsync(id);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger?.LogWarning(exception, "A sound pack package's sound {AssetId} could not be deleted.", id);
			}
		}
	}

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PackedSounds.Select(pack => (pack.Id, pack.Name)).ToList();

	/// <summary>The plan's lines with how many sounds each new pack carries.</summary>
	private static IReadOnlyList<PackageSoundPackChange> Describe(PackageManifest manifest, IReadOnlyList<PackageSoundPackChange> plan)
		=> plan.Select(change => manifest.PackedSounds.FirstOrDefault(pack => pack.Id == change.Id) is { } pack
			? change with { Sounds = pack.Sounds.Count }
			: change).ToList();

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};
}
