using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Plugins;
using Microsoft.Extensions.Logging.Abstractions;

namespace SharpMUSH.Tests.Server.Controllers;

/// <summary>
/// <c>GET /api/packages</c> counts what each package manages without reading the baselines, and reads the
/// dependency table once for every package instead of scanning it per package.
/// </summary>
public class PackagesControllerInstalledTests
{
	private static InstalledPackageRecord Package(string id) =>
		new(id, "1.0.0", "repo", $"{id}/", "commit", "main", DateTimeOffset.UnixEpoch, 1);

	[Test]
	public async Task CountsWithoutBaselinesAndGroupsDependentsFromOneRead()
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackagesAsync().Returns([Package("core"), Package("jobs"), Package("bbs")]);
		registry.CountManagedAttributesAsync("core").Returns(7);
		registry.CountPackageObjectsAsync("core").Returns(2);
		registry.CountManagedAttributesAsync("bbs").Returns(3);
		registry.GetAllPackageDependenciesAsync().Returns([
			new PackageDependencyRecord("jobs", "core", ""),
			new PackageDependencyRecord("bbs", "core", ">=1.0"),
			new PackageDependencyRecord("bbs", "jobs", "")
		]);
		var source = Substitute.For<IPackageSourceService>();
		var manifests = Substitute.For<IPackageManifestService>();
		var directories = PluginPackageFixture.ScratchDirectories();
		var uploads = new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance);
		var controller = new PackagesController(registry, source, manifests, Substitute.For<IPackageInstallService>(),
			Substitute.For<IPackageAuthoringService>(), Substitute.For<IPackageOperationRunner>(), uploads,
			new PackageManifestResolver(registry, source, manifests, uploads, BundledArchives.Off),
			Substitute.For<IAuditLog>(), new EngineVersion(new PackageVersion(2, 0, 0)),
			Substitute.For<SharpMUSH.Library.Services.Interfaces.IBundledPackageBootstrap>());

		var result = (IReadOnlyList<InstalledPackageDto>)((OkObjectResult)(await controller.GetInstalled()).Result!).Value!;

		var byId = result.ToDictionary(p => p.Package.Id);
		await Assert.That(byId["core"].ManagedAttributeCount).IsEqualTo(7);
		await Assert.That(byId["core"].ObjectCount).IsEqualTo(2);
		await Assert.That(byId["core"].Dependents).IsEquivalentTo(new[] { "bbs", "jobs" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(byId["jobs"].Dependents).IsEquivalentTo(new[] { "bbs" });
		await Assert.That(byId["bbs"].Dependents).IsEmpty();
		await Assert.That(byId["bbs"].ManagedAttributeCount).IsEqualTo(3);
		PluginPackageFixture.Delete(directories);
		await registry.DidNotReceive().GetManagedAttributesAsync(Arg.Any<string>());
		await registry.DidNotReceive().GetPackageObjectsAsync(Arg.Any<string>());
		await registry.DidNotReceive().GetPackageDependentsAsync(Arg.Any<string>());
		await registry.Received(1).GetAllPackageDependenciesAsync();
	}
	/// <summary>
	/// A bundled package is listed as a bridge when the catalogue installs it as one (availability-help) or its
	/// manifest says so (availability-alts, which a game installs by choice); a package from elsewhere is not.
	/// </summary>
	[Test]
	public async Task BundledBridgesAreListedAsBridges()
	{
		static InstalledPackageRecord Bundled(string id) => Package(id) with { SourceRepo = BundledPackageSource.SourceRepo };
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackagesAsync().Returns([Bundled("availability"), Bundled("availability-help"),
			Bundled("availability-alts"), Package("census-finger")]);
		registry.GetAllPackageDependenciesAsync().Returns([]);
		var source = Substitute.For<IPackageSourceService>();
		var manifests = new SharpMUSH.Library.Services.PackageManifestService();
		var directories = PluginPackageFixture.ScratchDirectories();
		var uploads = new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance);
		var controller = new PackagesController(registry, source, manifests, Substitute.For<IPackageInstallService>(),
			Substitute.For<IPackageAuthoringService>(), Substitute.For<IPackageOperationRunner>(), uploads,
			new PackageManifestResolver(registry, source, manifests, uploads, BundledArchives.Off), Substitute.For<IAuditLog>(), new(new(2, 0, 0)),
			Substitute.For<IBundledPackageBootstrap>());

		var result = (IReadOnlyList<InstalledPackageDto>)((OkObjectResult)(await controller.GetInstalled()).Result!).Value!;
		PluginPackageFixture.Delete(directories);

		var byId = result.ToDictionary(p => p.Package.Id);
		await Assert.That(byId["availability"].Bridge).IsFalse();
		await Assert.That(byId["availability-help"].Bridge).IsTrue();
		await Assert.That(byId["availability-alts"].Bridge).IsTrue();
		await Assert.That(byId["availability-alts"].Title).IsEqualTo("Availability: public alts");
		await Assert.That(byId["census-finger"].Bridge).IsFalse().Because("only a bundled install reads the bundled manifest");
	}

	/// <summary>The update check, the browse list and the README all show a version published after this server came out.</summary>
	[Test]
	public async Task ANewerBundledVersionIsShownEverywhere()
	{
		const string id = "wiki-reader";
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackageAsync(id).Returns(Package(id) with { SourceRepo = BundledPackageSource.SourceRepo, Version = "0.1.0" });
		var source = Substitute.For<IPackageSourceService>();
		var manifests = new SharpMUSH.Library.Services.PackageManifestService();
		var directories = PluginPackageFixture.ScratchDirectories();
		var uploads = new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance);
		var site = BundledArchives.Site.With(BundledArchives.Zip("1.5.0",
			(id + "/package.yaml", BundledArchives.Manifest(id, "99.0.0")), (id + "/README.md", "# Newer text")));
		var controller = new PackagesController(registry, source, manifests, Substitute.For<IPackageInstallService>(),
			Substitute.For<IPackageAuthoringService>(), Substitute.For<IPackageOperationRunner>(), uploads,
			new PackageManifestResolver(registry, source, manifests, uploads, BundledArchives.From(site)), Substitute.For<IAuditLog>(),
			new(new(2, 0, 0)), Substitute.For<IBundledPackageBootstrap>());

		var update = (PackageUpdateInfo)((OkObjectResult)(await controller.CheckForUpdate(id, CancellationToken.None)).Result!).Value!;
		var browse = (PackageRepoSnapshot)((OkObjectResult)(await controller.Browse("bundled", CancellationToken.None)).Result!).Value!;
		var readme = (ReadmeResponse)((OkObjectResult)(await controller.GetRemoteReadme("bundled", id, null, CancellationToken.None)).Result!).Value!;
		PluginPackageFixture.Delete(directories);

		await Assert.That(update).IsEqualTo(new PackageUpdateInfo("0.1.0", "99.0.0", "abc123", true, false, false));
		await Assert.That(browse.Packages.Count).IsEqualTo(BundledPackages.All.Count);
		await Assert.That(browse.Packages.Single(p => p.PackageId == id).Version).IsEqualTo("99.0.0");
		await Assert.That(readme.Html).Contains("Newer text");
	}

	[Test]
	public async Task RemoteTrustAndRemovalWaitForThePackageOperationGate()
	{
		var registry = Substitute.For<IPackageRegistryService>();
		var source = Substitute.For<IPackageSourceService>();
		var manifests = Substitute.For<IPackageManifestService>();
		var directories = PluginPackageFixture.ScratchDirectories();
		var uploads = new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance);
		var controller = new PackagesController(registry, source, manifests, Substitute.For<IPackageInstallService>(),
			Substitute.For<IPackageAuthoringService>(), Substitute.For<IPackageOperationRunner>(), uploads,
			new PackageManifestResolver(registry, source, manifests, uploads, BundledArchives.Off), Substitute.For<IAuditLog>(), new(new(2, 0, 0)),
			Substitute.For<IBundledPackageBootstrap>());
		var gate = new SharpMUSH.Library.Services.PackageOperationGate();
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var held = gate.RunAsync(async () => { entered.TrySetResult(); await release.Task; return true; });
		try
		{
			await entered.Task;
			var update = controller.UpsertRemote(new("test", "https://example.test/repo", "official", null), gate,
				Substitute.For<ISecretStore>(), new SharpMUSH.Library.Secrets.SecretStoreOptions("/nonexistent", _ => null), CancellationToken.None);
			var remove = controller.DeleteRemote("other", gate, Substitute.For<ISecretStore>(),
				new SharpMUSH.Library.Secrets.SecretStoreOptions("/nonexistent", _ => null), CancellationToken.None);
			await Assert.That(update.IsCompleted).IsFalse();
			await Assert.That(remove.IsCompleted).IsFalse();
			release.TrySetResult();
			await Task.WhenAll(update, remove);
			await registry.Received(1).UpsertPackageRemoteAsync(Arg.Is<PackageRemoteRecord>(r => r.Name == "test" && r.Trust == PackageRemoteTrust.Official));
			await registry.Received(1).RemovePackageRemoteAsync("other");
		}
		finally { release.TrySetResult(); await held; PluginPackageFixture.Delete(directories); }
	}

}
