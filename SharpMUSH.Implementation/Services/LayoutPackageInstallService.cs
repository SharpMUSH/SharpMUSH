using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Installs, upgrades and removes layout style packages (<c>kind: layout_style</c>, format 1.29) and hands every other kind to
/// <paramref name="inner"/>. A layout style package's layout styles become layout styles of the game's
/// (<see cref="PortalLayoutStyleService"/>), marked with the package. Each operation holds the package-operation gate,
/// as every other package operation does.
/// </summary>
public sealed class LayoutPackageInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IPackageOperationGate gate,
	PortalLayoutStyleService layouts,
	EngineVersion engine) : IPackageInstallService
{
	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		if (manifest.Kind != PackageKind.LayoutStyle)
		{
			return await inner.PlanAsync(manifest, configureAnswers, cancellationToken);
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var issues = new List<PackageManifestIssue>();
		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			issues.Add(PackageManifestIssue.Error("layout_styles", "The package's layout files have not been read."));
		}
		else
		{
			issues.AddRange(StylesheetProblems(manifest).Select(problem => PackageManifestIssue.Error("layout_styles", problem)));
		}

		if (installed is not null && installed.Kind != PackageKind.LayoutStyle)
		{
			issues.Add(PackageManifestIssue.Error("kind", "A package upgrade cannot change kind. Uninstall the old package first."));
		}

		var stored = await layouts.GetStoredAsync();
		return new PackageChangeset(manifest.Name, installed?.Version, manifest.Version.ToString(),
			installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			[], [], [],
			PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(), new HashSet<string>()),
			[], [])
		{
			ManifestIssues = issues,
			Layouts = Describe(manifest, PackageLayoutPlan.Compute(stored, manifest.Name, Identities(manifest))),
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current)
		};
	}

	/// <inheritdoc />
	public Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
		=> manifest.Kind != PackageKind.LayoutStyle
			? inner.ApplyAsync(manifest, request, cancellationToken, fileSource)
			: gate.RunAsync(() => ApplyLayoutsAsync(manifest, request, fileSource, cancellationToken), cancellationToken);

	/// <inheritdoc />
	public async Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.LayoutStyle }
			? await gate.RunAsync(() => UninstallLayoutsAsync(packageId, force), cancellationToken)
			: await inner.UninstallAsync(packageId, force, cancellationToken);

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
		=> await registry.GetInstalledPackageAsync(packageId) is InstalledPackageRecord { Kind: PackageKind.LayoutStyle }
			? new Error<string>($"Cannot roll back '{packageId}': a layout style package's revisions do not keep its stylesheets. "
				+ "Install the version you want instead.")
			: await inner.RollbackAsync(packageId, revision, cancellationToken);

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	private async Task<Result<PackageApplyResult>> ApplyLayoutsAsync(PackageManifest manifest, PackageApplyRequest request,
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

		if (StylesheetProblems(manifest) is [_, ..] problems)
		{
			return new Error<string>($"Layout files cannot be used: {string.Join("; ", problems)}");
		}

		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		if (installed is not null && installed.Kind != PackageKind.LayoutStyle)
		{
			return new Error<string>("A package upgrade cannot change kind. Uninstall the old package first.");
		}

		var dependencyIssues = PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(),
			new HashSet<string>());
		if (dependencyIssues.Count > 0)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", dependencyIssues.Select(Describe))}");
		}

		var dependencies = DependencyRecords(manifest);
		if (await PackageDependencyLoop.RefuseAsync(registry, manifest.Name, dependencies) is { } dependencyLoop)
		{
			return dependencyLoop;
		}

		var plan = PackageLayoutPlan.Compute(await layouts.GetStoredAsync(), manifest.Name, Identities(manifest));
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"layout style {b.Id}: {b.Detail}"))}");
		}

		var credits = PackageCredits.Of(manifest);
		var built = manifest.PortalLayouts.Select(layout => new StoredLayoutStyle
		{
			Id = layout.Id,
			Name = layout.Name,
			Shell = layout.Shell,
			Width = layout.Settings.Width,
			FrontPage = layout.Settings.FrontPage,
			SectionMenu = layout.Settings.SectionMenu,
			Footer = layout.Settings.Footer,
			Stylesheet = string.IsNullOrWhiteSpace(layout.Stylesheet) ? null : layout.Stylesheet,
			Package = manifest.Name,
			PackageVersion = manifest.Version.ToString(),
			PackageAuthors = credits is { Authors.Count: > 0 } ? [.. credits.Authors] : null,
			PackageLicense = credits?.License,
			PackageHomepage = credits?.Homepage,
		}).ToList();

		// Read everything the compensation needs before the first write, so a failed read leaves nothing changed.
		var previousDependencies = await registry.GetPackageDependenciesAsync(manifest.Name);
		var choiceMark = layouts.AccountChoiceMark;
		var before = await layouts.GetStoredAsync();
		switch (await layouts.ReplacePackageLayoutsAsync(manifest.Name, built))
		{
			case Success:
				break;
			case Error<string> error:
				return new Error<string>($"Plan is blocked: {error.Value}");
		}

		PackageApplyResult result;
		try
		{
			result = await RecordAsync(manifest, request, installed, plan, dependencies);
		}
		catch (Exception failure)
		{
			var undo = await UndoApplyAsync(manifest.Name, installed, previousDependencies, before, choiceMark);
			if (undo.Count == 0) throw;
			throw new AggregateException("The layout style package was not recorded, and putting back what came before failed too.",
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
			return result with
			{
				Notes = [.. result.Notes, $"Installed, but older revisions could not be removed: {ex.Message}"]
			};
		}

		return result;
	}

	/// <summary>The install row, its dependencies and a revision, as a managed package records them.</summary>
	private async Task<PackageApplyResult> RecordAsync(PackageManifest manifest, PackageApplyRequest request,
		InstalledPackageRecord? installed, IReadOnlyList<PackageLayoutChange> plan, IReadOnlyList<PackageDependencyRecord> dependencies)
	{
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var notes = plan.Select(change => change.Action switch
		{
			PackageThemeAction.Add => $"Added layout style {change.Name}. Try it in Admin › Portal › Layout styles.",
			PackageThemeAction.Update => $"Updated layout style {change.Name}.",
			_ => $"Removed layout style {change.Name}. {change.Detail}"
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
			Kind: PackageKind.LayoutStyle, PastMaximum: pastMaximum)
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

	private async Task<Result<Success>> UninstallLayoutsAsync(string packageId, bool force)
	{
		if (await registry.GetInstalledPackageAsync(packageId) is not InstalledPackageRecord { Kind: PackageKind.LayoutStyle })
		{
			return new Error<string>($"'{packageId}' is not an installed layout style package.");
		}

		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && !force)
		{
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. Uninstall them first or force-remove.");
		}

		var choiceMark = layouts.AccountChoiceMark;
		var stored = await layouts.GetStoredAsync();
		if (!force && stored.Layouts.FirstOrDefault(l => l.Package == packageId && PortalLayoutStyleService.IsDefault(stored, l.Id)) is { } inUse)
		{
			return new Error<string>($"Cannot uninstall '{packageId}': {inUse.Name} is the game default. Choose another layout style first, "
				+ $"or force-remove it and {BuiltInLayoutStyles.Rail.Name} takes its place.");
		}

		switch (await layouts.ReplacePackageLayoutsAsync(packageId, [], dropDefault: force))
		{
			case Success:
				try
				{
					await registry.RemoveInstalledPackageAsync(packageId);
				}
				catch (Exception failure)
				{
					try
					{
						await layouts.RestorePackageLayoutsAsync(packageId, stored, choiceMark);
					}
					catch (Exception restore)
					{
						throw new AggregateException(
							"The layout style package was not uninstalled, and putting its layout styles back failed too.", failure, restore);
					}

					throw;
				}

				return new Success();
			case Error<string> error:
				return new Error<string>($"Cannot uninstall '{packageId}': {error.Value}");
			default:
				throw new InvalidOperationException("Unknown layout write result.");
		}
	}

	/// <summary>
	/// Puts back the install row, dependencies and layout styles an apply changed before its record failed. Every step
	/// runs even when one before it throws; what failed is returned.
	/// </summary>
	private async Task<List<Exception>> UndoApplyAsync(string packageId, InstalledPackageRecord? installed,
		IReadOnlyList<PackageDependencyRecord> previousDependencies, PortalLayoutStylesData before, long choiceMark)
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
		await StepAsync(async () => await layouts.RestorePackageLayoutsAsync(packageId, before, choiceMark));
		return failures;
	}

	private static List<PackageDependencyRecord> DependencyRecords(PackageManifest manifest)
		=> manifest.Dependencies
			.Select(d => new PackageDependencyRecord(manifest.Name, d.PackageId, d.Constraint.ToString()))
			.ToList();

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PortalLayouts.Select(layout => (layout.Id, layout.Name)).ToList();

	private static IReadOnlyList<string> StylesheetProblems(PackageManifest manifest)
		=> manifest.PortalLayouts
			.Where(layout => layout.Stylesheet is not null)
			.SelectMany(layout => ThemeStylesheet.Validate(layout.Stylesheet).Select(problem => $"{layout.Id}: {problem}"))
			.ToList();

	private static IReadOnlyList<PackageLayoutChange> Describe(PackageManifest manifest, IReadOnlyList<PackageLayoutChange> plan)
		=> plan.Select(change => manifest.PortalLayouts.FirstOrDefault(layout => layout.Id == change.Id) is { } layout
			? change with { Shell = layout.Shell }
			: change).ToList();

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};
}
