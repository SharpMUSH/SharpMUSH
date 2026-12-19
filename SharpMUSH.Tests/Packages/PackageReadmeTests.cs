using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A package's README: read beside its manifest, kept with the revision an apply records, and shown for the
/// version installed.
/// </summary>
public class PackageReadmeTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

	private sealed class Files(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default) =>
			Task.FromResult(files.GetValueOrDefault(path));
	}

	private static Files With(params (string Name, string Text)[] files) =>
		new(files.ToDictionary(f => f.Name, f => Encoding.UTF8.GetBytes(f.Text)));

	[Test]
	public async Task Read_TakesTheFirstNameFound_WithLineEndingsAndBomNormalized()
	{
		var readme = (await PackageReadme.ReadAsync(With(("readme.md", "lower"), ("README.md", "﻿# Title\r\nBody\r\n"))))
			.Expect<string>();

		await Assert.That(readme).IsEqualTo("# Title\nBody\n");
	}

	[Test]
	public async Task Read_NoSource_NoFile_TooLarge_OrNotUtf8_IsNotFound()
	{
		await Assert.That((await PackageReadme.ReadAsync(null)).Value).IsTypeOf<NotFound>();
		await Assert.That((await PackageReadme.ReadAsync(With(("NOTES.md", "x")))).Value).IsTypeOf<NotFound>();
		await Assert.That((await PackageReadme.ReadAsync(With(("README.md", new string('a', PackageReadme.MaxBytes + 1))))).Value)
			.IsTypeOf<NotFound>();
		await Assert.That(PackageReadme.Decode([0xC3, 0x28]).Value).IsTypeOf<NotFound>();
	}

	/// <summary>Every bundled package that has a README in examples/packages ships it in the image.</summary>
	[Test]
	public async Task BundledPackages_EmbedTheirReadmes()
	{
		var examples = Path.Join(FindRepoRoot(), "examples", "packages");
		foreach (var descriptor in BundledPackages.All)
		{
			var file = Path.Join(examples, descriptor.PackageId, "README.md");
			if (!File.Exists(file))
			{
				continue;
			}

			var embedded = BundledPackages.EmbeddedReadme(descriptor.PackageId)
				.Expect<string>($"{descriptor.PackageId}'s README.md must be an EmbeddedResource");
			await Assert.That(embedded).IsEqualTo((await File.ReadAllTextAsync(file)).ReplaceLineEndings("\n"));
		}
	}

	/// <summary>
	/// Every picture a bundled package's README names, its logo and its screenshots under <c>shots/</c>, ships in the
	/// image and reads back from the package's files without a warning.
	/// </summary>
	[Test]
	public async Task BundledPackages_ReadTheirReadmePictures()
	{
		var pipeline = new WikiMarkdigPipeline();
		var pictured = 0;
		foreach (var descriptor in BundledPackages.All)
		{
			if (BundledPackages.EmbeddedReadme(descriptor.PackageId) is not string readme)
			{
				continue;
			}

			var urls = pipeline.ReadmePictureUrls(readme);
			var read = await PackageReadmePictures.ReadAsync(urls, BundledPackages.Files(descriptor.PackageId));

			await Assert.That(read.Warnings).IsEmpty().Because($"{descriptor.PackageId}'s README pictures must all be embedded");
			await Assert.That(read.Pictures.Count).IsEqualTo(urls.Count);
			pictured += urls.Count > 0 ? 1 : 0;
		}

		await Assert.That(pictured).IsGreaterThan(0);
	}

	/// <summary>A bundled package with no README of its own gets one written from its manifest.</summary>
	[Test]
	public async Task BundledPackage_WithoutReadme_IsDescribedFromItsManifest()
	{
		var descriptor = BundledPackages.Find("jobs-help").Expect<BundledPackages.Descriptor>();
		await Assert.That(BundledPackages.EmbeddedReadme("jobs-help").Value).IsTypeOf<NotFound>();

		var manifest = new PackageManifestService().ParseManifest(BundledPackages.ManifestYaml("jobs-help"))
			.Expect<ParsedPackageManifest>().Manifest;
		var readme = BundledPackages.Readme(descriptor, manifest);

		await Assert.That(readme).StartsWith($"# jobs-help {manifest.Version}");
		await Assert.That(readme).Contains("Shipped with this server and not installed automatically.");
	}

	/// <summary>A written README lists the objects a package creates, not the ones it only attaches attributes to.</summary>
	[Test]
	public async Task DescribedReadme_ListsCreatedObjectsOnly()
	{
		var descriptor = BundledPackages.Find("casefiles-scene").Expect<BundledPackages.Descriptor>();
		var manifest = new PackageManifestService().ParseManifest(BundledPackages.ManifestYaml("casefiles-scene"))
			.Expect<ParsedPackageManifest>().Manifest;
		await Assert.That(BundledPackages.EmbeddedReadme("casefiles-scene").Value).IsTypeOf<NotFound>();
		await Assert.That(manifest.Objects.Any(o => o.IsAttach)).IsTrue().Because("casefiles-scene attaches to another package's object");

		var creates = BundledPackages.Readme(descriptor, manifest).Split("## Creates\n")[1].Split('\n');

		await Assert.That(creates).IsEquivalentTo(manifest.Objects.Where(o => !o.IsAttach).Select(o => $"- {o.Name} (`{o.Type}`)"));
	}

	/// <summary>
	/// The README shown is the current revision's: an upgrade replaces it, an upgrade without one clears it, and a
	/// rollback brings back the one that revision was applied with.
	/// </summary>
	[Test, NotInParallel]
	public async Task Readme_FollowsTheCurrentRevision()
	{
		var id = $"readme-{Guid.NewGuid():N}";
		var manifest = new PackageManifestService().ParseManifest($$"""
			package: {{id}}
			version: "1.0"
			objects:
			  - ref: thing
			    type: thing
			    name: Readme Thing
			""").Expect<ParsedPackageManifest>().Manifest;

		Task<Result<PackageApplyResult>> Apply(string? readme, string commit) => Installer.ApplyAsync(manifest,
			new PackageApplyRequest(new PackageApplySource("https://example.invalid/packages", id, commit, null),
				new Dictionary<string, string>(), [], Readme: readme));

		await Assert.That((await Installer.GetReadmeAsync(id)).Value).IsTypeOf<NotFound>().Because("not installed yet");

		(await Apply("# First\n", "c1")).Expect<PackageApplyResult>();
		await Assert.That((await Installer.GetReadmeAsync(id)).Expect<string>()).IsEqualTo("# First\n");

		(await Apply("# Second\n", "c2")).Expect<PackageApplyResult>();
		await Assert.That((await Installer.GetReadmeAsync(id)).Expect<string>()).IsEqualTo("# Second\n");

		(await Apply(null, "c3")).Expect<PackageApplyResult>();
		await Assert.That((await Installer.GetReadmeAsync(id)).Value).IsTypeOf<NotFound>();

		(await Installer.RollbackAsync(id, 1)).Expect<PackageRollbackResult>();
		await Assert.That((await Installer.GetReadmeAsync(id)).Expect<string>()).IsEqualTo("# First\n");

		(await Installer.UninstallAsync(id, force: true)).Expect<Success>();
		await Assert.That((await Installer.GetReadmeAsync(id)).Value).IsTypeOf<NotFound>();
	}

	private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

	/// <summary>
	/// The pictures a README names are read from the package, each path once however it is written; one that cannot be
	/// shown is left out with a line that names it and says why.
	/// </summary>
	[Test]
	public async Task Pictures_AreReadFromThePackage_AndTheRestAreNamed()
	{
		var files = new Files(new()
		{
			["shots/board 1.png"] = Png,
			["shots/fake.png"] = Encoding.UTF8.GetBytes("not a picture"),
			["shots/run.svg"] = Encoding.UTF8.GetBytes("<svg><script>alert(1)</script></svg>"),
			["notes.txt"] = Encoding.UTF8.GetBytes("text")
		});

		var read = await PackageReadmePictures.ReadAsync(
			["shots/board%201.png", "./shots/board 1.png?v=2", "shots/fake.png", "shots/run.svg", "notes.txt", "gone.png", "../up.png"],
			files);

		await Assert.That(read.Pictures.Select(p => p.Path)).IsEquivalentTo(["shots/board 1.png"]);
		await Assert.That(read.Pictures[0].ContentType).IsEqualTo("image/png");
		await Assert.That(read.Warnings).Count().IsEqualTo(4);
		await Assert.That(read.Warnings).Contains("README picture shots/fake.png is left out: shots/fake.png is not the kind of picture its name says.");
		await Assert.That(read.Warnings).Contains("README picture shots/run.svg is left out: shots/run.svg holds script, which a packaged picture may not.");
		await Assert.That(read.Warnings).Contains("README picture notes.txt is left out: it is not a PNG, JPEG, GIF, WebP, AVIF or SVG picture.");
		await Assert.That(read.Warnings).Contains("README picture gone.png is left out: it is not in the package.");
	}

	/// <summary>Past the README's total, a picture is left out rather than read.</summary>
	[Test]
	public async Task Pictures_PastTheTotal_AreLeftOut()
	{
		var big = new byte[PackageThemeFiles.MaxImageBytes];
		Png.CopyTo(big, 0);
		var files = new Files(new() { ["a.png"] = big, ["b.png"] = big, ["c.png"] = big });

		var read = await PackageReadmePictures.ReadAsync(["a.png", "b.png", "c.png"], files);

		await Assert.That(read.Pictures.Select(p => p.Path)).IsEquivalentTo(["a.png", "b.png"]);
		await Assert.That(read.Warnings.Single()).IsEqualTo("README picture c.png is left out: the README's pictures are larger than 8 MB in all.");
	}

	/// <summary>A README rendered with its pictures shows each as a data URL, by any spelling of its path.</summary>
	[Test]
	public async Task Addresses_AreDataUrlsByPath()
	{
		var address = PackageReadmePictures.Addresses([new PackageReadmePicture("shots/board.png", "image/png", Png)]);

		await Assert.That(address("./shots/board.png")).IsEqualTo($"data:image/png;base64,{Convert.ToBase64String(Png)}");
		await Assert.That(address("shots/other.png")).IsNull();
	}

	/// <summary>
	/// A README that names one picture over and over embeds it only until the README's total is used up; the rest show
	/// their description.
	/// </summary>
	[Test]
	public async Task Addresses_CountEveryUse_TowardTheTotal()
	{
		var big = new byte[3 * 1024 * 1024];
		Png.CopyTo(big, 0);
		var address = PackageReadmePictures.Addresses([new PackageReadmePicture("shots/big.png", "image/png", big)]);

		var answers = Enumerable.Range(0, 5).Select(_ => address("shots/big.png")).ToList();

		await Assert.That(answers.Count(answer => answer is not null)).IsEqualTo(2);
		await Assert.That(answers[2]).IsNull();
	}

	/// <summary>The rendered README holds a repeated picture only as many times as the total allows.</summary>
	[Test]
	public async Task RenderedReadme_RepeatsAPictureOnlyWithinTheTotal()
	{
		var big = new byte[3 * 1024 * 1024];
		Png.CopyTo(big, 0);
		var markdown = string.Concat(Enumerable.Repeat("![Board](shots/big.png)\n\n", 10));
		var html = new WikiMarkdigPipeline().RenderReadmeToHtml(markdown,
			PackageReadmePictures.Addresses([new PackageReadmePicture("shots/big.png", "image/png", big)]));

		await Assert.That(html.Split("data:image/png;base64,").Length - 1).IsEqualTo(2);
		await Assert.That(html.Split("Board").Length - 1).IsEqualTo(10);
	}

	/// <summary>
	/// The revision keeps the README's pictures with its text: an upgrade replaces them, and a rollback brings back the
	/// ones that revision was applied with.
	/// </summary>
	[Test, NotInParallel]
	public async Task ReadmePictures_FollowTheCurrentRevision()
	{
		var id = $"readme-pictures-{Guid.NewGuid():N}";
		var manifest = new PackageManifestService().ParseManifest($$"""
			package: {{id}}
			version: "1.0"
			objects:
			  - ref: thing
			    type: thing
			    name: Readme Picture Thing
			""").Expect<ParsedPackageManifest>().Manifest;
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();

		Task<Result<PackageApplyResult>> Apply(string path, string commit) => Installer.ApplyAsync(manifest,
			new PackageApplyRequest(new PackageApplySource("https://example.invalid/packages", id, commit, null),
				new Dictionary<string, string>(), [], Readme: $"![Board]({path})\n")
			{
				ReadmePictures = [new PackageReadmePicture(path, "image/png", Png)]
			});

		(await Apply("first.png", "c1")).Expect<PackageApplyResult>();
		(await Apply("second.png", "c2")).Expect<PackageApplyResult>();
		var current = (await InstalledPackageReadme.ReadAsync(registry, id)).Expect<PackageReadmeContent>();
		await Assert.That(current.Pictures.Select(p => p.Path)).IsEquivalentTo(["second.png"]);
		await Assert.That(current.Pictures[0].Content).IsEquivalentTo(Png);

		(await Installer.RollbackAsync(id, 1)).Expect<PackageRollbackResult>();
		var rolledBack = (await InstalledPackageReadme.ReadAsync(registry, id)).Expect<PackageReadmeContent>();
		await Assert.That(rolledBack.Markdown).IsEqualTo("![Board](first.png)\n");
		await Assert.That(rolledBack.Pictures.Select(p => p.Path)).IsEquivalentTo(["first.png"]);

		(await Installer.UninstallAsync(id, force: true)).Expect<Success>();
	}

	private static string FindRepoRoot()
	{
		var directory = new DirectoryInfo(AppContext.BaseDirectory);
		while (directory is not null && !File.Exists(Path.Join(directory.FullName, "SharpMUSH.sln")))
		{
			directory = directory.Parent;
		}

		return directory?.FullName ?? throw new DirectoryNotFoundException("SharpMUSH.sln not found above the test output.");
	}
}
