using SharpMUSH.Library.Authorization;
using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;


namespace SharpMUSH.Library.Services;

/// <summary>Uninstall and rollback: removing a package and restoring what it displaced.</summary>
public partial class PackageInstallService
{
	public Task<Result<Success>> UninstallAsync(
		string packageId, bool force = false, CancellationToken cancellationToken = default)
		=> gate.RunAsync(() => UninstallExclusiveAsync(packageId, force, cancellationToken), cancellationToken);

	/// <summary>Everything an uninstall reads and writes, run inside the package-operation gate.</summary>
	private async Task<Result<Success>> UninstallExclusiveAsync(
		string packageId, bool force, CancellationToken cancellationToken)
	{
		await using var writes = await BeginWritesAsync(cancellationToken);
		if (await registry.GetInstalledPackageAsync(packageId) is not InstalledPackageRecord installed)
		{
			return new Error<string>($"'{packageId}' is not installed.");
		}

		if (PackageKindNames.ShipsOneBlock(installed.Kind))
		{
			return new Error<string>($"'{packageId}' is a {PackageKindNames.Text(installed.Kind).Replace('_', ' ')} package; the {PackageKindNames.Text(installed.Kind).Replace('_', ' ')} package installer removes it.");
		}

		var dependents = await registry.GetPackageDependentsAsync(packageId);
		if (dependents.Count > 0 && (!force || installed.Kind == PackageKind.Plugin))
		{
			var remedy = installed.Kind == PackageKind.Plugin ? "Uninstall them first." : "Uninstall them first or force-remove.";
			return new Error<string>(
				$"Cannot uninstall '{packageId}': {string.Join(", ", dependents.Select(d => d.PackageId))} depend(s) on it. {remedy}");
		}

		// This is authoritative even for ordinary (non-batch) uninstalls and force-removal. Runtime plugin
		// dependents can still be running after being configured off; removing their prerequisite needs a restart.
		if (installed.Kind == PackageKind.Plugin)
		{
			var blockers = await pluginAdministration.Value.GetBlockersAsync(packageId, false, cancellationToken);
			if (blockers.Packages.Count > 0 || blockers.Plugins.Count > 0)
			{
				return new Error<string>($"Cannot uninstall '{packageId}': packages [{string.Join(", ", blockers.Packages)}] "
					+ $"and plugins [{string.Join(", ", blockers.Plugins)}] depend on it. Remove dependent packages explicitly "
					+ "and stop dependent plugins first; a running plugin that cannot unload requires a restart.");
			}
		}

		// Managed packages (Phase 4): no game objects/attributes — remove the
		// deposited plugins/<id>/ directory (and unload the plugin if it is loaded
		// and unloadable), then drop the registry records.
		if (installed.DeployedFiles is { Count: > 0 })
		{
			var instances = installed.Kind == PackageKind.Ui
				? (await applications.GetApplicationsAsync()).Where(a => a.DefinitionId == packageId).ToArray()
				: [];
			if (instances.Length > 0 && !force)
				return new Error<string>($"UI definition '{packageId}' is used by {instances.Length} application instance(s). Remove them first or force-remove.");
			var removed = await managedInstaller.RemoveAsync(
				packageId, installed.DeployedFiles, cancellationToken);
			if (removed is Error<string> removeError)
			{
				return removeError;
			}

			try
			{
				// Removal refusal must leave registrations/configs intact. Delete them only after assets go.
				foreach (var instance in instances) await applications.RemoveApplicationAsync(instance.Slug);
				await registry.RemoveInstalledPackageAsync(packageId);
			}
			catch
			{
				// Files and registry rows have separate commits; retain configs for an explicit reapply/repair.
				foreach (var instance in instances) await applications.UpsertApplicationAsync(instance);
				throw;
			}
			return new Success();
		}

		var ownObjects = await registry.GetPackageObjectsAsync(packageId);
		var ownObjids = ownObjects.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);

