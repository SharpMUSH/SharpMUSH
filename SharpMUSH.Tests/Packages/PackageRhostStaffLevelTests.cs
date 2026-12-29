using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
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
public class PackageRhostStaffLevelTests
{
	[ClassDataSource<RhostStaffGameServerFactory>(Shared = SharedType.PerClass)]
	public required RhostStaffGameServerFactory Factory { get; init; }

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

	private static readonly PackageApplyRequest Request = new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", "rhost-staff-probe/", "commit-1", "main"),
		new Dictionary<string, string>(), []);

	private static PackageManifest Manifest(string version, string key) =>
		new PackageManifestService().ParseManifest($"""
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
			""") switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
		};
}
