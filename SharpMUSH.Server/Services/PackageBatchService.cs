using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>Reviews explicit lifecycle changes and executes the exact accepted snapshot through the existing runner.</summary>
public sealed class PackageBatchService(PackageManifestResolver resolver, IPackageRegistryService registry,
	IPackageInstallService installer, IPluginAdministration plugins, IPluginManager manager,
	IAdministrativeCapabilityService capabilities, IPackageOperationRunner operations,
	PackageBatchRunRegistry runs, IServiceScopeFactory scopes, IHostApplicationLifetime lifetime,
	EngineVersion engine, PluginInstallOptions installOptions, GameFeatureService features,
	PluginUploadStore uploads, IAuditLog audit, IBundledPackageBootstrap bundled, ILogger<PackageBatchService> logger)
{
	private const long MaxBatchPayloadBytes = 64 * 1024 * 1024;
	private sealed record Prepared(PackageBatchPlanResponse Plan, string Fingerprint, IReadOnlyList<PackageBatchCandidate> Candidates);
	private sealed record Finished(PackageBatchRunState State, string? Message = null);
	/// <summary>Only the gated run owns these payloads; reviews and the run registry never retain files.</summary>
	private sealed class ExecutionSources
	{
		public Dictionary<PackageBatchSource, ResolvedPackageManifest> Payloads { get; } = [];
		public bool Frozen { get; set; }
	}

	public async Task<Result<PackageBatchPlanResponse>> PlanAsync(PackageBatchPlanRequest request, CapabilityActor actor,
		CancellationToken cancellationToken = default)
	{
		if (!await Authorized(actor, cancellationToken, request.Intents)) return new Error<string>("The requested administrative permissions are required.");
		var prepared = await PrepareAsync(request, cancellationToken);
		if (prepared.Plan.Blockers.Count > 0) return prepared.Plan;
		return runs.CreateReview(actor, request, prepared.Plan, prepared.Fingerprint) switch
		{
			PackageBatchPlanResponse reviewed => reviewed,
			Error<string> error => prepared.Plan with { Blockers = [new("", "review-capacity", error.Value)] }
		};
	}

	public async Task<Result<PackageBatchRunResponse>> ApplyAsync(PackageBatchApplyRequest request, CapabilityActor actor,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		if (!await Authorized(actor, cancellationToken)) return new Error<string>("Package administration permission is required.");
		if (string.IsNullOrWhiteSpace(request.ReviewToken)) return new Error<string>("Request a fresh review first.");
		return runs.Admit(request.ReviewToken, actor) switch
		{
			PackageBatchAdmission admitted => Start(admitted),
			Error<string> error => error
		};
	}

	public async Task<FoundResult<PackageBatchRunResponse>> GetRunAsync(string id, CapabilityActor actor,
		CancellationToken cancellationToken = default)
	{
		if (!await Authorized(actor, cancellationToken)) return new Error<string>("Package administration permission is required.");
		return runs.Get(id, actor) switch
		{
			PackageBatchRunResponse run => run,
			NotFound => new NotFound()
		};
	}

	private PackageBatchRunResponse Start(PackageBatchAdmission admission)
	{
		if (admission.IsNew) _ = Task.Run(() => ExecuteOwnedAsync(admission), CancellationToken.None);
		return admission.Run;
	}

	private async Task ExecuteOwnedAsync(PackageBatchAdmission admission)
	{
		try
		{
			await using var scope = scopes.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<PackageBatchService>()
				.ExecuteAsync(admission, lifetime.ApplicationStopping);
		}
		catch (Exception)
		{
			logger.LogWarning("Package batch {RunId} could not finish its owned execution scope.", admission.Run.Id);
			if (runs.Get(admission.Run.Id, admission.Snapshot.Actor) is PackageBatchRunResponse current
				&& current.State is PackageBatchRunState.Pending or PackageBatchRunState.Running)
				runs.Update(current.Id, PackageBatchRunState.Unknown, current.Steps.Select(s => s with
				{ State = s.State == PackageBatchStepState.Completed ? s.State : PackageBatchStepState.Unknown }).ToArray(),
					"The outcome is unknown. Refresh actual state and request a fresh review.");
		}
	}

	private async Task ExecuteAsync(PackageBatchAdmission admission, CancellationToken hostToken)
	{
		var snapshot = admission.Snapshot;
		var sources = new ExecutionSources();
		var steps = snapshot.Plan.Steps.Select(s => new PackageBatchStepProgress(s.StepId, s.Intent, PackageBatchStepState.Unrun)).ToArray();
		runs.Update(admission.Run.Id, PackageBatchRunState.Running, steps);
		try
		{
			var outcome = await operations.RunAsync("batch", async _ =>
			{
				var token = hostToken;
				// All exits after a committed step return normally so the runner drains collected lifecycle hooks.
				try
				{
					var current = await RevalidateAsync(snapshot, token, sources);
					var restartPending = false;
					var reviews = (snapshot.Request.Reviews ?? []).ToDictionary(r => r.StepId, StringComparer.Ordinal);
					foreach (var (step, index) in snapshot.Plan.Steps.Select((step, index) => (step, index)))
					{
						if (!await Authorized(snapshot.Actor, token, snapshot.Request.Intents)) return Stop(index, PackageBatchStepState.Failed, "Permission changed; review the remaining changes.");
						token.ThrowIfCancellationRequested();
						steps[index] = steps[index] with { State = PackageBatchStepState.Running };
						Publish();
						var committed = false;
						try
						{
							switch (step.Intent.Action)
							{
								case PackageBatchAction.Install:
									if (step.Intent.Source is not { } source) return Stop(index, PackageBatchStepState.Failed, "The package source is missing.");
									if (!sources.Payloads.TryGetValue(source, out var fetched))
										return Stop(index, PackageBatchStepState.NeedsReview, "The reviewed package snapshot is unavailable; review again.");
									var candidate = current.Candidates.Single(c => Same(c.Manifest.Name, step.Intent.TargetId));
									if (candidate.Fingerprint != fetched.Fingerprint) return Stop(index, PackageBatchStepState.NeedsReview, "The source changed; review again.");
									if (fetched.Manifest.RequiredPlugins.Any(id => manager.Registration(id) is null))
										return Stop(index, PackageBatchStepState.AwaitingRestart, "A required plugin is not running. Restart separately, then request a fresh review.");
									var review = reviews.GetValueOrDefault(step.StepId) ?? new PackageBatchStepReview(step.StepId);
									var actual = await installer.PlanAsync(fetched.Manifest, review.ConfigureAnswers, token);
									if (actual.IsBlocked || step.Review is null || NewConflicts(step.Review.Changeset, actual)
										|| PackageConflictReview.Validate(actual, review.Decisions ?? []).Count > 0)
										return Stop(index, PackageBatchStepState.NeedsReview, "Current content needs a fresh review.");
									var apply = new PackageApplyRequest(new(fetched.Remote.Url, fetched.ApplyPath, fetched.Source.Commit, fetched.Remote.Branch),
										review.ConfigureAnswers ?? new(), review.Decisions ?? [], review.KeepRevisions,
										review.AllowPluginCode, review.AllowPastMaximum, fetched.Readme)
									{ ReadmePictures = fetched.ReadmePictures };
									if (await installer.ApplyAsync(fetched.Manifest, apply, token, fetched.Files) is not PackageApplyResult)
										return Stop(index, PackageBatchStepState.NeedsReview, "The installer refused the current content. Review again.");
									committed = true;
									if (fetched.Manifest.Kind == PackageKind.Plugin)
									{
										restartPending = true;
										if (await PluginProgressAsync(step.Intent.TargetId, token) is PluginStatusDto installedStatus)
											steps[index] = steps[index] with { Plugin = installedStatus };
										steps[index] = steps[index] with { Message = "Plugin files installed. Restart separately to load the reviewed version." };
									}
									await features.SetDeclinedAsync(step.Intent.TargetId, declined: false);
									if (PluginUploadStore.IsUploadRemote(source.Remote)) uploads.Discard(source.Path);
									if (fetched.Manifest.Kind is PackageKind.Plugin or PackageKind.Ui)
										await Audit(AuditActions.PluginInstall, step, snapshot.Actor, token);
									if (PackageServerCompatibility.Check(fetched.Manifest, engine.Current).Fit == PackageServerFit.AboveMaximum)
										await Audit(AuditActions.PackagePastMaximum, step, snapshot.Actor, token);
									break;
								case PackageBatchAction.Uninstall:
									var removesPlugin = await registry.GetInstalledPackageAsync(step.Intent.TargetId) is InstalledPackageRecord { Kind: PackageKind.Plugin };
									// A bridge removed with a package it joins goes with that package, not by a choice of its own.
									var bridgeGoesWithItsHalf = BundledPackages.All.Any(p => p.Bridge && Same(p.PackageId, step.Intent.TargetId))
										&& (await registry.GetPackageDependenciesAsync(step.Intent.TargetId)).Any(dependency => snapshot.Plan.Steps.Any(other =>
											other.Intent.Action == PackageBatchAction.Uninstall && Same(other.Intent.TargetId, dependency.DependsOnId)));
									if (removesPlugin)
									{
										var blocked = await plugins.GetBlockersAsync(step.Intent.TargetId, false, token);
										if (blocked.Plugins.Count > 0) return Stop(index, PackageBatchStepState.AwaitingRestart, "A dependent plugin is still configured on or running. Refresh after it stops.");
										if (blocked.Packages.Count > 0) return Stop(index, PackageBatchStepState.NeedsReview, "Installed content still requires this plugin; review again.");
									}
									if (await installer.UninstallAsync(step.Intent.TargetId, cancellationToken: token) is Error<string> refused)
										return Stop(index, PackageBatchStepState.NeedsReview, refused.Value);
									committed = true;
									if (removesPlugin)
									{
										if (await PluginProgressAsync(step.Intent.TargetId, token) is PluginStatusDto removedStatus)
											steps[index] = steps[index] with { Plugin = removedStatus };
										if (manager.Registration(step.Intent.TargetId) is not null)
										{
											restartPending = true;
											steps[index] = steps[index] with { Message = "Files removed; the plugin is still running until the server restarts." };
										}
									}
									if (!bridgeGoesWithItsHalf) await features.SetDeclinedAsync(step.Intent.TargetId, declined: true);
									break;
								case PackageBatchAction.PluginOn:
								case PackageBatchAction.PluginOff:
									if (await plugins.SetEnabledAsync(step.Intent.TargetId, step.Intent.Action == PackageBatchAction.PluginOn, token)
										is not PluginChangeResponse changed)
										return Stop(index, PackageBatchStepState.NeedsReview, "The plugin state change was refused. Refresh its actual state.");
									committed = true;
									steps[index] = steps[index] with { Plugin = changed.Plugin with { Reason = null } };
									if (changed.Plugin.Pending != PluginPendingChange.None)
									{
										restartPending = true;
										steps[index] = steps[index] with { Message = "Configured state saved; a separate restart is still required." };
									}
									await Audit(step.Intent.Action == PackageBatchAction.PluginOn ? AuditActions.PluginEnable : AuditActions.PluginDisable,
										step, snapshot.Actor, token);
									break;
							}
							steps[index] = steps[index] with { State = PackageBatchStepState.Completed, Message = steps[index].Message ?? "Completed." };
							Publish();
						}
						catch (OperationCanceledException)
						{
							if (committed) return CommittedFollowupFailed(index);
							return Stop(index, PackageBatchStepState.Unknown, "Execution stopped. Refresh actual state before retrying.");
						}
						catch (Exception)
						{
							logger.LogWarning("Package batch {RunId} step {StepId} failed.", admission.Run.Id, step.StepId);
							if (committed) return CommittedFollowupFailed(index);
							return Stop(index, PackageBatchStepState.Unknown, "The step failed. Refresh actual state and request a fresh review.");
						}
					}
					return new Finished(restartPending ? PackageBatchRunState.AwaitingRestart : PackageBatchRunState.Completed,
						restartPending ? "A restart is still required. Restart separately, then refresh actual state." : null);
				}
				catch (PackageOperationRefusedException refused) { return new Finished(HasCompleted() ? PackageBatchRunState.Partial : PackageBatchRunState.Failed, refused.Reason); }
				catch (OperationCanceledException) { return new Finished(HasCompleted() ? PackageBatchRunState.Partial : PackageBatchRunState.Cancelled, "Execution stopped; refresh actual state."); }
				catch (Exception) { return new Finished(HasCompleted() ? PackageBatchRunState.Partial : PackageBatchRunState.Failed, "The batch could not continue. Refresh actual state."); }
				finally { sources.Payloads.Clear(); } // Release binary snapshots before deferred lifecycle hooks run.
			}, CancellationToken.None, async _ =>
			{
				await RevalidateAsync(snapshot, hostToken, sources);
				return new BackupProvenance("pre-package", snapshot.Actor.AccountId, "batch",
					string.Join(", ", snapshot.Plan.Steps.Select(s => s.Intent.TargetId)));
			});
			// RunAsync returns after the lifecycle hooks. Only now may polling observe a terminal run.
			var finished = outcome switch
			{
				PackageOperationRan<Finished> ran => ran.Result,
				PackageOperationRefused refused => new Finished(PackageBatchRunState.Failed, refused.Reason)
			};
			// A bridge to +help or +config arrives with the package it joins.
			if (HasCompleted()) await bundled.InstallBridgesAsync(hostToken);
			runs.Update(admission.Run.Id, finished.State, steps, finished.Message);
		}
		catch (OperationCanceledException) { runs.Update(admission.Run.Id, HasCompleted() ? PackageBatchRunState.Partial : PackageBatchRunState.Cancelled, steps, "Execution stopped. Refresh actual state."); }
		catch (Exception) { runs.Update(admission.Run.Id, PackageBatchRunState.Unknown, steps, "The outcome is unknown. Refresh actual state."); }
		finally { sources.Payloads.Clear(); } // Also covers pre-backup refusal and runner exceptions before the body.

		bool HasCompleted() => steps.Any(s => s.State == PackageBatchStepState.Completed);
		void Publish() => runs.Update(admission.Run.Id, PackageBatchRunState.Running, steps);
		Finished CommittedFollowupFailed(int index)
		{
			steps[index] = steps[index] with
			{
				State = PackageBatchStepState.Completed,
				Message = "The change committed, but its follow-up bookkeeping did not finish. Refresh before retrying."
			};
			Publish();
			return new(PackageBatchRunState.Partial, steps[index].Message);
		}
		Finished Stop(int index, PackageBatchStepState state, string message)
		{
			steps[index] = steps[index] with
			{
				State = state,
				Message = message,
				ReviewUrl = ReviewUrl(steps[index].Intent)
			};
			if (state == PackageBatchStepState.AwaitingRestart)
				for (var i = index + 1; i < steps.Length; i++) steps[i] = steps[i] with { State = PackageBatchStepState.AwaitingRestart };
			Publish();
			return new(state == PackageBatchStepState.AwaitingRestart ? PackageBatchRunState.AwaitingRestart
				: HasCompleted() ? PackageBatchRunState.Partial : state == PackageBatchStepState.Unknown ? PackageBatchRunState.Unknown : PackageBatchRunState.Failed, message);
		}
	}

	/// <summary>The source a plan found for a needed package, what the packages that need it accept, and the sources it took the place of.</summary>
	private sealed record FoundDependency(PackageBatchSource Source, IReadOnlyList<VersionConstraint> Constraints, IReadOnlyList<PackageBatchSource> Replaced);

	private async Task<Prepared> PrepareAsync(PackageBatchPlanRequest request, CancellationToken token, ExecutionSources? sources = null)
	{
		var blockers = new List<PackageBatchBlocker>();
		void Block(string id, string code, string text) => blockers.Add(new(id, code, text));
		if (request.Intents.Count is 0 or > 32 || request.Reviews?.Count > 32
			|| JsonSerializer.SerializeToUtf8Bytes(request).Length > 4 * 1024 * 1024)
			return new(new([], [], [new("", "batch-limit", "Use between 1 and 32 changes and reviews within the review size limit.")], null, null), "", []);
		var installed = await registry.GetInstalledPackagesAsync();
		var dependencies = await registry.GetAllPackageDependenciesAsync();
		var pluginList = await plugins.ListAsync(token);
		var pluginMetadata = await plugins.ReadDependenciesAsync(token);
		var remotes = await registry.GetPackageRemotesAsync();
		var candidates = new List<PackageBatchCandidate>();
		var canonicalSources = new Dictionary<string, PackageBatchSource>(StringComparer.OrdinalIgnoreCase);
		var queued = new HashSet<string>(StringComparer.Ordinal);
		var listings = new Dictionary<string, Result<PackageRepoSnapshot>>(StringComparer.Ordinal);
		var found = new Dictionary<string, FoundDependency>(StringComparer.OrdinalIgnoreCase);
		var pending = new Queue<PackageBatchIntent>(request.Intents.Where(i => i.Action == PackageBatchAction.Install));
		long binaryBytes = 0;
		long payloadBytes = 0;
		while (pending.TryDequeue(out var intent))
		{
			// A package that needs an older release replaced this one before it was read.
			if (found.TryGetValue(intent.TargetId, out var latest) && latest.Replaced.Contains(intent.Source!)) continue;
			if (intent.Source is not { } source) { Block(intent.TargetId, "missing-source", "Choose a package source."); continue; }
			if (!queued.Add(JsonSerializer.Serialize(source))) continue;
			if (queued.Count > 32) { Block(intent.TargetId, "batch-limit", "Resolve at most 32 package sources per batch."); break; }
			ResolvedPackageManifest resolved;
			if (sources is { Frozen: true })
			{
				if (!sources.Payloads.TryGetValue(source, out var cached))
				{ Block(intent.TargetId, "source-unavailable", "The reviewed source snapshot is unavailable. Request a fresh review."); continue; }
				// A cached payload never grants trust after its configured source changed or disappeared.
				if (!BundledPackages.IsCatalogueRemote(cached.Remote.Name) && !PluginUploadStore.IsUploadRemote(cached.Remote.Name)
					&& !remotes.Contains(cached.Remote))
				{ Block(intent.TargetId, "source-changed", "The configured source changed. Request a fresh review."); continue; }
				resolved = cached;
			}
			else
			{
				if (await resolver.ResolveAsync(source, true, token) is not ResolvedPackageManifest fresh)
				{ Block(intent.TargetId, "source-unavailable", "The requested source could not be resolved. Refresh and choose an available source."); continue; }
				resolved = fresh;
			}
			if (!Same(intent.TargetId, resolved.Manifest.Name)) { Block(intent.TargetId, "source-mismatch", "The source names a different package."); continue; }
			binaryBytes += resolved.BinaryBytes;
			if (binaryBytes > MaxBatchPayloadBytes) { Block(intent.TargetId, "batch-binary-limit", "A batch may contain at most 64 MiB of binary package files."); break; }
			// Account for retained UTF-16 payload text without serializing another large manifest copy.
			// This bounds payload size, not object/copy overhead in the managed heap.
			payloadBytes += resolved.BinaryBytes + 2L * (resolved.Source.ManifestYaml.Length + (long)(resolved.Readme?.Length ?? 0)
				+ resolved.Manifest.WikiPages.Sum(page => (long)(page.Markdown?.Length ?? 0))
				+ PackageThemeFiles.LoadedBytes(resolved.Manifest) / 2
				+ resolved.ReadmePictures.Sum(picture => (long)picture.Content.Length) / 2
				+ resolved.Warnings.Sum(warning => (long)warning.Length));
			if (payloadBytes > MaxBatchPayloadBytes) { Block(intent.TargetId, "batch-payload-limit", "A batch may retain at most 64 MiB of source payloads, including loaded text and binaries."); break; }
			var canonical = new PackageBatchSource(resolved.Remote.Name, resolved.ApplyPath, source.Version);
			if (sources is { Frozen: false })
			{
				// Ordinary content already has its README/wiki bodies loaded and needs no source file provider.
				var retained = resolved.Manifest.Kind is PackageKind.Plugin or PackageKind.Ui ? resolved : resolved with { Files = null };
				sources.Payloads[source] = retained;
				sources.Payloads[canonical] = retained;
			}
			canonicalSources[intent.TargetId] = canonical;
			candidates.Add(new(canonical, resolved.Manifest, resolved.Source.Commit, resolved.Fingerprint, resolved.Warnings));
			foreach (var dependency in resolved.Manifest.Dependencies.Where(d =>
				!request.Intents.Any(i => i.Action == PackageBatchAction.Install && Same(i.TargetId, d.PackageId))))
			{
				if (installed.FirstOrDefault(p => Same(p.Id, dependency.PackageId)) is { } current
					&& PackageVersion.TryParse(current.Version, out var version)
					&& dependency.Constraint.IsSatisfiedBy(version, includePrereleases: true)) continue;
				PackageBatchSource? next = null;
				if (dependency.Source is { } hint)
				{
					if (hint.RemoteAmong(remotes) is { } remote)
					{
						next = await HintedSourceAsync(remote, hint.Path ?? "", dependency);
						if (next is null) continue;
					}
				}
				// A hint naming a repository this game has no remote for falls back to the bundled copy, as one with no hint does.
				if (next is null && BundledPackages.Contains(dependency.PackageId)) next = new(BundledPackages.RemoteName, dependency.PackageId);
				if (next is not null) pending.Enqueue(new(dependency.PackageId, PackageBatchAction.Install, next));
			}
		}

		// Where a dependency comes from: the newest release every package that needs it accepts, or the branch tip when no
		// release fits. Null when the remote cannot be read. A frozen plan has every source already.
		async Task<PackageBatchSource?> HintedSourceAsync(PackageRemoteRecord remote, string path, PackageDependencySpec dependency)
		{
			if (sources is { Frozen: true }) return new(remote.Name, path);
			if (!listings.TryGetValue(remote.Name, out var listing))
				listings[remote.Name] = listing = await resolver.ListAsync(remote, token);
			if (listing is not PackageRepoSnapshot snapshot)
			{
				Block(dependency.PackageId, "source-unavailable", $"The remote {remote.Name} could not be read.");
				return null;
			}
			var releases = snapshot.Packages.FirstOrDefault(p => p.Path.Trim('/') == path.Trim('/'))?.Versions ?? [];
			PackageBatchSource Newest(IReadOnlyCollection<VersionConstraint> accepted) => new(remote.Name, path, releases
				.FirstOrDefault(tag => PackageVersion.TryParse(tag.Version, out var version) && accepted.All(c => c.IsSatisfiedBy(version)))?.Version);

			if (!found.TryGetValue(dependency.PackageId, out var earlier))
			{
				var first = Newest([dependency.Constraint]);
				found[dependency.PackageId] = new(first, [dependency.Constraint], []);
				return first;
			}
			var shared = Newest([.. earlier.Constraints, dependency.Constraint]);
			if (shared.Version is null || shared.Remote != earlier.Source.Remote || shared.Path != earlier.Source.Path) return earlier.Source;
			var replaces = shared != earlier.Source;
			if (replaces) candidates.RemoveAll(c => Same(c.Manifest.Name, dependency.PackageId) && c.Source.Version == earlier.Source.Version);
			found[dependency.PackageId] = new(shared, [.. earlier.Constraints, dependency.Constraint],
				replaces ? [.. earlier.Replaced, earlier.Source] : earlier.Replaced);
			return shared;
		}

		var normalized = request.Intents.Select(i => i with
		{
			TargetId = i.TargetId.Trim(),
			Source = i.Action == PackageBatchAction.Install && canonicalSources.TryGetValue(i.TargetId, out var source) ? source : i.Source
		}).ToArray();
		var projection = new PackageBatchProjection(installed, dependencies, candidates, pluginList.Plugins,
			pluginMetadata.Dependencies, pluginMetadata.Fingerprint);
		var plan = PackageBatchPlanner.Plan(new(normalized, request.Reviews), projection);
		blockers.AddRange(plan.Blockers);
		var desired = installed.Where(p => !normalized.Any(i => i.Action is PackageBatchAction.Uninstall or PackageBatchAction.Install && Same(i.TargetId, p.Id))).ToList();
		foreach (var candidate in candidates.Where(c => normalized.Any(i => i.Action == PackageBatchAction.Install && Same(i.TargetId, c.Manifest.Name))))
			desired.Add(new(candidate.Manifest.Name, candidate.Manifest.Version.ToString(), "projection", null, candidate.Commit, null, DateTimeOffset.UnixEpoch, 0));
		var desiredPlugins = pluginList.Plugins.Where(PackageBatchPlanner.IsRunning).Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var candidate in candidates.Where(c => c.Manifest.Kind == PackageKind.Plugin && normalized.Any(i =>
			i.Action == PackageBatchAction.Install && Same(i.TargetId, c.Manifest.Name) && i.Source == c.Source)))
			desiredPlugins.Add(candidate.Manifest.Name);
		foreach (var intent in normalized.Where(i => i.Action == PackageBatchAction.PluginOn)) desiredPlugins.Add(intent.TargetId);
		foreach (var intent in normalized.Where(i => i.Action == PackageBatchAction.PluginOff)) desiredPlugins.Remove(intent.TargetId);
		var reviews = (request.Reviews ?? []).GroupBy(r => r.StepId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
		if (reviews.Count != request.Reviews?.Count && request.Reviews is not null) Block("", "duplicate-reviews", "Submit only one review per step.");
		var steps = new List<PackageBatchStep>();
		// What the game has when each step runs: the installed packages, as the steps before it leave them.
		var membersBefore = installed.Select(PackageSlotCheck.Of).ToList();
		var stylesBefore = new HashSet<(string Setting, string Value)>();
		var permissionsBefore = new HashSet<string>(StringComparer.Ordinal);
		foreach (var step in plan.Steps)
		{
			if (step.Intent.Action != PackageBatchAction.Install)
			{
				if (step.Intent.Action == PackageBatchAction.Uninstall && (!reviews.TryGetValue(step.StepId, out var consent) || !consent.ConfirmUninstall))
					Block(step.Intent.TargetId, "confirmation-required", "Confirm this uninstall and its existing removal effects.");
				if (step.Intent.Action == PackageBatchAction.Uninstall) membersBefore.RemoveAll(p => Same(p.Id, step.Intent.TargetId));
				steps.Add(step); continue;
			}
			var matching = candidates.Where(c => Same(c.Manifest.Name, step.Intent.TargetId) && c.Source == step.Intent.Source).ToArray();
			if (matching.Length != 1) { steps.Add(step); continue; }
			var candidate = matching[0];
			var identityPlan = await installer.PlanAsync(candidate.Manifest, cancellationToken: token);
			var stepId = Hash(step.StepId + JsonSerializer.Serialize(identityPlan));
			reviews.TryGetValue(stepId, out var review);
			var answers = review?.ConfigureAnswers ?? new Dictionary<string, string>();
			var changeset = answers.Count > 0 ? await installer.PlanAsync(candidate.Manifest, answers, token) : identityPlan;
			changeset = changeset with { DependencyIssues = PackagePlanService.CheckDependenciesAndConflicts(candidate.Manifest, desired, desiredPlugins) };
			changeset = WithSlotsInstalledBefore(changeset, candidate.Manifest, membersBefore);
			changeset = WithPermissionsInstalledBefore(changeset, permissionsBefore);
			changeset = WithStylesInstalledBefore(changeset, stylesBefore);
			membersBefore.RemoveAll(p => Same(p.Id, candidate.Manifest.Name));
			membersBefore.Add(PackageSlotCheck.Of(candidate.Manifest));
			permissionsBefore.UnionWith(candidate.Manifest.Declared.Permissions.Select(p => p.Name));
			stylesBefore.UnionWith(candidate.Manifest.PackagedStyleChoices.Select(c => (c.Setting, ThemeStyleChoice.ValueOf(candidate.Manifest.Name, c.Name))));
			var payload = PackageReviewPresenter.For(candidate.Manifest, candidate.Commit, changeset, answers, candidate.Warnings ?? []);
			steps.Add(step with { StepId = stepId, Review = payload });
			if (payload.Configure.Any(c => !c.Answered)) Block(step.Intent.TargetId, "configuration-required", "Answer every configure prompt before applying.");
			foreach (var reason in PackageBlockReasons.For(changeset)) Block(step.Intent.TargetId, "content-blocked", reason);
			if (PackageConflictReview.Validate(changeset, review?.Decisions ?? [], rejectUnused: true).Count > 0) Block(step.Intent.TargetId, "decisions-required", "Review and resolve the current conflicts.");
			if (candidate.Manifest.Kind is PackageKind.Plugin or PackageKind.Ui && (!installOptions.Allowed || review?.AllowPluginCode != true))
				Block(step.Intent.TargetId, "plugin-consent-required", "Managed package installation must be allowed and explicitly trusted for this apply.");
			if (candidate.Manifest.Binary is { } binary && !PluginContractVersion.Satisfies(binary.MinServerVersion))
				Block(step.Intent.TargetId, "plugin-contract-incompatible", $"Needs plugin contract {binary.MinServerVersion}. This server provides {PluginContractVersion.Current}.");
			if (changeset.Compatibility?.Fit == PackageServerFit.AboveMaximum && review?.AllowPastMaximum != true)
				Block(step.Intent.TargetId, "maximum-consent-required",
					$"Works with SharpMUSH up to {changeset.Compatibility.Maximum}. This server is {changeset.Compatibility.Server}. Open its review to install it anyway.");
		}
		plan = plan with { Steps = steps, Blockers = blockers.Distinct().ToArray() };
		return new(plan, JsonDigest.Of(new { Projection = projection.Digest(), Steps = steps, engine.Current, installOptions.Allowed }), candidates);
	}

	/// <summary>
	/// <paramref name="changeset"/> with its slots checked against <paramref name="members"/>, the packages as the batch's
	/// earlier steps leave them, so a package may fill a slot of one the batch installs before it.
	/// </summary>
	private static PackageChangeset WithSlotsInstalledBefore(PackageChangeset changeset, PackageManifest manifest,
		IReadOnlyList<PackageSlotCheck.Member> members)
		=> changeset.Slots is null ? changeset : changeset with
		{
			Slots = PackageSlotCheck.Plan(PackageSlotCheck.Of(manifest), members.FirstOrDefault(m => Same(m.Id, manifest.Name)),
				[.. members.Where(m => !Same(m.Id, manifest.Name))])
		};

	/// <summary>
	/// <paramref name="changeset"/> with each wiki page unblocked that waits only for <paramref name="permissions"/>: those
	/// declared by the packages the batch installs before it. The apply plans it again once they are in.
	/// </summary>
	private static PackageChangeset WithPermissionsInstalledBefore(PackageChangeset changeset, IReadOnlySet<string> permissions)
		=> changeset.Wiki is null ? changeset : changeset with
		{
			Wiki = [.. changeset.Wiki.Select(page => page is { OncePermitted: { } permitted, MissingPermissions: { } missing }
				&& missing.All(permissions.Contains) ? permitted : page)]
		};

	/// <summary>
	/// <paramref name="changeset"/> with each theme unblocked that waits only for style choices <paramref name="styles"/>
	/// holds: those of the style packs the batch installs before it. The apply plans it again once they are in.
	/// </summary>
	private static PackageChangeset WithStylesInstalledBefore(PackageChangeset changeset, IReadOnlySet<(string Setting, string Value)> styles)
		=> changeset.Themes is null ? changeset : changeset with
		{
			Themes = changeset.Themes.Select(theme => theme is { ActionOnceStyled: { } action, MissingStyles: { } missing }
				&& missing.All(style => styles.Contains((style.Key, style.Value)))
				? theme with
				{
					Action = action,
					Detail = null,
					Tokens = new Dictionary<string, string>((theme.Tokens ?? missing).Where(t => !missing.ContainsKey(t.Key)).Concat(missing)),
					ActionOnceStyled = null,
					MissingStyles = null
				}
				: theme).ToList()
		};

	private async Task<bool> Authorized(CapabilityActor actor, CancellationToken token, IReadOnlyList<PackageBatchIntent>? intents = null)
		=> await capabilities.AuthorizeAsync(actor, PortalPermission.PackagesAdmin, token)
			&& (intents?.Any(i => i.Action is PackageBatchAction.PluginOn or PackageBatchAction.PluginOff) != true
				|| await capabilities.AuthorizeAsync(actor, PortalPermission.ServerOperate, token));

	private async Task<Prepared> RevalidateAsync(PackageBatchReviewSnapshot snapshot, CancellationToken token, ExecutionSources sources)
	{
		token.ThrowIfCancellationRequested();
		if (!await Authorized(snapshot.Actor, token, snapshot.Request.Intents))
			throw new PackageOperationRefusedException("Your permission changed after the review; nothing was changed.");
		var current = await PrepareAsync(snapshot.Request, token, sources);
		if (current.Plan.Blockers.Count > 0)
			throw new PackageOperationRefusedException(
				$"The batch is blocked now: {string.Join(" ", current.Plan.Blockers.Select(b => b.Message))} Nothing was changed; review it again.");
		if (current.Fingerprint != snapshot.Fingerprint)
			throw new PackageOperationRefusedException(
				$"{ChangedSinceReview(snapshot.Plan, current.Plan)} Nothing was changed; review the batch again.");
		sources.Frozen = true;
		return current;
	}

	/// <summary>What differs between the reviewed plan and the plan now, in words, for a refused batch.</summary>
	private static string ChangedSinceReview(PackageBatchPlanResponse reviewed, PackageBatchPlanResponse now)
	{
		static string Describe(PackageBatchStep step)
			=> $"{step.Intent.Action} {step.Intent.TargetId}{(step.Intent.Source?.Version is { } version ? " " + version : "")}";
		var before = reviewed.Steps.Select(Describe).ToArray();
		var after = now.Steps.Select(Describe).ToArray();
		if (!before.SequenceEqual(after, StringComparer.Ordinal))
			return $"The steps changed after the review (now: {string.Join(", ", after)}).";
		var pairs = reviewed.Steps.Zip(now.Steps).ToArray();
		var sourceMoved = pairs
			.Where(pair => pair.First.Commit != pair.Second.Commit || pair.First.ResolvedVersion != pair.Second.ResolvedVersion)
			.Select(pair => pair.Second.Intent.TargetId)
			.ToArray();
		if (sourceMoved.Length > 0)
			return $"New commits reached the source of {string.Join(", ", sourceMoved)} after the review.";
		var installed = pairs
			.Where(pair => pair.First.InstalledVersion != pair.Second.InstalledVersion)
			.Select(pair => $"{pair.Second.Intent.TargetId} is now {pair.Second.InstalledVersion ?? "not installed"}")
			.ToArray();
		return installed.Length > 0
			? $"Installed packages changed after the review: {string.Join(", ", installed)}."
			: "The packages, the server version or the install settings changed after the review.";
	}

	private async Task<Found<PluginStatusDto>> PluginProgressAsync(string id, CancellationToken token)
		=> (await plugins.ListAsync(token)).Plugins.FirstOrDefault(p => Same(p.Id, id)) is { } plugin
			? plugin with { Reason = null } : new NotFound();
	private async ValueTask Audit(string action, PackageBatchStep step, CapabilityActor actor, CancellationToken token)
		=> await audit.RecordPortalAsync(actor.AccountId, action, new AuditTarget(action == AuditActions.PackagePastMaximum ? AuditTargetKinds.Package : AuditTargetKinds.Plugin, step.Intent.TargetId, step.Intent.TargetId),
			$"Reviewed batch {step.Intent.Action}", token);
	private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
	private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
	private static string? ReviewUrl(PackageBatchIntent intent) => intent.Source is { } source
		? $"/admin/packages/review?remote={Uri.EscapeDataString(source.Remote)}&path={Uri.EscapeDataString(source.Path)}"
			+ (source.Version is null ? "" : $"&version={Uri.EscapeDataString(source.Version)}") : null;
	private static bool NewConflicts(PackageChangeset reviewed, PackageChangeset actual)
	{
		var before = Conflicts(reviewed).ToHashSet(StringComparer.Ordinal);
		return Conflicts(actual).Any(value => !before.Contains(value));
		static IEnumerable<string> Conflicts(PackageChangeset set) => set.Attributes.Where(a => a.Action == PackageAttributeAction.Conflict).Select(a => JsonSerializer.Serialize(a))
			.Concat(set.Structure.Where(s => s.Action == PackageStructureAction.Conflict).Select(s => JsonSerializer.Serialize(s)))
			.Concat((set.Wiki ?? []).Where(w => w.Action == PackageWikiAction.Conflict).Select(w => JsonSerializer.Serialize(w)));
	}
}
