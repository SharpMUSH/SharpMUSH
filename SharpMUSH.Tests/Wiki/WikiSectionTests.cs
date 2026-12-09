using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Wiki;

/// <summary>
/// A page's sections (<see cref="WikiSections"/>) and the <c>[[Page#heading]]</c> links that point at them.
/// </summary>
public class WikiSectionTests
{
	private const string Dragons = """
		# Dragons

		Old and proud.

		## Habitat

		Dragons nest high.

		### Mountains

		Cold peaks.

		### Coasts

		Sea cliffs.

		## Diet

		Sheep, mostly.

		::: center
		## Inside a block
		:::

		## Habitat

		A second heading with the same text.

		## Lairs {#Hoards}

		Gold.
		""";

	private static WikiMarkdigPipeline Pipeline() => new();

	[Test]
	public async Task ASectionRunsToTheNextHeadingOfItsLevel_WithTheDeeperOnesInIt()
	{
		var section = WikiSections.Cut(Dragons, "habitat");

		await Assert.That(section).IsNotNull();
		await Assert.That(section!.Id).IsEqualTo("habitat");
		await Assert.That(section.Title).IsEqualTo("Habitat");
		await Assert.That(section.Level).IsEqualTo(2);
		await Assert.That(section.Markdown).StartsWith("## Habitat\n");
		await Assert.That(section.Markdown).Contains("### Mountains");
		await Assert.That(section.Markdown).Contains("Sea cliffs.");
		await Assert.That(section.Markdown).DoesNotContain("Diet");
	}

	[Test]
	public async Task UntilAny_StopsAtTheNextHeadingOfAnyLevel()
	{
		var section = WikiSections.Cut(Dragons, "habitat", untilAny: true);

		await Assert.That(section!.Markdown).Contains("Dragons nest high.");
		await Assert.That(section.Markdown).DoesNotContain("Mountains");
	}

	[Test]
	public async Task TheLastSectionRunsToTheEndOfThePage()
	{
		var section = WikiSections.Cut(Dragons, "hoards");

		await Assert.That(section!.Markdown).IsEqualTo("## Lairs {#Hoards}\n\nGold.\n");
		await Assert.That(section.Title).IsEqualTo("Lairs");
	}

	[Test]
	[Arguments("Habitat", "habitat")]
	[Arguments("habitat-1", "habitat-1")]
	[Arguments("Hoards", "Hoards")]
	[Arguments("hoards", "Hoards")]
	[Arguments("Lairs", "Hoards")]
	[Arguments("Where they live?", null)]
	public async Task AHeadingIsNamedByItsIdOrItsText(string anchor, string? id)
	{
		var section = WikiSections.Cut(Dragons, anchor);

		await Assert.That(section?.Id).IsEqualTo(id);
	}

	[Test]
	public async Task ARepeatedHeadingIsReachedByItsNumberedId()
	{
		var section = WikiSections.Cut(Dragons, "habitat-1");

		await Assert.That(section!.Markdown).Contains("A second heading with the same text.");
	}

	[Test]
	public async Task AHeadingInsideABlockStartsNoSection_AndStaysInTheOneAroundIt()
	{
		await Assert.That(WikiSections.Cut(Dragons, "inside-a-block")).IsNull();
		await Assert.That(WikiSections.Cut(Dragons, "diet")!.Markdown).Contains("## Inside a block\n:::");
	}

	[Test]
	public async Task AHeadingLinkPointsAtTheHeadingsId()
	{
		var html = Pipeline().RenderToHtml("See [[Help:Dragons#Where they live]] and [[nests|Help:Dragons#habitat]].");

		await Assert.That(html).Contains("href=\"/wiki/help/dragons#where-they-live\"");
		await Assert.That(html).Contains(">Dragons#Where they live</a>");
		await Assert.That(html).Contains("href=\"/wiki/help/dragons#habitat\">nests</a>");
	}

	[Test]
	public async Task AHeadingLinkWithNoPage_PointsAtThisPage()
	{
		var html = Pipeline().RenderToHtml("Back to [[#Habitat]].");

		await Assert.That(html).Contains("<a href=\"#habitat\">Habitat</a>");
	}

	[Test]
	public async Task APageHeadingCarriesTheIdALinkWrites()
	{
		var html = Pipeline().RenderToHtml("## Where they live\n");

		await Assert.That(html).Contains("<h2 id=\"where-they-live\">");
		await Assert.That(WikiSections.AnchorId("Where they live")).IsEqualTo("where-they-live");
	}

	[Test]
	public async Task APackagePageLinksToAHeadingInFull_OrToOneOfItsOwn()
	{
		PackageWikiPageSpec Page(string markdown) => new("dragons", WikiNamespace.Main, "Dragons", [], null, markdown, PackageWikiRequires.None);
		var declared = new[] { Page("") };

		var full = PackageWikiLinks.Check(Page("[[Nests|main:dragons#habitat]] and [[#diet]]"), declared, "dragons.md").ToList();
		var bare = PackageWikiLinks.Check(Page("[[Dragons#habitat]]"), declared, "dragons.md").ToList();

		await Assert.That(full).IsEmpty();
		await Assert.That(bare.Single().Message).Contains("The link [[Dragons#habitat]] must name its page in full");
	}
	[Test]
	public async Task AReferenceLinkKeepsItsDefinitionFromElsewhereOnThePage()
	{
		var section = WikiSections.Cut("## Maps\n\nSee [the atlas][atlas].\n\n## Notes\n\nNone.\n\n[atlas]: https://example.com/atlas\n", "maps");

		await Assert.That(section!.Markdown).IsEqualTo("## Maps\n\nSee [the atlas][atlas].\n\n[atlas]: https://example.com/atlas\n");
	}

	[Test]
	public async Task ASectionWithoutReferenceLinksIsCutAsWritten()
		=> await Assert.That(WikiSections.Cut("## A\n\nOne.\n\n## B\n\nTwo.\n", "a")!.Markdown).IsEqualTo("## A\n\nOne.\n");
	[Test]
	public async Task AHeadingThatMakesNoIdIsNamedByItsText()
	{
		var section = WikiSections.Cut("## 2026\n\nThe year.\n\n## 2027\n\nThe next.\n", "2027");

		await Assert.That(section!.Markdown).IsEqualTo("## 2027\n\nThe next.\n");
		await Assert.That(WikiSections.Anchor("2027")).IsEqualTo("2027");
		await Assert.That(WikiSections.Anchor("3 Lairs")).IsEqualTo("lairs");
	}

	[Test]
	public async Task AHeadingWithALinkIsNamedByTheWordsAReaderSees()
	{
		var section = WikiSections.Cut("## See [[Help:Dragons]] {#related}\n\nMore.\n", "See Dragons");

		await Assert.That(section!.Title).IsEqualTo("See Dragons");
		await Assert.That(section.Id).IsEqualTo("related");
	}

	[Test]
	[Arguments("C#", "C#", null)]
	[Arguments("Dragons#Diet", "Dragons", "Diet")]
	[Arguments("#Diet", "", "Diet")]
	[Arguments("#", "", null)]
	public async Task AHashWithNothingAfterItIsPartOfTheTitle(string target, string page, string? heading)
		=> await Assert.That(WikiHelpers.SplitHeading(target)).IsEqualTo((page, heading));
}
