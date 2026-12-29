using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests;

public static class PackageTestExtensions
{
	/// <summary>
	/// Force-uninstalls <paramref name="packageId"/> as a test's cleanup does, and first the bundled bridges over it to
	/// +help and +config, as the packages page does: a bridge left behind would keep naming the objects of a package that
	/// is gone, and the next install of it would not register again. Both steps run in one hold of the package gate, as the
	/// packages page's do, so another test's install cannot put a bridge back between them.
	/// </summary>
	public static Task<Result<Success>> UninstallWithBridgesAsync(this IServiceProvider services, string packageId)
		=> services.GetRequiredService<IPackageOperationGate>().RunAsync(async () =>
		{
			await services.GetRequiredService<IBundledPackageBootstrap>().UninstallBridgesOverAsync(packageId, CancellationToken.None);
			return await services.GetRequiredService<IPackageInstallService>().UninstallAsync(packageId, force: true, CancellationToken.None);
		});

	/// <summary>
	/// Installs <paramref name="packageId"/> from the package library checkout (<see cref="TestPaths.PackageLibrary"/>),
	/// recorded as from the official library, as a game that installed it from there would have it.
	/// </summary>
	public static async Task<Result<PackageApplyResult>> ApplyFromLibraryAsync(this IServiceProvider services, string packageId)
	{
		var directory = Path.Join(TestPaths.PackageLibrary, packageId);
		if (services.GetRequiredService<IPackageManifestService>().ParseManifest(await File.ReadAllTextAsync(Path.Join(directory, "package.yaml")))
			is not ParsedPackageManifest parsed)
		{
			return new Error<string>($"{packageId}/package.yaml in the package library does not parse.");
		}

		var request = new PackageApplyRequest(
			new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH.Packages", packageId + "/", "library-checkout", "main"),
			new Dictionary<string, string>(), []);
		return await services.GetRequiredService<IPackageInstallService>()
			.ApplyAsync(parsed.Manifest, request, fileSource: new DirectoryPackageFileSource(directory));
	}

	/// <summary>
	/// Installs <paramref name="packageId"/> from its bundled manifest without the <paramref name="plugins"/> it names, which
	/// the test host does not load; the test stands in for what they add.
	/// </summary>
	public static async Task<Result<PackageApplyResult>> ApplyBundledWithoutPluginsAsync(this IServiceProvider services, string packageId,
		params IReadOnlyCollection<string> plugins)
	{
		if (services.GetRequiredService<IPackageManifestService>().ParseManifest(BundledPackages.ManifestYaml(packageId)) is not ParsedPackageManifest parsed)
		{
			return new Error<string>($"The bundled {packageId} package does not parse.");
		}

		var manifest = parsed.Manifest with { Plugins = [.. (parsed.Manifest.Plugins ?? []).Where(plugin => !plugins.Contains(plugin))] };
		return await services.GetRequiredService<IPackageInstallService>().ApplyAsync(manifest, new PackageApplyRequest(
			new PackageApplySource(BundledPackages.SourceRepo, packageId, BundledPackages.SourceCommit, null), new Dictionary<string, string>(), []));
	}

	/// <summary>
	/// Installs a package <paramref name="packageId"/> whose one object holds <c>TRANSFORM`TEST</c> set to
	/// <paramref name="code"/> and fills <paramref name="slot"/> with it, depending on <paramref name="needs"/>, so it runs
	/// after their contributions: how a test adds to a slot the way another package would. Uninstall it with <see cref="UninstallWithBridgesAsync"/>.
	/// </summary>
	public static async Task<Result<PackageApplyResult>> ContributeAsync(this IServiceProvider services, string packageId,
		string slot, string code, params string[] needs)
	{
		var yaml = $"""
			format: "1.28"
			package: {packageId}
			title: Test contribution
			version: "1.0.0"
			{(needs.Length > 0 ? "depends:\n" + string.Join("\n", needs.Select(id => $"  - package: {id}")) : "")}
			objects:
			  - ref: code
			    type: thing
			    name: Test Contribution {packageId}
			    attributes:
			      TRANSFORM`TEST: |-
			        {code}
			contributes:
			  - slot: {slot}
			    object: code
			    attribute: TRANSFORM`TEST
			""";
		if (services.GetRequiredService<IPackageManifestService>().ParseManifest(yaml) is not ParsedPackageManifest parsed)
		{
			return new Error<string>($"The contribution to {slot} from {packageId} does not parse.");
		}

		var request = new PackageApplyRequest(
			new PackageApplySource("https://example.com/tests", packageId + "/", "test", "main"),
			new Dictionary<string, string>(), []);
		return await services.GetRequiredService<IPackageInstallService>().ApplyAsync(parsed.Manifest, request);
	}
}
