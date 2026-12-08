using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Authentication;
using SharpMUSH.Tests.Server;

namespace SharpMUSH.Tests.Wiki;

/// <summary>
/// <c>::: embed Page#heading</c> shows another page's body or section to a reader who may see that page, and the same
/// notice for a page that is missing, forbidden or a draft; the page's stored HTML and text never hold the embedded text.
/// </summary>
public class WikiEmbedTests
{
	private const string Lore = "Old and proud.\n\n## Habitat\n\nDragons nest high. See [the diet](#diet) and [[#Diet]].\n\n"
		+ "### Mountains\n\nCold peaks.\n\n## Diet\n\nSheep, mostly.\n";

	private static readonly WikiReader Player = WikiReader.From([PortalPermission.WikiRead], "#50");
	private static readonly WikiReader Editor = WikiReader.From([PortalPermission.WikiRead, PortalPermission.WikiEdit], "#51");

	private sealed record World(WikiStoreService Wiki, WikiEmbedService Embeds, WikiMarkdigPipeline Pipeline, WikiAccessService Access);

	private static World Make()
	{
		var wiki = InMemoryWikiStore.CreateService();
		var monitor = Substitute.For<IOptionsMonitor<SharpMUSHOptions>>();
		monitor.CurrentValue.Returns(TestSharpMushOptions.Create());
		var localization = new WikiLocalizationService(wiki, new WikiLocaleResolver(monitor), NullLogger<WikiLocalizationService>.Instance);
		var access = new WikiAccessService(wiki, InMemoryRoleRegistry.Seeded(), new PermissionResolver());
		return new World(wiki, new WikiEmbedService(wiki, localization, access), new WikiMarkdigPipeline(), access);
	}

	private static async Task<WikiPage> PageAsync(World world, string title, string markdown, bool published = true, string author = "#1")
	{
		var page = (await world.Wiki.CreateAsync(title, markdown, author)).Expect<WikiPage>();
		return (await world.Wiki.SetMetadataAsync(page.Id, [], published)).Expect<WikiPage>();
	}

	private static async Task<string> ShowAsync(World world, string markdown, WikiReader reader, WikiPage? host = null)
	{
		var document = world.Pipeline.Parse(markdown);
		await world.Embeds.AnswerAsync(document, new WikiEmbedReading(reader, host, null, world.Pipeline.Parse));
		return world.Pipeline.Render(document);
	}

