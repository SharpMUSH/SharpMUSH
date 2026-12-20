using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Installs, upgrades and removes theme style packages (<c>kind: theme_style</c>, format 1.32) and hands every other
/// kind to <paramref name="inner"/>. A theme style package's choices become the game's (<see cref="ThemeStyleChoiceService"/>),
/// marked with the package, and the pictures their stylesheets show are stored with the game's media
/// (<see cref="IWikiAssetService"/>) and served from there. Each operation holds the package-operation gate, as every other package operation does.
/// </summary>
public sealed class ThemeStylePackageInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IPackageOperationGate gate,
	ThemeStyleChoiceService choices,
	PortalThemeService themes,
	IWikiAssetService assets,
	EngineVersion engine,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	ILogger<ThemeStylePackageInstallService>? logger = null) : IPackageInstallService
{
	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		if (manifest.Kind != PackageKind.ThemeStyle)
		{
			return await inner.PlanAsync(manifest, configureAnswers, cancellationToken);
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var issues = new List<PackageManifestIssue>();
		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			issues.Add(PackageManifestIssue.Error("theme_styles", "The package's theme style files have not been read."));
		}

		if (installed is not null && installed.Kind != PackageKind.ThemeStyle)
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
			StyleChoices = ThemeStyleChoicePlan.Compute(await choices.GetStoredAsync(), manifest.Name, Identities(manifest), await ThemesAsync())
				.Select(change => change with
				{
					Description = manifest.PackagedStyleChoices.FirstOrDefault(c => c.Setting == change.Setting && c.Name == change.Name)?.Description
				})
				.ToList(),
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current)
		};
	}

	/// <inheritdoc />
	public Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
		=> manifest.Kind != PackageKind.ThemeStyle
			? inner.ApplyAsync(manifest, request, cancellationToken, fileSource)
			: gate.RunAsync(() => ApplyChoicesAsync(manifest, request, fileSource, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
		// The kind is read inside the gate, so another operation cannot change the package between the read and the uninstall.
		// The gate is reentrant: the inner installer takes it again without waiting.
		=> gate.RunAsync(async () => await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.ThemeStyle }
			? await UninstallChoicesAsync(packageId, force)
			: await inner.UninstallAsync(packageId, force, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.ThemeStyle }
			? new Error<string>($"Cannot roll back '{packageId}': a theme style package's revisions do not keep its stylesheets and pictures. "
				+ "Install the version you want instead.")
			: await inner.RollbackAsync(packageId, revision, cancellationToken);

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	private async Task<Result<PackageApplyResult>> ApplyChoicesAsync(PackageManifest manifest, PackageApplyRequest request,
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
		if (installed is not null && installed.Kind != PackageKind.ThemeStyle)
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

		var plan = ThemeStyleChoicePlan.Compute(await choices.GetStoredAsync(), manifest.Name, Identities(manifest), await ThemesAsync());
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"{b.Setting} choice {b.Name}: {b.Detail}"))}");
		}

		// Read everything the compensation needs before the first write, so a failed read leaves nothing changed.
		var previousDependencies = await registry.GetPackageDependenciesAsync(manifest.Name);
		var previous = await choices.GetPackageChoicesAsync(manifest.Name);
		var saved = new List<string>();
		var built = new List<StoredStyleChoice>();
		foreach (var choice in manifest.PackagedStyleChoices)
		{
			switch (await StoreAsync(manifest, choice, saved, cancellationToken))
			{
				case StoredStyleChoice stored:
					built.Add(stored);
					break;
				case Error<string> error:
					await DeleteAsync(saved);
					return error;
			}
		}

		switch (await choices.ReplacePackageChoicesAsync(manifest.Name, built))
		{
			case IReadOnlyList<string> released:
				return await RecordOrRestoreAsync(manifest, request, installed, plan, dependencies, previous, previousDependencies, saved,
					released);
			case Error<string> error:
				await DeleteAsync(saved);
				return new Error<string>($"Plan is blocked: {error.Value}");
			default:
				throw new InvalidOperationException("Unknown theme style write result.");
		}
	}

	/// <summary>
	/// The registry rows for a version whose choices are written; if they cannot be written, the previous version's
	/// choices and rows go back, so the game and the registry agree. The pictures the new version no longer uses are
	/// deleted only once both are written.
	/// </summary>
	private async Task<Result<PackageApplyResult>> RecordOrRestoreAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageThemeStyleChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies,
		IReadOnlyList<StoredStyleChoice> previous, IReadOnlyList<PackageDependencyRecord> previousDependencies,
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
			throw new AggregateException("The theme style package was not recorded, and putting back what came before failed too.",
				[failure, .. undo]);
		}

		await DeleteAsync(released);

		// Old revisions go once the new one is recorded. The install stands without that, so a failed prune is a note on
		// the result, never a failure of the apply.
		try
		{
			await registry.PrunePackageRevisionsAsync(manifest.Name, Math.Max(1, request.KeepRevisions));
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
	/// Puts back the install row, the dependencies and the choices that came before, each tried whatever the others do.
	/// The new version's pictures are deleted only once its choices are no longer stored.
	/// </summary>
	private async Task<List<Exception>> UndoApplyAsync(string packageId, InstalledPackageRecord? installed,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, IReadOnlyList<StoredStyleChoice> previous, IReadOnlyList<string> saved)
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
			switch (await choices.ReplacePackageChoicesAsync(packageId, previous))
			{
				case IReadOnlyList<string>:
					await DeleteAsync(saved);
					break;
				case Error<string> error:
					throw new InvalidOperationException($"The previous theme style choices could not be put back: {error.Value}");
			}
		});
		return failures;
	}

	/// <summary>
	/// <paramref name="choice"/> as the game stores it: its pictures saved with the game's media, under the Package
	/// Manager, and its stylesheet pointed at where they are served and checked once more as it will be stored.
	/// </summary>
	private async Task<Result<StoredStyleChoice>> StoreAsync(PackageManifest manifest, PackageThemeStyleSpec choice, List<string> saved,
		CancellationToken cancellationToken)
	{
		if (choice.Stylesheet is not { } css)
		{
			return new Error<string>($"{choice.Key}: {choice.StylesheetFile} has not been read.");
		}

		var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
		var ids = new List<string>();
		var owner = $"#{DatabaseOptions.PackageManagerOrSeeded(configuration.CurrentValue.Database.PackageManager)}";
		foreach (var image in choice.Images)
		{
			if (image.Content is not { } bytes)
			{
				return new Error<string>($"{choice.Key}: {image.File} has not been read.");
			}

			await using var content = new MemoryStream(bytes, writable: false);
			switch (await assets.SaveAsync(Path.GetFileName(image.File), image.ContentType, content, owner, isPrivate: true, cancellationToken))
			{
				case WikiAsset asset:
					saved.Add(asset.Id);
					ids.Add(asset.Id);
					addresses[image.File] = $"/api/wiki-assets/{asset.Id}/{asset.FileName}";
					break;
				case Error<string> error:
					return new Error<string>($"{choice.Key}: {image.File} could not be stored: {error.Value}");
			}
		}

		var stylesheet = ThemeStyleChoiceCss.OwnKeyframes(PackageThemeFiles.PointAt(css, choice.Images, image => addresses[image.File]),
			ThemeStyleChoiceCss.PrefixFor(choice.Setting, choice.Name));
		if (ThemeStylesheet.Validate(stylesheet).Concat(ThemeStyleChoiceCss.Problems(stylesheet)).ToList() is [_, ..] problems)
		{
			return new Error<string>($"Theme style files cannot be used: {choice.Key}: {string.Join(" ", problems)}");
		}

		return new StoredStyleChoice
		{
			Setting = choice.Setting,
			Name = choice.Name,
			Label = choice.Label,
			Description = choice.Description,
			Css = stylesheet,
			Package = manifest.Name,
			PackageTitle = manifest.Title,
			PackageVersion = manifest.Version.ToString(),
			Assets = ids
		};
	}

	/// <summary>The install row, its dependencies and a revision, as a managed package records them.</summary>
	private async Task<PackageApplyResult> RecordAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageThemeStyleChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies)
	{
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var notes = plan.Select(change => change.Action switch
		{
			PackageThemeAction.Add => $"Added the {change.Setting} choice {change.Label}. The theme editor offers it now.",
			PackageThemeAction.Update => $"Updated the {change.Setting} choice {change.Label}.",
			_ => $"Removed the {change.Setting} choice {change.Label}. {change.Detail}"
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
			Kind: PackageKind.ThemeStyle, PastMaximum: pastMaximum)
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

	private async Task<Result<Success>> UninstallChoicesAsync(string packageId, bool force)
	{
		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && !force)
		{
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. Uninstall them first or force-remove.");
		}

		var previous = await choices.GetPackageChoicesAsync(packageId);
		switch (await choices.ReplacePackageChoicesAsync(packageId, []))
		{
			case IReadOnlyList<string> released:
				try
				{
					await registry.RemoveInstalledPackageAsync(packageId);
				}
				catch
				{
					await choices.ReplacePackageChoicesAsync(packageId, previous);
					throw;
				}

				await DeleteAsync(released);
				return new Success();
			case Error<string> error:
				return new Error<string>($"Cannot uninstall '{packageId}': {error.Value}");
			default:
				throw new InvalidOperationException("Unknown theme style write result.");
		}
	}

	private async Task DeleteAsync(IEnumerable<string> ids)
	{
		// Best effort: a picture that cannot be deleted stays on disk, private and unused, rather than failing a write
		// that has already happened.
		foreach (var id in ids)
		{
			try
			{
				await assets.DeleteAsync(id);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger?.LogWarning(exception, "A theme style package's picture {AssetId} could not be deleted.", id);
			}
		}
	}

	private static IReadOnlyList<(string Setting, string Name, string Label)> Identities(PackageManifest manifest)
		=> manifest.PackagedStyleChoices.Select(choice => (choice.Setting, choice.Name, choice.Label)).ToList();

	/// <summary>Every theme on the game, published or not, for what a removed choice changes.</summary>
	private async Task<IReadOnlyList<PortalTheme>> ThemesAsync() => (await themes.GetThemesAsync(includeUnpublished: true)).Themes;

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};
}
