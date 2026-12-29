using System.Text.Json;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;


namespace SharpMUSH.Library.Services;

/// <summary>Plan: gathers the live state the pure plan engine diffs against.</summary>
public partial class PackageInstallService
{
	public async Task<PackageChangeset> PlanAsync(
		PackageManifest manifest,
		IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		var inputs = await GatherInputsAsync(manifest, configureAnswers ?? new Dictionary<string, string>(), cancellationToken);
		var changeset = planner.ComputeChangeset(inputs);
		manifest = ResolveWikiMembers(manifest, reference => PlanResolve(manifest, inputs, changeset, reference));
		var manifestIssues = new List<PackageManifestIssue>(PackageManifestService.ValidateWikiLandingPage(manifest));
		if (manifestIssues.Count == 0)
		{
			manifestIssues.AddRange(await CheckPreviousWikiLandingAsync(manifest, inputs.Installed, cancellationToken));
		}

		var landingNotes = manifestIssues.Count == 0
			? WikiLandingNotes(manifest, inputs.Installed)
			: manifestIssues.Select(issue => $"Wiki landing page blocked ({issue.Path}): {issue.Message}").ToArray();
		var declarations = await PlanDeclarationsAsync(manifest, inputs.Installed, cancellationToken);
		var wikiKindIssues = await CheckWikiKindAsync(manifest, declarations, cancellationToken);
		return changeset with
		{
			ManifestIssues = [.. manifestIssues, .. wikiKindIssues],
			Notes = [.. changeset.Notes, .. landingNotes, .. wikiKindIssues.Select(issue => $"Blocked: {issue.Message}"), .. SchemaNotes(changeset)],
			Declarations = declarations,
			Settings = await PlanSettingsAsync(inputs, changeset),
			Wiki = await NameMembersAsync(await wiki.PlanAsync(manifest.Name, manifest.Version.ToString(), manifest.WikiPages,
				DeclaredPermissions(manifest), cancellationToken), cancellationToken),
			Compatibility = PackageServerCompatibility.Check(manifest, engine.Current),
			LocalHooks = await PlanLocalHooksAsync(changeset, cancellationToken),
			Commands = await PlanCommandsAsync(manifest, inputs.Installed) is { Count: > 0 } commands ? commands : null,
			Slots = await PlanSlotsAsync(manifest, inputs.Installed) is { Count: > 0 } slots ? slots : null,
			MapEffects = PackageMapEffectChange.Compute(PackageMapEffectsJson.FromJson(inputs.Installed?.MapEffects), manifest.PackagedMapEffects) is { Count: > 0 } effects ? effects : null
		};
	}

	/// <summary>
	/// The lifecycle hooks the game's own objects hold without the package shipping them, which the apply runs too.
	/// What the package ships is on <see cref="PackageChangeset.Attributes"/> already.
	/// </summary>
	private async Task<IReadOnlyList<PackageLocalHook>> PlanLocalHooksAsync(PackageChangeset changeset,
		CancellationToken cancellationToken)
	{
		if (changeset.LifecycleHook is not { } hook)
		{
			return [];
		}

		var shipped = changeset.Attributes
			.Where(a => string.Equals(a.Attribute, hook, StringComparison.OrdinalIgnoreCase))
			.Select(a => a.TargetRef)
			.ToHashSet(StringComparer.Ordinal);

		var hooks = new List<PackageLocalHook>();
		foreach (var change in changeset.Objects.Where(o => o.Objid is not null && !shipped.Contains(o.Ref) && changeset.RunsLifecycleOn(o)))
		{
			if (HelperFunctions.ParseDbRef(change.Objid!) is not DBRef dbref)
			{
				continue;
			}

			var leaf = await attributeStore.GetAttributeAsync(dbref, [hook], cancellationToken)
				.LastOrDefaultAsync(cancellationToken);
			if (leaf is not null)
			{
				hooks.Add(new PackageLocalHook(change.Ref, change.Objid!, hook, leaf.Value.ToPlainText()));
			}
		}

		return hooks;
	}

	/// <summary>The custom permissions the manifest declares, which its wiki pages may require before they exist.</summary>
	private static IReadOnlyCollection<string> DeclaredPermissions(PackageManifest manifest)
		=> [.. manifest.Declared.Permissions.Select(p => p.Name)];

