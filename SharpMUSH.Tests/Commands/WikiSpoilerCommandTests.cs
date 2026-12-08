using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@wiki</c> shows a page's spoilers closed, each line a link to <c>@wiki/spoiler &lt;page&gt;=&lt;n&gt;</c>, which
/// shows that one opened, behind the same gates as the page.
/// </summary>
public class WikiSpoilerCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IWikiService WikiService => WebAppFactoryArg.Services.GetRequiredService<IWikiService>();

	private const string Markdown = "Before.\n\n::::spoiler[Act 3 ending]\nThe keeper was the ghost.\n\n:::spoiler[Epilogue]\nThe lamp still burns.\n:::\n::::\n\n:::secret[Who sank the Gull]\nThe harbourmaster.\n:::";

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);
		await WebAppFactoryArg.Services.GetRequiredService<IRoleRegistryService>().AssignRoleToObjectAsync(player.DbRef.Number, BuiltInRoles.ApprovedSlug);
		await Mediator.Send(new InvalidateGrantsCommand(player.DbRef.Number));
		return player;
	}

	private async Task<WikiPage> PageAsync(string prefix, bool published = true)
	{
		var page = (await WikiService.CreateAsync(TestIsolationHelpers.GenerateUniqueName(prefix), Markdown, "#1")).Expect<WikiPage>();
		return (await WikiService.SetMetadataAsync(page.Id, [], published)).Expect<WikiPage>();
	}

	/// <summary>The last thing <paramref name="player"/> was sent about <paramref name="page"/> after running <paramref name="command"/>.</summary>
	private async Task<MString> RunAsync(TestIsolationHelpers.TestPlayer player, WikiPage page, string command)
	{
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		return WebAppFactoryArg.Notifications.RawFor(player.DbRef)
			.Select(message => message switch { MString markup => markup, string text => MarkupText.Plain(text) })
			.Last(message => message.ToPlainText().Contains($"Wiki: {page.Title} [{page.Namespace}]", StringComparison.Ordinal)
				|| message.ToPlainText().StartsWith("WIKI:", StringComparison.Ordinal));
	}

	[Test]
	public async Task APageShowsItsSpoilerClosedWithALinkToOpenIt()
	{
		var player = await PlayerAsync("WikiSpoilerView");
		var page = await PageAsync("SpoilerView");

		var view = await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}");
		var text = view.ToPlainText();

		await Assert.That(text).Contains("▸ Spoiler 1: Act 3 ending");
		await Assert.That(text).DoesNotContain("@wiki/spoiler");
		await Assert.That(text).DoesNotContain("ghost");
		await Assert.That(text).DoesNotContain("Epilogue");
		await Assert.That(text).Contains("┃ ※ Who sank the Gull");
		await Assert.That(text).Contains("┃ The harbourmaster.");
		await Assert.That(view.Render(MarkupFormat.Mxp)).Contains($"@wiki/spoiler {page.Namespace}:{page.Slug}=1");
		await Assert.That(view.Render(MarkupFormat.Mxp)).DoesNotContain("ghost");
		await Assert.That(view.Render(MarkupFormat.Ansi)).DoesNotContain("ghost");
	}

	[Test]
	public async Task ABrowserGetsTheSpoilerAsAShowHide()
	{
		var player = await PlayerAsync("WikiSpoilerBrowser");
		var page = await PageAsync("SpoilerBrowser");

		var html = (await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}")).Render(MarkupFormat.Html);

		await Assert.That(html).Contains("<details class=\"ms-disclosure\"><summary class=\"ms-summary\">Spoiler 1: Act 3 ending</summary>");
		await Assert.That(html).Contains("ghost");
	}

	[Test]
	public async Task SoftcodeThatBoxesRenderedMarkdownKeepsTheShowHideForABrowser()
	{
		var boxed = await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain("box(rendermarkdown(:::spoiler%[Act 3%]%rHidden text.%r:::),Lore)"));

		await Assert.That(boxed.ToPlainText()).Contains("Spoiler: Act 3");
		await Assert.That(boxed.ToPlainText()).DoesNotContain("Hidden text.");
		await Assert.That(boxed.Render(MarkupFormat.Ansi)).DoesNotContain("Hidden text.");
		await Assert.That(boxed.Render(MarkupFormat.Html)).Contains("<summary class=\"ms-summary\">Spoiler: Act 3</summary>");
		await Assert.That(boxed.Render(MarkupFormat.Html)).Contains("Hidden text.");
	}

	[Test]
	public async Task TheSpoilerSwitchOpensOneSpoilerAndKeepsTheOneInsideClosed()
	{
		var player = await PlayerAsync("WikiSpoilerOpen");
		var page = await PageAsync("SpoilerOpen");

		var view = await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}=1");
		var text = view.ToPlainText();

		await Assert.That(text).Contains("┃ ▸ Spoiler 1: Act 3 ending");
		await Assert.That(text).Contains("┃ The keeper was the ghost.");
		await Assert.That(text).Contains("Spoiler 2: Epilogue");
		await Assert.That(text).DoesNotContain("@wiki/spoiler");
		await Assert.That(text).DoesNotContain("lamp");
		await Assert.That(text).DoesNotContain("harbourmaster");
		await Assert.That(view.Render(MarkupFormat.Mxp)).Contains($"@wiki/spoiler {page.Namespace}:{page.Slug}=2");

		var inner = (await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}=2")).ToPlainText();
		await Assert.That(inner).Contains("┃ The lamp still burns.");
	}

	[Test]
	public async Task ANumberPastTheLastSpoilerIsRefused()
	{
		var player = await PlayerAsync("WikiSpoilerMissing");
		var page = await PageAsync("SpoilerMissing");

		var reply = await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}=3");

		await Assert.That(reply.ToPlainText()).IsEqualTo("WIKI: That page has no spoiler 3.");
	}

	[Test]
	[Arguments("0", "WIKI: That page has no spoiler 0.")]
	[Arguments("-1", "WIKI: That page has no spoiler -1.")]
	[Arguments("two", "WIKI: Give the page and the spoiler's number: @wiki/spoiler <page>=<n>.")]
	public async Task ANumberThatNamesNoSpoilerIsRefused(string number, string expected)
	{
		var player = await PlayerAsync($"WikiSpoilerBad{number.Replace("-", "m")}");
		var page = await PageAsync($"SpoilerBad{number.Replace("-", "m")}");

		var reply = await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}={number}");

		await Assert.That(reply.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task ADraftsSpoilerIsWithheldWithItsBody()
	{
		var player = await PlayerAsync("WikiSpoilerDraft");
		var page = await PageAsync("SpoilerDraft", published: false);

		var text = (await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}=1")).ToPlainText();

		await Assert.That(text).DoesNotContain("ghost");
		await Assert.That(text).Contains("This is a draft");
	}

	[Test]
	public async Task ASpoilerLinkKeepsTheViewsModifiers()
	{
		var player = await PlayerAsync("WikiSpoilerSourceLink");
		var page = await PageAsync("SpoilerSourceLink");

		var view = await RunAsync(player, page, $"@wiki/view/source/draft {page.Namespace}:{page.Slug}");

		await Assert.That(view.Render(MarkupFormat.Mxp)).Contains($"@wiki/spoiler/source/draft {page.Namespace}:{page.Slug}=1");
	}

	[Test]
	public async Task AnOpenedSpoilerAnswersItsLiveListings()
	{
		var player = await PlayerAsync("WikiSpoilerLive");
		var category = TestIsolationHelpers.GenerateUniqueName("spoilercat").ToLowerInvariant();
		var listed = (await WikiService.CreateAsync(TestIsolationHelpers.GenerateUniqueName("SpoilerListed"), "Body.", "#1",
			categories: [category])).Expect<WikiPage>();
		var page = (await WikiService.CreateAsync(TestIsolationHelpers.GenerateUniqueName("SpoilerLive"),
			$":::spoiler[Listed]\n::: category {category}\n:::\n:::", "#1")).Expect<WikiPage>();

		var text = (await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}=1")).ToPlainText();

		await Assert.That(text).DoesNotContain("live listing");
		await Assert.That(text).Contains(listed.Title);
	}
}
