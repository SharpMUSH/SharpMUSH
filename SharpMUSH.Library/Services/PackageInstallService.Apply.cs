using System.Text.Json;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Applications;
using SharpMUSH.Library.Models.Portal.Widgets;
using SharpMUSH.Library.Services.Interfaces;


namespace SharpMUSH.Library.Services;

/// <summary>Apply: executes a reviewed changeset, including the application and managed-package kinds.</summary>
public partial class PackageInstallService
{
	public async Task<Result<PackageApplyResult>> ApplyAsync(
		PackageManifest manifest,
		PackageApplyRequest request,
		CancellationToken cancellationToken = default,
		IPackageFileSource? fileSource = null)
		=> await gate.RunAsync(() => ApplyExclusiveAsync(manifest, request, fileSource, cancellationToken), cancellationToken) switch
		{
			CommittedApply committed => await RunLifecycleAsync(committed, cancellationToken),
			Error<string> error => error
		};

	/// <summary>
	/// A committed apply, and the changeset whose lifecycle hooks are still to run: none for a managed
	/// package, which has no objects to run them on.
	/// </summary>
	private sealed record CommittedApply(PackageApplyResult Result, PackageChangeset? Changeset);

	/// <summary>
	/// Runs a committed apply's <c>AINSTALL</c> or <c>AUPDATE</c>, outside the gate: it is softcode, it is
	/// not part of the apply and is never undone, and the runner swallows and logs its failures, so a
	/// bad hook never fails an install.
	/// </summary>
	private async Task<Result<PackageApplyResult>> RunLifecycleAsync(CommittedApply committed, CancellationToken cancellationToken)
	{
		if (committed.Changeset is not null)
		{
			await lifecycle.RunLifecycleAsync(committed.Changeset, committed.Result.CreatedObjects, cancellationToken);
		}

		return committed.Result;
	}