	[Test]
	public async Task AHeadingShowsItsSection_WithoutItsHeadingLine()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);

		var html = await ShowAsync(world, "Intro.\n\n::: embed Lore#habitat\n:::\n", Player);

		await Assert.That(html).Contains("Dragons nest high.");
		await Assert.That(html).Contains("Cold peaks.");
		await Assert.That(html).DoesNotContain("Sheep");
		await Assert.That(html).DoesNotContain("Old and proud.");
		await Assert.That(html).DoesNotContain(">Habitat</h2>");
		await Assert.That(html).Contains("<section class=\"wiki-embed\">");
		await Assert.That(html).DoesNotContain("From Lore");
	}

	[Test]
	public async Task SourceNamesThePageItIsFrom_LinkedToIt()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);

		var html = await ShowAsync(world, "::: embed Lore#habitat source\n:::\n", Player);

		await Assert.That(html).Contains("From Lore › Habitat");
		await Assert.That(html).Contains("href=\"/wiki/main/lore#habitat\"");
	}

	[Test]
	public async Task AWholePageShowsItsBody()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);

		var html = await ShowAsync(world, "::: embed Lore source\n:::\n", Player);

		await Assert.That(html).Contains("Old and proud.");
		await Assert.That(html).Contains("Sheep, mostly.");
		await Assert.That(html).Contains("From Lore</a>");
	}

	[Test]
	public async Task HeadingLevelAndUntilOptions()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);

		var html = await ShowAsync(world, "::: embed Lore#habitat heading level=4\n:::\n", Player);
		await Assert.That(html).Contains("<h4 id=\"embed-1-habitat\">Habitat</h4>");
		await Assert.That(html).Contains("<h5 id=\"embed-1-mountains\">Mountains</h5>");

		var any = await ShowAsync(world, "::: embed Lore#habitat until=any\n:::\n", Player);
		await Assert.That(any).Contains("Dragons nest high.");
		await Assert.That(any).DoesNotContain("Cold peaks.");
	}

	[Test]
	public async Task LinksToTheEmbeddedPagesHeadings_PointAtThatPage()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);

		var html = await ShowAsync(world, "::: embed Lore#habitat\n:::\n", Player);

		await Assert.That(html).Contains("href=\"/wiki/main/lore#diet\"");
		await Assert.That(html).DoesNotContain("href=\"#diet\"");
	}

	[Test]
	public async Task AMissingPage_AMissingHeading_AndAForbiddenPage_ShowTheSameNotice()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		var secret = await PageAsync(world, "Secret", "## Habitat\n\nThe hidden lair.\n");
		await world.Wiki.SetRequirementsAsync(WikiRuleTarget.ForPage(secret.Id),
			new Dictionary<WikiAction, IReadOnlyList<string>> { [WikiAction.Read] = [PortalPermission.WikiAdmin] }, "#1");

		var missing = await ShowAsync(world, "::: embed Nowhere#habitat\n:::\n", Player);
		var noHeading = await ShowAsync(world, "::: embed Lore#lairs\n:::\n", Player);
		var forbidden = await ShowAsync(world, "::: embed Secret#habitat\n:::\n", Player);

		await Assert.That(forbidden).Contains(WikiEmbeds.Notice);
		await Assert.That(forbidden).DoesNotContain("hidden lair");
		await Assert.That(forbidden).DoesNotContain("Secret");
		await Assert.That(missing).IsEqualTo(forbidden);
		await Assert.That(noHeading).IsEqualTo(forbidden);

		var admin = WikiReader.From([PortalPermission.WikiRead, PortalPermission.WikiAdmin], "#2");
		await Assert.That(await ShowAsync(world, "::: embed Secret#habitat\n:::\n", admin)).Contains("The hidden lair.");
	}

	[Test]
	public async Task AVisitorSeesOnlyWhatAVisitorMayOpen()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		var secret = await PageAsync(world, "Secret", "The hidden lair.\n");
		await world.Wiki.SetRequirementsAsync(WikiRuleTarget.ForPage(secret.Id),
			new Dictionary<WikiAction, IReadOnlyList<string>> { [WikiAction.Read] = [PortalPermission.WikiEdit] }, "#1");
		var visitor = await world.Access.AnonymousAsync();

		var html = await ShowAsync(world, "::: embed Lore#diet\n:::\n\n::: embed Secret\n:::\n", visitor);

		await Assert.That(html).Contains("Sheep, mostly.");
		await Assert.That(html).DoesNotContain("hidden lair");
		await Assert.That(html).Contains(WikiEmbeds.Notice);
	}

	[Test]
	public async Task QuietShowsNothing_AndTheAuthorsTextReplacesTheNotice()
	{
		var world = Make();

		var quiet = await ShowAsync(world, "Before.\n\n::: embed Nowhere quiet\n:::\n\nAfter.", Player);
		await Assert.That(quiet).DoesNotContain(WikiEmbeds.Notice);
		await Assert.That(quiet).DoesNotContain("wiki-embed");

		var own = await ShowAsync(world, "::: embed Nowhere\nAsk a storyteller.\n:::\n", Player);
		await Assert.That(own).Contains("Ask a storyteller.");
		await Assert.That(own).DoesNotContain(WikiEmbeds.Notice);
	}

	[Test]
	public async Task ACalloutNestsInAnEmbedWithoutExtraColons()
	{
		var world = Make();

		var html = await ShowAsync(world, "::: embed Nowhere\n::: warning\nYou have no access to this.\n:::\n:::\n\nAfter.", Player);

		await Assert.That(html).Contains("wiki-callout wiki-callout-warning");
		await Assert.That(html).Contains("You have no access to this.");
		await Assert.That(html).Contains("<p>After.</p>");
		await Assert.That(html).DoesNotContain(":::");
	}

	[Test]
	public async Task TheAuthorsTextCanBeACallout()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		const string page = "::::: embed Nowhere\n::: warning\nYou have no access to this.\n:::\n:::::\n\n"
			+ "::::: embed Lore#diet\n::: warning\nYou have no access to this.\n:::\n:::::\n";

		var html = await ShowAsync(world, page, Player);

		await Assert.That(html).Contains("wiki-callout wiki-callout-warning");
		await Assert.That(html).Contains("You have no access to this.");
		await Assert.That(html).Contains("Sheep, mostly.");
		await Assert.That(html.Split("You have no access").Length).IsEqualTo(2);
	}

	[Test]
	public async Task ADraftIsEmbeddedOnlyForItsAuthor()
	{
		var world = Make();
		await PageAsync(world, "Plans", "Burn the bridge.\n", published: false, author: "#50");
		var other = WikiReader.From([PortalPermission.WikiRead], "#60");

		await Assert.That(await ShowAsync(world, "::: embed Plans\n:::\n", Player)).Contains("Burn the bridge.");
		var hidden = await ShowAsync(world, "::: embed Plans\n:::\n", other);
		await Assert.That(hidden).DoesNotContain("Burn the bridge.");
		await Assert.That(hidden).Contains(WikiEmbeds.Notice);
	}

	[Test]
	public async Task AnEditorIsToldWhyAnEmbedIsBroken_OthersAreNot()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		var host = await PageAsync(world, "Host", "::: embed Lore#lairs\n:::\n");

		var editor = await ShowAsync(world, host.MarkdownSource, Editor, host);
		await Assert.That(editor).Contains("Embed: Lore has no heading");

		var reader = await ShowAsync(world, host.MarkdownSource, Player, host);
		await Assert.That(reader).Contains(WikiEmbeds.Notice);
	}

	[Test]
	public async Task ALoopEndsInALine()
	{
		var world = Make();
		var a = await PageAsync(world, "Alpha", "Alpha text.\n\n::: embed Beta\n:::\n");
		await PageAsync(world, "Beta", "Beta text.\n\n::: embed Alpha\n:::\n");

		var html = await ShowAsync(world, a.MarkdownSource, Player, a);

		await Assert.That(html).Contains("Beta text.");
		await Assert.That(html).Contains(WikiEmbeds.LoopLimit);
	}

	[Test]
	public async Task EmbedsStopBelowThreeLevels()
	{
		var world = Make();
		for (var i = 1; i <= 4; i++)
			await PageAsync(world, $"Level{i}", $"Text {i}.\n\n::: embed Level{i + 1}\n:::\n");
		await PageAsync(world, "Level5", "Text 5.\n");

		var html = await ShowAsync(world, "::: embed Level1\n:::\n", Player);

		await Assert.That(html).Contains("Text 3.");
		await Assert.That(html).DoesNotContain("Text 4.");
		await Assert.That(html).Contains(WikiEmbeds.DepthLimit);
	}

	[Test]
	public async Task NoMoreThanSixteenEmbedsAreAnswered()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		var markdown = string.Concat(Enumerable.Repeat("::: embed Lore#diet\n:::\n\n", WikiEmbeds.MaxEmbeds + 1));

		var html = await ShowAsync(world, markdown, Player);

		await Assert.That(html.Split("Sheep, mostly.").Length - 1).IsEqualTo(WikiEmbeds.MaxEmbeds);
		await Assert.That(html).Contains(WikiEmbeds.CountLimit);
	}

	[Test]
	public async Task ArgumentsGoInAsPlainText_OutsideCode()
	{
		var world = Make();
		await PageAsync(world, "Seal", "Hail {{who|stranger}}, `{{who}}` and {{title}}.\n");

		var html = await ShowAsync(world, "::: embed Seal who=\"*Ana* [[Lore]]\"\n:::\n", Player);
		await Assert.That(html).Contains("Hail *Ana* [[Lore]], <code>{{who}}</code>");
		await Assert.That(html).Contains("<span class=\"wiki-arg\">title</span>");

		var direct = world.Pipeline.RenderToHtml("Hail {{who|stranger}} and {{title}}.");
		await Assert.That(direct).Contains("Hail stranger and <span class=\"wiki-arg\">title</span>.");
	}

	[Test]
	public async Task StoredHtmlAndTextHoldOnlyThePlace()
	{
		var world = Make();
		await PageAsync(world, "Lore", Lore);
		const string markdown = "Mine.\n\n::: embed Lore\nFallback words.\n:::\n";

		var stored = world.Pipeline.RenderToHtml(markdown);
		await Assert.That(stored).Contains($"<div class=\"{WikiEmbeds.SlotClass}\"></div>");
		await Assert.That(stored).DoesNotContain("Fallback words.");
		await Assert.That(world.Pipeline.ExtractPlainText(markdown)).IsEqualTo("Mine.");
	}

	[Test]
	[Arguments("Lore", "Lore", false, false, null, false)]
	[Arguments("Lore:Red Dragons#habitat quiet heading source", "Lore:Red Dragons#habitat", true, true, null, false)]
	[Arguments("\"Quiet Things\" level=3 until=any", "Quiet Things", false, false, 3, true)]
	public async Task TheFenceLineIsRead(string line, string target, bool quiet, bool heading, int? level, bool untilAny)
	{
		var spec = WikiEmbeds.Read(line).Expect<WikiEmbedSpec>();

		await Assert.That(spec.ShowSource).IsEqualTo(line.EndsWith("source"));
		await Assert.That(spec.Target).IsEqualTo(target);
		await Assert.That(spec.Quiet).IsEqualTo(quiet);
		await Assert.That(spec.ShowHeading).IsEqualTo(heading);
		await Assert.That(spec.Level).IsEqualTo(level);
		await Assert.That(spec.UntilAny).IsEqualTo(untilAny);
	}

	[Test]
	[Arguments("")]
	[Arguments("Lore level=9")]
	[Arguments("Lore until=never")]
	[Arguments("Lore who=\"open")]
	public async Task ABadFenceLineIsRefused(string line)
		=> await Assert.That(WikiEmbeds.Read(line) is SharpMUSH.Library.DiscriminatedUnions.Error<string>).IsTrue();
}
