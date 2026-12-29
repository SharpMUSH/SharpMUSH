using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>A host with a world of its own, since choosing another set of staff roles changes the whole game.</summary>
public class RhostStaffGameServerFactory : ServerWebAppFactory
{
	protected override bool UsesOwnWorld => true;
}

/// <summary>
/// On a game with RhostMUSH's staff levels an admin package's objects are Immortals, and a Wizard may not change an
/// Immortal. The Package Manager writes their locks, so it has to be one too.
/// </summary>
[NotInParallel(nameof(PackageRhostStaffLevelTests))]
public class PackageRhostStaffLevelTests
{
	[ClassDataSource<RhostStaffGameServerFactory>(Shared = SharedType.PerClass)]
	public required RhostStaffGameServerFactory Factory { get; init; }

	/// <summary>The tests share a world, so each starts on SharpMUSH's staff roles whichever ran before it.</summary>
	[Before(Test)]
	public async Task StartOnSharpMUSHsStaffRolesAsync()
	{
		var roles = Factory.Services.GetRequiredService<IRoleRegistryService>();
		foreach (var level in BuiltInRoles.RhostLevels) await roles.RemoveRoleAsync(level.Slug);
		await Factory.Services.GetRequiredService<IExpandedObjectDataService>()
			.SetExpandedServerDataAsync(new StaffLevelChoice { Set = StaffLevelSets.SharpMUSH });
		await Factory.Services.GetRequiredService<IPackagePrivilegeService>().ReconcilePrivilegesAsync();
	}

	[Test]
	public async Task AnAdminPackageWithALockInstallsAndUpgrades()
	{
		var services = Factory.Services;
		var roles = services.GetRequiredService<IRoleRegistryService>();
		var installer = services.GetRequiredService<IPackageInstallService>();
		var manager = (int)DatabaseOptions.PackageManagerOrSeeded(
			services.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue.Database.PackageManager);
		foreach (var level in BuiltInRoles.RhostLevels)
		{
			await roles.UpsertRoleAsync(level);
		}

		await services.GetRequiredService<IExpandedObjectDataService>()
			.SetExpandedServerDataAsync(new StaffLevelChoice { Set = StaffLevelSets.RhostMUSH });
		await Assert.That(await roles.GetObjectRolesAsync(manager)).Contains(BuiltInRoles.WizardSlug);

		(await installer.ApplyAsync(Manifest("1.0.0", "PERM^softcode.use"), Request)).Expect<PackageApplyResult>();
		var held = await roles.GetObjectRolesAsync(manager);
		await Assert.That(held).Contains(BuiltInRoles.ImmortalSlug);
		await Assert.That(held).DoesNotContain(BuiltInRoles.WizardSlug);

		(await installer.ApplyAsync(Manifest("1.1.0", "PERM^config.admin"), Request)).Expect<PackageApplyResult>();
	}

	/// <summary>
	/// A package installed before the game had RhostMUSH's levels: what it granted wizards and royalty reaches immortals and
	/// councilors when the levels are chosen, stays cleared where the game clears it, comes back with a level made anew, and goes with the package.
	/// </summary>
	[Test]
	public async Task ALevelMadeAfterAPackageHasWhatThePackageGrantedTheRoleBehindIt()
	{
		const string permission = "rhostgrant.run";
		var services = Factory.Services;
		var roles = services.GetRequiredService<IRoleRegistryService>();
		var installer = services.GetRequiredService<IPackageInstallService>();
		var privileges = services.GetRequiredService<IPackagePrivilegeService>();
		async Task<PermissionState> StateAsync(string slug) => await roles.GetRoleAsync(slug) is SharpRole role
			? role.Permissions.GetValueOrDefault(permission, PermissionState.Inherit)
			: PermissionState.Inherit;

		(await installer.ApplyAsync(Grants, Request)).Expect<PackageApplyResult>();
		await Assert.That(await StateAsync(BuiltInRoles.WizardSlug)).IsEqualTo(PermissionState.Allow);

		foreach (var level in BuiltInRoles.RhostLevels) await roles.UpsertRoleAsync(level);
		await privileges.ReconcilePrivilegesAsync();
		await Assert.That(await StateAsync(BuiltInRoles.ImmortalSlug)).IsEqualTo(PermissionState.Allow);
		await Assert.That(await StateAsync(BuiltInRoles.CouncilorSlug)).IsEqualTo(PermissionState.Allow);
		await Assert.That(await StateAsync(BuiltInRoles.ArchitectSlug)).IsEqualTo(PermissionState.Inherit);

		var councilor = (await roles.GetRoleAsync(BuiltInRoles.CouncilorSlug)).Expect<SharpRole>();
		councilor.Permissions.Remove(permission);
		await roles.UpsertRoleAsync(councilor);
		await privileges.ReconcilePrivilegesAsync();
		await Assert.That(await StateAsync(BuiltInRoles.CouncilorSlug)).IsEqualTo(PermissionState.Inherit);

		// Going to SharpMUSH's levels and back makes the levels anew, with the grants.
		foreach (var level in BuiltInRoles.RhostLevels) await roles.RemoveRoleAsync(level.Slug);
		await privileges.ReconcilePrivilegesAsync();
		foreach (var level in BuiltInRoles.RhostLevels) await roles.UpsertRoleAsync(level);
		await privileges.ReconcilePrivilegesAsync();
		await Assert.That(await StateAsync(BuiltInRoles.ImmortalSlug)).IsEqualTo(PermissionState.Allow);
		await Assert.That(await StateAsync(BuiltInRoles.CouncilorSlug)).IsEqualTo(PermissionState.Allow);

		await installer.UninstallAsync("rhost-grant-probe");
		await Assert.That(await StateAsync(BuiltInRoles.WizardSlug)).IsEqualTo(PermissionState.Inherit);
		await Assert.That(await StateAsync(BuiltInRoles.ImmortalSlug)).IsEqualTo(PermissionState.Inherit);
		await Assert.That((await roles.GetCustomPermissionsAsync()).Any(p => p.Scope == permission)).IsFalse();
	}

	private static readonly PackageApplyRequest Request = new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", "rhost-staff-probe/", "commit-1", "main"),
		new Dictionary<string, string>(), []);

	private static PackageManifest Grants => Parse("""
			format: "1.25"
			package: rhost-grant-probe
			title: Grant probe
			version: "1.0.0"
			categories:
			  permissions:
			    - name: Grant probe
			      description: A probe's permission.
			permissions:
			  - name: rhostgrant.run
			    category: Grant probe
			grants:
			  wizard: [rhostgrant.run]
			  royalty: [rhostgrant.run]
			objects:
			  - ref: core
			    type: thing
			    name: Grant Probe
			""");

	private static PackageManifest Manifest(string version, string key) => Parse($"""
			format: "1.25"
			package: rhost-staff-probe
			title: Staff level probe
			version: "{version}"
			objects:
			  - ref: core
			    type: thing
			    name: Staff Level Probe
			    privilege: admin
			    locks:
			      staff: "{key}"
			    attributes:
			      NOTE: "probe"
			""");

	private static PackageManifest Parse(string yaml) =>
		new PackageManifestService().ParseManifest(yaml) switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
		};
}
