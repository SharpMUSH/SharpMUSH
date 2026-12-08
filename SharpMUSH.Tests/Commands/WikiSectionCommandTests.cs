using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@wiki &lt;page&gt;#&lt;heading&gt;</c> shows one section of a page, a <c>[[Page#heading]]</c> link runs it, and
/// <c>wiki(&lt;page&gt;#&lt;heading&gt;)</c> answers the section's text.
/// </summary>
public class WikiSectionCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IWikiService WikiService => WebAppFactoryArg.Services.GetRequiredService<IWikiService>();

	private const string Markdown = "Old and proud.\n\n## Habitat\n\nDragons nest high.\n\n### Mountains\n\nCold peaks.\n\n"
		+ "See [[#Diet]].\n\n:::spoiler[Lair]\nUnder the falls.\n:::\n\n## Diet\n\nSheep, mostly.";

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);
		await WebAppFactoryArg.Services.GetRequiredService<IRoleRegistryService>().AssignRoleToObjectAsync(player.DbRef.Number, BuiltInRoles.ApprovedSlug);
		await Mediator.Send(new InvalidateGrantsCommand(player.DbRef.Number));
		return player;
	}

	private async Task<WikiPage> PageAsync(string prefix)
	{
		var page = (await WikiService.CreateAsync(TestIsolationHelpers.GenerateUniqueName(prefix), Markdown, "#1")).Expect<WikiPage>();
		return (await WikiService.SetMetadataAsync(page.Id, [], true)).Expect<WikiPage>();
	}

	/// <summary>The last thing <paramref name="player"/> was sent about <paramref name="page"/> after running <paramref name="command"/>.</summary>
	private async Task<MString> RunAsync(TestIsolationHelpers.TestPlayer player, WikiPage page, string command)
	{
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		return WebAppFactoryArg.Notifications.RawFor(player.DbRef)
			.Select(message => message switch { MString markup => markup, string text => MarkupText.Plain(text) })
			.Last(message => message.ToPlainText().Contains($"Wiki: {page.Title}", StringComparison.Ordinal)
				|| message.ToPlainText().StartsWith("WIKI:", StringComparison.Ordinal));
	}

	[Test]
	public async Task AHeadingShowsItsSectionAlone()
	{
		var player = await PlayerAsync("WikiSectionView");
		var page = await PageAsync("SectionView");

		var text = (await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}#habitat")).ToPlainText();

		await Assert.That(text).Contains($"Wiki: {page.Title} › Habitat [{page.Namespace}]");
		await Assert.That(text).Contains("Dragons nest high.");
		await Assert.That(text).Contains("Cold peaks.");
		await Assert.That(text).DoesNotContain("Old and proud.");
		await Assert.That(text).DoesNotContain("Sheep");
	}

	[Test]
	public async Task ALinkToAHeadingOfThePage_RunsThatSection_AndItsSpoilerOpensFromIt()
	{
		var player = await PlayerAsync("WikiSectionLinks");
		var page = await PageAsync("SectionLinks");

		var mxp = (await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}#habitat")).Render(MarkupFormat.Mxp);

		await Assert.That(mxp).Contains($"@wiki {page.Namespace}:{page.Slug}#diet");
		await Assert.That(mxp).Contains($"@wiki/spoiler {page.Namespace}:{page.Slug}#habitat=1");

		var opened = (await RunAsync(player, page, $"@wiki/spoiler {page.Namespace}:{page.Slug}#habitat=1")).ToPlainText();
		await Assert.That(opened).Contains("Under the falls.");
	}

	[Test]
	public async Task AHeadingThePageDoesNotHave_IsRefused()
	{
		var player = await PlayerAsync("WikiSectionMissing");
		var page = await PageAsync("SectionMissing");

		var reply = await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}#lairs");

		await Assert.That(reply.ToPlainText()).IsEqualTo("WIKI: That page has no section lairs.");
	}

	[Test]
	public async Task WikiFunction_AnswersASectionsText()
	{
		var page = await PageAsync("SectionFunction");
		var reference = $"{page.Namespace}:{page.Slug}";

		var markdown = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,markdown)")))!.Message!.ToPlainText();
		var title = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,title)")))!.Message!.ToPlainText();
		var section = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,section)")))!.Message!.ToPlainText();
		var whole = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference},section)")))!.Message!.ToPlainText();
		var missing = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#lairs)")))!.Message!.ToPlainText();

		await Assert.That(markdown).IsEqualTo("## Diet\n\nSheep, mostly.\n");
		await Assert.That(title).IsEqualTo(page.Title);
		await Assert.That(section).IsEqualTo("Diet");
		await Assert.That(whole).IsEqualTo("");
		await Assert.That(missing).IsEqualTo("#-1 NO SUCH WIKI SECTION");
	}
	[Test]
	public async Task ADraftsHeadingsStayHiddenUntilItsBodyIsShown()
	{
		var player = await PlayerAsync("WikiSectionDraft");
		var created = (await WikiService.CreateAsync(TestIsolationHelpers.GenerateUniqueName("SectionDraft"), Markdown, "#1")).Expect<WikiPage>();
		var page = (await WikiService.SetMetadataAsync(created.Id, [], false)).Expect<WikiPage>();

		var shown = (await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}#habitat")).ToPlainText();
		var missing = (await RunAsync(player, page, $"@wiki {page.Namespace}:{page.Slug}#lairs")).ToPlainText();

		await Assert.That(shown).Contains($"Wiki: {page.Title} [");
		await Assert.That(shown).DoesNotContain("Habitat");
		await Assert.That(shown).DoesNotContain("Dragons nest high.");
		await Assert.That(missing).DoesNotContain("no section");
	}

	[Test]
	public async Task WikiFunction_AnswersTheSourcesFieldsForASectionOnlyTheSourceHas()
	{
		var page = await PageAsync("SectionSourceFields");
		await WikiService.UpsertTranslationAsync(page.Id, "fr", "Dragons en francais", "Vieux et fiers.", "#1", null, true, expectedRevisionNumber: null);
		var reference = $"{page.Namespace}:{page.Slug}";

		var markdown = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,markdown,fr)")))!.Message!.ToPlainText();
		var title = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,title,fr)")))!.Message!.ToPlainText();
		var locale = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference}#diet,locale,fr)")))!.Message!.ToPlainText();
		var whole = (await FunctionParser.FunctionParse(MarkupText.Plain($"wiki({reference},title,fr)")))!.Message!.ToPlainText();

		await Assert.That(markdown).IsEqualTo("## Diet\n\nSheep, mostly.\n");
		await Assert.That(title).IsEqualTo(page.Title);
		await Assert.That(locale).IsNotEqualTo("fr");
		await Assert.That(whole).IsEqualTo("Dragons en francais");
	}
}
