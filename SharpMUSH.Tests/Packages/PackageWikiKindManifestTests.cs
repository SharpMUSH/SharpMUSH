using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary><c>kind: wiki</c>, a page's <c>private:</c> block and <c>pin_order:</c> (format 1.26), as the manifest reads them.</summary>
public class PackageWikiKindManifestTests
{
	private readonly PackageManifestService _service = new();

	private static string Header(string format = "\"1.26\"", string kind = "wiki")
		=> $"""
			format: {format}
			package: fk-wiki
			title: "Final Kingdom: wiki"
			kind: {kind}
			version: 1.0.0
			""";

	private const string Pages = """
		wiki:
		  - page: main:final_kingdom
		    title: Final Kingdom χ
		    categories: [Community]
		    markdown: The setting.
		  - page: category:community
		    title: Community
		    pin: true
		    markdown: Who plays here.
		  - page: category:worlds
		    title: Worlds
		    pin: true
		    markdown: Every world.
		""";

	private PackageManifestResult<ParsedPackageManifest> Parse(string yaml) => _service.ParseManifest(yaml);

	private IReadOnlyList<PackageManifestIssue> Errors(string yaml)
		=> Parse(yaml).Expect<PackageManifestFailure>().Issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).ToList();

	private IReadOnlyList<PackageManifestIssue> Warnings(string yaml)
		=> Parse(yaml).Expect<ParsedPackageManifest>().Warnings;

	[Test]
	public async Task AWikiPackageReadsItsPagesAndPinOrder()
	{
		var manifest = Parse(Header() + "\n" + Pages + "\npin_order: [worlds, community]\n").Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.Wiki);
		await Assert.That(manifest.Objects).IsEmpty();
		await Assert.That(manifest.PinOrder!).IsEquivalentTo(new[] { "worlds", "community" });
		await Assert.That(manifest.WikiPages.Single(p => p.Page == "worlds").PinRank).IsEqualTo(0);
		await Assert.That(manifest.WikiPages.Single(p => p.Page == "community").PinRank).IsEqualTo(1);
		await Assert.That(manifest.WikiPages.Single(p => p.Page == "final_kingdom").PinRank).IsNull();
		// The title no longer decides the slug: the page keeps its identity.
		await Assert.That(manifest.WikiPages[0].Page).IsEqualTo("final_kingdom");
		await Assert.That(manifest.WikiPages[0].Title).IsEqualTo("Final Kingdom χ");
	}

	[Test]
	public async Task KindWikiBelowItsFormatIsRefused()
	{
		var errors = Errors(Header(format: "\"1.25\"") + "\n" + Pages);
		await Assert.That(errors.Any(e => e.Path == "kind" && e.Message.Contains("1.26"))).IsTrue();
	}

	[Test]
	public async Task AWikiPackageCarriesNoObjectsThemesOrCollectionKeys()
	{
		var errors = Errors(Header() + """

			objects:
			  - ref: seal
			    type: thing
			    name: Seal
			themes:
			  - id: dusk
			    name: Dusk
			    dark: true
			wiki_collection_name: Lore
			""" + "\n" + Pages);

		await Assert.That(errors.Any(e => e.Path == "objects")).IsTrue();
		await Assert.That(errors.Any(e => e.Path == "themes")).IsTrue();
		await Assert.That(errors.Any(e => e.Path == "wiki_collection_name")).IsTrue();
	}

	[Test]
	public async Task AWikiPackageNeedsPages()
	{
		var errors = Errors(Header());
		await Assert.That(errors.Any(e => e.Path == "wiki")).IsTrue();
	}

	[Test]
	public async Task APrivatePageReadsItsLeadAndMembers()
	{
		var manifest = Parse(Header() + """

			depends:
			  - package: fk-lore
			    version: ">=0.2"
			wiki:
			  - page: main:corridors_of_darkness
			    title: Corridors of Darkness
			    markdown: Lore.
			    private:
			      members:
			        - role:Lore-Darkness/reader
			        - "{{fk-lore/keeper}}/contributor"
			""").Expect<ParsedPackageManifest>().Manifest;

		var page = manifest.WikiPages.Single();
		await Assert.That(page.Private!.Lead).IsEqualTo("{{$package_manager}}");
		await Assert.That(page.Members).IsEquivalentTo(new[]
		{
			"role:lore-darkness/reader", "{{$package_manager}}/lead", "{{fk-lore/keeper}}/contributor"
		});
	}

	[Test]
	public async Task APrivateMemberNamingAPackageItDoesNotDependOnIsRefused()
	{
		var errors = Errors(Header() + """

			wiki:
			  - page: main:secret
			    title: Secret
			    markdown: Hidden.
			    private:
			      members:
			        - "{{fk-lore/keeper}}/reader"
			""");
		await Assert.That(errors.Any(e => e.Message.Contains("not listed under 'depends'"))).IsTrue();
	}

	[Test]
	public async Task APrivateMemberWithAnUnknownLevelIsRefused()
	{
		var errors = Errors(Header() + """

			wiki:
			  - page: main:secret
			    title: Secret
			    markdown: Hidden.
			    private:
			      members: [role:royalty/owner]
			""");
		await Assert.That(errors.Any(e => e.Path == "wiki[0].private.members[0]" && e.Message.Contains("level"))).IsTrue();
	}

	[Test]
	public async Task APrivateMemberThatIsNeitherARoleNorARefIsRefused()
	{
		var errors = Errors(Header() + """

			wiki:
			  - page: main:secret
			    title: Secret
			    markdown: Hidden.
			    private:
			      members: [Bob/reader]
			""");
		await Assert.That(errors.Any(e => e.Path == "wiki[0].private.members[0]" && e.Message.Contains("neither a role"))).IsTrue();
	}

	[Test]
	public async Task PrivateIsReadInAContentPackToo()
	{
		var manifest = Parse(Header(kind: "softcode") + """

			wiki:
			  - page: help:gm_appendix
			    title: GM appendix
			    markdown: For the GMs.
			    private:
			      members: [role:royalty/reader]
			""").Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.Softcode);
		await Assert.That(manifest.WikiPages.Single().Members).Contains("role:royalty/reader");
	}

	[Test]
	public async Task PrivateBelowItsFormatIsIgnoredWithAWarning()
	{
		var yaml = Header(format: "\"1.25\"", kind: "softcode") + """

			wiki:
			  - page: help:gm_appendix
			    title: GM appendix
			    markdown: For the GMs.
			    private:
			      members: [role:royalty/reader]
			""";
		await Assert.That(Warnings(yaml).Any(w => w.Path == "wiki[0].private")).IsTrue();
		await Assert.That(Parse(yaml).Expect<ParsedPackageManifest>().Manifest.WikiPages.Single().Private).IsNull();
	}

	[Test]
	public async Task PinOrderNamingAnUnpinnedCategoryWarns()
	{
		var warnings = Warnings(Header() + "\n" + Pages + "\npin_order: [worlds, rules]\n");
		await Assert.That(warnings.Any(w => w.Path == "pin_order[1]" && w.Message.Contains("rules"))).IsTrue();
	}

	[Test]
	public async Task APermissionADependencyDeclaresDoesNotWarn()
	{
		const string page = """
			wiki:
			  - page: main:final_kingdom
			    title: Final Kingdom χ
			    markdown: The setting.
			    requires: {edit: [softcode.fk.staff]}
			""";
		var withDependency = Warnings(Header() + "\ndepends:\n  - package: fk-lore\n    version: \">=0.2\"\n" + page);
		var without = Warnings(Header() + "\n" + page);

		await Assert.That(withDependency.Any(w => w.Message.Contains("softcode.fk.staff"))).IsFalse();
		await Assert.That(without.Any(w => w.Message.Contains("softcode.fk.staff"))).IsTrue();
	}

	[Test]
	public async Task TheWriterKeepsKindPrivateAndPinOrder()
	{
		var manifest = Parse(Header() + """

			wiki:
			  - page: main:corridors_of_darkness
			    title: Corridors of Darkness
			    markdown: Lore.
			    private:
			      lead: "{{$package_manager}}"
			      members: [role:royalty/reader]
			  - page: category:worlds
			    title: Worlds
			    pin: true
			    markdown: Every world.
			pin_order: [worlds]
			""").Expect<ParsedPackageManifest>().Manifest;

		var again = Parse(PackageManifestWriter.Write(manifest)).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(again.Kind).IsEqualTo(PackageKind.Wiki);
		await Assert.That(again.PinOrder!).IsEquivalentTo(new[] { "worlds" });
		await Assert.That(again.WikiPages[0].Private!.Lead).IsEqualTo("{{$package_manager}}");
		await Assert.That(again.WikiPages[0].Members).IsEquivalentTo(manifest.WikiPages[0].Members);
	}

	/// <summary>The fixture package, read the way <c>tools/PackageValidator</c> reads a repo with <c>--strict</c>.</summary>
	[Test]
	public async Task TheFixtureWikiPackageValidatesStrictly()
	{
		var directory = Path.Join(AppContext.BaseDirectory, "PackageFixtures", "game-wiki");
		var parsed = Parse(await File.ReadAllTextAsync(Path.Join(directory, "package.yaml"))).Expect<ParsedPackageManifest>();
		await Assert.That(parsed.Warnings).IsEmpty();

		var loaded = (await PackageWikiBodies.LoadAsync(parsed.Manifest, new DirectoryPackageFileSource(directory))).Expect<PackageWikiLoad>();
		await Assert.That(loaded.Warnings).IsEmpty();
		await Assert.That(loaded.Manifest.Kind).IsEqualTo(PackageKind.Wiki);
		await Assert.That(loaded.Manifest.WikiPages.Single(p => p.Page == "council_minutes").Members)
			.Contains("role:harbour-council/contributor");
		await Assert.That(loaded.Manifest.WikiPages.All(p => p.Markdown is not null)).IsTrue();
	}
}