	/// <summary>What the package's configuration options would do; nothing when it sets none and owns none.</summary>
	private async Task<IReadOnlyList<PackageSettingChange>> PlanSettingsAsync(PackagePlanInputs inputs, PackageChangeset changeset)
	{
		var manifest = inputs.Manifest;
		if (manifest.Settings is not { Count: > 0 } && inputs.Installed?.Settings is null)
		{
			return [];
		}

		// Before the apply, an object this package will create has no dbref yet; the plan shows its ref instead.
		var existing = changeset.Objects.Where(o => o.Objid is not null)
			.ToDictionary(o => o.Ref, o => o.Objid!, StringComparer.Ordinal);
		string? Resolve(PackageRef reference) => reference switch
		{
			{ Kind: PackageRefKind.Internal, Package: not null } =>
				inputs.CrossPackageObjids.GetValueOrDefault($"{reference.Package}/{reference.Name}"),
			{ Kind: PackageRefKind.Internal } => existing.GetValueOrDefault(reference.Name),
			{ Kind: PackageRefKind.WellKnown } => inputs.WellKnownObjids.GetValueOrDefault(reference.Name),
			{ Kind: PackageRefKind.Configure } => ResolveConfigure(manifest, inputs.ConfigureAnswers, reference.Name),
			_ => null
		};

		return await settings.PlanAsync(manifest.Name, manifest.Settings ?? [], inputs.Installed?.Settings, Resolve);
	}

	/// <summary>What the package's roles, permissions and categories would do; nothing when it declares none and owns none.</summary>
	private async Task<IReadOnlyList<PackageDeclarationChange>> PlanDeclarationsAsync(
		PackageManifest manifest, InstalledPackageRecord? installed, CancellationToken cancellationToken)
		=> manifest.Declared.IsEmpty && installed?.Owned is null
			? []
			: await declarations.PlanAsync(manifest.Name, manifest.Declared, installed?.Owned, cancellationToken);

	private async Task<PackagePlanInputs> GatherInputsAsync(
		PackageManifest manifest,
		IReadOnlyDictionary<string, string> configureAnswers,
		CancellationToken cancellationToken)
	{
		var installed = await registry.GetInstalledPackageAsync(manifest.Name) is InstalledPackageRecord found ? found : null;
		var installedObjects = await registry.GetPackageObjectsAsync(manifest.Name);
		var baselines = await registry.GetManagedAttributesAsync(manifest.Name);
		var allInstalled = await registry.GetInstalledPackagesAsync();

		var otherManaged = new List<ManagedAttributeRecord>();
		foreach (var package in allInstalled.Where(p => p.Id != manifest.Name))
		{
			otherManaged.AddRange(await registry.GetManagedAttributesAsync(package.Id));
		}

		var crossPackageObjids = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var dependency in manifest.Dependencies)
		{
			foreach (var record in await registry.GetPackageObjectsAsync(dependency.PackageId))
			{
				crossPackageObjids[$"{dependency.PackageId}/{record.Ref}"] = record.Objid;
			}
		}

		var structureBaselines = DeserializeStructureBaselines(await registry.GetManagedStructuresAsync(manifest.Name));

		var wellKnown = await BuildWellKnownMapAsync(cancellationToken);
		var live = await GatherLiveStateAsync(
			manifest, installedObjects, baselines, wellKnown, configureAnswers, crossPackageObjids, cancellationToken);

