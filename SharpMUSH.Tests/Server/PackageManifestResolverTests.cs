using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Plugins;

namespace SharpMUSH.Tests.Server;

public class PackageManifestResolverTests
{
	private sealed class MutableFiles : IPackageFileSource
	{
		public byte[] Bytes { get; set; } = [1, 2, 3];
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult<byte[]?>(path switch
			{
				PluginPackageFixture.DllName => Bytes,
				"plugin.json" => PluginPackageFixture.PluginJson("sample"),
				_ => null
			});
	}
	private static readonly PackageRemoteRecord Remote = new("test", "https://example.test/repo", PackageRemoteTrust.Unknown, "main");
	private const string Yaml = "package: sample\nversion: 1.0.0\nobjects:\n  - ref: root\n    name: Sample\n    type: thing\n";

	private sealed class Fixture : IDisposable
	{
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();
		public IPackageSourceService Source { get; } = Substitute.For<IPackageSourceService>();
		private readonly Library.Plugins.PluginDirectories directories = PluginPackageFixture.ScratchDirectories();
		public PackageManifestResolver Resolver { get; }
		public Fixture(BundledPackageUpdates? bundled = null)
		{
			var manifests = new PackageManifestService();
			Registry.GetPackageRemoteAsync("test").Returns(Remote);
			Source.RefreshAsync(Remote, Arg.Any<CancellationToken>()).Returns(new PackageRepoSnapshot("test", Remote.Url, "new", []));
			Source.GetManifestAsync(Remote, "sample", null, Arg.Any<CancellationToken>()).Returns(new PackageManifestSource(Yaml, "new", null));
			Source.GetFileSourceAsync(Remote, "sample", "new", Arg.Any<CancellationToken>()).Returns(new Error<string>("no files"));
			Resolver = new(Registry, Source, manifests, new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance), bundled ?? BundledArchives.Off);
		}
		public void Dispose() => PluginPackageFixture.Delete(directories);
	}

	[Test]
	public async Task RefreshesBeforeResolvingAndBindsTrust()
	{
		using var f = new Fixture();
		var first = (await f.Resolver.ResolveAsync(new("test", "sample"), true, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		Received.InOrder(() =>
		{
			f.Source.RefreshAsync(Remote, Arg.Any<CancellationToken>());
			f.Source.GetManifestAsync(Remote, "sample", null, Arg.Any<CancellationToken>());
		});
		f.Registry.GetPackageRemoteAsync("test").Returns(Remote with { Trust = PackageRemoteTrust.Official });
		f.Source.GetManifestAsync(Arg.Any<PackageRemoteRecord>(), "sample", null, Arg.Any<CancellationToken>()).Returns(new PackageManifestSource(Yaml, "new", null));
		f.Source.GetFileSourceAsync(Arg.Any<PackageRemoteRecord>(), "sample", "new", Arg.Any<CancellationToken>()).Returns(new Error<string>("no files"));
		var second = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(first.Fingerprint).IsNotEqualTo(second.Fingerprint);
	}

	[Test]
	public async Task RefreshFailureDoesNotUseCachedManifest()
	{
		using var f = new Fixture();
		f.Source.RefreshAsync(Remote, Arg.Any<CancellationToken>()).Returns(new Error<string>("fetch failed"));
		var failure = (await f.Resolver.ResolveAsync(new("test", "sample"), true, CancellationToken.None)).Expect<PackageManifestResolutionFailure>();
		await Assert.That(failure.Message).Contains("fetch failed");
		await f.Source.DidNotReceive().GetManifestAsync(Arg.Any<PackageRemoteRecord>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task OrdinaryResolutionPreservesCacheAndInvalidManifestStatus()
	{
		using var f = new Fixture();
		f.Source.GetManifestAsync(Remote, "sample", null, Arg.Any<CancellationToken>()).Returns(new PackageManifestSource("not: a package", "new", null));
		var failure = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<PackageManifestResolutionFailure>();
		await Assert.That(failure.StatusCode).IsEqualTo(422);
		await Assert.That(failure.Issues).IsNotEmpty();
		await f.Source.DidNotReceive().RefreshAsync(Arg.Any<PackageRemoteRecord>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task CatalogueHonoursVersionAndNormalizesPath()
	{
		using var f = new Fixture();
		var id = BundledPackages.All.First().PackageId;
		var found = (await f.Resolver.ResolveAsync(new(BundledPackages.RemoteName, $"/{id}/"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(found.ApplyPath).IsEqualTo(id);
		var failure = (await f.Resolver.ResolveAsync(new(BundledPackages.RemoteName, id, "9999.0.0"), false, CancellationToken.None)).Expect<PackageManifestResolutionFailure>();
		await Assert.That(failure.StatusCode).IsEqualTo(404);
	}

	[Test]
	public async Task CatalogueInstallsTheNewerVersionPublishedForThisServer()
	{
		const string id = "wiki-reader";
		using var f = new Fixture(BundledArchives.From(BundledArchives.Site.With(BundledArchives.Zip("1.5.0",
			(id + "/package.yaml", BundledArchives.Manifest(id, "99.0.0")), (id + "/README.md", "# Newer")))));

		var found = (await f.Resolver.ResolveAsync(new(BundledPackages.RemoteName, id, "99.0.0"), true, CancellationToken.None))
			.Expect<ResolvedPackageManifest>();

		await Assert.That(found.Manifest.Version.ToString()).IsEqualTo("99.0.0");
		await Assert.That(found.Source.Commit).IsEqualTo("abc123");
		await Assert.That(found.Remote.Url).IsEqualTo(BundledPackages.SourceRepo);
		await Assert.That(found.Readme).IsEqualTo("# Newer");
	}

	/// <summary>
	/// The catalogue's UI package resolves with the files the server embeds, and those files deploy through the same
	/// installer a UI package from a remote uses.
	/// </summary>
	[Test]
	public async Task CatalogueUiPackageResolvesWithItsEmbeddedFilesAndDeploys()
	{
		using var f = new Fixture();
		var found = (await f.Resolver.ResolveAsync(new(BundledPackages.RemoteName, "builder-graph"), false, CancellationToken.None))
			.Expect<ResolvedPackageManifest>();
		await Assert.That(found.Manifest.Kind).IsEqualTo(PackageKind.Ui);
		await Assert.That(found.BinaryBytes).IsGreaterThan(0L);

		var directories = PluginPackageFixture.ScratchDirectories();
		try
		{
			var installer = new PluginPackageInstaller(Substitute.For<IPluginManager>(), new(true), directories,
				NullLogger<PluginPackageInstaller>.Instance);
			var request = new PackageApplyRequest(new(BundledPackages.SourceRepo, found.ApplyPath, BundledPackages.SourceCommit, null),
				new Dictionary<string, string>(), [], AllowPluginCode: true);
			await Assert.That(await installer.DeployAsync(found.Manifest, request, found.Files!) is IReadOnlyList<string>).IsTrue();
			await Assert.That(await new Library.Applications.UiPackageStore(directories).GetAsync("builder-graph")).IsNotNull();
		}
		finally { PluginPackageFixture.Delete(directories); }
	}

	[Test]
	public async Task BinarySnapshotAndFingerprintBindActualBytes()
	{
		using var f = new Fixture();
		var files = new MutableFiles();
		f.Source.GetManifestAsync(Remote, "sample", null, Arg.Any<CancellationToken>()).Returns(
			new PackageManifestSource(PluginPackageFixture.Yaml("sample", dllSha: new string('0', 64)), "new", null));
		f.Source.GetFileSourceAsync(Remote, "sample", "new", Arg.Any<CancellationToken>()).Returns(files);
		var first = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(first.BinaryBytes).IsEqualTo(3L + PluginPackageFixture.PluginJson("sample").LongLength);
		files.Bytes[0] = 9;
		var original = await first.Files!.ReadFileAsync(PluginPackageFixture.DllName);
		await Assert.That(original![0]).IsEqualTo((byte)1);
		original[0] = 8;
		await Assert.That((await first.Files.ReadFileAsync(PluginPackageFixture.DllName))![0]).IsEqualTo((byte)1);
		var second = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(first.Fingerprint).IsNotEqualTo(second.Fingerprint);
	}

	private sealed class ReadmeFiles(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.GetValueOrDefault(path));
	}

	/// <summary>
	/// The README's pictures are read with it and are part of what was reviewed: a changed picture changes the
	/// fingerprint, and one that cannot be shown is a warning on the review.
	/// </summary>
	[Test]
	public async Task ReadsTheReadmesPictures_IntoTheReview()
	{
		using var f = new Fixture();
		byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];
		var files = new Dictionary<string, byte[]>
		{
			["README.md"] = System.Text.Encoding.UTF8.GetBytes("# Sample\n\n![Board](shots/board.png) ![Gone](gone.png)\n"),
			["shots/board.png"] = png
		};
		f.Source.GetFileSourceAsync(Remote, "sample", "new", Arg.Any<CancellationToken>()).Returns(new ReadmeFiles(files));

		var first = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(first.ReadmePictures.Select(p => p.Path)).IsEquivalentTo(["shots/board.png"]);
		await Assert.That(first.Warnings).Contains("README picture gone.png is left out: it is not in the package.");

		files["shots/board.png"] = [.. png, 2];
		var second = (await f.Resolver.ResolveAsync(new("test", "sample"), false, CancellationToken.None)).Expect<ResolvedPackageManifest>();
		await Assert.That(second.Fingerprint).IsNotEqualTo(first.Fingerprint);
	}
}