	/// <summary>Everything an apply reads and writes, run inside the package-operation gate.</summary>
	private async Task<Result<CommittedApply>> ApplyExclusiveAsync(
		PackageManifest manifest,
		PackageApplyRequest request,
		IPackageFileSource? fileSource,
		CancellationToken cancellationToken)
	{
		if (PackageKindNames.ShipsOneBlock(manifest.Kind))
		{
			return new Error<string>($"{manifest.Name} is a {PackageKindNames.Text(manifest.Kind).Replace('_', ' ')} package; the {PackageKindNames.Text(manifest.Kind).Replace('_', ' ')} package installer applies it.");
		}

		var manifestIssues = PackageManifestService.ValidateWikiLandingPage(manifest);
		if (manifestIssues.Count > 0)
		{
			return InvalidWikiLanding(manifestIssues);
		}

		var compatibility = PackageServerCompatibility.Check(manifest, engine.Current);
		if (RefuseServerVersion(compatibility, request) is { } refused)
		{
			return refused;
		}

		// Managed packages (Phase 4) carry a compiled C# plugin DLL rather than
		// softcode: there is no plan/changeset to compute. Verify + trust-gate +
		// deposit the binaries, then record the install (with the deployed file
		// list) and return. The plugin loads on the next boot.
		// The package's stylesheets are read once, here, so what is stored is what was checked.
		switch (await PackageStyleFiles.LoadAsync(manifest, fileSource, cancellationToken))
		{
			case PackageStyleLoad loaded:
				manifest = loaded.Manifest;
				break;
			case Error<string> error:
				return error;
		}

		if (manifest.Kind is PackageKind.Plugin or PackageKind.Ui)
		{
			return await ApplyManagedAsync(manifest, request, fileSource, cancellationToken) switch
			{
				PackageApplyResult applied => new CommittedApply(applied, null),
				Error<string> error => error
			};
		}

		if (manifest.Objects.Any(o => o.Type == PackageObjectType.Player))
		{
			return new Error<string>("Packages containing player objects are not yet supported by the apply engine.");
		}

		// A content pack's file: pages are read once, here, so the plan and the apply see the same text.
		switch (await PackageWikiBodies.LoadAsync(manifest, fileSource, cancellationToken))
		{
			case PackageWikiLoad loaded:
				manifest = loaded.Manifest;
				break;
			case Error<string> error:
				return error;
		}

		// So are the pictures of its map effects.
		switch (await PackageThemeFiles.LoadAsync(manifest, fileSource, cancellationToken))
		{
			case PackageManifest loaded:
				manifest = loaded;
				break;
			case Error<string> error:
				return error;
		}

		// Planning, its guard reads and the writes share one retained world.
		await using var writes = await BeginWritesAsync(cancellationToken);
		var inputs = await GatherInputsAsync(manifest, request.ConfigureAnswers, cancellationToken);
		var landingIssues = await CheckPreviousWikiLandingAsync(manifest, inputs.Installed, cancellationToken);
		if (landingIssues.Count > 0)
		{
			return InvalidWikiLanding(landingIssues);
		}

		var changeset = planner.ComputeChangeset(inputs);
		changeset = changeset with { Notes = [.. changeset.Notes, .. WikiLandingNotes(manifest, inputs.Installed)] };
		changeset = changeset with { Notes = [.. changeset.Notes, .. SchemaNotes(changeset)] };

		if (changeset.IsBlocked)
		{
			return Blocked(changeset.DependencyIssues);
		}

		var declared = await PlanDeclarationsAsync(manifest, inputs.Installed, cancellationToken);

		if (await CheckWikiKindAsync(manifest, declared, cancellationToken) is { Count: > 0 } wikiKindIssues)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", wikiKindIssues.Select(issue => issue.Message))}");
		}

		if (declared.Where(d => d.Action == PackageDeclarationAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(d => $"{d.Kind.Noun()} {d.Name}: {d.Detail}"))}");
		}

		if ((await PlanSettingsAsync(inputs, changeset)).Where(s => s.Action == PackageSettingAction.Blocked).ToArray()
			is { Length: > 0 } blockedSettings)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blockedSettings.Select(s => $"setting {s.Option}: {s.Detail}"))}");
		}

		// Members resolved as the reviewed plan resolved them, so the preflight compares the same entries it showed.
		var planPages = ResolveWikiRefs(manifest, reference => PlanResolve(manifest, inputs, changeset, reference)).WikiPages;
		var wikiPlan = await wiki.PlanAsync(manifest.Name, manifest.Version.ToString(), planPages,
			DeclaredPermissions(manifest), cancellationToken);
		if (wikiPlan.Where(w => w.Action == PackageWikiAction.Blocked).ToArray() is { Length: > 0 } blockedPages)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blockedPages.Select(w => $"wiki page {w.TargetRef}/{w.Page}: {w.Detail}"))}");
		}

		var decisionErrors = PackageConflictReview.Validate(changeset with { Wiki = wikiPlan }, request.ConflictDecisions);
		if (decisionErrors.Count > 0) return new Error<string>($"Unresolved conflicts: {string.Join("; ", decisionErrors)}");
		var decisions = request.ConflictDecisions.ToDictionary(
			d => DecisionKey(d.TargetRef, d.Attribute), d => d, StringComparer.Ordinal);

		var pmWizard = writes.PackageManager;
		var run = new ApplyRun(manifest, request, inputs, changeset, decisions, pmWizard, writes);

		foreach (var change in changeset.Objects.Where(c => c.Action
			is PackageObjectAction.NoChange or PackageObjectAction.UpdateMetadata or PackageObjectAction.Rename))
		{
			run.ObjidByRef[change.Ref] = change.Objid!;
		}

		// Attach objects (decision 20.3): the target must already exist; we
		// never create it, so an unresolved target is a hard apply error.
		foreach (var change in changeset.Objects.Where(c => c.Action == PackageObjectAction.Attach))
		{
			var objid = change.Objid;
			var target = objid is null ? null : await GetKnownAsync(objid, cancellationToken);
			if (objid is null || target is null)
			{
				return new Error<string>(
					$"Attach target for {{{{{change.Ref}}}}} ({change.Name}) does not resolve to an existing object; "
					+ "configure it or check the http_handler setting before applying.");
			}

			// A player's limit is also the limit of every object it owns that has none of its own, so a
			// package may raise the limit of an object it attaches to, never of a player.
			if (target.IsPlayer
				&& manifest.Objects.FirstOrDefault(o => o.Ref == change.Ref)?.Attributes.ContainsKey(LiveWire.AttributeName) == true)
			{
				return new Error<string>(
					$"{{{{{change.Ref}}}}} ({change.Name}) is a player; a package cannot give a player a function_invocation_limit.");
			}

			run.ObjidByRef[change.Ref] = objid;
		}

		// Application packages (kind: application) register a portal app instead of creating
		// objects; its string fields resolve through the same ref map, so {{?configure}} settings
		// land here too. Built before the first write: an answer can still name no role or zone.
		RegisteredApplication? application = null;
		if (manifest is { Kind: PackageKind.Application, Application: not null })
		{
			switch (BuildRegisteredApplication(manifest.Application, manifest.Name, run.Resolve))
			{
				case RegisteredApplication built:
					application = built;
					break;
				case Error<string> error:
					return error;
			}
		}

		if (await FindForeseeableFailureAsync(manifest, changeset, decisions, run.Resolve, cancellationToken) is string foreseen)
		{
			return new Error<string>(foreseen);
		}

		if ((await PlanCommandsAsync(manifest, inputs.Installed)).Where(c => c.Action == PackageCommandAction.Blocked).ToArray()
			is { Length: > 0 } blockedCommands)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blockedCommands.Select(c => $"command {c.Name}: {c.Detail}"))}");
		}

		if (await RefuseSlotsAsync(manifest, inputs.Installed) is { } refusedSlots)
		{
			return refusedSlots;
		}

		if (await RefuseSlotDestinationsAsync(manifest.Name, manifest.DeclaredSlots, run.ObjidByRef) is { } sharedStore)
		{
			return sharedStore;
		}

		if (await RefuseDependencyLoopAsync(manifest.Name, DependencyRecords(manifest)) is { } dependencyLoop)
		{
			return dependencyLoop;
		}

		return await ApplyChangesetAsync(run, application, cancellationToken) switch
		{
			PackageApplyResult applied => await AfterCommitAsync(run, applied),
			Error<string> error => await writes.RevertAsync(error)
		};
	}

	/// <summary>
	/// What follows a committed apply inside the gate: deleting the wiki pages it let go of untouched and pruning
	/// old revisions, which are not part of the apply and are not undone. Its lifecycle hooks run once the gate is released.
	/// </summary>
	private async Task<CommittedApply> AfterCommitAsync(ApplyRun run, PackageApplyResult applied)
	{
		await wiki.DeleteReleasedAsync(run.Writes, run.WikiDeletions, WikiEditor(run.PackageManager), run.Notes);
		await registry.PrunePackageRevisionsAsync(run.Manifest.Name, Math.Max(1, run.Request.KeepRevisions));
		await SyncCommandsAsync(run.Inputs.Installed?.Commands, run.Commands, run.Notes);
		return new CommittedApply(applied, run.Changeset);
	}

	/// <summary>
	/// One softcode or application apply in progress: what it was asked to do, the objids its refs
	/// resolve to so far, and what it has created, written through <see cref="Writes"/>.
	/// </summary>
	private sealed record ApplyRun(
		PackageManifest Manifest,
		PackageApplyRequest Request,
		PackagePlanInputs Inputs,
		PackageChangeset Changeset,
		Dictionary<string, PackageConflictDecision> Decisions,
		SharpPlayer PackageManager,
		PackageWriteTransaction Writes)
	{
		public Dictionary<string, PackageObjectSpec> ManifestByRef { get; } =
			Manifest.Objects.ToDictionary(o => o.Ref, StringComparer.Ordinal);

		public Dictionary<string, string> ObjidByRef { get; } = new(StringComparer.Ordinal);

		public Dictionary<string, string> Created { get; } = new(StringComparer.Ordinal);

		/// <summary>The declared items the package owns after this apply (<see cref="InstalledPackageRecord.Owned"/>).</summary>
		public PackageDeclarations? Owned { get; set; }

		/// <summary>The options the package owns after this apply (<see cref="InstalledPackageRecord.Settings"/>).</summary>
		public IReadOnlyList<PackageSettingRecord>? Settings { get; set; }

		/// <summary>The accepted owned/live entrance resolved after the actual wiki apply.</summary>
		public PackageWikiLandingPageBinding? WikiLandingPage { get; set; }

		/// <summary>The commands the package adds after this apply (<see cref="InstalledPackageRecord.Commands"/>).</summary>
		public IReadOnlyList<PackageCommandRecord>? Commands { get; set; }

		public List<string> Notes { get; } = [.. Changeset.Notes];

		/// <summary>The wiki pages this apply let go of untouched, deleted once it commits.</summary>
		public List<PackageWikiDeletion> WikiDeletions { get; } = [];

		/// <summary>Live values of attributes this apply overwrote, for the revision's pre-apply record.</summary>
		public List<PackageRevisionSnapshotAttribute> PreApply { get; } = [];

		/// <summary>Each managed attribute's value after this apply, for the revision snapshot.</summary>
		public Dictionary<(string Objid, string Attribute), string> FinalValues { get; } = [];

		public string? Resolve(PackageRef reference) => reference switch
		{
			{ Kind: PackageRefKind.Internal, Package: not null } =>
				Inputs.CrossPackageObjids.GetValueOrDefault($"{reference.Package}/{reference.Name}"),
			{ Kind: PackageRefKind.Internal } => ObjidByRef.GetValueOrDefault(reference.Name),
			{ Kind: PackageRefKind.WellKnown } => Inputs.WellKnownObjids.GetValueOrDefault(reference.Name),
			{ Kind: PackageRefKind.Configure } => ResolveConfigure(Manifest, Request.ConfigureAnswers, reference.Name),
			_ => null
		};
	}

	/// <summary>The passes of an apply, in order. The last write, the revision record, commits it.</summary>
	private async Task<Result<PackageApplyResult>> ApplyChangesetAsync(
		ApplyRun run, RegisteredApplication? application, CancellationToken cancellationToken)
	{
		if (await CreateObjectsAsync(run, cancellationToken) is string createError)
		{
			return new Error<string>(createError);
		}

		if (await WireObjectsAsync(run, cancellationToken) is string wiringError)
		{
			return new Error<string>(wiringError);
		}

		if (await ApplyAttributesAsync(run, cancellationToken) is string attributeError)
		{
			return new Error<string>(attributeError);
		}

		if (await ApplyStructureAsync(run, cancellationToken) is string structureError)
		{
			return new Error<string>(structureError);
		}

		if (await ApplyDeclarationsAsync(run, cancellationToken) is Error<string> declarationError)
		{
			return declarationError;
		}

		if (await ApplySettingsAsync(run) is Error<string> settingError)
		{
			return settingError;
		}

		if (await ApplyWikiAsync(run, cancellationToken) is Error<string> wikiError)
		{
			return wikiError;
		}

		switch (await ResolveWikiLandingAsync(run.Manifest, run.Inputs.Installed, cancellationToken))
		{
			case PackageWikiLandingSelection selection:
				run.WikiLandingPage = selection switch
				{
					PackageWikiLandingBound bound => bound.Binding,
					PackageWikiLandingAbsent => null
				};
				break;
			case Error<string> error:
				return error;
		}

		await RetireRemovedObjectsAsync(run, cancellationToken);
		return await RecordApplyAsync(run, application, cancellationToken);
	}

	/// <summary>Pass 1: creates objects, so every internal ref has an objid.</summary>
	private async Task<string?> CreateObjectsAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		foreach (var change in run.Changeset.Objects.Where(c => c.Action
			is PackageObjectAction.Create or PackageObjectAction.RecreateMissing))
		{
			switch (await CreateObjectAsync(
				run.Writes, run.ManifestByRef[change.Ref], run.PackageManager, run.Resolve, run.Notes, cancellationToken))
			{
				case string objid:
					run.ObjidByRef[change.Ref] = objid;
					run.Created[change.Ref] = objid;
					break;
				case Error<string> error:
					return error.Value;
			}
		}

		return null;
	}

	/// <summary>Pass 2: exit links, parents and renames; flags, powers and locks come in pass 4.</summary>
	private async Task<string?> WireObjectsAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		foreach (var spec in run.Manifest.Objects)
		{
			if (await ApplyObjectWiringAsync(run.Writes, spec, run.ObjidByRef[spec.Ref], run.Created.ContainsKey(spec.Ref),
				run.Changeset, run.Resolve, cancellationToken) is string error)
			{
				return error;
			}
		}

		return null;
	}

	/// <summary>Pass 3: attributes, per the changeset's decision for each.</summary>
	private async Task<string?> ApplyAttributesAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		foreach (var change in run.Changeset.Attributes)
		{
			var objid = change.Objid ?? run.ObjidByRef.GetValueOrDefault(change.TargetRef);
			if (objid is null)
			{
				return $"Internal error: no objid for attribute target '{change.TargetRef}'.";
			}

			string? newValue;
			if (run.ManifestByRef.TryGetValue(change.TargetRef, out var spec)
				&& spec.Attributes.GetValueOrDefault(change.Attribute) is { } attrSpec)
			{
				// Code: tokens become [v(PM`REFS`...)] recalls — never dbrefs (20.21).
				newValue = PackageRefIndirection.TransformCode(attrSpec.Value, spec.IsAttach ? run.Manifest.Name : null);
			}
			else if (change.NewValue is not null && PackageRefIndirection.IsRefAttribute(change.Attribute))
			{
				// Engine-managed ref attr: the value IS the resolution. FindForeseeableFailureAsync
				// has already refused a token nothing resolves.
				newValue = PackageRefSubstitution.Substitute(change.NewValue, run.Resolve, out var unresolved);
				if (unresolved.Count > 0)
				{
					return UnresolvedRef(change.TargetRef, change.Attribute, unresolved[0]);
				}
			}
			else
			{
				newValue = change.NewValue;
			}

			if (await ApplyAttributeChangeAsync(run.Writes, run.Manifest, change, objid, newValue, run.Decisions,
				run.PackageManager, run.PreApply, run.FinalValues, run.Notes, cancellationToken) is string error)
			{
				return error;
			}
		}

		return null;
	}

	/// <summary>
	/// Pass 4: object structure (flags, powers, locks, attribute flags) per the three-way merge —
	/// add, remove, keep-local or conflict, never additive.
	/// </summary>
	private async Task<string?> ApplyStructureAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		foreach (var change in run.Changeset.Structure)
		{
			var objid = change.Objid ?? run.ObjidByRef.GetValueOrDefault(change.TargetRef);
			if (objid is null)
			{
				return $"Internal error: no objid for structure target '{change.TargetRef}'.";
			}

			// Lock values resolve at apply time (refs to objects created this apply
			// only get dbrefs now), exactly like attribute code — never trust the
			// plan-time NewValue for a lock write.
			var effective = change;
			if (change.Kind == PackageStructureKind.Lock
				&& change.Action is PackageStructureAction.Add or PackageStructureAction.Conflict
				&& run.ManifestByRef.TryGetValue(change.TargetRef, out var lockSpec)
				&& LockNames.Fold(lockSpec.Locks).TryGetValue(change.Element, out var rawLock))
			{
				var resolvedLock = PackageRefSubstitution.Substitute(rawLock, run.Resolve, out var unresolved);
				if (unresolved.Count > 0)
				{
					return UnresolvedRef(change.TargetRef, $"lock:{change.Element}", unresolved[0]);
				}

				effective = change with { NewValue = resolvedLock };
			}

			if (await ApplyStructureChangeAsync(run.Writes, effective, objid, run.Decisions, run.Notes, cancellationToken) is string error)
			{
				return error;
			}
		}

		return null;
	}

	/// <summary>
	/// Pass 4b: the roles, permissions and categories the package declares. Skipped when the package
	/// declares none and owns none.
	/// </summary>
	private async Task<Error<string>?> ApplyDeclarationsAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		var owned = run.Inputs.Installed?.Owned;
		if (run.Manifest.Declared.IsEmpty && owned is null)
		{
			return null;
		}

		var applied = await declarations.ApplyAsync(run.Writes, run.Manifest.Name, run.Manifest.Declared, owned, run.Notes, cancellationToken);
		if (applied is Error<string> error)
		{
			return error;
		}

		if (applied is PackageDeclarations now && !now.IsEmpty)
		{
			run.Owned = now;
		}

		return null;
	}

	/// <summary>
	/// Pass 4c: the configuration options the package sets, once its objects exist so a ref resolves. Skipped when
	/// the package sets none and owns none.
	/// </summary>
	private async Task<Error<string>?> ApplySettingsAsync(ApplyRun run)
	{
		var owned = run.Inputs.Installed?.Settings;
		if (run.Manifest.Settings is not { Count: > 0 } && owned is null)
		{
			return null;
		}

		switch (await settings.ApplyAsync(run.Writes, run.Manifest.Name, run.Manifest.Settings ?? [], owned, run.Resolve, run.Notes))
		{
			case Error<string> error:
				return error;
			case IReadOnlyList<PackageSettingRecord> now:
				run.Settings = now.Count > 0 ? now : null;
				return null;
		}

		return null;
	}

	/// <summary>
	/// Pass 4d: the wiki pages the package ships (format 1.4), once its permissions exist so a page can require one.
	/// The pages it lets go of untouched are deleted after the commit, which cannot be undone.
	/// </summary>
	private async Task<Error<string>?> ApplyWikiAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		var pages = ResolveWikiRefs(run.Manifest, run.Resolve).WikiPages;
		if (await CheckResolvedWikiRefsAsync(pages, cancellationToken) is { } badMember)
		{
			return badMember;
		}

		switch (await wiki.ApplyAsync(run.Writes, run.Manifest.Name, run.Manifest.Version.ToString(), pages,
			DeclaredPermissions(run.Manifest), run.Manifest.Locale,
			change => run.Decisions.GetValueOrDefault(DecisionKey(change.TargetRef, change.Page)),
			WikiEditor(run.PackageManager), run.Notes, cancellationToken))
		{
			case Error<string> error:
				return error;
			case IReadOnlyList<PackageWikiDeletion> deletions:
				run.WikiDeletions.AddRange(deletions);
				break;
		}

		return null;
	}

	/// <summary>Who the package's wiki pages are written as: the Package Manager wizard.</summary>
	private static string WikiEditor(SharpPlayer packageManager) => packageManager.Object.DBRef.ToString();

	/// <summary>Pass 5: objects removed from the package are halted and marked GOING; see <see cref="ReleaseObjectAsync"/>.</summary>
	private async Task RetireRemovedObjectsAsync(ApplyRun run, CancellationToken cancellationToken)
	{
		foreach (var change in run.Changeset.Objects.Where(c => c.Action == PackageObjectAction.Delete))
		{
			await ReleaseObjectAsync(run.Writes, change.Objid!, run.Notes, cancellationToken);
			await run.Writes.RemovePackageObjectAsync(run.Manifest.Name, change.Ref);
			await run.Writes.RemoveManagedStructureAsync(run.Manifest.Name, change.Objid!);
		}
	}

	/// <summary>
	/// Pass 6: the registry — objects, structure baselines, the package row, dependencies and the
	/// application registration — and then the revision record, which commits the apply.
	/// </summary>
	private async Task<PackageApplyResult> RecordApplyAsync(ApplyRun run, RegisteredApplication? application,
		CancellationToken cancellationToken)
	{
		var manifest = run.Manifest;
		var writes = run.Writes;

		foreach (var change in run.Changeset.Objects.Where(c => c.Action == PackageObjectAction.Rename))
		{
			await writes.RemovePackageObjectAsync(manifest.Name, change.RenamedFromRef!);
		}

		// Attach objects are NOT recorded here — the package does not own them.
		// Their managed attributes live in sys_managed_attributes, which is what
		// uninstall clears (without destroying the object). Decision 20.3.
		foreach (var spec in manifest.Objects.Where(o => !o.IsAttach))
		{
			await writes.UpsertPackageObjectAsync(new PackageObjectRecord(
				manifest.Name, spec.Ref, run.ObjidByRef[spec.Ref], spec.Type.ToString().ToLowerInvariant()));
		}

		// Persist the object-structure baseline (= the resolved manifest structure)
		// for every managed object — including attach objects, which own attribute
		// flags — and capture it for the rollback snapshot. An attach object with no managed
		// structure carries no row (its baseline is cleared if one lingered).
		var structureSnapshot = new List<PackageRevisionSnapshotStructure>();
		foreach (var spec in manifest.Objects)
		{
			var structObjid = run.ObjidByRef[spec.Ref];
			if (BuildResolvedStructure(spec, run.Resolve, run.Inputs.StaffLevelSet) is not { } declared)
			{
				await writes.RemoveManagedStructureAsync(manifest.Name, structObjid);
				continue;
			}

			var resolved = await WithRolesTheGameHasAsync(declared, cancellationToken);

			await writes.UpsertManagedStructureAsync(new ManagedStructureRecord(
				manifest.Name, structObjid, JsonSerializer.Serialize(resolved, SnapshotJson), manifest.Version.ToString()));
			structureSnapshot.Add(new PackageRevisionSnapshotStructure(
				structObjid, resolved.Flags, resolved.Powers, resolved.Locks, resolved.AttributeFlags)
			{
				Roles = resolved.Roles,
				Privilege = resolved.Privilege,
				Name = resolved.Name
			});
		}

		// The package record must exist BEFORE its dependency edges: graph
		// DEPENDS_ON relationship, so a fresh install would otherwise lose
		// its edges silently.
		var revision = (run.Inputs.Installed?.CurrentRevision ?? 0) + 1;
		var source = run.Request.Source;
		var pastMaximum = PastMaximum(manifest, run.Notes);
		run.Commands = ResolveCommands(manifest, run.ObjidByRef);
		await writes.UpsertInstalledPackageAsync(new InstalledPackageRecord(
			manifest.Name, manifest.Version.ToString(), source.Repo, source.Path,
			source.Commit, source.Branch, DateTimeOffset.UtcNow, revision, Owned: run.Owned, Settings: run.Settings,
			Kind: manifest.Kind, PastMaximum: pastMaximum, Plugins: manifest.Plugins)
		{
			WikiCollectionName = manifest.WikiCollectionName,
			WikiCollection = manifest.WikiCollection,
			WikiLandingPage = run.WikiLandingPage,
			Preferences = manifest.Preferences,
			Commands = run.Commands,
			Slots = NullIfEmpty(manifest.DeclaredSlots),
			Contributions = NullIfEmpty(manifest.Contributions),
			Styles = manifest.StyleSheet,
			GlobalStyles = manifest.GlobalStyleSheet,
			MapEffects = PackageMapEffectsJson.ToJson(manifest.PackagedMapEffects),
			Credits = PackageCredits.Of(manifest)
		});

		var dependencies = DependencyRecords(manifest);
		await writes.SetPackageDependenciesAsync(manifest.Name, dependencies);

		if (application is not null)
		{
			await writes.UpsertApplicationAsync(application);
			run.Notes.Add($"Registered application '{application.Slug}' ({application.Kind}) at /apps/{application.Slug}.");
		}

		var snapshot = new PackageRevisionSnapshot(
			manifest.Version.ToString(),
			manifest.Objects
				.Select(o => new PackageRevisionSnapshotObject(o.Ref, run.ObjidByRef[o.Ref], o.Type.ToString().ToLowerInvariant(),
					o.IsAttach ? PackageObjectRelation.Attached : PackageObjectRelation.Owned))
				.ToList(),
			run.FinalValues.Select(kv => new PackageRevisionSnapshotAttribute(kv.Key.Objid, kv.Key.Attribute, kv.Value)).ToList(),
			structureSnapshot,
			pastMaximum,
			run.Request.Readme,
			manifest.Plugins)
		{
			WikiCollectionName = manifest.WikiCollectionName,
			WikiCollection = manifest.WikiCollection,
			WikiLandingPage = run.WikiLandingPage,
			ReadmePictures = NullIfEmpty(run.Request.ReadmePictures ?? []),
			Preferences = manifest.Preferences,
			Commands = run.Commands ?? [],
			Slots = NullIfEmpty(manifest.DeclaredSlots),
			Contributions = NullIfEmpty(manifest.Contributions),
			Styles = manifest.StyleSheet,
			GlobalStyles = manifest.GlobalStyleSheet,
			MapEffects = NullIfEmpty(manifest.PackagedMapEffects),
			Dependencies = dependencies
		};

		// Where the installed revision kept its slot lists, then the lists themselves, before the revision record: that
		// write cannot be undone, so it stays the last one before the commit.
		var retiredStores = await SlotStoresAsync(run.Inputs.Installed);
		await WriteSlotListsAsync(writes, run.Notes, cancellationToken, retiredStores,
			pending: (manifest.Name, run.ObjidByRef, run.FinalValues.Keys),
			before: await ContributionEndpointsAsync(run.Inputs.Installed));
		await registry.AddPackageRevisionAsync(new PackageRevisionRecord(
			manifest.Name, revision,
			run.Inputs.Installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			manifest.Version.ToString(), source.Commit,
			JsonSerializer.Serialize(snapshot, SnapshotJson),
			JsonSerializer.Serialize(run.Request.ConfigureAnswers, SnapshotJson),
			JsonSerializer.Serialize(run.PreApply, SnapshotJson),
			DateTimeOffset.UtcNow));
		writes.Commit();

		return new PackageApplyResult(revision, run.Created, run.Notes);
	}

	/// <summary>
	/// Applies a <see cref="PackageKind.Plugin"/> package (Phase 4): delegates to
	/// <see cref="IPluginPackageInstaller"/> to verify + trust-gate + deposit the
	/// carried plugin DLL(s), then records the install with the deployed file list
	/// and a revision. No game objects, attributes, or plan are involved. The
	/// plugin loads on the next server boot.
	/// </summary>
	private async Task<Result<PackageApplyResult>> ApplyManagedAsync(
		PackageManifest manifest,
		PackageApplyRequest request,
		IPackageFileSource? fileSource,
		CancellationToken cancellationToken)
	{
		if (fileSource is null)
		{
			return new Error<string>(
				$"Plugin package '{manifest.Name}' cannot be installed without a binary source to read its DLL(s) from.");
		}

		if (await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord installed && installed.Kind != manifest.Kind)
			return new Error<string>("A package upgrade cannot change kind. Uninstall the old package first.");

		// The same dependency/conflict gate a softcode plan enforces, and it must run here: once
		// DeployAsync has written plugins/<id>/, the loader runs that code on the next boot.
		var issues = PackagePlanService.CheckDependenciesAndConflicts(manifest, await registry.GetInstalledPackagesAsync(),
			RunningPlugins(manifest));
		if (issues.Count > 0)
		{
			return Blocked(issues);
		}

		if (await RefuseSlotsAsync(manifest,
			await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord current ? current : null) is { } refusedSlots)
		{
			return refusedSlots;
		}

		// Before DeployAsync, for the same reason: a plugin's contributions imply edges like a softcode package's do.
		if (await RefuseDependencyLoopAsync(manifest.Name, DependencyRecords(manifest)) is { } dependencyLoop)
		{
			return dependencyLoop;
		}

		return await managedInstaller.DeployAsync(manifest, request, fileSource, cancellationToken) switch
		{
			IReadOnlyList<string> deployed => await RecordManagedDeploymentAsync(manifest, request, deployed),
			Error<string> error => error,
		};
	}

	/// <summary>
	/// The engine-version gate every apply passes: a server below <c>requires_server</c> is refused, and one newer
	/// than <c>maximum_server</c> only with the administrator's confirmation. <c>verified_server</c> only warns.
	/// </summary>
	private static Error<string>? RefuseServerVersion(PackageServerCompatibility compatibility, PackageApplyRequest request)
		=> compatibility.Fit switch
		{
			PackageServerFit.BelowMinimum => new Error<string>(
				$"Plan is blocked: requires SharpMUSH {compatibility.Minimum}; this server is {compatibility.Server}."),
			PackageServerFit.AboveMaximum when !request.AllowPastMaximum => new Error<string>(
				$"This package runs on SharpMUSH up to {compatibility.Maximum}; this server is {compatibility.Server}. "
				+ "Confirm that you want to apply it anyway."),
			_ => null
		};

	/// <summary>The confirmation to record when this apply goes past the package's <c>maximum_server</c>, with a note saying so.</summary>
	private PackageMaximumOverride? PastMaximum(PackageManifest manifest, List<string> notes)
	{
		if (manifest.MaximumServer is not { } maximum || !maximum.IsExceededBy(engine.Current))
		{
			return null;
		}

		notes.Add($"Applied past maximum_server {maximum}: this server is {engine.Current}. The choice is recorded on the package.");
		return new PackageMaximumOverride(engine.Current.ToString(), maximum.ToString(), DateTimeOffset.UtcNow);
	}

	private static Error<string> Blocked(IEnumerable<PackageDependencyIssue> issues) =>
		new($"Plan is blocked: {string.Join("; ", issues.Select(Describe))}");

	private static string Describe(PackageDependencyIssue issue) => issue switch
	{
		{ IsPlugin: true } => $"needs the {issue.PackageId} plugin, which is not running",
		{ IsConflict: true } => $"conflicts with installed {issue.PackageId} {issue.InstalledVersion}",
		_ => $"requires {issue.PackageId} {issue.Constraint}{(issue.InstalledVersion is null ? " (not installed)" : $" (installed: {issue.InstalledVersion})")}"
	};

	/// <summary>
	/// Records a managed package whose binaries <see cref="IPluginPackageInstaller"/> has deposited: the
	/// install row with the deployed file list, its dependencies, and a revision.
	/// </summary>
	private async Task<PackageApplyResult> RecordManagedDeploymentAsync(
		PackageManifest manifest,
		PackageApplyRequest request,
		IReadOnlyList<string> deployed)
	{
		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var revision = (installed?.CurrentRevision ?? 0) + 1;
		var notes = new List<string>
		{
			manifest.Kind == PackageKind.Ui
				? $"Installed UI definition {manifest.Name} with {deployed.Count} verified files; create applications referring to this definition."
				: $"Installed {deployed.Count} verified file(s) for plugin {manifest.Name}. It starts when the server restarts."
		};

		await registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(
			manifest.Name, manifest.Version.ToString(), request.Source.Repo, request.Source.Path,
			request.Source.Commit, request.Source.Branch, DateTimeOffset.UtcNow, revision, deployed,
			Kind: manifest.Kind, PastMaximum: PastMaximum(manifest, notes), Plugins: manifest.Plugins)
		{
			WikiCollectionName = manifest.WikiCollectionName,
			WikiCollection = manifest.WikiCollection,
			Preferences = manifest.Preferences,
			Slots = NullIfEmpty(manifest.DeclaredSlots),
			Contributions = NullIfEmpty(manifest.Contributions),
			Styles = manifest.StyleSheet,
			GlobalStyles = manifest.GlobalStyleSheet,
			Credits = PackageCredits.Of(manifest)
		});

		await registry.SetPackageDependenciesAsync(manifest.Name, DependencyRecords(manifest));

		// A minimal revision snapshot: a managed package has no objects/attributes,
		// so history retains the version and deployment metadata without an object snapshot.
		var snapshot = new PackageRevisionSnapshot(
			manifest.Version.ToString(), [], [], [], Readme: request.Readme, Plugins: manifest.Plugins)
		{
			WikiCollectionName = manifest.WikiCollectionName,
			WikiCollection = manifest.WikiCollection,
			ReadmePictures = NullIfEmpty(request.ReadmePictures ?? []),
			Preferences = manifest.Preferences,
			Slots = NullIfEmpty(manifest.DeclaredSlots),
			Contributions = NullIfEmpty(manifest.Contributions),
			Styles = manifest.StyleSheet,
			GlobalStyles = manifest.GlobalStyleSheet
		};
		await registry.AddPackageRevisionAsync(new PackageRevisionRecord(
			manifest.Name, revision,
			installed is null ? PackageRevisionKind.Install : PackageRevisionKind.Upgrade,
			manifest.Version.ToString(), request.Source.Commit,
			JsonSerializer.Serialize(snapshot, SnapshotJson),
			JsonSerializer.Serialize(request.ConfigureAnswers, SnapshotJson),
			"[]",
			DateTimeOffset.UtcNow));
		await registry.PrunePackageRevisionsAsync(manifest.Name, Math.Max(1, request.KeepRevisions));

		return new PackageApplyResult(revision, new Dictionary<string, string>(StringComparer.Ordinal), notes);
	}

	/// <summary>
	/// Resolves an application package's <c>application:</c> block into a
	/// <see cref="RegisteredApplication"/>, substituting refs in its string
	/// fields and parsing the role/kind/zone enums. Provenance is stamped with
	/// the package id so uninstall can reclaim it.
	/// </summary>
	private static Result<RegisteredApplication> BuildRegisteredApplication(
		PackageApplicationSpec spec, string packageId, Func<PackageRef, string?> resolve)
	{
		string? Sub(string? value) =>
			value is null ? null : PackageRefSubstitution.Substitute(value, resolve, out _);

		var roleText = Sub(spec.MinimumRole) ?? nameof(PortalRole.Player);
		// Enum.TryParse accepts any integer, so "99" would otherwise register a role that does not exist.
		if (!Enum.TryParse<PortalRole>(roleText, ignoreCase: true, out var role) || !Enum.IsDefined(role))
		{
			return new Error<string>(
				$"Application '{spec.Slug}': minimum_role '{roleText}' is not a valid role — answer its configure prompt or fix the manifest.");
		}

		var zones = new List<WidgetZone>();
		foreach (var zoneText in spec.Zones.Select(Sub).Where(z => !string.IsNullOrWhiteSpace(z)))
		{
			if (!Enum.TryParse<WidgetZone>(zoneText, ignoreCase: true, out var zone) || !Enum.IsDefined(zone))
			{
				return new Error<string>(
					$"Application '{spec.Slug}': zone '{zoneText}' is not a valid widget zone — answer its configure prompt or fix the manifest.");
			}

			zones.Add(zone);
		}

		if (spec.ConfigurationTile is { } tile && (!tile.HasSafeRoute() || !tile.HasValidOptions() || string.IsNullOrWhiteSpace(tile.Id)
			|| string.IsNullOrWhiteSpace(tile.Title) || string.IsNullOrWhiteSpace(tile.Permission)))
			return new Error<string>("Application configuration tile is invalid.");

		var application = new RegisteredApplication(
			spec.Slug,
			Sub(spec.DisplayName) ?? spec.Slug,
			Sub(spec.Icon),
			Enum.Parse<ApplicationKind>(spec.Kind.ToString()),
			Sub(spec.SchemaUrl) ?? spec.SchemaUrl,
			Sub(spec.DataUrl),
			Sub(spec.SubmitRoute),
			role,
			Sub(spec.NavPlacement),
			zones.Count == 0 ? null : zones,
			spec.Order,
			packageId,
			Scope: Sub(spec.Scope),
			OobPackage: Sub(spec.OobPackage),
			Permission: Sub(spec.Permission)?.Trim() is { Length: > 0 } permission ? permission : null,
			NavUrl: Sub(spec.NavUrl),
			ConfigurationTile: spec.ConfigurationTile)
		{
			UnreadUrl = Sub(spec.UnreadUrl)
		};

		return application;
	}
}
