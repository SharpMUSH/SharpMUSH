using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Unit tests for the pure plan engine (decisions 20.7, 20.15, 20.20):
/// the three-way truth table, delete/rename classification, dependency and
/// conflict checks, and $command collision detection. No database required.
/// </summary>
public class PackagePlanServiceTests
{
	private readonly PackagePlanService _service = new();
	private readonly PackageManifestService _manifests = new();

	private static readonly DateTimeOffset Anchor = new(2026, 6, 12, 12, 0, 0, TimeSpan.Zero);

	private PackageManifest Parse(string yaml) => _manifests.ParseManifest(yaml) switch
	{
		ParsedPackageManifest parsed => parsed.Manifest,
		PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
	};

	private static InstalledPackageRecord Installed(string id, string version = "1.0.0") => new(
		id, version, "https://example.com/repo", $"{id}/", "commit-1", "main", Anchor, 1);

	private static LiveObjectState LiveObject(string objid, string name, params (string Attr, string Value)[] attrs) => new(
		objid, true, name,
		attrs.ToDictionary(a => a.Attr, a => a.Value, StringComparer.OrdinalIgnoreCase));

	private static PackagePlanInputs Inputs(
		PackageManifest manifest,
		InstalledPackageRecord? installed = null,
		IReadOnlyList<PackageObjectRecord>? installedObjects = null,
		IReadOnlyList<ManagedAttributeRecord>? baselines = null,
		IReadOnlyList<InstalledPackageRecord>? allInstalled = null,
		IReadOnlyList<ManagedAttributeRecord>? otherManaged = null,
		LivePackageState? live = null,
		IReadOnlyDictionary<string, string>? configure = null,
		IReadOnlyDictionary<string, PackageStructureBaseline>? structureBaselines = null,
		IReadOnlySet<string>? runningPlugins = null) => new(
		manifest,
		installed,
		installedObjects ?? [],
		baselines ?? [],
		allInstalled ?? (installed is null ? [] : [installed]),
		otherManaged ?? [],
		live ?? LivePackageState.Empty,
		new Dictionary<string, string> { ["room_zero"] = "#0:0" },
		configure ?? new Dictionary<string, string>(),
		new Dictionary<string, string>(),
		structureBaselines,
		runningPlugins);

	private const string SimpleManifest =
		"""
		package: probe
		version: "1.1"
		objects:
		  - ref: a
		    type: thing
		    name: Thing A
		    attributes:
		      FN_X: "value-new"
		""";