		// Attachment guard (decision 20.3): another package may manage
		// attributes on one of THIS package's objects (cross-package attach).
		// Destroying the object would orphan those attributes, so block while
		// any attachment exists — unless forced.
		if (ownObjids.Count > 0 && !force)
		{
			var attachers = new SortedSet<string>(StringComparer.Ordinal);
			foreach (var objid in ownObjids)
			{
				foreach (var managed in (await registry.GetManagedAttributesForObjectAsync(objid))
					.Where(managed => managed.PackageId != packageId))
				{
					attachers.Add(managed.PackageId);
				}
			}

			if (attachers.Count > 0)
			{
				return new Error<string>(
					$"Cannot uninstall '{packageId}': {string.Join(", ", attachers)} {(attachers.Count == 1 ? "is" : "are")} attached to its object(s). Uninstall them first or force-remove.");
			}
		}

		return await RetirePackageAsync(writes, installed, ownObjects, cancellationToken) switch
		{
			Error<string> error => await writes.RevertAsync(error),
			_ => new Success()
		};
	}

	/// <summary>
	/// The writes of an uninstall that has passed its guards. Removing the package's rows is the
	/// last write and commits it: that also drops its revisions, so it cannot be reverted.
	/// </summary>
	private async Task<Error<string>?> RetirePackageAsync(
		PackageWriteTransaction writes,
		InstalledPackageRecord installed,
		IReadOnlyList<PackageObjectRecord> ownObjects,
		CancellationToken cancellationToken)
	{
		var packageId = installed.Id;
		var notes = new List<string>();
		var editor = WikiEditor(writes.PackageManager);

		// Its wiki pages go when nobody changed them, after the commit; a changed one stays as the game's.
		IReadOnlyList<PackageWikiDeletion> wikiDeletions = [];
		switch (await wiki.ApplyAsync(writes, packageId, installed.Version, [], [], null, _ => null, editor, notes, cancellationToken))
		{
			case Error<string> wikiError:
				return wikiError;
			case IReadOnlyList<PackageWikiDeletion> deletions:
				wikiDeletions = deletions;
				break;
		}

		// Its roles, permissions and categories go unless the game relies on them.
		if (installed.Owned is not null
			&& await declarations.ApplyAsync(writes, packageId, PackageDeclarations.None, installed.Owned, notes, cancellationToken) is Error<string> error)
		{
			return error;
		}

		// The options it set get back the values they replaced, unless the game has changed them since.
		if (installed.Settings is not null
			&& await settings.ApplyAsync(writes, packageId, [], installed.Settings, _ => null, notes) is Error<string> settingError)
		{
			return settingError;
		}

		var ownObjids = ownObjects.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);

		// Managed attrs on objects this package does NOT own (cross-package): clear them.
		foreach (var group in (await registry.GetManagedAttributesAsync(packageId))
			.Where(m => !ownObjids.Contains(m.Objid)).GroupBy(m => m.Objid))
		{
			// An attribute another package also manages stays: it is still that package's.
			var otherManaged = (await registry.GetManagedAttributesForObjectAsync(group.Key))
				.Where(a => a.PackageId != packageId)
				.Select(a => TypedName(a.Attribute)).ToHashSet(StringComparer.OrdinalIgnoreCase);
			if (HelperFunctions.ParseDbRef(group.Key) is not DBRef dbref)
			{
				continue;
			}

			// Leaves first: clearing a branch that still has a leaf only empties it, so a branch cleared before its
			// leaves would stay behind, empty, and conflict with the next install that attaches it.
			foreach (var managed in group.Where(a => !otherManaged.Contains(TypedName(a.Attribute)))
				.OrderByDescending(a => TypedName(a.Attribute).Count(c => c == AttributeTreeSeparators.Stored)))
			{
				await writes.ClearAttributeAsync(dbref, await StoredPathAsync(dbref, managed.Attribute, cancellationToken), cancellationToken);
			}
		}

		foreach (var record in ownObjects)
		{
			await ReleaseObjectAsync(writes, record.Objid, notes, cancellationToken);
		}

		// Application packages own portal registrations rather than objects;
		// reclaim every application this package installed.
		foreach (var app in (await applications.GetApplicationsAsync())
			.Where(a => string.Equals(a.OwningPackage, packageId, StringComparison.Ordinal)))
		{
			await writes.RemoveApplicationAsync(app.Slug);
			notes.Add($"Removed application '{app.Slug}'.");
		}

		// The lists are written before the registry forgets the package: that removal cannot be undone, so nothing
		// that can fail comes between it and the commit.
		await WriteSlotListsAsync(writes, notes, cancellationToken, await SlotStoresAsync(installed, attachedOnly: true),
			leaving: packageId);
		await registry.RemoveInstalledPackageAsync(packageId);
		writes.Commit();
		await wiki.DeleteReleasedAsync(writes, wikiDeletions, editor, notes);

		// Its declared commands go, then what its STARTUP registered in memory goes with its objects: a hook, a
		// global function or an @command/add command left pointing at one would keep running its code until a restart.
		await SyncCommandsAsync(installed.Commands, null, notes);
		await ForgetRegistrationsAsync(ownObjects, notes);
		return null;
	}

	/// <summary>
	/// Forgets the hooks, global functions and hook-less added commands that target
	/// <paramref name="objects"/>. They live only in memory, so this runs once the uninstall has
	/// committed: there is nothing to put back if it is reverted.
	/// </summary>
	private async Task ForgetRegistrationsAsync(IReadOnlyList<PackageObjectRecord> objects, List<string> notes)
	{
		// Full objids, so a package object destroyed earlier whose number now names another object
		// does not take that object's registrations with it.
		var targets = new List<DBRef>();
		foreach (var record in objects)
		{
			if (HelperFunctions.ParseDbRef(record.Objid) is DBRef dbref)
			{
				targets.Add(dbref);
			}
		}

		if (targets.Count == 0)
		{
			return;
		}

		var forgotten = await registrations.Value.ForgetRegistrationsOnAsync(targets);
		if (!forgotten.IsEmpty)
		{
			notes.Add(forgotten.Describe());
		}
	}

	// ── README ───────────────────────────────────────────────────────────────

	public async Task<Found<string>> GetReadmeAsync(string packageId)
		=> await InstalledPackageReadme.ReadAsync(registry, packageId) switch
		{
			PackageReadmeContent readme => readme.Markdown,
			_ => new NotFound()
		};

	// ── Rollback ─────────────────────────────────────────────────────────────

	public Task<Result<PackageRollbackResult>> RollbackAsync(
		string packageId, int revision, CancellationToken cancellationToken = default)
		=> gate.RunAsync(() => RollbackExclusiveAsync(packageId, revision, cancellationToken), cancellationToken);

	/// <summary>Everything a rollback reads and writes, run inside the package-operation gate.</summary>
	private async Task<Result<PackageRollbackResult>> RollbackExclusiveAsync(
		string packageId, int revision, CancellationToken cancellationToken)
	{
		await using var writes = await BeginWritesAsync(cancellationToken);
		if (await registry.GetInstalledPackageAsync(packageId) is not InstalledPackageRecord installed)
		{
			return new Error<string>($"'{packageId}' is not installed.");
		}

		if (PackageKindNames.ShipsOneBlock(installed.Kind))
		{
			return new Error<string>($"Cannot roll back '{packageId}': it is a {PackageKindNames.Text(installed.Kind).Replace('_', ' ')} package. Install the version you want instead.");
		}

		// A revision snapshot carries version, objects, attributes and structure. A managed package's
		// deployed files and an application package's portal registration live outside it, so a
		// rollback would move the recorded version while the newer DLLs or registration stayed live.
		if (installed.DeployedFiles is { Count: > 0 })
		{
			return new Error<string>(
				$"Cannot roll back '{packageId}': it is a managed package, and its revisions do not keep the files "
				+ $"deployed under plugins/{packageId}/. Install the version you want instead.");
		}

		if ((await applications.GetApplicationsAsync())
			.Any(a => string.Equals(a.OwningPackage, packageId, StringComparison.Ordinal)))
		{
			return new Error<string>(
				$"Cannot roll back '{packageId}': it registers a portal application, and its revisions do not keep "
				+ "that registration. Install the version you want instead.");
		}

		if (await registry.GetPackageRevisionAsync(packageId, revision) is not PackageRevisionRecord record)
		{
			return new Error<string>($"'{packageId}' has no revision {revision}.");
		}

		var snapshot = JsonSerializer.Deserialize<PackageRevisionSnapshot>(record.ManifestSnapshotJson, SnapshotJson);
		if (snapshot is null)
		{
			return new Error<string>($"Revision {revision} has no usable snapshot.");
		}

		if ((snapshot.Plugins ?? []).FirstOrDefault(id => plugins.Value.Registration(id) is null) is string absent)
		{
			return new Error<string>(
				$"Cannot roll back '{packageId}': revision {revision} needs the {absent} plugin, which is not running.");
		}

		if (await RefuseRollbackSlotsAsync(installed, snapshot) is { } refusedSlots)
		{
			return refusedSlots;
		}

		if (await RefuseSlotDestinationsAsync(packageId, snapshot.Slots ?? [],
			snapshot.Objects.ToDictionary(o => o.Ref, o => o.Objid, StringComparer.Ordinal)) is { } sharedStore)
		{
			return sharedStore;
		}

		if (snapshot.Dependencies is { } restoredDependencies
			&& await RefuseDependencyLoopAsync(packageId, restoredDependencies) is { } dependencyLoop)
		{
			return dependencyLoop;
		}

		var managedAttributes = await registry.GetManagedAttributesAsync(packageId);
		var sharedAttributes = new HashSet<(string Objid, string Attribute)>();
		foreach (var objid in snapshot.Attributes.Select(a => a.Objid)
			.Concat(managedAttributes.Select(a => a.Objid)).Distinct(StringComparer.Ordinal))
		{
			foreach (var shared in (await registry.GetManagedAttributesForObjectAsync(objid))
				.Where(a => a.PackageId != packageId))
			{
				sharedAttributes.Add((objid, TypedName(shared.Attribute).ToUpperInvariant()));
			}
		}

		// Validate restores of attributes another package also manages before writing even the first one.
		// A rollback must not change what another package relies on, such as a ref to our historical resolution.
		foreach (var attribute in snapshot.Attributes.Where(a => sharedAttributes.Contains((a.Objid, TypedName(a.Attribute).ToUpperInvariant()))))
		{
			if (HelperFunctions.ParseDbRef(attribute.Objid) is not DBRef dbref
				|| (await database.GetObjectNodeAsync(dbref, cancellationToken)).IsNone)
			{
				continue;
			}
			var live = await attributeStore.GetAttributeAsync(dbref, await StoredPathAsync(dbref, attribute.Attribute, cancellationToken), cancellationToken)
				.LastOrDefaultAsync(cancellationToken);
			if (live?.Value.ToPlainText() != attribute.Value)
			{
				return new Error<string>($"Cannot roll back '{packageId}': {attribute.Objid}/{attribute.Attribute} is shared with another package and differs from revision {revision}.");
			}
		}

		return await PlanObjectRollbackAsync(packageId, revision, snapshot, cancellationToken) switch
		{
			ObjectRollback objects => await RestoreRevisionAsync(
				writes, installed, record, snapshot, managedAttributes, sharedAttributes, objects, cancellationToken),
			Error<string> error => error
		};
	}

	/// <summary>
	/// How the package's object registry moves to the objects a revision owned.
	/// </summary>
	/// <param name="Wanted">The registry records the revision implies.</param>
	/// <param name="Stale">Current records the revision does not have (a later object, or a later ref for one).</param>
	/// <param name="Revive">Owned at the revision, not now: removed later and released then.</param>
	/// <param name="Release">Owned now, not at the revision: added later, so released now.</param>
	private sealed record ObjectRollback(
		IReadOnlyList<PackageObjectRecord> Wanted,
		IReadOnlyList<PackageObjectRecord> Stale,
		IReadOnlyList<PackageObjectRecord> Revive,
		IReadOnlyList<PackageObjectRecord> Release);

	/// <summary>
	/// Works out <see cref="ObjectRollback"/>, refusing before any write when it cannot be done: an
	/// owned object that no longer exists cannot be recreated, and a snapshot written before
	/// <see cref="PackageObjectRelation"/> was recorded cannot say whether an entry the registry does
	/// not hold was owned or only attached.
	/// </summary>
	private async Task<Result<ObjectRollback>> PlanObjectRollbackAsync(
		string packageId, int revision, PackageRevisionSnapshot snapshot, CancellationToken cancellationToken)
	{
		var current = await registry.GetPackageObjectsAsync(packageId);
		var currentObjids = current.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);

		var wanted = new List<PackageObjectRecord>();
		foreach (var obj in snapshot.Objects.Where(o => o.Relation != PackageObjectRelation.Attached))
		{
			// An unrecorded entry the registry still holds was owned: a package registers only objects it created.
			if (obj.Relation == PackageObjectRelation.Unrecorded && !currentObjids.Contains(obj.Objid))
			{
				return new Error<string>(
					$"Cannot roll back '{packageId}' to revision {revision}: that revision predates recording whether the "
					+ $"package owns or only attaches to each object, and {obj.Objid} ({{{{{obj.Ref}}}}}) is not registered "
					+ "to the package now, so there is no way to tell whether to restore it.");
			}

			wanted.Add(new PackageObjectRecord(packageId, obj.Ref, obj.Objid, obj.Type));
		}

		var revive = wanted.Where(o => !currentObjids.Contains(o.Objid)).ToList();
		foreach (var obj in revive)
		{
			if (await GetKnownAsync(obj.Objid, cancellationToken) is null)
			{
				return new Error<string>(
					$"Cannot roll back '{packageId}' to revision {revision}: {obj.Objid} ({{{{{obj.Ref}}}}}) was destroyed "
					+ "after that revision, and a rollback cannot recreate it.");
			}
		}

		var wantedObjids = wanted.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);
		return new ObjectRollback(
			wanted,
			current.Where(c => !wanted.Any(w => w.Ref == c.Ref && w.Objid == c.Objid)).ToList(),
			revive,
			current.Where(c => !wantedObjids.Contains(c.Objid)).ToList());
	}

	/// <summary>
	/// The writes of a rollback that has passed every check, in one transaction: objects back into the
	/// registry first, so the attribute and structure restores find them, objects the revision did not
	/// own released last, and the new revision record committing it.
	/// </summary>
	private async Task<PackageRollbackResult> RestoreRevisionAsync(
		PackageWriteTransaction writes,
		InstalledPackageRecord installed,
		PackageRevisionRecord record,
		PackageRevisionSnapshot snapshot,
		IReadOnlyList<ManagedAttributeRecord> managedAttributes,
		HashSet<(string Objid, string Attribute)> sharedAttributes,
		ObjectRollback objects,
		CancellationToken cancellationToken)
	{
		var packageId = installed.Id;
		var revision = record.Revision;
		var pmWizard = writes.PackageManager;
		var notes = new List<string>();
		var restoredKeys = new HashSet<(string, string)>();
		var restoredTrees = new HashSet<(string, string)>();

		foreach (var stale in objects.Stale)
		{
			await writes.RemovePackageObjectAsync(packageId, stale.Ref);
		}

		foreach (var owned in objects.Wanted)
		{
			await writes.UpsertPackageObjectAsync(owned);
		}

		foreach (var revived in objects.Revive)
		{
			await ReviveObjectAsync(writes, revived.Objid, notes, cancellationToken);
		}

		foreach (var attribute in snapshot.Attributes)
		{
			if (HelperFunctions.ParseDbRef(attribute.Objid) is not DBRef dbref
				|| (await database.GetObjectNodeAsync(dbref, cancellationToken)).IsNone)
			{
				notes.Add($"Skipped {attribute.Objid}/{attribute.Attribute}: object no longer exists.");
				continue;
			}

			await writes.SetAttributeAsync(
				dbref, await StoredPathAsync(dbref, attribute.Attribute, cancellationToken), MarkupText.Plain(attribute.Value), pmWizard, cancellationToken);
			await writes.UpsertManagedAttributeAsync(new ManagedAttributeRecord(
				packageId, attribute.Objid, attribute.Attribute.ToUpperInvariant(),
				attribute.Value, ContentHash.Sha256Hex(attribute.Value), snapshot.Version));
			restoredKeys.Add((attribute.Objid, attribute.Attribute.ToUpperInvariant()));
			restoredTrees.Add((attribute.Objid, await StoredKeyAsync(dbref, attribute.Attribute, cancellationToken)));
		}

		// Attributes managed now but absent from the snapshot: remove to match the old state.
		foreach (var managed in managedAttributes
			.Where(m => !restoredKeys.Contains((m.Objid, m.Attribute.ToUpperInvariant()))))
		{
			var shared = sharedAttributes.Contains((managed.Objid, TypedName(managed.Attribute).ToUpperInvariant()));
			// Another spelling of an attribute just restored, such as FN.TWO for FN`TWO: only its record goes.
			var dbref = HelperFunctions.ParseDbRef(managed.Objid);
			var restoredAs = dbref is DBRef restoredOn
				&& restoredTrees.Contains((managed.Objid, await StoredKeyAsync(restoredOn, managed.Attribute, cancellationToken)));
			if (dbref is DBRef clearOn && !shared && !restoredAs)
			{
				await writes.ClearAttributeAsync(clearOn, await StoredPathAsync(clearOn, managed.Attribute, cancellationToken), cancellationToken);
			}

			await writes.RemoveManagedAttributeAsync(packageId, managed.Objid, managed.Attribute);
			notes.Add(shared
				? $"Released ownership of shared attribute {managed.Objid}/{managed.Attribute}; its value was retained."
				: restoredAs
					? $"Dropped the record of {managed.Objid}/{managed.Attribute}; revision {revision} names the same attribute another way."
					: $"Removed {managed.Objid}/{managed.Attribute} (not present in revision {revision}).");
		}

		await RestoreStructureAsync(writes, packageId, snapshot, sharedAttributes, notes, cancellationToken);

		foreach (var released in objects.Release)
		{
			await ReleaseObjectAsync(writes, released.Objid, notes, cancellationToken);
		}

		if (installed.Owned is not null)
		{
			notes.Add("Roles, permissions, categories and attribute entries are left as they are: a rollback restores objects and attributes only.");
		}

		if (installed.Settings is not null)
		{
			notes.Add("Configuration options are left as they are: a rollback restores objects and attributes only.");
		}

		if ((await registry.GetPackageWikiPagesAsync(packageId)).Count > 0)
		{
			notes.Add("Wiki pages are left as they are: a rollback restores objects and attributes only.");
		}

		var landing = await RestoreWikiLandingAsync(packageId, snapshot, notes, cancellationToken) switch
		{
			PackageWikiLandingBound bound => bound.Binding,
			PackageWikiLandingAbsent => null
		};
		var commands = await RollbackCommandsAsync(installed, snapshot, notes);
		// Where the installed revision kept its slot lists; read before the installed record changes.
		var retiredStores = await SlotStoresAsync(installed);
		var newRevision = installed.CurrentRevision + 1;
		await writes.UpsertInstalledPackageAsync(installed with
		{
			Version = snapshot.Version,
			PastMaximum = snapshot.PastMaximum,
			Plugins = snapshot.Plugins,
			WikiCollectionName = snapshot.WikiCollectionName,
			WikiCollection = snapshot.WikiCollection,
			WikiLandingPage = landing,
			Preferences = snapshot.Preferences,
			Commands = commands,
			Slots = snapshot.Slots,
			Contributions = snapshot.Contributions,
			Styles = snapshot.Styles,
			GlobalStyles = snapshot.GlobalStyles,
			MapEffects = PackageMapEffectsJson.ToJson(snapshot.MapEffects),
			CurrentRevision = newRevision,
			InstalledAt = DateTimeOffset.UtcNow
		});
		// The contributions come back with the edges they imply, so uninstall sees the hosts this revision fills. The
		// edges kept now stay too, since the settings, wiki pages and declarations a rollback leaves may still need them;
		// only an edge that the leaving contributions implied, and the restored revision does not have, goes.
		if (snapshot.Dependencies is { } dependencies)
		{
			var leavingHosts = (installed.Contributions ?? []).Select(c => c.Host).ToHashSet(StringComparer.Ordinal);
			var implied = VersionConstraint.Any.ToString();
			var kept = (await registry.GetPackageDependenciesAsync(packageId))
				.Where(edge => !(leavingHosts.Contains(edge.DependsOnId) && edge.Constraint == implied))
				.Where(edge => dependencies.All(restored => restored.DependsOnId != edge.DependsOnId));
			await writes.SetPackageDependenciesAsync(packageId, [.. dependencies, .. kept]);
		}

		// The lists before the revision record: that write cannot be undone, so it stays the last one before the commit.
		await WriteSlotListsAsync(writes, notes, cancellationToken, retiredStores,
			pending: (packageId, snapshot.Objects.ToDictionary(o => o.Ref, o => o.Objid, StringComparer.Ordinal),
				snapshot.Attributes.Select(a => (a.Objid, a.Attribute))),
			before: await ContributionEndpointsAsync(installed));
		await registry.AddPackageRevisionAsync(record with
		{
			Revision = newRevision,
			Kind = PackageRevisionKind.Rollback,
			ManifestSnapshotJson = landing == snapshot.WikiLandingPage
				? record.ManifestSnapshotJson
				: JsonSerializer.Serialize(snapshot with { WikiLandingPage = landing }, SnapshotJson),
			AppliedAt = DateTimeOffset.UtcNow
		});
		writes.Commit();
		await SyncCommandsAsync(installed.Commands, commands, notes);

		return new PackageRollbackResult(newRevision, revision, notes);
	}

	/// <summary>
	/// Reconciles each object's package-managed structure to a revision snapshot
	/// (rollback): sets the snapshot's flags/powers/locks/attribute flags and
	/// unsets package-managed elements absent from it, and gives back the
	/// name the package had for the object unless the game renamed it. Scoped to elements the
	/// package set, so admin-added extras are never disturbed. An attribute another package also
	/// manages keeps its flags: its value is retained too, and the flags are part of what that package
	/// installed (a shared function_invocation_limit is only read while it stays internal).
	/// </summary>
	private async Task RestoreStructureAsync(
		PackageWriteTransaction writes,
		string packageId, PackageRevisionSnapshot snapshot, HashSet<(string Objid, string Attribute)> sharedAttributes,
		List<string> notes, CancellationToken cancellationToken)
	{
		var noDecisions = new Dictionary<string, PackageConflictDecision>(StringComparer.Ordinal);
		// Fold once, here, so the whole rollback speaks canonical: a revision written before lock
		// names were canonical spells a lock the way that world did. Left raw, its `Teleport` add and
		// the folded baseline's `tport` removal both canonicalise to Teleport in the provider, the
		// removal is applied last, and the rollback deletes the lock the revision asked it to keep.
		// A WIZARD or ROYALTY flag is compared as its role on both sides (PackageStructureRoles), and a privilege role is
		// the one it is under the staff roles the game uses now, not when the revision was written.
		var staffLevelSet = (snapshot.Structure ?? []).Any(s => s.Privilege is not null)
			? await StaffLevels.CurrentSetAsync(mediator, Roles, cancellationToken)
			: StaffLevelSets.SharpMUSH;
		var target = (snapshot.Structure ?? [])
			.ToDictionary(s => s.Objid, s => ResolvePrivilege(PackageStructureRoles.Fold(s with { Locks = LockNames.Fold(s.Locks) }), staffLevelSet),
				StringComparer.Ordinal);
		var current = DeserializeStructureBaselines(await registry.GetManagedStructuresAsync(packageId))
			.ToDictionary(kv => kv.Key, kv => PackageStructureRoles.Fold(kv.Value), StringComparer.Ordinal);

		var owned = snapshot.Objects.Where(o => o.Relation != PackageObjectRelation.Attached)
			.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);

		foreach (var objid in target.Keys.Union(current.Keys, StringComparer.Ordinal))
		{
			if (await GetKnownAsync(objid, cancellationToken) is not { } node)
			{
				notes.Add($"Skipped structure for {objid}: object no longer exists.");
				continue;
			}

			var want = target.GetValueOrDefault(objid);
			var have = current.GetValueOrDefault(objid) ?? PackageStructureBaseline.Empty;

			foreach (var change in StructureRollbackChanges(objid, have, want)
				.Where(c => !(c is { Kind: PackageStructureKind.AttributeFlag, Action: PackageStructureAction.Remove, Attribute: { } attribute }
					&& sharedAttributes.Contains((objid, TypedName(attribute).ToUpperInvariant())))))
			{
				var error = await ApplyStructureChangeAsync(writes, change, objid, noDecisions, notes, cancellationToken);
				if (error is not null)
				{
					notes.Add(error);
				}
			}

			// An object the game renamed keeps its name; any other gets the name it had at the revision.
			if (want?.Name is { } name && node.Object().Name == have.Name)
			{
				await writes.SetNameAsync(node, name, cancellationToken);
			}

			// A revision written before names were recorded has none to restore: the object's name and its record stay.
			var recordedName = want?.Name ?? (owned.Contains(objid) ? have.Name : null);
			if (want is null && recordedName is not null)
			{
				await writes.UpsertManagedStructureAsync(new ManagedStructureRecord(packageId, objid,
					JsonSerializer.Serialize(PackageStructureBaseline.Empty with { Name = recordedName }, SnapshotJson), snapshot.Version));
			}
			else if (want is null)
			{
				await writes.RemoveManagedStructureAsync(packageId, objid);
			}
			else
			{
				var baseline = await WithRolesTheGameHasAsync(new PackageStructureBaseline(want.Flags, want.Powers, want.Locks, want.AttributeFlags)
				{
					Roles = want.Roles,
					Privilege = want.Privilege,
					Name = recordedName
				}, cancellationToken);
				await writes.UpsertManagedStructureAsync(new ManagedStructureRecord(
					packageId, objid, JsonSerializer.Serialize(baseline, SnapshotJson), snapshot.Version));
			}
		}
	}

	/// <summary><paramref name="structure"/> with its privilege role the one it is under <paramref name="staffLevelSet"/>.</summary>
	private static PackageRevisionSnapshotStructure ResolvePrivilege(PackageRevisionSnapshotStructure structure, string staffLevelSet)
		=> structure.Privilege is not { } privilege
			? structure
			: structure with
			{
				Roles =
				[
					.. structure.Roles.Where(role => !PackagePrivileges.RolesOf(privilege).Contains(role, StringComparer.OrdinalIgnoreCase)),
					PackagePrivileges.RoleFor(privilege, staffLevelSet)
				]
			};

	/// <summary>Synthesizes the add/remove structure changes that move <paramref name="have"/> to <paramref name="want"/>.</summary>
	private static IEnumerable<PackageStructureChange> StructureRollbackChanges(
		string objid, PackageStructureBaseline have, PackageRevisionSnapshotStructure? want)
	{
		var wantFlags = want?.Flags ?? Array.Empty<string>();
		var wantPowers = want?.Powers ?? Array.Empty<string>();
		var wantLocks = want?.Locks ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var wantAttrFlags = want?.AttributeFlags ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

		IEnumerable<PackageStructureChange> Set(PackageStructureKind kind, string? attribute,
			IReadOnlyList<string> haveSet, IReadOnlyList<string> wantSet)
		{
			var wantHash = new HashSet<string>(wantSet, StringComparer.OrdinalIgnoreCase);
			foreach (var element in wantSet)
			{
				yield return new PackageStructureChange(objid, objid, kind, element, PackageStructureAction.Add, attribute);
			}

			foreach (var element in haveSet.Where(e => !wantHash.Contains(e)))
			{
				yield return new PackageStructureChange(objid, objid, kind, element, PackageStructureAction.Remove, attribute);
			}
		}

		foreach (var change in Set(PackageStructureKind.ObjectFlag, null, have.Flags, wantFlags))
		{
			yield return change;
		}

		foreach (var change in Set(PackageStructureKind.ObjectPower, null, have.Powers, wantPowers))
		{
			yield return change;
		}

		foreach (var change in Set(PackageStructureKind.ObjectRole, null, have.Roles, want?.Roles ?? Array.Empty<string>()))
		{
			yield return change;
		}

		var attrNames = new HashSet<string>(have.AttributeFlags.Keys, StringComparer.OrdinalIgnoreCase);
		attrNames.UnionWith(wantAttrFlags.Keys);
		foreach (var attr in attrNames)
		{
			var changes = Set(PackageStructureKind.AttributeFlag, attr,
				have.AttributeFlags.GetValueOrDefault(attr) ?? [], wantAttrFlags.GetValueOrDefault(attr) ?? []);
			foreach (var change in changes)
			{
				yield return change;
			}
		}

		foreach (var (lockType, value) in wantLocks)
		{
			yield return new PackageStructureChange(
				objid, objid, PackageStructureKind.Lock, lockType, PackageStructureAction.Add, NewValue: value);
		}

		foreach (var lockType in have.Locks.Keys.Where(k => !wantLocks.ContainsKey(k)))
		{
			yield return new PackageStructureChange(
				objid, objid, PackageStructureKind.Lock, lockType, PackageStructureAction.Remove);
		}
	}
}
