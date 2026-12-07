using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Wiki;

/// <summary>
/// Callouts (<c>:::warning[Title]</c>) and spoilers (<c>:::spoiler[Title]</c>) as the wiki pipeline renders them for the
/// portal, and as search text and the crawler's page see them.
/// </summary>
public class WikiCalloutTests
{
	private static WikiMarkdigPipeline Pipeline() => new();

	[Test]
	[Arguments("note", "note")]
	[Arguments("info", "note")]
	[Arguments("tip", "tip")]
	[Arguments("important", "important")]
	[Arguments("warning", "warning")]
	[Arguments("caution", "warning")]
	[Arguments("danger", "danger")]
	[Arguments("secret", "secret")]
	public async Task EachKindIsABoxWithItsClass(string written, string kind)
	{
		var html = Pipeline().RenderToHtml($":::{written}\nBody.\n:::");

		await Assert.That(html).Contains($"<div class=\"wiki-callout wiki-callout-{kind}\" role=\"note\">");
		await Assert.That(html).Contains("<p>Body.</p>");
	}

	[Test]
	public async Task ATitleInBracketsIsTheFirstLine()
	{
		var html = Pipeline().RenderToHtml(":::warning[Bridge out]\nTravel by boat.\n:::");

		await Assert.That(html).Contains("<p class=\"wiki-callout-title\">Bridge out</p>");
	}

	[Test]
	public async Task WithNoTitleTheKindIsTheTitle()
	{
		var html = Pipeline().RenderToHtml(":::caution\nCareful.\n:::");

		await Assert.That(html).Contains("<p class=\"wiki-callout-title\">Warning</p>");
	}

	[Test]
	public async Task ATitleIsOneLineOfMarkdown()
	{
		var html = Pipeline().RenderToHtml(":::tip[Type `+map` and **see**]\nBody.\n:::");

		await Assert.That(html).Contains("<p class=\"wiki-callout-title\">Type <code>+map</code> and <strong>see</strong></p>");
	}

	[Test]
	public async Task ATitleCannotWriteHtml()
	{
		var html = Pipeline().RenderToHtml(":::note[<script>alert(1)</script>]\nBody.\n:::");

		await Assert.That(html).DoesNotContain("<script>");
	}

	[Test]
	public async Task AnOuterBlockWithMoreColonsHoldsAnInnerOne()
	{
		var html = Pipeline().RenderToHtml("::::secret[Who sank the Gull]\nThe harbourmaster.\n\n:::danger\nDo not tell.\n:::\n::::\n\nAfter.");

		var secret = html.IndexOf("wiki-callout-secret", StringComparison.Ordinal);
		var danger = html.IndexOf("wiki-callout-danger", StringComparison.Ordinal);
		var after = html.IndexOf("<p>After.</p>", StringComparison.Ordinal);
		await Assert.That(secret).IsGreaterThanOrEqualTo(0);
		await Assert.That(danger).IsGreaterThan(secret);
		await Assert.That(after).IsGreaterThan(danger);
		// The danger box and the secret box both close before the paragraph after them.
		await Assert.That(html[danger..after].Split("</div>").Length - 1).IsEqualTo(2);
	}

	[Test]
	public async Task ASpoilerIsClosedDetails()
	{
		var html = Pipeline().RenderToHtml(":::spoiler[Act 3 ending]\nThe keeper was the ghost.\n:::");

		await Assert.That(html).Contains("<details class=\"wiki-spoiler\">");
		await Assert.That(html).Contains("<summary>Act 3 ending</summary>");
		await Assert.That(html).Contains($"{WikiSpoilerHtml.BodyOpen}\n<p>The keeper was the ghost.</p>");
		await Assert.That(html).DoesNotContain("<details class=\"wiki-spoiler\" open");
	}

	[Test]
	public async Task ASpoilerWithNoTitleIsCalledSpoiler()
	{
		var html = Pipeline().RenderToHtml(":::spoiler\nHidden.\n:::");

		await Assert.That(html).Contains("<summary>Spoiler</summary>");
	}

	[Test]
	public async Task SearchTextKeepsASpoilersTitleAndLeavesOutItsBody()
	{
		var text = Pipeline().ExtractPlainText("Before.\n\n:::spoiler[Act 3 ending]\nThe keeper was the ghost.\n:::\n\n:::secret[Who]\nThe harbourmaster.\n:::");

		await Assert.That(text).Contains("Act 3 ending");
		await Assert.That(text).DoesNotContain("ghost");
		await Assert.That(text).Contains("The harbourmaster.")
			.Because("a secret box is read by everyone who reads the page");
	}

	[Test]
	public async Task TheCrawlersPageLeavesOutEverySpoilersBody()
	{
		var html = Pipeline().RenderToHtml(
			"Before.\n\n::::spoiler[One]\nFirst secret.\n\n:::note\nNested note.\n:::\n::::\n\nMiddle.\n\n:::spoiler[Two]\nSecond secret.\n:::\n\nAfter.");

		var shown = WikiSpoilerHtml.WithoutBodies(html);

		await Assert.That(shown).DoesNotContain("secret.");
		await Assert.That(shown).DoesNotContain("Nested note.");
		await Assert.That(shown).Contains("<summary>One</summary>");
		await Assert.That(shown).Contains("<summary>Two</summary>");
		await Assert.That(shown).Contains("<p>Middle.</p>");
		await Assert.That(shown).Contains("<p>After.</p>");
		await Assert.That(shown.Split("<details").Length).IsEqualTo(shown.Split("</details>").Length);
	}

	[Test]
	[Arguments("note[Bridge out] rest", "note", "Bridge out", "rest")]
	[Arguments("note", "note", null, "")]
	[Arguments("spoiler[A [nested] title]", "spoiler", "A [nested] title", "")]
	[Arguments("category lore", "category", null, "lore")]
	public async Task AFenceLineIsNameTitleAndRest(string line, string name, string? title, string rest)
	{
		var fence = WikiFence.Parse(line);

		await Assert.That(fence.Name).IsEqualTo(name);
		await Assert.That(fence.Title).IsEqualTo(title);
		await Assert.That(fence.Rest).IsEqualTo(rest);
	}

	[Test]
	public async Task SpoilersAreNumberedInPageOrderNestedAfterTheirHolder()
	{
		var document = Markdig.Markdown.Parse(
			"::::spoiler[One]\n:::spoiler[Two]\nx\n:::\n::::\n\n:::spoiler[Three]\ny\n:::", WikiMarkdigPipeline.CreatePipeline());

		var titles = WikiCallouts.Spoilers(document).Select(spoiler => WikiFence.Of(spoiler).Title ?? string.Empty);

		await Assert.That(string.Join(",", titles)).IsEqualTo("One,Two,Three");
	}
}
