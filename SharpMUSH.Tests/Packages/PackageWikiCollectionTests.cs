using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>A package may list its wiki pages in the collection of a package it depends on (<c>wiki_collection:</c>).</summary>
public class PackageWikiCollectionTests
{
	private readonly PackageManifestService _service = new();

	private PackageManifestResult<ParsedPackageManifest> Parse(string extra, string format = "1.36") =>
		_service.ParseManifest($"""
			format: "{format}"
			package: jobs-pages
			title: Jobs pages
			version: 1.0.0
			depends:
			  - package: help-pages
			    version: ">=1.0"
			wiki:
			  - page: help:jobs
			    title: Jobs
			    markdown: Text.

			""" + extra + "\n");

	[Test]
	public async Task TheNamedPackageIsReadAndWrittenBack()
	{
		var parsed = Parse("wiki_collection: help-pages").Expect<ParsedPackageManifest>();
		await Assert.That(parsed.Manifest.WikiCollection).IsEqualTo("help-pages");
		await Assert.That(parsed.Warnings).IsEmpty();

		var again = _service.ParseManifest(PackageManifestWriter.Write(parsed.Manifest)).Expect<ParsedPackageManifest>();
		await Assert.That(again.Manifest.WikiCollection).IsEqualTo("help-pages");
	}

	[Test]
	[Arguments("wiki_collection: another-package")]
	[Arguments("wiki_collection: jobs-pages")]
	[Arguments("wiki_collection: [help-pages]")]
	[Arguments("wiki_collection:")]
	public async Task OnlyADependencyCanBeNamed(string line)
	{
		var failure = Parse(line).Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(issue => issue.Path == "wiki_collection")).IsTrue();
	}

	[Test]
	[Arguments("wiki_collection_name: Jobs", "wiki_collection_name")]
	[Arguments("wiki_landing_page: help:jobs", "wiki_landing_page")]
	public async Task TheCollectionsNameAndEntranceBelongToTheNamedPackage(string line, string path)
	{
		var failure = Parse("wiki_collection: help-pages\n" + line).Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(issue => issue.Path == path)).IsTrue();
	}

	[Test]
	public async Task AnEarlierFormatWarnsAndIgnoresTheKey()
	{
		var parsed = Parse("wiki_collection: another-package", "1.35").Expect<ParsedPackageManifest>();
		await Assert.That(parsed.Manifest.WikiCollection).IsNull();
		await Assert.That(parsed.Warnings.Any(issue => issue.Path == "wiki_collection" && issue.Message.Contains("1.36", StringComparison.Ordinal))).IsTrue();
	}
}
