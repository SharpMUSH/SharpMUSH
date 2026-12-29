using System.Text.RegularExpressions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;
using SharpMUSH.Tools.HelpWiki;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// The wiki pages of the <c>-help-wiki</c> packages are written from the systems' <c>+help</c> topics by <c>tools/HelpWiki</c>.
/// </summary>
public partial class HelpWikiPagesTests
{
	[GeneratedRegex(@"- page: ""help:(?<slug>[^""]+)""")]
	private static partial Regex HelpPage();

	[GeneratedRegex(@"\[\[[^\]|]+\|help:(?<slug>[^\]#]+)")]
	private static partial Regex HelpLink();

	private static string Packages()
	{
		for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
		{
			var candidate = Path.Join(directory.FullName, "examples", "packages");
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

	/// <summary>A link to a page that no package brings is a red link on the website, and opens nothing in +help.</summary>
	[Test]
	public async Task EveryLinkToAHelpPage_NamesAPageThatAPackageBrings()
	{
		var directories = HelpWikiPackages().Append("plus-help-wiki").Select(package => Path.Join(Packages(), package)).ToList();
		var pages = directories.SelectMany(directory => HelpPage().Matches(File.ReadAllText(Path.Join(directory, "package.yaml"))))
			.Select(page => page.Groups["slug"].Value)
			.Append("house_rules") // The example in the topic about writing one.
			.ToHashSet(StringComparer.Ordinal);
		var links = directories.SelectMany(directory => Directory.EnumerateFiles(directory, "*.md", SearchOption.AllDirectories))
			.SelectMany(file => HelpLink().Matches(File.ReadAllText(file)).Select(link => (File: file, Slug: link.Groups["slug"].Value)))
			.ToList();

		await Assert.That(links.Count).IsGreaterThan(100);
		await Assert.That(links.Where(link => !pages.Contains(link.Slug)).Select(link => $"{link.File}: {link.Slug}")).IsEmpty();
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
