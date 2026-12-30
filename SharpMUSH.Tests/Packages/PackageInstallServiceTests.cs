using System.Text.Json;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Applications;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// End-to-end integration test for the apply engine: install a package with
/// rooms/things/exits/configure refs against the real database, customize an
/// attribute, upgrade through a conflict, roll back, and uninstall.
/// </summary>
public class PackageInstallServiceTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private ISharpDatabase Database => WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IPackageRegistryService Registry => (IPackageRegistryService)Database;
	private IApplicationRegistryService Applications => (IApplicationRegistryService)Database;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();
	private PackageManifestService Manifests { get; } = new();

	private static PackageApplySource Source(string commit = "commit-1") => new(
		"https://github.com/SharpMUSH/SharpMUSH-Packages", "e2e-pkg/", commit, "main");

	/// <summary>
	/// The end-to-end package at <paramref name="version"/>. The two versions differ only in the
	/// shipped <c>FN_FMT</c> value, which is what the upgrade-conflict test customises.
	/// </summary>
	private static string E2EManifest(string version, string fnFormat) =>
		$$$"""
		package: e2e-pkg
		version: "{{{version}}}"
		configure:
		  storage:
		    label: "Storage object"
		objects:
		  - ref: lounge
		    type: room
		    name: E2E Lounge
		  - ref: board
		    type: thing
		    name: E2E Board
		    location: "{{lounge}}"
		    parent: "{{lounge}}"
		    flags: [no_command]
		    locks:
		      use: "{{board}}"
		    attributes:
		      CMD_+E2E: |-
		        $+e2e:@pemit %#=[u({{board}}/FN_FMT,%#)] stored at {{?storage}}
		      FN_FMT: |-
		        {{{fnFormat}}}
		  - ref: lounge_out
		    type: exit
		    name: Out;out;o
		    location: "{{lounge}}"
		    destination: "{{?storage}}"
		""";

	private PackageManifest Parse(string yaml) => Manifests.ParseManifest(yaml) switch
	{
		ParsedPackageManifest parsed => parsed.Manifest,
		PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
	};

	/// <summary>Applies <paramref name="manifest"/> from the test source at <paramref name="commit"/>, with no conflict decisions.</summary>
	private Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest,
		IReadOnlyDictionary<string, string>? answers = null, string commit = "commit-1") =>
		Installer.ApplyAsync(manifest, new PackageApplyRequest(Source(commit), answers ?? new Dictionary<string, string>(), []));

	/// <summary>The objid of the well-known object <c>#<paramref name="number"/></c>.</summary>
	private async Task<string> ObjidAsync(int number) =>
		(await Database.GetObjectNodeAsync(new DBRef(number))).Expect<AnySharpObject>().Object().DBRef.ToString();

	private async Task<string> ReadAttributeAsync(string objid, string attribute)
	{
		var dbref = DBRef.Parse(objid);
		var leaf = await Database.GetAttributeAsync(dbref, attribute.Split('`'), CancellationToken.None)
			.LastOrDefaultAsync();
		return leaf?.Value.ToPlainText() ?? "";
	}

	private async Task<string> EvaluateAttributeAsync(string objid, string attribute)
	{
		var result = await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain($"[u({objid}/{attribute})]"));
		return result.ToPlainText();
	}

	private async Task<IReadOnlyList<string>> ReadAttributeFlagsAsync(string objid, string attribute)
	{
		var dbref = DBRef.Parse(objid);
		var leaf = await Database.GetAttributeAsync(dbref, attribute.Split('`'), CancellationToken.None)
			.LastOrDefaultAsync();
		return leaf?.Flags.Select(f => f.Name).ToList() ?? [];
	}

	[Test, NotInParallel]
	public async Task WellKnownRefs_InstallAndUpgradeWithExistingRefTree()
	{
		var manifest = Parse("""
			package: well-known-refs
			version: "1.0"
			objects:
			  - ref: core
			    type: thing
			    name: Reference Core
			    attributes:
			      FN_ZERO: "{{$room_zero}}"
			""");
		var answers = new Dictionary<string, string>();
		var installed = await ApplyAsync(manifest, answers);
		var applied = installed.Expect<PackageApplyResult>();
		var objid = applied.CreatedObjects["core"];
		var upgraded = Parse("""
			package: well-known-refs
			version: "1.1"
			objects:
			  - ref: core
			    type: thing
			    name: Reference Core
			    attributes:
			      FN_ZERO: "{{$room_zero}}"
			      FN_PM: "{{$package_manager}}"
			      FN_GOD: "{{$god}}"
			      FN_START: "{{$player_start}}"
			      FN_MASTER: "{{$master_room}}"
			""");
		var plan = await Installer.PlanAsync(upgraded, answers);
		await Assert.That(plan.HasConflicts).IsFalse();
		await Assert.That((await ApplyAsync(upgraded, answers, "commit-2")).Value).IsTypeOf<PackageApplyResult>();
		foreach (var (name, number) in new[] { ("ROOM_ZERO", 0), ("PACKAGE_MANAGER", 7), ("GOD", 1), ("PLAYER_START", 0), ("MASTER_ROOM", 2) })
		{
			var expected = await ObjidAsync(number);
			await Assert.That(await ReadAttributeAsync(objid, $"PM`REFS`{name}")).IsEqualTo(expected);
		}
		await Assert.That((await Installer.PlanAsync(upgraded, answers)).Attributes.All(a => a.Action == PackageAttributeAction.NoChange)).IsTrue();
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await Database.SetAttributeAsync(DBRef.Parse(objid),
			["PM", "REFS", "PACKAGE_MANAGER"], MarkupText.Empty, pm);
		var beforeRepair = await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain($"[u({objid}/FN_PM)]"));
		await Assert.That(beforeRepair.ToPlainText()).IsEqualTo("");
		var repair = await Installer.PlanAsync(upgraded, answers);
		await Assert.That(repair.Attributes.Single(a => a.Attribute == "PM`REFS`PACKAGE_MANAGER").Action)
			.IsEqualTo(PackageAttributeAction.AutoUpgrade);
		await Assert.That((await ApplyAsync(upgraded, answers, "commit-3")).Value).IsTypeOf<PackageApplyResult>();
		var expectedPm = await ObjidAsync(7);
		await Assert.That(await ReadAttributeAsync(objid, "PM`REFS`PACKAGE_MANAGER")).IsEqualTo(expectedPm);
		var evaluated = await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain($"[u({objid}/FN_PM)]"));
		await Assert.That(evaluated.ToPlainText()).IsEqualTo(expectedPm);
		await Assert.That((await Installer.UninstallAsync(manifest.Name)).Value).IsTypeOf<Success>();
	}

	/// <summary>
	/// With <c>package_manager</c> unset, <c>{{$package_manager}}</c> names the same player the installer
	/// writes as: the seeded Package Manager, #7. It resolved to #3, the Ancestor Room, so profile-handler's
	/// <c>FUN`PROFILE`CHARACTERVISIBLE</c> stopped filtering the real Package Manager out of the character directory.
	/// </summary>
	[Test]
	public async Task AnUnsetPackageManager_ResolvesThePackageManagerRefToTheSeededPlayer()
	{
		var live = WebAppFactoryArg.Services.GetRequiredService<IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions>>().CurrentValue;
		var unset = new FixedOptions(live with { Database = live.Database with { PackageManager = null } });
		var installer = new PackageInstallService(
			Database,
			Database,
			Database,
			Database,
			Registry,
			Applications,
			WebAppFactoryArg.Services.GetRequiredService<IPackagePlanService>(),
			unset,
			WebAppFactoryArg.Services.GetRequiredService<IPackageLifecycleRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<IPluginPackageInstaller>(),
			WebAppFactoryArg.Services.GetRequiredService<IMediator>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationGate>(),
			WebAppFactoryArg.Services.GetRequiredService<ILockService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageDeclarationService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageSettingService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageWikiService>(),
				WebAppFactoryArg.Services.GetRequiredService<Lazy<IRuntimeRegistrationService>>(),
				WebAppFactoryArg.Services.GetRequiredService<EngineVersion>(),
				WebAppFactoryArg.Services.GetRequiredService<Lazy<IPluginManager>>(), WebAppFactoryArg.Services.GetRequiredService<Lazy<IPluginAdministration>>(),
			TestPackageWrites.Factory(WebAppFactoryArg.Services, Applications));
		var manifest = Parse("""
			package: unset-package-manager-ref
			version: "1.0"
			objects:
			  - ref: core
			    type: thing
			    name: Unset Package Manager Probe
			    attributes:
			      FN_PM: "{{$package_manager}}"
			""");

		var plan = await installer.PlanAsync(manifest, new Dictionary<string, string>());

		await Assert.That(plan.Attributes.Single(a => a.Attribute == "PM`REFS`PACKAGE_MANAGER").NewValue)
			.IsEqualTo(await ObjidAsync((int)SharpMUSH.Configuration.Options.DatabaseOptions.SeededPackageManager));
	}

	private sealed class FixedOptions(SharpMUSH.Configuration.Options.SharpMUSHOptions value)
		: IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions>
	{
		public SharpMUSH.Configuration.Options.SharpMUSHOptions CurrentValue => value;
	}

	[Test, NotInParallel]
	public async Task LegacyAttachedRefUpgrade_MigratesLocalValueAndRetainsSharedPath()
	{
		var manifest = Parse("""
			package: legacy-ref-probe
			version: "1.0"
			objects:
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      LEGACY_SRC: "{{$god}}"
			""");
		var answers = new Dictionary<string, string>();
		await Assert.That((await ApplyAsync(manifest, answers)).Value).IsTypeOf<PackageApplyResult>();
		var host = await ObjidAsync(0);
		var god = await ObjidAsync(1);
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		var custom = pm.Object.DBRef.ToString();
		const string isolated = "PM`ATTACHED_REFS`LEGACY-REF-PROBE`GOD";
		// Seed the state left by the old installer, including a local re-point.
		await Database.ClearAttributeAsync(new DBRef(0), isolated.Split('`'));
		await Registry.RemoveManagedAttributeAsync(manifest.Name, host, isolated);
		await Database.SetAttributeAsync(new DBRef(0), ["PM", "REFS", "GOD"], MarkupText.Plain(custom), pm);
		await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(manifest.Name, host, "PM`REFS`GOD", god, "h", "1.0"));
		await Database.SetAttributeAsync(new DBRef(0), ["LEGACY_SRC"], MarkupText.Plain("[v(PM`REFS`GOD)]"), pm);
		await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(manifest.Name, host, "LEGACY_SRC", "[v(PM`REFS`GOD)]", "h", "1.0"));

		var plan = await Installer.PlanAsync(manifest, answers);
		await Assert.That(plan.HasConflicts).IsTrue();
		await Assert.That(plan.Attributes.Single(a => a.Attribute == isolated).PreviousAttribute).IsEqualTo("PM`REFS`GOD");
		await Assert.That((await Installer.ApplyAsync(manifest, new PackageApplyRequest(Source("commit-2"), answers,
			[new PackageConflictDecision("registration", isolated, PackageConflictResolution.KeepMine)]))).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That(await ReadAttributeAsync(host, isolated)).IsEqualTo(custom);
		await Assert.That(await ReadAttributeAsync(host, "PM`REFS`GOD")).IsEqualTo(custom);
		var evaluated = await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain($"[u({host}/LEGACY_SRC)]"));
		await Assert.That(evaluated.ToPlainText()).IsEqualTo(custom);
		await Assert.That((await Installer.PlanAsync(manifest, answers)).HasConflicts).IsFalse();
		await Assert.That((await Installer.UninstallAsync(manifest.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(host, "PM`REFS`GOD")).IsEqualTo(custom);
		await Database.ClearAttributeAsync(new DBRef(0), ["PM", "REFS", "GOD"]);
	}

	[Test, NotInParallel]
	public async Task UninstallLegacyAttacher_PreservesRefsStillManagedByAnotherPackage()
	{
		PackageManifest Consumer(string name) => Parse($$$"""
			package: {{{name}}}
			version: "1.0"
			objects:
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      {{{name}}}: "source"
			""");
		var first = Consumer("legacy-uninstall-a");
		var second = Consumer("legacy-uninstall-b");
		var answers = new Dictionary<string, string>();
		await Assert.That((await ApplyAsync(first, answers)).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That((await ApplyAsync(second, answers)).Value).IsTypeOf<PackageApplyResult>();
		var host = await ObjidAsync(0);
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		var value = pm.Object.DBRef.ToString();
		await Database.SetAttributeAsync(new DBRef(0), ["PM", "REFS", "SHARED"], MarkupText.Plain(value), pm);
		foreach (var package in new[] { first.Name, second.Name })
		{
			await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(package, host, "PM`REFS`SHARED", value, "h", "1.0"));
		}
		await Assert.That((await Installer.UninstallAsync(first.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(host, "PM`REFS`SHARED")).IsEqualTo(value);
		await Assert.That((await Installer.UninstallAsync(second.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(host, "PM`REFS`SHARED")).IsEqualTo("");
	}

	/// <summary>An attribute two packages manage stays when the first is uninstalled, and goes with the second.</summary>
	[Test, NotInParallel]
	public async Task Uninstall_KeepsAnAttributeAnotherPackageStillManages()
	{
		PackageManifest Sharer(string name) => Parse($$$"""
			package: {{{name}}}
			version: "1.0"
			objects:
			  - ref: shared
			    target: "{{$room_zero}}"
			    attributes:
			      SHARED_DETAIL: "same value"
			""");
		var first = Sharer("shared-uninstall-a");
		var second = Sharer("shared-uninstall-b");
		var answers = new Dictionary<string, string>();
		await Assert.That((await ApplyAsync(first, answers)).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That((await ApplyAsync(second, answers)).Value).IsTypeOf<PackageApplyResult>()
			.Because("the second package adopts the value the first wrote");
		var host = await ObjidAsync(0);
		await Assert.That((await Installer.UninstallAsync(first.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(host, "SHARED_DETAIL")).IsEqualTo("same value");
		await Assert.That((await Installer.UninstallAsync(second.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(host, "SHARED_DETAIL")).IsEqualTo("");
	}

	/// <summary>
	/// Rolling back to a revision without an attribute another package also manages keeps it; rolling back
	/// to one that holds a different value for it is refused before any write.
	/// </summary>
	[Test, NotInParallel]
	[Arguments(false)]
	[Arguments(true)]
	public async Task Rollback_ProtectsAnAttributeAnotherPackageStillManages(bool revisionHoldsIt)
	{
		var package = revisionHoldsIt ? "shared-rollback-held-a" : "shared-rollback-absent-a";
		var other = revisionHoldsIt ? "shared-rollback-held-b" : "shared-rollback-absent-b";
		var attribute = revisionHoldsIt ? "SHARED_ROLLBACK_HELD" : "SHARED_ROLLBACK_ABSENT";
		var code = $"{attribute}_CODE";
		var host = await ObjidAsync(0);
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		foreach (var id in new[] { package, other })
		{
			await Registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(id, "1.1.0",
				Source().Repo, Source().Path, "current", "main", DateTimeOffset.UtcNow, 2));
			await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(id, host, attribute, "shared", "h", "1.1.0"));
		}
		await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(package, host, code, "current", "h", "1.1.0"));
		await Database.SetAttributeAsync(new DBRef(0), [code], MarkupText.Plain("current"), pm);
		await Database.SetAttributeAsync(new DBRef(0), [attribute], MarkupText.Plain("shared"), pm);
		var snapshot = new PackageRevisionSnapshot("1.0.0", [],
			revisionHoldsIt
				? [new PackageRevisionSnapshotAttribute(host, code, "old"), new PackageRevisionSnapshotAttribute(host, attribute, "old")]
				: [new PackageRevisionSnapshotAttribute(host, code, "old")]);
		await Registry.AddPackageRevisionAsync(new PackageRevisionRecord(package, 1, PackageRevisionKind.Install,
			"1.0.0", "old", JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "{}", "[]", DateTimeOffset.UtcNow));

		var rolledBack = await Installer.RollbackAsync(package, 1);
		if (revisionHoldsIt)
		{
			await Assert.That(rolledBack.Expect<Error<string>>().Value).Contains("shared");
			await Assert.That(await ReadAttributeAsync(host, code)).IsEqualTo("current");
		}
		else
		{
			await Assert.That(rolledBack.Value).IsTypeOf<PackageRollbackResult>();
			await Assert.That(await ReadAttributeAsync(host, code)).IsEqualTo("old");
			await Assert.That((await Registry.GetManagedAttributesAsync(package)).Any(a => a.Attribute == attribute)).IsFalse();
		}
		await Assert.That(await ReadAttributeAsync(host, attribute)).IsEqualTo("shared");
		await Assert.That((await Installer.UninstallAsync(package)).Value).IsTypeOf<Success>();
		await Assert.That((await Installer.UninstallAsync(other)).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LegacyRollback_ProtectsOtherPackagesBeforeAnyWrites(bool conflictingValue)
	{
		const string package = "legacy-rollback-a";
		const string other = "legacy-rollback-b";
		const string restoredRef = "PM`REFS`ROLLBACK_RESTORE";
		const string removedRef = "PM`REFS`ROLLBACK_REMOVE";
		var host = await ObjidAsync(0);
		var god = await ObjidAsync(1);
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		var liveRef = conflictingValue ? pm.Object.DBRef.ToString() : god;
		foreach (var id in new[] { package, other })
		{
			await Registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(id, "1.1.0",
				Source().Repo, Source().Path, "current", "main", DateTimeOffset.UtcNow, 2));
			await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(id, host, removedRef, god, "h", "1.1.0"));
		}
		await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(other, host, restoredRef, liveRef, "h", "1.1.0"));
		await Registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(package, host, "ROLLBACK_CODE", "current", "h", "1.1.0"));
		await Database.SetAttributeAsync(new DBRef(0), ["ROLLBACK_CODE"], MarkupText.Plain("current"), pm);
		await Database.SetAttributeAsync(new DBRef(0), restoredRef.Split('`'), MarkupText.Plain(liveRef), pm);
		await Database.SetAttributeAsync(new DBRef(0), removedRef.Split('`'), MarkupText.Plain(god), pm);
		var snapshot = new PackageRevisionSnapshot("1.0.0", [],
		[
			new PackageRevisionSnapshotAttribute(host, "ROLLBACK_CODE", "old"),
			new PackageRevisionSnapshotAttribute(host, restoredRef, god)
		]);
		await Registry.AddPackageRevisionAsync(new PackageRevisionRecord(package, 1, PackageRevisionKind.Install,
			"1.0.0", "old", JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "{}", "[]", DateTimeOffset.UtcNow));

		var rolledBack = await Installer.RollbackAsync(package, 1);
		if (conflictingValue)
		{
			var refusal = rolledBack.Expect<Error<string>>();
			await Assert.That(refusal.Value).Contains("shared");
			await Assert.That(await ReadAttributeAsync(host, "ROLLBACK_CODE")).IsEqualTo("current");
			await Assert.That(await ReadAttributeAsync(host, restoredRef)).IsEqualTo(liveRef);
			var untouched = (await Registry.GetInstalledPackageAsync(package)).Expect<InstalledPackageRecord>();
			await Assert.That(untouched.CurrentRevision).IsEqualTo(2);
			await Registry.RemoveManagedAttributeAsync(other, host, restoredRef);
			rolledBack = await Installer.RollbackAsync(package, 1);
		}
		await Assert.That(rolledBack.Value).IsTypeOf<PackageRollbackResult>();
		await Assert.That(await ReadAttributeAsync(host, "ROLLBACK_CODE")).IsEqualTo("old");
		await Assert.That(await ReadAttributeAsync(host, restoredRef)).IsEqualTo(god);
		await Assert.That(await ReadAttributeAsync(host, removedRef)).IsEqualTo(god);
		await Assert.That((await Registry.GetManagedAttributesAsync(package)).Any(a => a.Attribute == removedRef)).IsFalse();
		await Assert.That((await Installer.UninstallAsync(package)).Value).IsTypeOf<Success>();
		await Assert.That((await Installer.UninstallAsync(other)).Value).IsTypeOf<Success>();
	}

	/// <summary>
	/// A revision written before lock names were canonical names <see cref="LockType.Teleport"/> the way
	/// that world spelled it — <c>tport</c>, which is why <see cref="LockNames"/> still carries it as
	/// an alias. Rolling back to it must leave the lock in place: the raw <c>tport</c> add and the
	/// folded baseline's <c>Teleport</c> removal both canonicalise in the provider, and the removal is
	/// applied last, so the rollback used to delete the very lock the revision asked it to keep — and
	/// an absent lock reads as "no lock", which passes everybody.
	/// </summary>
	[Test, NotInParallel]
	public async Task LegacyRollback_KeepsALockTheOldWorldSpelledDifferently()
	{
		const string package = "legacy-lock-rollback";
		var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		var store = WebAppFactoryArg.Services.GetRequiredService<IObjectStore>();
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var player = (await store.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var target = await mediator.Send(new CreateRoomCommand("legacy-lock-rollback-" + Guid.NewGuid().ToString("N"), player));
		var node = (await store.GetObjectNodeAsync(target)).Expect<AnySharpObject>();
		var objid = node.Object().DBRef.ToString();
		await store.SetLockAsync(node.Object(), nameof(LockType.Teleport), new SharpLockData("=#1"));

		await Registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(package, "1.1.0",
			Source().Repo, Source().Path, "current", "main", DateTimeOffset.UtcNow, 2));
		// What the package holds now: canonical, because every baseline is folded when it is read.
		await Registry.UpsertManagedStructureAsync(new ManagedStructureRecord(package, objid,
			JsonSerializer.Serialize(new PackageStructureBaseline([], [],
				new Dictionary<string, string> { [nameof(LockType.Teleport)] = "=#1" },
				new Dictionary<string, IReadOnlyList<string>>()), json), "1.1.0"));
		// What the revision holds: the pre-canonicalisation spelling of the same lock.
		var snapshot = new PackageRevisionSnapshot("1.0.0", [], [],
		[
			new PackageRevisionSnapshotStructure(objid, [], [],
				new Dictionary<string, string> { ["tport"] = "=#1" },
				new Dictionary<string, IReadOnlyList<string>>())
		]);
		await Registry.AddPackageRevisionAsync(new PackageRevisionRecord(package, 1, PackageRevisionKind.Install,
			"1.0.0", "old", JsonSerializer.Serialize(snapshot, json), "{}", "[]", DateTimeOffset.UtcNow));

		var rolledBack = await Installer.RollbackAsync(package, 1);

		await Assert.That(rolledBack.Value).IsTypeOf<PackageRollbackResult>();
		var locks = (await store.GetObjectNodeAsync(target)).Expect<AnySharpObject>().Object().Locks;
		await Assert.That(locks.ContainsKey(nameof(LockType.Teleport))).IsTrue()
			.Because("rolling back to a revision that carries the lock must not remove it");
		await Assert.That(LockKeyReferences.WithoutCreationTimes(locks[nameof(LockType.Teleport)].LockString)).IsEqualTo("=#1");
		// And the baseline it persists is canonical, so the next rollback does not repeat the round trip.
		var persisted = JsonSerializer.Deserialize<PackageStructureBaseline>(
			(await Registry.GetManagedStructuresAsync(package)).Single(s => s.Objid == objid).StructureJson, json);
		await Assert.That(persisted!.Locks.Keys.Single()).IsEqualTo(nameof(LockType.Teleport));
		await Assert.That((await Installer.UninstallAsync(package)).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task AttachedRefs_AreIsolatedAcrossPackagesAndUninstall()
	{
		PackageManifest Consumer(string name) => Parse($$$"""
			package: {{{name}}}
			version: "1.0"
			objects:
			  - ref: help
			    type: thing
			    name: Reference Help
			  - ref: registration
			    target: "{{$room_zero}}"
			    attributes:
			      SRC`{{{name}}}: "{{help}}"
			""");
		var answers = new Dictionary<string, string>();
		var first = Consumer("ref-consumer-a");
		var second = Consumer("ref-consumer-b");
		var a = await ApplyAsync(first, answers);
		var appliedA = a.Expect<PackageApplyResult>();
		var b = await ApplyAsync(second, answers);
		var appliedB = b.Expect<PackageApplyResult>();
		var host = await ObjidAsync(0);
		await Assert.That(await ReadAttributeAsync(host, "SRC`REF-CONSUMER-A")).IsEqualTo("[v(PM`ATTACHED_REFS`REF-CONSUMER-A`HELP)]");
		await Assert.That(await ReadAttributeAsync(host, "PM`ATTACHED_REFS`REF-CONSUMER-A`HELP")).IsEqualTo(appliedA.CreatedObjects["help"]);
		await Assert.That(await ReadAttributeAsync(host, "PM`ATTACHED_REFS`REF-CONSUMER-B`HELP")).IsEqualTo(appliedB.CreatedObjects["help"]);
		await Assert.That((await Installer.PlanAsync(first, answers)).Attributes.All(x => x.Action == PackageAttributeAction.NoChange)).IsTrue();
		await Assert.That(await EvaluateAttributeAsync(host, "SRC`REF-CONSUMER-A")).IsEqualTo(appliedA.CreatedObjects["help"]);
		await Assert.That(await EvaluateAttributeAsync(host, "SRC`REF-CONSUMER-B")).IsEqualTo(appliedB.CreatedObjects["help"]);
		await Assert.That((await Installer.UninstallAsync(first.Name)).Value).IsTypeOf<Success>();
		await Assert.That(await EvaluateAttributeAsync(host, "SRC`REF-CONSUMER-A")).IsEqualTo("");
		await Assert.That(await EvaluateAttributeAsync(host, "SRC`REF-CONSUMER-B")).IsEqualTo(appliedB.CreatedObjects["help"]);
		await Assert.That(await ReadAttributeAsync(host, "PM`ATTACHED_REFS`REF-CONSUMER-B`HELP")).IsEqualTo(appliedB.CreatedObjects["help"]);
		await Assert.That((await Installer.UninstallAsync(second.Name)).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task InstallUpgradeRollbackUninstall_EndToEnd()
	{
		var roomZero = await ObjidAsync(0);
		var answers = new Dictionary<string, string> { ["storage"] = roomZero };
		var manifestV1 = Parse(E2EManifest("1.0", "version-one-format"));

		var plan = await Installer.PlanAsync(manifestV1, answers);
		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(plan.Objects.Count(o => o.Action == PackageObjectAction.Create)).IsEqualTo(3);

		var install = await ApplyAsync(manifestV1, answers);
		var result = install.Expect<PackageApplyResult>();
		await Assert.That(result.Revision).IsEqualTo(1);
		await Assert.That(result.CreatedObjects.Keys.Order().ToArray())
			.IsEquivalentTo((string[])["board", "lounge", "lounge_out"]);

		var boardObjid = result.CreatedObjects["board"];
		var loungeObjid = result.CreatedObjects["lounge"];

		var boardNode = await Database.GetObjectNodeAsync(DBRef.Parse(boardObjid));
		await Assert.That(boardNode.IsNone).IsFalse();
		await Assert.That(boardNode.Expect<AnySharpObject>().Object().Name).IsEqualTo("E2E Board");

		// Code carries v(PM`REFS`...) recalls, never dbrefs (decision 20.21).
		var cmd = await ReadAttributeAsync(boardObjid, "CMD_+E2E");
		await Assert.That(cmd).Contains("[v(PM`REFS`BOARD)]");
		await Assert.That(cmd).Contains("[v(PM`REFS`STORAGE)]");
		await Assert.That(cmd).DoesNotContain("{{");
		await Assert.That(cmd).DoesNotContain(boardObjid);
		await Assert.That(await ReadAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-one-format");
		await Assert.That(await EvaluateAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-one-format");

		await Assert.That(await ReadAttributeAsync(boardObjid, "PM`REFS`BOARD")).IsEqualTo(boardObjid);
		await Assert.That(await ReadAttributeAsync(boardObjid, "PM`REFS`STORAGE")).IsEqualTo(roomZero);

		var installedRecord = (await Registry.GetInstalledPackageAsync("e2e-pkg")).Expect<InstalledPackageRecord>();
		await Assert.That(installedRecord.Version).IsEqualTo("1.0.0");
		await Assert.That((await Registry.GetPackageObjectsAsync("e2e-pkg")).Count).IsEqualTo(3);
		var baselines = await Registry.GetManagedAttributesAsync("e2e-pkg");
		await Assert.That(baselines.Single(b => b.Attribute == "FN_FMT").BaselineValue).IsEqualTo("version-one-format");
		await Assert.That(baselines.Single(b => b.Attribute == "PM`REFS`BOARD").BaselineValue).IsEqualTo(boardObjid);
		await Assert.That((await Registry.GetPackageRevisionsAsync("e2e-pkg")).Single().Kind)
			.IsEqualTo(PackageRevisionKind.Install);

		var idle = await Installer.PlanAsync(manifestV1, answers);
		await Assert.That(idle.Attributes.All(a => a.Action == PackageAttributeAction.NoChange)).IsTrue();
		await Assert.That(idle.HasConflicts).IsFalse();

		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await Database.SetAttributeAsync(
			DBRef.Parse(boardObjid), ["FN_FMT"],
			MarkupText.Plain("my-custom-format"), pm);

		var manifestV2 = Parse(E2EManifest("1.1", "version-two-format"));
		var upgradePlan = await Installer.PlanAsync(manifestV2, answers);
		var conflict = upgradePlan.Attributes.Single(a => a.Action == PackageAttributeAction.Conflict);
		await Assert.That(conflict.Conflict).IsEqualTo(PackageConflictKind.ModifyModify);
		await Assert.That(conflict.BaseValue).IsEqualTo("version-one-format");
		await Assert.That(conflict.LiveValue).IsEqualTo("my-custom-format");
		await Assert.That(conflict.NewValue).IsEqualTo("version-two-format");

		var undecided = (await ApplyAsync(manifestV2, answers, "commit-2")).Expect<Error<string>>();
		await Assert.That(undecided.Value).Contains("Unresolved conflicts");

		var upgrade = await Installer.ApplyAsync(manifestV2, new PackageApplyRequest(
			Source("commit-2"), answers,
			[new PackageConflictDecision(conflict.TargetRef, conflict.Attribute, PackageConflictResolution.TakeTheirs)]));
		var upgraded = upgrade.Expect<PackageApplyResult>();
		await Assert.That(upgraded.Revision).IsEqualTo(2);
		await Assert.That(upgraded.CreatedObjects.Count).IsEqualTo(0);
		await Assert.That(await ReadAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-two-format");
		await Assert.That(await EvaluateAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-two-format");
		var upgradedRecord = (await Registry.GetInstalledPackageAsync("e2e-pkg")).Expect<InstalledPackageRecord>();
		await Assert.That(upgradedRecord.Version).IsEqualTo("1.1.0");

		var rollback = await Installer.RollbackAsync("e2e-pkg", 1);
		var rolledBack = rollback.Expect<PackageRollbackResult>();
		await Assert.That(rolledBack.Revision).IsEqualTo(3);
		await Assert.That(rolledBack.RestoredFromRevision).IsEqualTo(1);
		await Assert.That(await ReadAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-one-format");
		await Assert.That(await EvaluateAttributeAsync(boardObjid, "FN_FMT")).IsEqualTo("version-one-format");
		var afterRollback = (await Registry.GetInstalledPackageAsync("e2e-pkg")).Expect<InstalledPackageRecord>();
		await Assert.That(afterRollback.Version).IsEqualTo("1.0.0");
		await Assert.That(afterRollback.CurrentRevision).IsEqualTo(3);

		var uninstall = await Installer.UninstallAsync("e2e-pkg");
		await Assert.That(uninstall.Value).IsTypeOf<Success>();
		await Assert.That((await Registry.GetInstalledPackageAsync("e2e-pkg")).Value).IsTypeOf<NotFound>();
		await Assert.That((await Registry.GetPackageObjectsAsync("e2e-pkg")).Count).IsEqualTo(0);

		// Created objects are marked GOING (the @destroy convention), not hard-deleted.
		var goneBoard = await Database.GetObjectNodeAsync(DBRef.Parse(boardObjid));
		await Assert.That(goneBoard.IsNone).IsFalse();

		// Keep the lounge objid referenced so the variable is used even if asserts change.
		await Assert.That(loungeObjid).IsNotNull();
	}

	[Test, NotInParallel]
	public async Task AttachObject_ManagesAttrsOnExistingObject_UninstallLeavesObject()
	{
		// Attach mode (decision 20.3): a package that manages attributes on an
		// object it does not own. Uses a {{?configure}} target so it's isolated
		// from the shared http_handler. Mirrors how http-hooks attaches to #4.
		var pmNode = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<AnySharpObject>();
		var pm = pmNode.Expect<SharpPlayer>();
		var location = pmNode.AsOptionalContainer.Expect<AnySharpContainer>();

		// A pre-existing object the package will attach to (not created by it).
		var hostDbref = await Database.CreateThingAsync("Attach Host", location, pm, location);
		await Database.SetAttributeAsync(hostDbref, ["PRE_EXISTING"], MarkupText.Plain("untouched"), pm);
		var hostObjid = (await Database.GetObjectNodeAsync(hostDbref)).Expect<AnySharpObject>().Object().DBRef.ToString();

		var manifest = Parse(
			"""
			package: attach-pkg
			version: "1.0"
			configure:
			  host:
			    label: "Object to attach to"
			objects:
			  - ref: handler
			    target: "{{?host}}"
			    attributes:
			      CMD_X: |-
			        $+x:@pemit %#=managed
			""");

		var answers = new Dictionary<string, string> { ["host"] = hostObjid };
		var install = await ApplyAsync(manifest, answers);
		var applied = install.Expect<PackageApplyResult>();
		await Assert.That(applied.CreatedObjects.Count).IsEqualTo(0);

		await Assert.That(await ReadAttributeAsync(hostObjid, "CMD_X")).IsEqualTo("$+x:@pemit %#=managed");
		await Assert.That(await ReadAttributeAsync(hostObjid, "PRE_EXISTING")).IsEqualTo("untouched");

		// The package owns the attribute (sys_managed_attributes) but NOT the
		// object (sys_package_objects is empty — attach mode).
		await Assert.That((await Registry.GetPackageObjectsAsync("attach-pkg")).Count).IsEqualTo(0);
		var managed = await Registry.GetManagedAttributesAsync("attach-pkg");
		await Assert.That(managed.Single().Objid).IsEqualTo(hostObjid);
		await Assert.That(managed.Single().Attribute).IsEqualTo("CMD_X");

		// Uninstall removes the managed attribute but leaves the host object —
		// it is not the package's to destroy.
		await Assert.That((await Installer.UninstallAsync("attach-pkg")).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(hostObjid, "CMD_X")).IsEqualTo("");
		await Assert.That(await ReadAttributeAsync(hostObjid, "PRE_EXISTING")).IsEqualTo("untouched");
		var hostStillThere = await Database.GetObjectNodeAsync(DBRef.Parse(hostObjid));
		await Assert.That(hostStillThere.IsNone).IsFalse();
	}

	[Test, NotInParallel]
	public async Task CrossPackageAttach_BlocksProvidersUninstall_UntilAttacherGone()
	{
		// Request #1: a package that PROVIDES an object cannot be uninstalled
		// while another package is ATTACHED to it (manages attributes on it).
		var provider = Parse(
			"""
			package: attach-provider
			version: "1.0"
			objects:
			  - ref: hub
			    type: thing
			    name: Attach Hub
			    attributes:
			      FN_BASE: |-
			        base
			""");
		var attacher = Parse(
			"""
			package: attach-consumer
			version: "1.0"
			depends:
			  - attach-provider: ">=1.0"
			objects:
			  - ref: ext
			    target: "{{attach-provider/hub}}"
			    attributes:
			      FN_EXT: |-
			        extension
			""");

		var answers = new Dictionary<string, string>();
		var providerResult = await ApplyAsync(provider, answers);
		var providerApplied = providerResult.Expect<PackageApplyResult>();
		var hubObjid = providerApplied.CreatedObjects["hub"];

		// The attacher manages an attribute on the provider's object (cross-package attach).
		await Assert.That((await ApplyAsync(attacher, answers)).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That(await ReadAttributeAsync(hubObjid, "FN_EXT")).IsEqualTo("extension");
		await Assert.That((await Registry.GetPackageObjectsAsync("attach-consumer")).Count).IsEqualTo(0);

		// Uninstalling the provider is blocked while the attacher is present —
		// both by the dependency and by the attachment guard.
		var blocked = (await Installer.UninstallAsync("attach-provider")).Expect<Error<string>>();
		await Assert.That(blocked.Value).Contains("attach-consumer");

		await Assert.That((await Installer.UninstallAsync("attach-consumer")).Value).IsTypeOf<Success>();
		await Assert.That(await ReadAttributeAsync(hubObjid, "FN_EXT")).IsEqualTo("");
		await Assert.That((await Installer.UninstallAsync("attach-provider")).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task Uninstall_BlockedByDependents_UnlessForced()
	{
		var basePkg = Parse(
			"""
			package: e2e-base
			version: "1.0"
			objects:
			  - ref: core
			    type: thing
			    name: E2E Base Core
			    attributes:
			      FN_CORE: |-
			        base-core
			""");
		var dependent = Parse(
			"""
			package: e2e-child
			version: "1.0"
			depends:
			  - e2e-base: ">=1.0"
			objects:
			  - ref: child
			    type: thing
			    name: E2E Child
			    parent: "{{e2e-base/core}}"
			""");

		var answers = new Dictionary<string, string>();
		await Assert.That((await ApplyAsync(basePkg, answers)).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That((await ApplyAsync(dependent, answers)).Value).IsTypeOf<PackageApplyResult>();

		var blocked = (await Installer.UninstallAsync("e2e-base")).Expect<Error<string>>();
		await Assert.That(blocked.Value).Contains("e2e-child");

		await Assert.That((await Installer.UninstallAsync("e2e-child")).Value).IsTypeOf<Success>();
		await Assert.That((await Installer.UninstallAsync("e2e-base")).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task ApplicationPackage_RegistersAndUnregisters_PortalApplication()
	{
		// An application package owns no objects: it depends on a softcode package
		// and registers a portal application, with a {{?configure}} ref tuning the
		// minimum role at apply (decision 20.22).
		var routes = Parse(
			"""
			package: appdep-routes
			version: "1.0"
			objects:
			  - ref: marker
			    type: thing
			    name: Appdep Routes Marker
			""");

		var appPackage = Parse(
			"""
			format: 1.11
			package: appdep-app
			version: 1.0.0
			kind: application
			depends:
			  - appdep-routes: ">=1.0"
			configure:
			  access:
			    label: "Minimum role"
			    type: string
			    default: player
			  staff:
			    label: "Permission"
			    type: string
			    default: appdep.staff
			application:
			  slug: appdep
			  display_name: Appdep Application
			  icon: assignment_ind
			  type: page
			  schema_url: http/appdep/schema
			  submit_route: http/appdep
			  minimum_role: "{{?access}}"
			  nav_placement: main
			  scope: play
			  oob_package: appdep.now
			  permission: "{{?staff}}"
			  order: 50
			  configuration_tile:
			    id: appdep-settings
			    title: Appdep configuration
			    description: Settings
			    route: /apps/appdep/settings
			    permission: config.admin
			""");

		var answers = new Dictionary<string, string> { ["access"] = "wizard", ["staff"] = "appdep.staff" };

		// The dependency must be present first — the plan blocks until then.
		var blockedPlan = await Installer.PlanAsync(appPackage, answers);
		await Assert.That(blockedPlan.IsBlocked).IsTrue();

		await Assert.That((await ApplyAsync(routes)).Value).IsTypeOf<PackageApplyResult>();

		var plan = await Installer.PlanAsync(appPackage, answers);
		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(plan.Objects.Count).IsEqualTo(0);
		await Assert.That(plan.Notes.Any(n => n.Contains("Registers application 'appdep'"))).IsTrue();

		var apply = await ApplyAsync(appPackage, answers);
		var applied = apply.Expect<PackageApplyResult>();
		await Assert.That(applied.CreatedObjects.Count).IsEqualTo(0);

		var registered = await Applications.GetApplicationAsync("appdep");
		var app = registered.Expect<RegisteredApplication>();
		await Assert.That(app.DisplayName).IsEqualTo("Appdep Application");
		await Assert.That(app.Kind).IsEqualTo(ApplicationKind.Page);
		await Assert.That(app.SchemaUrl).IsEqualTo("http/appdep/schema");
		await Assert.That(app.MinimumRole).IsEqualTo(PortalRole.Wizard);
		await Assert.That(app.OwningPackage).IsEqualTo("appdep-app");
		await Assert.That(app.Scope).IsEqualTo("play");
		await Assert.That(app.OobPackage).IsEqualTo("appdep.now");
		await Assert.That(app.Permission).IsEqualTo("appdep.staff");

		await Assert.That(app.ConfigurationTile!.Route).IsEqualTo("/apps/appdep/settings");
		var upgradedTile = app.ConfigurationTile with { Title = "Upgraded configuration" };
		var upgrade = appPackage with
		{
			Version = new PackageVersion(1, 1, 0),
			Application = appPackage.Application! with { ConfigurationTile = upgradedTile }
		};
		await Assert.That((await ApplyAsync(upgrade, answers)).Value).IsTypeOf<PackageApplyResult>();
		await Assert.That((await Applications.GetApplicationAsync("appdep")).Expect<RegisteredApplication>()
			.ConfigurationTile).IsEqualTo(upgradedTile);

		// The dependency cannot be removed while the application depends on it.
		var blockedUninstall = (await Installer.UninstallAsync("appdep-routes")).Expect<Error<string>>();
		await Assert.That(blockedUninstall.Value).Contains("appdep-app");

		await Assert.That((await Installer.UninstallAsync("appdep-app")).Value).IsTypeOf<Success>();
		await Assert.That((await Applications.GetApplicationAsync("appdep")).Value).IsTypeOf<NotFound>();
		await Assert.That((await Registry.GetInstalledPackageAsync("appdep-app")).Value).IsTypeOf<NotFound>();

		await Assert.That((await Installer.UninstallAsync("appdep-routes")).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task Upgrade_AppliesAttributeFlags_AndRemovesDroppedAttribute()
	{
		// Two apply-side upgrade behaviours the end-to-end test above does not
		// cover: declared attribute flags are applied to the live attribute, and
		// an attribute dropped from the new version (locally untouched) is cleanly
		// deleted — value cleared AND its baseline record removed.
		var v1 = Parse(
			"""
			package: flags-pkg
			version: "1.0"
			objects:
			  - ref: widget
			    type: thing
			    name: Flags Widget
			    attributes:
			      FN_KEEP:
			        value: |-
			          keep-me
			        flags: [no_command, veiled]
			      FN_DROP: |-
			        drop-me-next-version
			""");

		var install = await ApplyAsync(v1);
		var applied = install.Expect<PackageApplyResult>();
		var widgetObjid = applied.CreatedObjects["widget"];

		// Attribute flags landed on the live attribute (applied additively at apply).
		var keepFlags = await ReadAttributeFlagsAsync(widgetObjid, "FN_KEEP");
		await Assert.That(keepFlags).Contains("no_command");
		await Assert.That(keepFlags).Contains("veiled");
		await Assert.That(await ReadAttributeAsync(widgetObjid, "FN_DROP")).IsEqualTo("drop-me-next-version");
		await Assert.That((await Registry.GetManagedAttributesAsync("flags-pkg")).Any(b => b.Attribute == "FN_DROP")).IsTrue();

		// Upgrade to v2: FN_DROP is gone from the manifest and was never modified
		// locally, so the plan classifies it as a clean Delete.
		var v2 = Parse(
			"""
			package: flags-pkg
			version: "1.1"
			objects:
			  - ref: widget
			    type: thing
			    name: Flags Widget
			    attributes:
			      FN_KEEP:
			        value: |-
			          keep-me
			        flags: [no_command, veiled]
			""");

		var plan = await Installer.PlanAsync(v2);
		await Assert.That(plan.Attributes.Single(a => a.Attribute == "FN_DROP").Action)
			.IsEqualTo(PackageAttributeAction.Delete);

		var upgrade = await ApplyAsync(v2, commit: "commit-2");
		await Assert.That(upgrade.Value).IsTypeOf<PackageApplyResult>();

		await Assert.That(await ReadAttributeAsync(widgetObjid, "FN_DROP")).IsEqualTo("");
		await Assert.That((await Registry.GetManagedAttributesAsync("flags-pkg")).Any(b => b.Attribute == "FN_DROP")).IsFalse();
		await Assert.That(await ReadAttributeAsync(widgetObjid, "FN_KEEP")).IsEqualTo("keep-me");
		await Assert.That(await ReadAttributeFlagsAsync(widgetObjid, "FN_KEEP")).Contains("veiled");

		await Assert.That((await Installer.UninstallAsync("flags-pkg")).Value).IsTypeOf<Success>();
	}

	private async Task<IReadOnlyList<string>> ReadObjectFlagsAsync(string objid)
	{
		var node = await Database.GetObjectNodeAsync(DBRef.Parse(objid));
		var flags = new List<string>();
		await foreach (var flag in node.Expect<AnySharpObject>().Object().Flags.Value)
		{
			flags.Add(flag.Name);
		}

		return flags;
	}

	private async Task<bool> HasLockAsync(string objid, string lockType)
	{
		var node = await Database.GetObjectNodeAsync(DBRef.Parse(objid));
		return node.Expect<AnySharpObject>().Object().Locks.ContainsKey(lockType);
	}

	/// <summary>
	/// Every other assertion in this file reads the object back through <c>Database</c>, which is
	/// the store and therefore never sees the cache at all. This one reads it the way the rest of
	/// the engine does — <see cref="GetObjectNodeQuery"/>, the cached <c>object:#N</c> entry — and
	/// so is the only test here that can observe an install writing around the cache.
	/// </summary>
	/// <remarks>
	/// The upgrade changes exactly the three things the installer used to write straight at the
	/// store: the name (<c>UpdateMetadata</c>), the parent, and a lock. The widget carries no
	/// attributes, so no attribute command incidentally invalidates <c>object:#N</c> for it and
	/// masks the bug. Engine data trunk §1: "a direct store write leaves the cache stale for the
	/// entry's whole lifetime".
	/// </remarks>
	[Test, NotInParallel]
	public async Task UpgradeRewiring_IsVisibleThroughTheCachedObjectRead()
	{
		var v1 = Parse(
			"""
			package: coherence-pkg
			version: "1.0"
			objects:
			  - ref: hall_a
			    type: room
			    name: Coherence Hall A
			  - ref: hall_b
			    type: room
			    name: Coherence Hall B
			  - ref: widget
			    type: thing
			    name: Coherence Widget One
			    location: "{{hall_a}}"
			    parent: "{{hall_a}}"
			    locks:
			      use: "{{hall_a}}"
			""");

		var answers = new Dictionary<string, string>();
		var install = await ApplyAsync(v1, answers);
		var applied = install.Expect<PackageApplyResult>();

		var widget = DBRef.Parse(applied.CreatedObjects["widget"]);
		var hallA = DBRef.Parse(applied.CreatedObjects["hall_a"]);
		var hallB = DBRef.Parse(applied.CreatedObjects["hall_b"]);

		// Prime object:#N. From here on every cached read serves this snapshot until a write
		// declaring the key removes it.
		var before = (await Mediator.Send(new GetObjectNodeQuery(widget))).Expect<AnySharpObject>();
		await Assert.That(before.Object().Name).IsEqualTo("Coherence Widget One");
		await Assert.That((await before.Object().Parent.WithCancellation(CancellationToken.None))
			.Expect<AnySharpObject>().Object().DBRef.Number).IsEqualTo(hallA.Number);

		var v2 = Parse(
			"""
			package: coherence-pkg
			version: "1.1"
			objects:
			  - ref: hall_a
			    type: room
			    name: Coherence Hall A
			  - ref: hall_b
			    type: room
			    name: Coherence Hall B
			  - ref: widget
			    type: thing
			    name: Coherence Widget Two
			    location: "{{hall_a}}"
			    parent: "{{hall_b}}"
			    locks:
			      use: "{{hall_b}}"
			""");

		var upgrade = await ApplyAsync(v2, answers, "commit-2");
		await Assert.That(upgrade.Value).IsTypeOf<PackageApplyResult>();

		var after = (await Mediator.Send(new GetObjectNodeQuery(widget))).Expect<AnySharpObject>();
		await Assert.That(after.Object().Name).IsEqualTo("Coherence Widget Two")
			.Because("the rename must invalidate object:#N, not just land in the store");
		await Assert.That((await after.Object().Parent.WithCancellation(CancellationToken.None))
			.Expect<AnySharpObject>().Object().DBRef.Number).IsEqualTo(hallB.Number)
			.Because("the re-parent must invalidate object:#N, not just land in the store");
		await Assert.That(after.Object().Locks.TryGetValue("use", out var useLock)).IsTrue();
		await Assert.That(useLock!.LockString).Contains($"#{hallB.Number}")
			.Because("the lock rewrite must invalidate object:#N, not just land in the store");

		await Assert.That((await Installer.UninstallAsync("coherence-pkg")).Value).IsTypeOf<Success>();
	}

	[Test, NotInParallel]
	public async Task Upgrade_AddsAndRemovesObjectFlagsAndLocks()
	{
		// v1 sets two flags and a lock; v2 drops one flag and the lock entirely.
		// Full object-structure diff: the dropped flag is unset and the lock removed,
		// while the retained flag survives — never additive.
		var v1 = Parse(
			"""
			package: struct-pkg
			version: "1.0"
			objects:
			  - ref: gadget
			    type: thing
			    name: Struct Gadget
			    flags: [dark, opaque]
			    locks:
			      use: "=#1"
			    attributes:
			      FN: |-
			        x
			""");

		var install = await ApplyAsync(v1);
		var applied = install.Expect<PackageApplyResult>();
		var gadgetObjid = applied.CreatedObjects["gadget"];

		var flagsV1 = await ReadObjectFlagsAsync(gadgetObjid);
		await Assert.That(flagsV1).Contains("DARK");
		await Assert.That(flagsV1).Contains("OPAQUE");
		await Assert.That(await HasLockAsync(gadgetObjid, "use")).IsTrue();

		var v2 = Parse(
			"""
			package: struct-pkg
			version: "1.1"
			objects:
			  - ref: gadget
			    type: thing
			    name: Struct Gadget
			    flags: [dark]
			    attributes:
			      FN: |-
			        x
			""");

		var plan = await Installer.PlanAsync(v2);
		await Assert.That(plan.Structure.Single(s =>
				s.Kind == PackageStructureKind.ObjectFlag && string.Equals(s.Element, "opaque", StringComparison.OrdinalIgnoreCase))
			.Action).IsEqualTo(PackageStructureAction.Remove);
		await Assert.That(plan.Structure.Single(s => s.Kind == PackageStructureKind.Lock).Action)
			.IsEqualTo(PackageStructureAction.Remove);

		var upgrade = await ApplyAsync(v2, commit: "commit-2");
		await Assert.That(upgrade.Value).IsTypeOf<PackageApplyResult>();

		var flagsV2 = await ReadObjectFlagsAsync(gadgetObjid);
		await Assert.That(flagsV2).Contains("DARK");
		await Assert.That(flagsV2).DoesNotContain("OPAQUE");
		await Assert.That(await HasLockAsync(gadgetObjid, "use")).IsFalse();

		await Assert.That((await Installer.UninstallAsync("struct-pkg")).Value).IsTypeOf<Success>();
	}

	/// <summary>
	/// A ticket bucket the game renamed stays renamed through updates and rollbacks; one it left alone follows the
	/// package. An install whose record holds no names keeps every name on its first update, and tracks them after it.
	/// </summary>
	[Test, NotInParallel]
	public async Task RenamedObject_KeepsItsNameThroughUpdateAndRollback()
	{
		const string id = "renamed-object-pkg";
		PackageManifest Version(string version, string plain) => Parse($"""
			package: {id}
			version: "{version}"
			objects:
			  - ref: apps
			    type: thing
			    name: Applications
			  - ref: plain
			    type: thing
			    name: {plain}
			""");
		var store = WebAppFactoryArg.Services.GetRequiredService<IObjectStore>();
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		async Task<AnySharpObject> NodeAsync(string objid) => (await store.GetObjectNodeAsync(DBRef.Parse(objid))).Expect<AnySharpObject>();
		async Task<string> NameAsync(string objid) => (await NodeAsync(objid)).Object().Name;

		var created = (await ApplyAsync(Version("1.0", "First"))).Expect<PackageApplyResult>().CreatedObjects;
		var (apps, plain) = (created["apps"], created["plain"]);
		await mediator.Send(new SetNameCommand(await NodeAsync(apps), MarkupText.Plain("Apps")));

		var updated = (await ApplyAsync(Version("1.1", "Second"), commit: "commit-2")).Expect<PackageApplyResult>();
		await Assert.That(await NameAsync(apps)).IsEqualTo("Apps");
		await Assert.That(await NameAsync(plain)).IsEqualTo("Second");
		await Assert.That(updated.Notes.Any(n => n.Contains("'Apps'") && n.Contains("'Applications'"))).IsTrue();

		(await Installer.RollbackAsync(id, 1)).Expect<PackageRollbackResult>();
		await Assert.That(await NameAsync(apps)).IsEqualTo("Apps");
		await Assert.That(await NameAsync(plain)).IsEqualTo("First");

		foreach (var record in await Registry.GetManagedStructuresAsync(id))
		{
			await Registry.UpsertManagedStructureAsync(record with { StructureJson = JsonSerializer.Serialize(PackageStructureBaseline.Empty, json) });
		}

		await ApplyAsync(Version("1.2", "Third"), commit: "commit-3");
		await Assert.That(await NameAsync(plain)).IsEqualTo("First");
		await mediator.Send(new SetNameCommand(await NodeAsync(plain), MarkupText.Plain("Third")));
		await ApplyAsync(Version("1.3", "Fourth"), commit: "commit-4");
		await Assert.That(await NameAsync(plain)).IsEqualTo("Fourth");
		await Assert.That(await NameAsync(apps)).IsEqualTo("Apps");

		await Assert.That((await Installer.UninstallAsync(id)).Value).IsTypeOf<Success>();
	}

	/// <summary>
	/// End-to-end through the real DB registry: a plugin package deposits its carried DLL into scratch plugin
	/// directories, the install records the deployed file list and the plugin kind on the installed-package record
	/// (proving both round-trip through the active provider), and uninstall removes the directory. A dedicated
	/// installer points at the scratch directories, so the real plugins folder is never touched.
	/// </summary>
	[Test, NotInParallel]
	public async Task PluginPackage_InstallRecordsDeployedFilesAndKind_UninstallRemovesThem()
	{
		const string id = "e2e-plugin";
		var directories = SharpMUSH.Tests.Plugins.PluginPackageFixture.ScratchDirectories();
		try
		{
			var manifest = Parse(SharpMUSH.Tests.Plugins.PluginPackageFixture.Yaml(id));
			var source = new SharpMUSH.Tests.Plugins.PluginPackageFixture.BinarySource(id);

			var pluginInstaller = new SharpMUSH.Library.Services.PluginPackageInstaller(
				WebAppFactoryArg.Services.GetRequiredService<IPluginManager>(),
				SharpMUSH.Tests.Plugins.PluginPackageFixture.Allowed,
				directories,
				Microsoft.Extensions.Logging.Abstractions.NullLogger<SharpMUSH.Library.Services.PluginPackageInstaller>.Instance);

			var installer = new PackageInstallService(
				Database,
				Database,
				Database,
				Database,
				Registry,
				Applications,
				WebAppFactoryArg.Services.GetRequiredService<IPackagePlanService>(),
				WebAppFactoryArg.Services.GetRequiredService<IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions>>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageLifecycleRunner>(),
				pluginInstaller,
				WebAppFactoryArg.Services.GetRequiredService<IMediator>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageOperationGate>(),
				WebAppFactoryArg.Services.GetRequiredService<ILockService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageDeclarationService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageSettingService>(),
				WebAppFactoryArg.Services.GetRequiredService<IPackageWikiService>(),
				WebAppFactoryArg.Services.GetRequiredService<Lazy<IRuntimeRegistrationService>>(),
				WebAppFactoryArg.Services.GetRequiredService<EngineVersion>(),
				WebAppFactoryArg.Services.GetRequiredService<Lazy<IPluginManager>>(), WebAppFactoryArg.Services.GetRequiredService<Lazy<IPluginAdministration>>(),
			TestPackageWrites.Factory(WebAppFactoryArg.Services, Applications));

			var refused = await installer.ApplyAsync(
				manifest,
				new PackageApplyRequest(Source(), new Dictionary<string, string>(), [], 10, AllowPluginCode: false),
				CancellationToken.None,
				source);
			await Assert.That(refused.Value).IsTypeOf<Error<string>>().Because("a plugin install without the confirmation must be refused");
			await Assert.That((await Registry.GetInstalledPackageAsync(id)).Value).IsTypeOf<NotFound>()
				.Because("a refused plugin install records nothing");

			var applied = await installer.ApplyAsync(
				manifest,
				new PackageApplyRequest(Source(), new Dictionary<string, string>(), [], 10, AllowPluginCode: true),
				CancellationToken.None,
				source);
			await Assert.That(applied.Value).IsTypeOf<PackageApplyResult>().Because("the confirmation and matching hashes install it");

			var depositedDll = System.IO.Path.Combine(directories.Installed, id, SharpMUSH.Tests.Plugins.PluginPackageFixture.DllName);
			await Assert.That(System.IO.File.Exists(depositedDll)).IsTrue();

			var record = (await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>();
			await Assert.That(record.Kind).IsEqualTo(PackageKind.Plugin)
				.Because("the package's kind must round-trip, so the portal can show a plugin package as one");
			await Assert.That(record.DeployedFiles).IsNotNull();
			await Assert.That(record.DeployedFiles!).Contains(SharpMUSH.Tests.Plugins.PluginPackageFixture.DllName)
				.Because("the deployed file list must round-trip through the active DB provider");

			var uninstalled = await installer.UninstallAsync(id);
			await Assert.That(uninstalled.Value).IsTypeOf<Success>();
			await Assert.That(System.IO.Directory.Exists(System.IO.Path.Combine(directories.Installed, id))).IsFalse();
			await Assert.That((await Registry.GetInstalledPackageAsync(id)).Value).IsTypeOf<NotFound>();
		}
		finally
		{
			SharpMUSH.Tests.Plugins.PluginPackageFixture.Delete(directories);
		}
	}
}
