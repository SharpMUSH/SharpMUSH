using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;
using SharpMUSH.Tools.HelpWiki;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// The wiki pages of the <c>-help-wiki</c> packages are written from the systems' <c>+help</c> topics by <c>tools/HelpWiki</c>.
/// </summary>
public class HelpWikiPagesTests
{
	private static string Packages()
	{
		for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
		{
			var candidate = Path.Combine(directory.FullName, "examples", "packages");
			if (Directory.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new DirectoryNotFoundException("examples/packages is not above the test's own directory.");
	}

	public static IEnumerable<string> HelpWikiPackages() => HelpWikiPages.PackagesIn(Packages());

	[Test]
	[MethodDataSource(nameof(HelpWikiPackages))]
	public async Task ThePages_AreWhatTheTopicsSay(string package)
	{
		var output = HelpWikiPages.Build(Packages(), package);

		await Assert.That(HelpWikiPages.Differences(Packages(), output)).IsEmpty()
			.Because("a topic changed: run `dotnet run --project tools/HelpWiki -- examples/packages` and raise the package's version");
	}

	[Test]
	[MethodDataSource(nameof(HelpWikiPackages))]
	public async Task TheServerCarriesEveryPage(string package)
	{
		var manifest = new PackageManifestService().ParseManifest(BundledPackages.ManifestYaml(package)).Expect<ParsedPackageManifest>().Manifest;
		var files = manifest.WikiPages.Select(page => page.File).OfType<string>().ToList();

		await Assert.That(files).IsNotEmpty();
		foreach (var file in files)
		{
			await Assert.That(await BundledPackages.Files(package).ReadFileAsync(file)).IsNotNull().Because($"{package}'s {file} is embedded");
		}
	}

	[Test]
	[Arguments(@"Read it with %[brackets%] \[here\], 50%% off", "Read it with [brackets] [here], 50% off")]
	[Arguments("`[census theme]` stays", "`[census theme]` stays")]
	[Arguments("one%rtwo%bthree", "one\ntwo three")]
	public async Task Plain_RemovesTheEscapes(string stored, string shown) =>
		await Assert.That(HelpWikiPages.Plain(stored)).IsEqualTo(shown);

	[Test]
	[Arguments("Hello [name(%#)]")]
	[Arguments("Hello %#")]
	[Arguments("Kept on {{logger}}")]
	public async Task Plain_RefusesATopicThatRunsSoftcode(string stored) =>
		await Assert.That(HelpWikiPages.Plain(stored)).IsNull();
}
