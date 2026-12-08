using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>Who made a package, as its manifest says, and how the lists that offer it carry that.</summary>
public class PackageCreditsTests
{
	private readonly PackageManifestService _service = new();

	private PackageManifest Parse(string credits) => _service.ParseManifest(
		$"""
		format: 1
		package: credited
		version: 1.0.0
		{credits}
		description: "Credited package"
		objects:
		  - ref: core
		    type: thing
		    name: Core
		""").Expect<ParsedPackageManifest>().Manifest;

	[Test]
	public async Task TheManifestsAuthorsLicenseAndHomepageAreTheCredits()
	{
		var credits = PackageCredits.Of(Parse("authors: [Ada, Grace]\nlicense: LicenseRef-Salvage-Union-OGL-1.0b\nhomepage: https://example.com/pkg"));

		await Assert.That(credits).IsNotNull();
		await Assert.That(credits!.Authors).IsEquivalentTo((string[])["Ada", "Grace"]);
		await Assert.That(credits.AuthorList).IsEqualTo("Ada, Grace");
		await Assert.That(credits.License).IsEqualTo("LicenseRef-Salvage-Union-OGL-1.0b");
		await Assert.That(credits.LicenseName).IsEqualTo("Salvage-Union-OGL-1.0b");
		await Assert.That(credits.Homepage).IsEqualTo("https://example.com/pkg");
	}

	[Test]
	public async Task AManifestThatNamesNoneHasNoCredits()
		=> await Assert.That(PackageCredits.Of(Parse(""))).IsNull();

	[Test]
	public async Task ALicenseAloneIsStillCredited()
	{
		var credits = PackageCredits.Of(Parse("license: MIT"));

		await Assert.That(credits).IsNotNull();
		await Assert.That(credits!.Authors).IsEmpty();
		await Assert.That(credits.LicenseName).IsEqualTo("MIT");
	}

	[Test]
	public async Task TheLibraryListingCarriesTheCredits()
	{
		var entry = PackageRepoEntry.From("credited", Parse("authors: [Balerion300]\nlicense: MIT"), []);

		await Assert.That(entry.Credits).IsNotNull();
		await Assert.That(entry.Credits!.AuthorList).IsEqualTo("Balerion300");
		await Assert.That(entry.Credits.LicenseName).IsEqualTo("MIT");
	}
}