		return new PackagePlanInputs(
			manifest, installed, installedObjects, baselines, allInstalled, otherManaged, live,
			wellKnown, configureAnswers, crossPackageObjids, structureBaselines, RunningPlugins(manifest))
		{
			StaffLevelSet = await StaffLevelSetAsync(manifest, cancellationToken)
		};
	}

	/// <summary>The game's set of staff roles, which a <c>privilege:</c> resolves against; read only when the manifest has one.</summary>
	private async Task<string> StaffLevelSetAsync(PackageManifest manifest, CancellationToken cancellationToken)
		=> manifest.Objects.Any(spec => spec.Privilege is not null)
			? await StaffLevels.CurrentSetAsync(mediator, Roles, cancellationToken)
			: StaffLevelSets.SharpMUSH;

	/// <summary>
	/// Deserializes persisted structure baselines into the plan engine's input
	/// map, normalizing lock-type and attribute keys to case-insensitive so the
	/// three-way merge lines up regardless of stored casing.
	/// </summary>
	private static IReadOnlyDictionary<string, PackageStructureBaseline> DeserializeStructureBaselines(
		IReadOnlyList<ManagedStructureRecord> records)
	{
		var result = new Dictionary<string, PackageStructureBaseline>(StringComparer.Ordinal);
		foreach (var record in records)
		{
			var parsed = JsonSerializer.Deserialize<PackageStructureBaseline>(record.StructureJson, SnapshotJson);
			result[record.Objid] = parsed is null
				? PackageStructureBaseline.Empty
				: parsed with
				{
					// Fold rather than copy: a baseline written before lock names were canonical can
					// hold two spellings of one lock, which a case-insensitive copy would throw on.
					Locks = LockNames.Fold(parsed.Locks),
					AttributeFlags = parsed.AttributeFlags.ToDictionary(
						kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase)
				};
		}

		return result;
	}

	private async Task<LivePackageState> GatherLiveStateAsync(
		PackageManifest manifest,
		IReadOnlyList<PackageObjectRecord> installedObjects,
		IReadOnlyList<ManagedAttributeRecord> baselines,
		IReadOnlyDictionary<string, string> wellKnown,
		IReadOnlyDictionary<string, string> configureAnswers,
		IReadOnlyDictionary<string, string> crossPackageObjids,
		CancellationToken cancellationToken)
	{
		// Attributes of interest per objid: everything this package manages
		// plus everything the manifest would set on already-installed objects.
		var attrsByObjid = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
		void Want(string objid, string attribute)
		{
			if (!attrsByObjid.TryGetValue(objid, out var set))
			{
				attrsByObjid[objid] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			}

			set.Add(attribute);
		}

		foreach (var baseline in baselines)
		{
			Want(baseline.Objid, baseline.Attribute);
		}

		var installedByRef = installedObjects.ToDictionary(o => o.Ref, StringComparer.Ordinal);
		var orphanObjids = installedObjects.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);
		var attachObjids = new List<string>();
		foreach (var obj in manifest.Objects)
		{
			// Attach objects (decision 20.3): resolve the existing target and
			// read the attributes the manifest manages on it.
			if (obj.Target is not null)
			{
				var targetObjid = obj.Target switch
				{
					{ Kind: PackageRefKind.WellKnown } => wellKnown.GetValueOrDefault(obj.Target.Name),
					{ Kind: PackageRefKind.Configure } => configureAnswers.GetValueOrDefault(obj.Target.Name),
					{ Kind: PackageRefKind.Internal, Package: not null } =>
						crossPackageObjids.GetValueOrDefault($"{obj.Target.Package}/{obj.Target.Name}"),
					_ => null
				};
				if (targetObjid is null)
				{
					continue;
				}

				attachObjids.Add(targetObjid);
				foreach (var attrName in obj.Attributes.Keys)
				{
					Want(targetObjid, attrName);
				}

				foreach (var reference in PackageRefIndirection.RefsUsedIn(obj, obj.IsAttach ? manifest.Name : null))
				{
					Want(targetObjid, PackageRefIndirection.AttributeNameFor(reference, obj.IsAttach ? manifest.Name : null));
				}

				continue;
			}

			var record = installedByRef.GetValueOrDefault(obj.Ref)
				?? obj.PreviousRefs.Select(r => installedByRef.GetValueOrDefault(r)).FirstOrDefault(r => r is not null);
			if (record is null)
			{
				continue;
			}

			orphanObjids.Remove(record.Objid);
			foreach (var attrName in obj.Attributes.Keys)
			{
				Want(record.Objid, attrName);
			}

			// Engine-managed ref attrs (decision 20.21) — the plan engine
			// three-way-compares them like any other managed attribute.
			foreach (var reference in PackageRefIndirection.RefsUsedIn(obj, obj.IsAttach ? manifest.Name : null))
			{
				Want(record.Objid, PackageRefIndirection.AttributeNameFor(reference, obj.IsAttach ? manifest.Name : null));
			}
		}

		var states = new Dictionary<string, LiveObjectState>(StringComparer.Ordinal);
		foreach (var objid in installedObjects.Select(o => o.Objid)
			.Concat(baselines.Select(b => b.Objid))
			.Concat(attachObjids)
			.Distinct())
		{
			states[objid] = await ReadLiveObjectAsync(
				objid,
				attrsByObjid.GetValueOrDefault(objid) ?? [],
				checkContents: orphanObjids.Contains(objid),
				cancellationToken);
		}

		return new LivePackageState(states);
	}

	private async Task<LiveObjectState> ReadLiveObjectAsync(
		string objid, IReadOnlyCollection<string> attributes, bool checkContents, CancellationToken cancellationToken)
	{
		if (HelperFunctions.ParseDbRef(objid) is not DBRef dbref)
		{
			return new LiveObjectState(objid, false, "", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
		}

		if (await database.GetObjectNodeAsync(dbref, cancellationToken) is not AnySharpObject known)
		{
			return new LiveObjectState(objid, false, "", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
		}

		var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var attributeFlags = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
		foreach (var attribute in attributes)
		{
			var leaf = await attributeStore
				.GetAttributeAsync(dbref, await StoredPathAsync(dbref, attribute, cancellationToken), cancellationToken)
				.LastOrDefaultAsync(cancellationToken);
			if (leaf is not null)
			{
				values[attribute] = leaf.Value.ToPlainText();
				attributeFlags[attribute] = leaf.Flags.Select(f => f.Name).ToList();
			}
		}

		var hasContents = checkContents
			&& await navigation.GetContentRefsAsync(dbref, cancellationToken).AnyAsync(cancellationToken);

		// Full live object structure for the three-way structure merge.
		var sharpObject = known.Object();
		var flags = (await sharpObject.ReadOwnFlagNamesAsync(cancellationToken)).ToList();
		var powers = (await sharpObject.ReadOwnPowerNamesAsync(cancellationToken)).ToList();
		var locks = sharpObject.Locks.ToDictionary(
			kv => kv.Key, kv => kv.Value.LockString, StringComparer.OrdinalIgnoreCase);

		var roles = (await sharpObject.Grants.WithCancellation(cancellationToken)).Roles
			.Where(held => held.Source == RoleSource.Object)
			.Select(held => held.Role.Slug)
			.ToList();

		return new LiveObjectState(objid, true, sharpObject.Name, values, hasContents, flags, powers, locks, attributeFlags)
		{
			Roles = roles
		};
	}

	private async Task<IReadOnlyDictionary<string, string>> BuildWellKnownMapAsync(CancellationToken cancellationToken)
	{
		var options = configuration.CurrentValue.Database;
		var map = new Dictionary<string, string>(StringComparer.Ordinal);

		async Task AddAsync(string name, uint? number, uint fallback)
		{
			if (await database.GetObjectNodeAsync(new DBRef((int)(number ?? fallback)), cancellationToken) is AnySharpObject node)
			{
				map[name] = node.Object().DBRef.ToString();
			}
		}

		await AddAsync(WellKnownRefs.RoomZero, 0, 0);
		await AddAsync(WellKnownRefs.God, 1, 1);
		await AddAsync(WellKnownRefs.MasterRoom, options.MasterRoom, 2);
		await AddAsync(WellKnownRefs.PlayerStart, options.PlayerStart, 0);
		await AddAsync(WellKnownRefs.PackageManager, options.PackageManager, DatabaseOptions.SeededPackageManager);

		// http_handler and event_handler are optional (nullable, no fixed fallback) — only
		// mapped when configured, so a package targeting {{$http_handler}} or
		// {{$event_handler}} on a game without one fails to resolve rather than guessing a
		// dbref.
		if (options.HttpHandler is > 0)
		{
			await AddAsync(WellKnownRefs.HttpHandler, options.HttpHandler, options.HttpHandler.Value);
		}

		if (options.EventHandler is > 0)
		{
			await AddAsync(WellKnownRefs.EventHandler, options.EventHandler, options.EventHandler.Value);
		}

		// Optional in the same way: a game may turn its Ancestor Player off.
		if (options.AncestorPlayer is > 0)
		{
			await AddAsync(WellKnownRefs.AncestorPlayer, options.AncestorPlayer, options.AncestorPlayer.Value);
		}

		return map;
	}
}
