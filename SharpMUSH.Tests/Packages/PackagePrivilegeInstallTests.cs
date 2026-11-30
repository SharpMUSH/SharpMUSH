using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// An object's <c>privilege:</c> (format 1.25): the install gives the object the role the level is on the game, an
/// upgrade moves it to the role of the new level, a rollback moves it back, and a package that set the WIZARD flag
/// and now says <c>privilege: admin</c> keeps the same role. The shared test world uses SharpMUSH's staff roles.
/// </summary>
public class PackagePrivilegeInstallTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private IRoleRegistryService Roles => Services.GetRequiredService<IRoleRegistryService>();

	private static string NewId()
		=> $"privilege-{new string([.. TestIsolationHelpers.GenerateUniqueName("p").Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant()}";

	private static PackageApplyRequest Request(string id) => new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{id}/", "commit-1", "main"),
		new Dictionary<string, string>(), []);

	private static PackageManifest Manifest(string id, string version, string format, string structure) =>
		new PackageManifestService().ParseManifest($"""
			format: "{format}"
			package: {id}
			title: Privilege probe
			version: "{version}"
			objects:
			  - ref: core
			    type: thing
			    name: Privilege Probe
			{structure}
			    attributes:
			      NOTE: "probe"
			""") switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
		};

	private async Task<IReadOnlyList<string>> RolesOfAsync(PackageApplyResult applied)
	{
		var objid = applied.CreatedObjects.TryGetValue("core", out var created) ? created : throw new InvalidOperationException("core was not created");
		var number = HelperFunctions.ParseDbRef(objid) is DBRef dbref ? dbref.Number : throw new InvalidOperationException(objid);
		return await Roles.GetObjectRolesAsync(number);
	}

	private async Task<IReadOnlyList<string>> RolesOfAsync(string id)
	{
		var record = (await Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync(id)).Single(o => o.Ref == "core");
		var number = HelperFunctions.ParseDbRef(record.Objid) is DBRef dbref ? dbref.Number : throw new InvalidOperationException(record.Objid);
		return await Roles.GetObjectRolesAsync(number);
	}

	[Test]
	public async Task Install_GivesTheLevelsRole_UpgradeMovesIt_RollbackMovesItBack()
	{
		var id = NewId();

		var installed = (await Installer.ApplyAsync(Manifest(id, "1.0.0", "1.25", "    privilege: builder"), Request(id)))
			.Expect<PackageApplyResult>();
		await Assert.That(await RolesOfAsync(installed)).Contains(BuiltInRoles.BuilderSlug);

		(await Installer.ApplyAsync(Manifest(id, "1.1.0", "1.25", "    privilege: staff"), Request(id))).Expect<PackageApplyResult>();
		var staff = await RolesOfAsync(id);
		await Assert.That(staff).Contains(BuiltInRoles.RoyaltySlug);
		await Assert.That(staff).DoesNotContain(BuiltInRoles.BuilderSlug);

		(await Installer.RollbackAsync(id, 1)).Expect<PackageRollbackResult>();
		var rolledBack = await RolesOfAsync(id);
		await Assert.That(rolledBack).Contains(BuiltInRoles.BuilderSlug);
		await Assert.That(rolledBack).DoesNotContain(BuiltInRoles.RoyaltySlug);
	}

	[Test]
	public async Task AWizardFlagMovedToPrivilegeAdmin_KeepsTheWizardRole()
	{
		var id = NewId();

		var installed = (await Installer.ApplyAsync(Manifest(id, "1.0.0", "1.24", "    flags: [WIZARD]"), Request(id)))
			.Expect<PackageApplyResult>();
		await Assert.That(await RolesOfAsync(installed)).Contains(BuiltInRoles.WizardSlug);

		(await Installer.ApplyAsync(Manifest(id, "1.1.0", "1.25", "    privilege: admin"), Request(id))).Expect<PackageApplyResult>();
		await Assert.That(await RolesOfAsync(id)).Contains(BuiltInRoles.WizardSlug);

		// Nothing to change while the game keeps its staff roles.
		var notes = await Services.GetRequiredService<IPackagePrivilegeService>().ReconcilePrivilegesAsync();
		await Assert.That(notes.Any(note => note.StartsWith(id, StringComparison.Ordinal))).IsFalse();
	}
}