	[Test]
	public async Task AttachedRefUpgrade_RequiresChoiceForAmbiguousLegacyValue()
	{
		var manifest = Parse("""
			package: probe
			version: "1.1"
			objects:
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      SRC: "{{$god}}"
			""");
		var inputs = Inputs(manifest, installed: Installed("probe"),
			baselines: [new ManagedAttributeRecord("probe", "#0:0", "PM`REFS`GOD", "#1:0", "hash", "1.0")],
			live: new LivePackageState(new Dictionary<string, LiveObjectState>
			{
				["#0:0"] = LiveObject("#0:0", "Room", ("PM`REFS`GOD", "#99:0"))
			})) with
		{ WellKnownObjids = new Dictionary<string, string> { ["room_zero"] = "#0:0", ["god"] = "#1:0" } };
		var changes = _service.ComputeChangeset(inputs);
		var migrated = changes.Attributes.Single(a => a.Attribute == "PM`ATTACHED_REFS`PROBE`GOD");
		await Assert.That(migrated.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(migrated.PreviousAttribute).IsEqualTo("PM`REFS`GOD");
		await Assert.That(migrated.LiveValue).IsEqualTo("#99:0");
		await Assert.That(migrated.NewValue).IsEqualTo("#1:0");
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`REFS`GOD").Action)
			.IsEqualTo(PackageAttributeAction.RemoveBaseline);
	}

	[Test]
	public async Task EmptyManagedWellKnownRef_IsRepairedButConfigureAndNonemptyRepointsSurvive()
	{
		var manifest = Parse("""
			package: probe
			version: "1.1"
			configure:
			  greeting:
			    label: Greeting
			objects:
			  - ref: a
			    type: thing
			    name: Ref Probe
			    attributes:
			      FN_X: "{{$package_manager}} {{$god}} {{?greeting}}"
			""");
		var inputs = Inputs(manifest, installed: Installed("probe"),
			installedObjects: [new PackageObjectRecord("probe", "a", "#10:1", "thing")],
			baselines:
			[
				new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`PACKAGE_MANAGER", "#7:0", "h", "1.0"),
				new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`GOD", "#1:0", "h", "1.0"),
				new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`GREETING", "hello", "h", "1.0")
			],
			live: new LivePackageState(new Dictionary<string, LiveObjectState>
			{
				["#10:1"] = LiveObject("#10:1", "Ref Probe", ("PM`REFS`PACKAGE_MANAGER", ""),
					("PM`REFS`GOD", "#99:0"), ("PM`REFS`GREETING", ""))
			}), configure: new Dictionary<string, string> { ["greeting"] = "hello" }) with
		{ WellKnownObjids = new Dictionary<string, string> { ["package_manager"] = "#7:0", ["god"] = "#1:0" } };
		var changes = _service.ComputeChangeset(inputs);
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`REFS`PACKAGE_MANAGER").Action)
			.IsEqualTo(PackageAttributeAction.AutoUpgrade);
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`REFS`GOD").Action)
			.IsEqualTo(PackageAttributeAction.KeepLocal);
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`REFS`GREETING").Action)
			.IsEqualTo(PackageAttributeAction.KeepLocal);
	}

	[Test]
	public async Task AttachedCode_ScopesEveryRefKindAndCrossPackageDependency()
	{
		var manifest = Parse("""
			package: probe
			version: "1.0"
			depends:
			  - provider: ">=1.0"
			configure:
			  setting:
			    label: Setting
			objects:
			  - ref: own
			    type: thing
			    name: Own
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      SRC: "{{own}} {{?setting}} {{$god}} {{provider/remote}}"
			""");
		var changes = _service.ComputeChangeset(Inputs(manifest,
			allInstalled: [Installed("provider")], configure: new Dictionary<string, string> { ["setting"] = "answer" }) with
		{
			WellKnownObjids = new Dictionary<string, string> { ["room_zero"] = "#0:0", ["god"] = "#1:0" },
			CrossPackageObjids = new Dictionary<string, string> { ["provider/remote"] = "#99:0" }
		});
		await Assert.That(changes.IsBlocked).IsFalse();
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "SRC").NewValue).IsEqualTo(
			"[v(PM`ATTACHED_REFS`PROBE`OWN)] [v(PM`ATTACHED_REFS`PROBE`SETTING)] [v(PM`ATTACHED_REFS`PROBE`GOD)] [v(PM`ATTACHED_REFS`PROBE`PROVIDER`REMOTE)]");
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`ATTACHED_REFS`PROBE`SETTING").NewValue).IsEqualTo("answer");
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`ATTACHED_REFS`PROBE`GOD").NewValue).IsEqualTo("#1:0");
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`ATTACHED_REFS`PROBE`PROVIDER`REMOTE").NewValue).IsEqualTo("#99:0");
	}

	[Test]
	public async Task OwnedRefRemoval_IsNotMistakenForLegacyAttachmentOnSameObject()
	{
		var manifest = Parse("""
			package: probe
			version: "1.1"
			configure:
			  target:
			    label: Target
			objects:
			  - ref: own
			    type: thing
			    name: Own
			    attributes:
			      FN_OWN: "no longer uses a ref"
			  - ref: registration
			    target: "{{?target}}"
			    attributes:
			      SRC: "attached code without refs"
			""");
		var changes = _service.ComputeChangeset(Inputs(manifest, installed: Installed("probe"),
			installedObjects: [new PackageObjectRecord("probe", "own", "#10:1", "thing")],
			baselines: [new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`ROOM_ZERO", "#0:0", "h", "1.0")],
			live: new LivePackageState(new Dictionary<string, LiveObjectState>
			{
				["#10:1"] = LiveObject("#10:1", "Own", ("PM`REFS`ROOM_ZERO", "#99:0"))
			}), configure: new Dictionary<string, string> { ["target"] = "#10:1" }));
		var removed = changes.Attributes.Single(a => a.Attribute == "PM`REFS`ROOM_ZERO");
		await Assert.That(removed.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(removed.Conflict).IsEqualTo(PackageConflictKind.ModifyDelete);
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	[Arguments(true, true)]
	public async Task RemovedLegacyRef_RemainsAvailableToLocallyEditedAttachedCode(bool ownsTarget, bool removeAttachment)
	{
		var manifest = Parse("""
			package: probe
			version: "1.1"
			objects:
			  - ref: own
			    type: thing
			    name: Own
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      SRC: "replacement no longer uses a ref"
			""");
		if (removeAttachment)
		{
			manifest = manifest with { Objects = manifest.Objects.Where(o => !o.IsAttach).ToList() };
		}
		var changes = _service.ComputeChangeset(Inputs(manifest, installed: Installed("probe"),
			installedObjects: ownsTarget ? [new PackageObjectRecord("probe", "own", "#0:0", "thing")] : [],
			baselines:
			[
				new ManagedAttributeRecord("probe", "#0:0", "SRC", "[v(PM`REFS`GOD)]", "h", "1.0"),
				new ManagedAttributeRecord("probe", "#0:0", "PM`REFS`GOD", "#1:0", "h", "1.0")
			],
			live: new LivePackageState(new Dictionary<string, LiveObjectState>
			{
				["#0:0"] = LiveObject("#0:0", "Own", ("SRC", "local [v(PM`REFS`GOD)]"), ("PM`REFS`GOD", "#1:0"))
			})));
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "SRC").Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(changes.Attributes.Single(a => a.Attribute == "PM`REFS`GOD").Action).IsEqualTo(PackageAttributeAction.RemoveBaseline);
	}

	#region Fresh install

	[Test]
	public async Task FreshInstall_CreatesEverything()
	{
		var changeset = _service.ComputeChangeset(Inputs(Parse(SimpleManifest)));

		await Assert.That(changeset.Kind).IsEqualTo(PackageRevisionKind.Install);
		await Assert.That(changeset.FromVersion).IsNull();
		await Assert.That(changeset.IsBlocked).IsFalse();
		await Assert.That(changeset.Objects.Single().Action).IsEqualTo(PackageObjectAction.Create);
		var attr = changeset.Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Create);
		await Assert.That(attr.NewValue).IsEqualTo("value-new");
	}

	[Test]
	public async Task FreshInstall_CodeIndirects_RefAttrSynthesized()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.0"
			objects:
			  - ref: a
			    type: thing
			    name: A
			    attributes:
			      FN_X: "u({{b}}/FN_Y)"
			  - ref: b
			    type: thing
			    name: B
			""");

		var changeset = _service.ComputeChangeset(Inputs(manifest));

		// Code never carries dbrefs or tokens — it recalls via v(PM`REFS`...).
		var code = changeset.Attributes.Single(a => a.Attribute == "FN_X");
		await Assert.That(code.NewValue).IsEqualTo("u([v(PM`REFS`B)]/FN_Y)");
		await Assert.That(code.RequiresApplyResolution).IsFalse();

		// The engine-managed ref attr carries the (apply-time) resolution.
		var refAttr = changeset.Attributes.Single(a => a.Attribute == "PM`REFS`B");
		await Assert.That(refAttr.Action).IsEqualTo(PackageAttributeAction.Create);
		await Assert.That(refAttr.NewValue).IsEqualTo("{{b}}");
		await Assert.That(refAttr.RequiresApplyResolution).IsTrue();
		await Assert.That(changeset.Notes.Any(n => n.Contains("apply time"))).IsTrue();
	}

	[Test]
	public async Task RepointedRefAttr_SurvivesUpgrade_AsKeepLocal()
	{
		// The point of decision 20.21: a user re-points PM`REFS`B locally; the
		// package's own resolution is unchanged, so the re-point is preserved.
		var manifest = Parse(
			"""
			package: probe
			version: "1.1"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    attributes:
			      FN_X: "u({{b}}/FN_Y)"
			  - ref: b
			    type: thing
			    name: Thing B
			""");
		var installed = Installed("probe");
		var installedObjects = new[]
		{
			new PackageObjectRecord("probe", "a", "#10:1", "thing"),
			new PackageObjectRecord("probe", "b", "#20:5", "thing")
		};
		var baselines = new[]
		{
			new ManagedAttributeRecord("probe", "#10:1", "FN_X", "u([v(PM`REFS`B)]/FN_Y)", "h1", "1.0.0"),
			new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`B", "#20:5", "h2", "1.0.0")
		};
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A",
				("FN_X", "u([v(PM`REFS`B)]/FN_Y)"), ("PM`REFS`B", "#99:9")), // user re-pointed!
			["#20:5"] = LiveObject("#20:5", "Thing B")
		});

		var changeset = _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, baselines, live: live));

		var refAttr = changeset.Attributes.Single(a => a.Attribute == "PM`REFS`B");
		await Assert.That(refAttr.Action).IsEqualTo(PackageAttributeAction.KeepLocal);
		await Assert.That(refAttr.LiveValue).IsEqualTo("#99:9");
		await Assert.That(changeset.Attributes.Single(a => a.Attribute == "FN_X").Action)
			.IsEqualTo(PackageAttributeAction.NoChange);
	}

	#endregion

	#region Attach mode (decision 20.3)

	[Test]
	public async Task AttachObject_ManagesAttrsOnExistingTarget_NoCreateNoDelete()
	{
		var manifest = Parse(
			"""
			package: hooks
			version: "1.0"
			objects:
			  - ref: handler
			    target: "{{$http_handler}}"
			    attributes:
			      GET: |-
			        think routed
			""");

		// http_handler well-known resolves to an existing live object #4.
		var inputs = new PackagePlanInputs(
			manifest, null, [], [], [], [],
			new LivePackageState(new Dictionary<string, LiveObjectState>
			{
				["#4:7"] = new("#4:7", true, "HTTP Handler", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
			}),
			new Dictionary<string, string> { ["room_zero"] = "#0:0", ["http_handler"] = "#4:7" },
			new Dictionary<string, string>(),
			new Dictionary<string, string>());

		var changeset = _service.ComputeChangeset(inputs);

		var objchange = changeset.Objects.Single();
		await Assert.That(objchange.Action).IsEqualTo(PackageObjectAction.Attach);
		await Assert.That(objchange.Objid).IsEqualTo("#4:7");
		await Assert.That(changeset.Objects.Any(o => o.Action == PackageObjectAction.Create)).IsFalse();

		var attr = changeset.Attributes.Single(a => a.Attribute == "GET");
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Create);
		await Assert.That(attr.Objid).IsEqualTo("#4:7");
		await Assert.That(attr.NewValue).IsEqualTo("think routed");
	}

	#endregion

	#region Three-way truth table

	private PackageChangeset UpgradeWith(string? baseValue, string? liveValue, string newValue = "value-new")
	{
		var manifest = Parse(SimpleManifest.Replace("value-new", newValue));
		var installed = Installed("probe");
		var installedObjects = new[] { new PackageObjectRecord("probe", "a", "#10:1", "thing") };
		var baselines = baseValue is null
			? []
			: new[] { new ManagedAttributeRecord("probe", "#10:1", "FN_X", baseValue, "hash", "1.0.0") };
		var liveAttrs = liveValue is null
			? Array.Empty<(string, string)>()
			: [("FN_X", liveValue)];
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A", liveAttrs)
		});

		return _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, baselines, live: live));
	}

	[Test]
	public async Task Table_AllUnchanged_NoChange()
	{
		var attr = UpgradeWith("same", "same", "same").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.NoChange);
	}

	[Test]
	public async Task Table_PackageChanged_UserDidNot_AutoUpgrade()
	{
		var attr = UpgradeWith("old", "old").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.AutoUpgrade);
		await Assert.That(attr.BaseValue).IsEqualTo("old");
		await Assert.That(attr.LiveValue).IsEqualTo("old");
		await Assert.That(attr.NewValue).IsEqualTo("value-new");
	}

	[Test]
	public async Task Table_UserChanged_PackageDidNot_KeepLocal()
	{
		var attr = UpgradeWith("value-new", "customized").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.KeepLocal);
	}

	[Test]
	public async Task Table_BothChangedOnDifferentLines_Merges()
	{
		var attr = UpgradeWith("a\nb\nc", "A\nb\nc", "a\\nb\\nC").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Merge);
		await Assert.That(attr.Conflict).IsNull();
		await Assert.That(attr.MergedValue).IsEqualTo("A\nb\nC");
		await Assert.That(attr.IsLocalEdit).IsTrue();
	}

	[Test]
	public async Task Table_BothChangedTheSameLine_ConflictCarriesTheMarkedMerge()
	{
		var attr = UpgradeWith("a\nb", "a\nmine", "a\\ntheirs").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(attr.Conflict).IsEqualTo(PackageConflictKind.ModifyModify);
		await Assert.That(attr.MergedValue).IsEqualTo("a\n<<<<<<< game\nmine\n=======\ntheirs\n>>>>>>> package");
	}

	[Test]
	public async Task Table_BothChangedAOneLineValue_ConflictWithoutAMerge()
	{
		var attr = UpgradeWith("old", "customized").Attributes.Single();
		await Assert.That(attr.MergedValue).IsNull();
	}

	[Test]
	public async Task LocalEdits_AreWhatTheGameChanged()
	{
		await Assert.That(UpgradeWith("value-new", "customized").Attributes.Single().IsLocalEdit).IsTrue();
		await Assert.That(UpgradeWith("old", "customized").Attributes.Single().IsLocalEdit).IsTrue();
		await Assert.That(UpgradeWith("old", "old").Attributes.Single().IsLocalEdit).IsFalse();
		await Assert.That(UpgradeWith("same", "same", "same").Attributes.Single().IsLocalEdit).IsFalse();
	}

	[Test]
	public async Task Table_BothChanged_Conflict_WithAllThreePanes()
	{
		var attr = UpgradeWith("old", "customized").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(attr.Conflict).IsEqualTo(PackageConflictKind.ModifyModify);
		await Assert.That(attr.BaseValue).IsEqualTo("old");
		await Assert.That(attr.LiveValue).IsEqualTo("customized");
		await Assert.That(attr.NewValue).IsEqualTo("value-new");
	}

	[Test]
	public async Task Table_BothChangedToSameValue_NoChange()
	{
		var attr = UpgradeWith("old", "value-new").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.NoChange);
	}

	[Test]
	public async Task Table_UserDeleted_PackageUnchanged_KeepLocal()
	{
		var attr = UpgradeWith("value-new", liveValue: null).Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.KeepLocal);
		await Assert.That(attr.LiveValue).IsNull();
	}

	[Test]
	public async Task Table_UserDeleted_PackageChanged_DeleteModifyConflict()
	{
		var attr = UpgradeWith("old", liveValue: null).Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(attr.Conflict).IsEqualTo(PackageConflictKind.DeleteModify);
	}

	[Test]
	public async Task Table_Unmanaged_LiveMatches_Adopt()
	{
		var attr = UpgradeWith(baseValue: null, "value-new").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Adopt);
	}

	[Test]
	public async Task Table_Unmanaged_LiveDiffers_AddAddConflict()
	{
		var attr = UpgradeWith(baseValue: null, "someone elses code").Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(attr.Conflict).IsEqualTo(PackageConflictKind.AddAdd);
	}

	[Test]
	public async Task Table_Unmanaged_LiveAbsent_Create()
	{
		var attr = UpgradeWith(baseValue: null, liveValue: null).Attributes.Single();
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Create);
	}

	#endregion

	#region Attribute deletions (attr removed from new version)

	private PackageChangeset DroppedAttrChangeset(string? liveValue, IReadOnlyList<ManagedAttributeRecord>? otherManaged = null)
	{
		// New version no longer carries FN_GONE.
		var manifest = Parse(SimpleManifest);
		var installed = Installed("probe");
		var installedObjects = new[] { new PackageObjectRecord("probe", "a", "#10:1", "thing") };
		var baselines = new[]
		{
			new ManagedAttributeRecord("probe", "#10:1", "FN_X", "value-new", "h1", "1.0.0"),
			new ManagedAttributeRecord("probe", "#10:1", "FN_GONE", "base-gone", "h2", "1.0.0")
		};
		var liveAttrs = new List<(string, string)> { ("FN_X", "value-new") };
		if (liveValue is not null)
		{
			liveAttrs.Add(("FN_GONE", liveValue));
		}

		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A", liveAttrs.ToArray())
		});

		return _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, baselines, otherManaged: otherManaged, live: live));
	}

	[Test]
	public async Task Dropped_Unmodified_Delete()
	{
		var attr = DroppedAttrChangeset("base-gone").Attributes.Single(a => a.Attribute == "FN_GONE");
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Delete);
	}

	[Test]
	public async Task Dropped_LocallyModified_ModifyDeleteConflict()
	{
		var attr = DroppedAttrChangeset("customized").Attributes.Single(a => a.Attribute == "FN_GONE");
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.Conflict);
		await Assert.That(attr.Conflict).IsEqualTo(PackageConflictKind.ModifyDelete);
		await Assert.That(attr.LiveValue).IsEqualTo("customized");
	}

	[Test]
	[Arguments("base-gone")]
	[Arguments("edited locally")]
	public async Task Dropped_ManagedByAnotherPackage_KeepsTheAttribute(string liveValue)
	{
		var attr = DroppedAttrChangeset(liveValue,
				[new ManagedAttributeRecord("other", "#10:1", "FN_GONE", "base-gone", "h3", "1.0.0")])
			.Attributes.Single(a => a.Attribute == "FN_GONE");
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.RemoveBaseline);
	}

	[Test]
	public async Task Dropped_AlreadyGoneLive_RemoveBaseline()
	{
		var attr = DroppedAttrChangeset(null).Attributes.Single(a => a.Attribute == "FN_GONE");
		await Assert.That(attr.Action).IsEqualTo(PackageAttributeAction.RemoveBaseline);
	}

	#endregion

	#region Objects: rename, delete, recreate, metadata

	[Test]
	public async Task Rename_KeepsDbref_NeverDestroyCreate()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "2.0"
			objects:
			  - ref: bbs_core
			    type: thing
			    name: BBS Core
			    previous_refs: [bbs_parent]
			    attributes:
			      FN_X: "kept"
			""");
		var installed = Installed("probe");
		var installedObjects = new[] { new PackageObjectRecord("probe", "bbs_parent", "#20:5", "thing") };
		var baselines = new[] { new ManagedAttributeRecord("probe", "#20:5", "FN_X", "kept", "h", "1.0.0") };
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#20:5"] = LiveObject("#20:5", "BBS Core", ("FN_X", "kept"))
		});

		var changeset = _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, baselines, live: live));

		var obj = changeset.Objects.Single();
		await Assert.That(obj.Action).IsEqualTo(PackageObjectAction.Rename);
		await Assert.That(obj.Objid).IsEqualTo("#20:5");
		await Assert.That(obj.RenamedFromRef).IsEqualTo("bbs_parent");
		// Baselines keyed by objid still line up across the rename.
		await Assert.That(changeset.Attributes.Single().Action).IsEqualTo(PackageAttributeAction.NoChange);
	}

	[Test]
	public async Task RemovedObject_Delete_WithContentsWarning()
	{
		var manifest = Parse(SimpleManifest);
		var installed = Installed("probe");
		var installedObjects = new[]
		{
			new PackageObjectRecord("probe", "a", "#10:1", "thing"),
			new PackageObjectRecord("probe", "old_room", "#11:1", "room")
		};
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A", ("FN_X", "value-new")),
			["#11:1"] = LiveObject("#11:1", "Old Room") with { HasContents = true }
		});

		var changeset = _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, live: live));

		var deleted = changeset.Objects.Single(o => o.Ref == "old_room");
		await Assert.That(deleted.Action).IsEqualTo(PackageObjectAction.Delete);
		await Assert.That(deleted.Objid).IsEqualTo("#11:1");
		await Assert.That(changeset.Notes.Any(n => n.Contains("contains objects"))).IsTrue();
	}

	[Test]
	public async Task DestroyedOutOfBand_RecreateMissing()
	{
		var manifest = Parse(SimpleManifest);
		var installed = Installed("probe");
		var installedObjects = new[] { new PackageObjectRecord("probe", "a", "#10:1", "thing") };

		var changeset = _service.ComputeChangeset(Inputs(manifest, installed, installedObjects));

		await Assert.That(changeset.Objects.Single().Action).IsEqualTo(PackageObjectAction.RecreateMissing);
		await Assert.That(changeset.Notes.Any(n => n.Contains("destroyed outside"))).IsTrue();
	}

	/// <summary>The package calls the object "Thing A"; <paramref name="recorded"/> is the name it gave it last time.</summary>
	private PackageChangeset PlanName(string live, string? recorded, string manifest = SimpleManifest) =>
		_service.ComputeChangeset(Inputs(
			Parse(manifest), Installed("probe"), [new PackageObjectRecord("probe", "a", "#10:1", "thing")],
			live: new LivePackageState(new Dictionary<string, LiveObjectState> { ["#10:1"] = LiveObject("#10:1", live) }),
			structureBaselines: new Dictionary<string, PackageStructureBaseline>
			{
				["#10:1"] = PackageStructureBaseline.Empty with { Name = recorded }
			}));

	[Test]
	public async Task NameTheGameLeftAlone_TakesThePackagesNewName()
	{
		var obj = PlanName(live: "Old Name", recorded: "Old Name").Objects.Single();

		await Assert.That(obj.Action).IsEqualTo(PackageObjectAction.UpdateMetadata);
		await Assert.That(obj.Name).IsEqualTo("Thing A");
		await Assert.That(obj.MetadataDiffs!.Single()).IsEqualTo("name: 'Old Name' -> 'Thing A'");
	}

	[Test]
	[Arguments("Thing A")]
	[Arguments("Old Name")]
	[Arguments(null)]
	public async Task NameTheGameChanged_IsKept(string? recorded)
	{
		var changeset = PlanName(live: "Renamed By Hand", recorded);

		var obj = changeset.Objects.Single();
		await Assert.That(obj.Action).IsEqualTo(PackageObjectAction.NoChange);
		await Assert.That(obj.Name).IsEqualTo("Renamed By Hand");
		await Assert.That(obj.MetadataDiffs!.Count).IsEqualTo(0);
		await Assert.That(changeset.Notes.Single(n => n.Contains("keeps its name"))).Contains("'Renamed By Hand'").And.Contains("'Thing A'");
	}

	[Test]
	public async Task NameWithExitAliases_IsComparedWithoutThem()
	{
		var changeset = PlanName(live: "Thing A", recorded: "Thing A", SimpleManifest.Replace("name: Thing A", "name: Thing A;a;ta"));

		await Assert.That(changeset.Objects.Single().Action).IsEqualTo(PackageObjectAction.NoChange);
		await Assert.That(changeset.Notes.Any(n => n.Contains("keeps its name"))).IsFalse();
	}

	[Test]
	[Arguments("Old Name", "Thing A", 1)]
	[Arguments("Renamed By Hand", "Renamed By Hand", 0)]
	public async Task NameOfAnObjectWithANewRef_FollowsTheSameRule(string live, string expected, int diffs)
	{
		var obj = PlanName(live, recorded: "Old Name",
			SimpleManifest.Replace("- ref: a", "- ref: b\n    previous_refs: [a]")).Objects.Single();

		await Assert.That(obj.Action).IsEqualTo(PackageObjectAction.Rename);
		await Assert.That(obj.Name).IsEqualTo(expected);
		await Assert.That(obj.MetadataDiffs!.Count).IsEqualTo(diffs);
	}

	#endregion

	#region Dependencies & conflicts

	[Test]
	public async Task MissingDependency_Blocks_AndCarriesSourceHint()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.0"
			depends:
			  - package: who-where
			    version: ">=1.0"
			    source:
			      repo: https://github.com/SharpMUSH/SharpMUSH-Packages
			      path: who-where/
			objects:
			  - ref: a
			    type: thing
			    name: A
			""");

		var changeset = _service.ComputeChangeset(Inputs(manifest));

		await Assert.That(changeset.IsBlocked).IsTrue();
		var issue = changeset.DependencyIssues.Single();
		await Assert.That(issue.PackageId).IsEqualTo("who-where");
		await Assert.That(issue.InstalledVersion).IsNull();
		await Assert.That(issue.Source!.Repo).Contains("SharpMUSH-Packages");
	}

	[Test]
	public async Task VersionMismatch_Blocks_SatisfiedDependency_DoesNot()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.0"
			depends:
			  - who-where: ">=2.0"
			objects:
			  - ref: a
			    type: thing
			    name: A
			""");

		var tooOld = _service.ComputeChangeset(Inputs(manifest, allInstalled: [Installed("who-where", "1.2.0")]));
		await Assert.That(tooOld.IsBlocked).IsTrue();
		await Assert.That(tooOld.DependencyIssues.Single().InstalledVersion).IsEqualTo("1.2.0");

		var satisfied = _service.ComputeChangeset(Inputs(manifest, allInstalled: [Installed("who-where", "2.1.0")]));
		await Assert.That(satisfied.IsBlocked).IsFalse();
	}

	/// <summary>
	/// A package that calls into a plugin installs only while the plugin runs: without it, its commands and functions
	/// would call into nothing.
	/// </summary>
	[Test]
	public async Task PluginNotRunning_Blocks_RunningPlugin_DoesNot()
	{
		var manifest = Parse(
			"""
			format: 1.7
			package: probe
			version: "1.0"
			plugins: [scene]
			objects:
			  - ref: a
			    type: thing
			    name: A
			""");

		var absent = _service.ComputeChangeset(Inputs(manifest));
		await Assert.That(absent.IsBlocked).IsTrue();
		var issue = absent.DependencyIssues.Single();
		await Assert.That(issue.IsPlugin).IsTrue();
		await Assert.That(issue.PackageId).IsEqualTo("scene");

		var otherPlugin = _service.ComputeChangeset(Inputs(manifest, runningPlugins: new HashSet<string> { "discord" }));
		await Assert.That(otherPlugin.IsBlocked).IsTrue();

		var running = _service.ComputeChangeset(Inputs(manifest,
			runningPlugins: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Scene" }));
		await Assert.That(running.IsBlocked).IsFalse();
	}

	[Test]
	public async Task InstalledConflict_Blocks_EvenForPrereleaseVersions()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.0"
			conflicts:
			  - legacy-bbs
			objects:
			  - ref: a
			    type: thing
			    name: A
			""");

		var changeset = _service.ComputeChangeset(Inputs(
			manifest, allInstalled: [Installed("legacy-bbs", "0.9.0-beta")]));

		await Assert.That(changeset.IsBlocked).IsTrue();
		await Assert.That(changeset.DependencyIssues.Single().IsConflict).IsTrue();
	}

	#endregion

	#region $command collisions

	[Test]
	public async Task CommandPatternCollision_Detected_AcrossPackages()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.0"
			objects:
			  - ref: a
			    type: thing
			    name: A
			    attributes:
			      CMD_+WHO: "$+who:@pemit %#=mine"
			      CMD_OTHER: "$+unique *:@pemit %#=fine"
			      FN_PLAIN: "not a command"
			""");
		var otherManaged = new[]
		{
			new ManagedAttributeRecord("who-where", "#30:1", "CMD_+WHO", "$+WHO :@pemit %#=theirs", "h", "1.2.0")
		};

		var changeset = _service.ComputeChangeset(Inputs(manifest, otherManaged: otherManaged));

		var collision = changeset.CommandCollisions.Single();
		await Assert.That(collision.Pattern).IsEqualTo("+who");
		await Assert.That(collision.OtherPackageId).IsEqualTo("who-where");
		await Assert.That(collision.Attribute).IsEqualTo("CMD_+WHO");
	}

	[Test]
	public async Task CommandPatternExtraction_NormalizesCaseAndWhitespace()
	{
		await Assert.That(PackagePlanService.ExtractCommandPattern("$+BBread   *:@pemit %#=x")).IsEqualTo("+bbread *");
		await Assert.That(PackagePlanService.ExtractCommandPattern("plain value")).IsNull();
		await Assert.That(PackagePlanService.ExtractCommandPattern("$broken-no-colon")).IsNull();
	}

	#endregion

	#region Configure resolution

	[Test]
	public async Task ConfigureAnswers_ResolveIntoComparedValues()
	{
		var manifest = Parse(
			"""
			package: probe
			version: "1.1"
			configure:
			  storage:
			    label: "Storage"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    attributes:
			      FN_X: "get({{?storage}}/DATA)"
			""");
		var installed = Installed("probe");
		var installedObjects = new[] { new PackageObjectRecord("probe", "a", "#10:1", "thing") };
		var baselines = new[]
		{
			new ManagedAttributeRecord("probe", "#10:1", "FN_X", "get([v(PM`REFS`STORAGE)]/DATA)", "h", "1.0.0"),
			new ManagedAttributeRecord("probe", "#10:1", "PM`REFS`STORAGE", "#42:9", "h2", "1.0.0")
		};
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A",
				("FN_X", "get([v(PM`REFS`STORAGE)]/DATA)"), ("PM`REFS`STORAGE", "#42:9"))
		});

		// Answer present: code and ref attr both match their baselines → NoChange.
		var answered = _service.ComputeChangeset(Inputs(
			manifest, installed, installedObjects, baselines, live: live,
			configure: new Dictionary<string, string> { ["storage"] = "#42:9" }));
		await Assert.That(answered.Attributes.All(a => a.Action == PackageAttributeAction.NoChange)).IsTrue();

		// No answer yet: only the ref ATTR awaits resolution; code is total.
		var unanswered = _service.ComputeChangeset(Inputs(
			manifest, installed, installedObjects, baselines, live: live));
		await Assert.That(unanswered.Attributes.Single(a => a.Attribute == "FN_X").RequiresApplyResolution).IsFalse();
		await Assert.That(unanswered.Attributes.Single(a => a.Attribute == "PM`REFS`STORAGE").RequiresApplyResolution).IsTrue();
	}

	#endregion

	#region Removed-object attributes fold into the object delete

	[Test]
	public async Task RemovedObject_ItsManagedAttributes_AreNotSeparatelyClassified()
	{
		// When an entire object is dropped from the new version, the object-level
		// Delete is the unit of change (decision 20.15): its managed-attribute
		// baselines must NOT each surface as their own Delete/Conflict. This pins
		// the deletedObjids short-circuit in the baseline sweep — even a locally
		// modified attribute (which on a SURVIVING object would be a ModifyDelete
		// conflict) is folded into the single object Delete.
		var manifest = Parse(SimpleManifest); // only object {{a}} remains
		var installed = Installed("probe");
		var installedObjects = new[]
		{
			new PackageObjectRecord("probe", "a", "#10:1", "thing"),
			new PackageObjectRecord("probe", "gone", "#20:5", "thing")
		};
		var baselines = new[]
		{
			new ManagedAttributeRecord("probe", "#10:1", "FN_X", "value-new", "h1", "1.0.0"),
			new ManagedAttributeRecord("probe", "#20:5", "FN_OLD", "base", "h2", "1.0.0"),
			new ManagedAttributeRecord("probe", "#20:5", "FN_OLD2", "base2", "h3", "1.0.0")
		};
		var live = new LivePackageState(new Dictionary<string, LiveObjectState>
		{
			["#10:1"] = LiveObject("#10:1", "Thing A", ("FN_X", "value-new")),
			["#20:5"] = LiveObject("#20:5", "Gone Thing", ("FN_OLD", "locally-changed"), ("FN_OLD2", "base2"))
		});

		var changeset = _service.ComputeChangeset(Inputs(manifest, installed, installedObjects, baselines, live: live));

		var deleted = changeset.Objects.Single(o => o.Ref == "gone");
		await Assert.That(deleted.Action).IsEqualTo(PackageObjectAction.Delete);
		// None of the deleted object's attributes appear as separate changes.
		await Assert.That(changeset.Attributes.Any(a => a.Objid == "#20:5")).IsFalse();
		await Assert.That(changeset.Attributes.Any(a => a.Attribute is "FN_OLD" or "FN_OLD2")).IsFalse();
	}

	#endregion

	#region Object structure three-way merge (flags, powers, locks, attribute flags)

	// Full object-structure diffs (decision 20.7, extended): object flags, object
	// powers, attribute flags, and locks all merge three-way against a persisted
	// per-object structure baseline. Binary elements resolve deterministically and
	// never conflict; value-typed locks reuse the attribute conflict model.

	private const string FlaggedManifest =
		"""
		package: probe
		version: "1.1"
		objects:
		  - ref: a
		    type: thing
		    name: Thing A
		    flags: [no_command, dark]
		    powers: [pueblo]
		    attributes:
		      FN_X:
		        value: "value-new"
		        flags: [no_command, veiled]
		""";

	/// <summary>Builds inputs where {{a}} is installed at #10:1 with the given live structure and baseline.</summary>
	private PackagePlanInputs StructureInputs(
		string manifest, LiveObjectState liveA, PackageStructureBaseline? baselineA)
	{
		var live = new LivePackageState(new Dictionary<string, LiveObjectState> { ["#10:1"] = liveA });
		var structureBaselines = baselineA is null
			? null
			: new Dictionary<string, PackageStructureBaseline> { ["#10:1"] = baselineA };
		return Inputs(
			Parse(manifest), Installed("probe"),
			[new PackageObjectRecord("probe", "a", "#10:1", "thing")],
			[new ManagedAttributeRecord("probe", "#10:1", "FN_X", "value-new", "h", "1.0.0")],
			live: live, structureBaselines: structureBaselines);
	}

	private static LiveObjectState LiveStructured(
		IReadOnlyList<string>? flags = null, IReadOnlyList<string>? powers = null,
		IReadOnlyDictionary<string, string>? locks = null,
		IReadOnlyDictionary<string, IReadOnlyList<string>>? attrFlags = null) => new(
		"#10:1", true, "Thing A",
		new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["FN_X"] = "value-new" },
		false, flags, powers, locks, attrFlags);

	private static PackageStructureChange Flag(PackageChangeset cs, string name) =>
		cs.Structure.Single(s => s.Kind == PackageStructureKind.ObjectFlag && s.Element == name);

	[Test]
	public async Task FreshInstall_AllStructureIsAdd()
	{
		// No installed record/baseline: every flag, power, and attribute flag is Add.
		var changeset = _service.ComputeChangeset(Inputs(Parse(FlaggedManifest)));

		await Assert.That(Flag(changeset, "no_command").Action).IsEqualTo(PackageStructureAction.Add);
		await Assert.That(Flag(changeset, "dark").Action).IsEqualTo(PackageStructureAction.Add);
		await Assert.That(changeset.Structure.Single(s => s.Kind == PackageStructureKind.ObjectPower).Element)
			.IsEqualTo("pueblo");
		await Assert.That(changeset.Structure
			.Where(s => s.Kind == PackageStructureKind.AttributeFlag)
			.All(s => s.Action == PackageStructureAction.Add)).IsTrue();
	}

	[Test]
	public async Task NewFlag_Added_DroppedFlag_Removed()
	{
		// Baseline + live had [no_command]; the new version declares [no_command, dark]
		// and drops the previously-set [royalty] → dark Add, royalty Remove, no_command NoChange.
		var baseline = new PackageStructureBaseline(
			["no_command", "royalty"], [], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(flags: ["no_command", "royalty"]) with { Roles = ["royalty"] };

		var changeset = _service.ComputeChangeset(StructureInputs(FlaggedManifest, live, baseline));

		await Assert.That(Flag(changeset, "no_command").Action).IsEqualTo(PackageStructureAction.NoChange);
		await Assert.That(Flag(changeset, "dark").Action).IsEqualTo(PackageStructureAction.Add);
		// ROYALTY is the royalty role, so it is compared with the object's roles.
		await Assert.That(Role(changeset, "royalty").Action).IsEqualTo(PackageStructureAction.Remove);
		await Assert.That(changeset.Structure.Any(s => s.Kind == PackageStructureKind.ObjectFlag && s.Element == "royalty")).IsFalse();
	}

	private static PackageStructureChange Role(PackageChangeset cs, string slug) =>
		cs.Structure.Single(s => s.Kind == PackageStructureKind.ObjectRole && s.Element == slug);

	private const string PrivilegedManifest =
		"""
		format: "1.25"
		package: probe
		title: Probe
		version: "1.1"
		objects:
		  - ref: a
		    type: thing
		    name: Thing A
		    privilege: admin
		    attributes:
		      FN_X: "value-new"
		""";

	[Test]
	[Arguments(StaffLevelSets.SharpMUSH, BuiltInRoles.WizardSlug)]
	[Arguments(StaffLevelSets.RhostMUSH, BuiltInRoles.ImmortalSlug)]
	public async Task Privilege_InstallsTheRoleOfTheGamesStaffLevels(string set, string role)
	{
		var changeset = _service.ComputeChangeset(Inputs(Parse(PrivilegedManifest)) with { StaffLevelSet = set });

		var change = Role(changeset, role);
		await Assert.That(change.Action).IsEqualTo(PackageStructureAction.Add);
		await Assert.That(change.Privilege).IsEqualTo(PackagePrivilege.Admin);
		await Assert.That(changeset.Structure.Count(s => s.Kind == PackageStructureKind.ObjectRole)).IsEqualTo(1);
	}

	[Test]
	public async Task WizardFlagMovedToPrivilegeAdmin_IsTheSameRole()
	{
		// A package that set flags: [WIZARD] and now says privilege: admin changes nothing on a SharpMUSH game.
		var baseline = new PackageStructureBaseline(["WIZARD"], [], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(flags: ["WIZARD"]) with { Roles = [BuiltInRoles.WizardSlug] };

		var changeset = _service.ComputeChangeset(StructureInputs(PrivilegedManifest, live, baseline));

		await Assert.That(Role(changeset, BuiltInRoles.WizardSlug).Action).IsEqualTo(PackageStructureAction.NoChange);
		await Assert.That(changeset.Structure.Any(s => s.Kind == PackageStructureKind.ObjectFlag)).IsFalse();
	}

	[Test]
	public async Task WizardFlagMovedToPrivilegeAdmin_UnderRhostLevels_BecomesImmortal()
	{
		var baseline = new PackageStructureBaseline(["WIZARD"], [], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(flags: ["WIZARD"]) with { Roles = [BuiltInRoles.WizardSlug] };

		var changeset = _service.ComputeChangeset(
			StructureInputs(PrivilegedManifest, live, baseline) with { StaffLevelSet = StaffLevelSets.RhostMUSH });

		await Assert.That(Role(changeset, BuiltInRoles.WizardSlug).Action).IsEqualTo(PackageStructureAction.Remove);
		await Assert.That(Role(changeset, BuiltInRoles.ImmortalSlug).Action).IsEqualTo(PackageStructureAction.Add);
	}

	[Test]
	public async Task AdminRemovedFlag_PackageStillDeclares_KeepLocal()
	{
		// Baseline had no_command; admin unset it live; the package still declares it.
		var baseline = new PackageStructureBaseline(
			["no_command", "dark"], ["pueblo"], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(flags: ["dark"], powers: ["pueblo"]); // admin removed no_command

		var changeset = _service.ComputeChangeset(StructureInputs(FlaggedManifest, live, baseline));

		await Assert.That(Flag(changeset, "no_command").Action).IsEqualTo(PackageStructureAction.KeepLocal);
		await Assert.That(Flag(changeset, "dark").Action).IsEqualTo(PackageStructureAction.NoChange);
	}

	[Test]
	public async Task AdminAddedFlag_NotPackageManaged_LeftUntouched()
	{
		// The admin set an unrelated flag (wizard) the package neither knew nor wants:
		// it is not in baseline ∪ new, so it produces no structure change at all.
		var baseline = new PackageStructureBaseline(
			["no_command", "dark"], ["pueblo"], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(flags: ["no_command", "dark", "wizard"], powers: ["pueblo"]);

		var changeset = _service.ComputeChangeset(StructureInputs(FlaggedManifest, live, baseline));

		await Assert.That(changeset.Structure.Any(s => s.Element == "wizard")).IsFalse();
	}

	[Test]
	public async Task UnmanagedFlagMatchingNew_Adopt()
	{
		// No baseline (not previously managed) but the flag is already set live and
		// the new version declares it → Adopt (record baseline, no write).
		var live = LiveStructured(flags: ["no_command", "dark"], powers: ["pueblo"],
			attrFlags: new Dictionary<string, IReadOnlyList<string>> { ["FN_X"] = ["no_command", "veiled"] });

		var changeset = _service.ComputeChangeset(StructureInputs(FlaggedManifest, live, baselineA: null));

		await Assert.That(Flag(changeset, "no_command").Action).IsEqualTo(PackageStructureAction.Adopt);
	}

	[Test]
	public async Task AttributeFlag_AddedAndRemoved_AcrossVersions()
	{
		// Baseline attr-flags were [no_command]; new declares [no_command, veiled] →
		// veiled Add, no_command NoChange.
		var baseline = new PackageStructureBaseline(
			["no_command", "dark"], ["pueblo"], new Dictionary<string, string>(),
			new Dictionary<string, IReadOnlyList<string>> { ["FN_X"] = ["no_command"] });
		var live = LiveStructured(flags: ["no_command", "dark"], powers: ["pueblo"],
			attrFlags: new Dictionary<string, IReadOnlyList<string>> { ["FN_X"] = ["no_command"] });

		var changeset = _service.ComputeChangeset(StructureInputs(FlaggedManifest, live, baseline));

		var attrFlagChanges = changeset.Structure
			.Where(s => s.Kind == PackageStructureKind.AttributeFlag && s.Attribute == "FN_X")
			.ToDictionary(s => s.Element, s => s.Action);
		await Assert.That(attrFlagChanges["veiled"]).IsEqualTo(PackageStructureAction.Add);
		await Assert.That(attrFlagChanges["no_command"]).IsEqualTo(PackageStructureAction.NoChange);
	}

	[Test]
	public async Task Lock_BothChanged_Conflict_AdminUnchanged_AutoUpgrade()
	{
		// Locks are value-typed and reuse the attribute conflict model.
		const string manifest =
			"""
			package: probe
			version: "1.1"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    locks:
			      use: "=#5"
			    attributes:
			      FN_X: "value-new"
			""";

		// Package changed the lock (base "=#1" -> new "=#5"); admin left it at base.
		var baselineAuto = new PackageStructureBaseline(
			[], [], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#1" },
			new Dictionary<string, IReadOnlyList<string>>());
		var liveAuto = LiveStructured(locks: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#1" });
		var auto = _service.ComputeChangeset(StructureInputs(manifest, liveAuto, baselineAuto));
		var autoLock = auto.Structure.Single(s => s.Kind == PackageStructureKind.Lock);
		await Assert.That(autoLock.Action).IsEqualTo(PackageStructureAction.Add); // write the package's new lock
		await Assert.That(autoLock.NewValue).IsEqualTo("=#5");

		// Admin also changed it locally → ModifyModify conflict.
		var liveConflict = LiveStructured(locks: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#9" });
		var conflict = _service.ComputeChangeset(StructureInputs(manifest, liveConflict, baselineAuto));
		var conflictLock = conflict.Structure.Single(s => s.Kind == PackageStructureKind.Lock);
		await Assert.That(conflictLock.Action).IsEqualTo(PackageStructureAction.Conflict);
		await Assert.That(conflictLock.Conflict).IsEqualTo(PackageConflictKind.ModifyModify);
		await Assert.That(conflict.HasConflicts).IsTrue();
	}

	[Test]
	public async Task Lock_DroppedFromManifest_Unmodified_Remove()
	{
		const string manifest =
			"""
			package: probe
			version: "1.1"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    attributes:
			      FN_X: "value-new"
			""";
		var baseline = new PackageStructureBaseline(
			[], [], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#1" },
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(locks: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#1" });

		var changeset = _service.ComputeChangeset(StructureInputs(manifest, live, baseline));

		var lockChange = changeset.Structure.Single(s => s.Kind == PackageStructureKind.Lock);
		await Assert.That(lockChange.Action).IsEqualTo(PackageStructureAction.Remove);
	}

	[Test]
	public async Task Lock_StampedReadback_OfTheSameObject_IsUnchanged()
	{
		const string manifest =
			"""
			package: probe
			version: "1.1"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    locks:
			      use: "=#5"
			""";
		var baseline = new PackageStructureBaseline(
			[], [], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#5" },
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(locks: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#5:1000" });

		var lockChange = _service.ComputeChangeset(StructureInputs(manifest, live, baseline))
			.Structure.Single(s => s.Kind == PackageStructureKind.Lock);

		await Assert.That(lockChange.Action).IsEqualTo(PackageStructureAction.NoChange);
	}

	[Test]
	public async Task Lock_MovedToANewIncarnationOfTheSameNumber_IsWritten()
	{
		const string manifest =
			"""
			package: probe
			version: "1.1"
			objects:
			  - ref: a
			    type: thing
			    name: Thing A
			    locks:
			      use: "=#5:2000"
			""";
		var baseline = new PackageStructureBaseline(
			[], [], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#5:1000" },
			new Dictionary<string, IReadOnlyList<string>>());
		var live = LiveStructured(locks: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["use"] = "=#5:1000" });

		var lockChange = _service.ComputeChangeset(StructureInputs(manifest, live, baseline))
			.Structure.Single(s => s.Kind == PackageStructureKind.Lock);

		await Assert.That(lockChange.Action).IsEqualTo(PackageStructureAction.Add);
		await Assert.That(lockChange.NewValue).IsEqualTo("=#5:2000");
	}

	#endregion
}
