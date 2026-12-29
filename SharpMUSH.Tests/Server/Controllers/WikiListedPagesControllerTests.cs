using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Server.Controllers;

/// <summary>
/// A listed private page through the wiki API: a reader outside it gets its title in listings, a locked answer from the
/// existence check and a 403 naming it when it is opened, and nothing else. Unlisted private pages stay out of sight.
/// </summary>
public class WikiListedPagesControllerTests
{
	private const string Lead = "#7";
	private const string Outsider = "#42";

	private static async Task<(WikiStoreService Wiki, WikiPage Listed, WikiPage Unlisted)> SeedAsync()
	{
		var wiki = InMemoryWikiStore.CreateService();
		var listed = await PageAsync(wiki, "Lost Throne", "The throneword is tidecall.");
		var unlisted = await PageAsync(wiki, "Staff Plans", "Next week's plot.");
		foreach (var page in new[] { listed, unlisted })
		{
			(await wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id), [new WikiMember(Lead, WikiMemberLevel.Lead)], Lead))
				.Expect<None>();
		}
		(await wiki.SetListedAsync(WikiRuleTarget.ForPage(listed.Id), true, Lead)).Expect<None>();
		return (wiki, listed, unlisted);
	}

	private static async Task<WikiPage> PageAsync(WikiStoreService wiki, string title, string body)
	{
		var page = (await wiki.CreateAsync(title, body, "#1")).Expect<WikiPage>();
		return (await wiki.SetMetadataAsync(page.Id, ["circles"], published: true)).Expect<WikiPage>();
	}

	private static WikiEndpoints As(WikiStoreService wiki, string dbref, params string[] scopes)
		=> WikiControllerTestHarness.Build(wiki, authenticated: true, dbref, scopes).Wiki;

	private static WikiEndpoints Anonymous(WikiStoreService wiki)
		=> WikiControllerTestHarness.Build(wiki, authenticated: false, "", []).Wiki;

	private static IReadOnlyList<WikiPageSummaryDto> Rows(IActionResult result)
		=> ((IEnumerable<WikiPageSummaryDto>)((OkObjectResult)result).Value!).ToList();

	[Test]
	public async Task AnOutsiderSeesTheListedTitleLocked_AndNotTheUnlistedOne()
	{
		var (wiki, listed, _) = await SeedAsync();
		foreach (var reader in new[] { As(wiki, Outsider), Anonymous(wiki) })
		{
			var rows = Rows(await reader.Browse.ListCategoryPages("circles"));
			var row = rows.Single();
			await Assert.That(row.Title).IsEqualTo("Lost Throne");
			await Assert.That(row.Locked).IsTrue();
			await Assert.That(row.IsRestricted).IsTrue();
			await Assert.That(row.RevisionNumber).IsEqualTo(0);
			await Assert.That(row.LastEditedBy).IsNull();

			await Assert.That(Rows(await reader.Browse.ListAllPages()).Select(r => r.Slug)).IsEquivalentTo([listed.Slug]);
			// Recent changes carry an edit, which is more than a title.
			await Assert.That(Rows(await reader.Browse.GetRecentChanges())).IsEmpty();
		}
	}

	[Test]
	public async Task ALockedRowIsNamedByAPublishedTranslationOnly_EvenForAReaderOfDrafts()
	{
		var (wiki, listed, _) = await SeedAsync();
		await Assert.That(await wiki.UpsertTranslationAsync(listed.Id, "fr", "Trone Perdu", "Le mot.", Lead, null,
			published: false, expectedRevisionNumber: null) is WikiTranslation).IsTrue();

		var row = Rows(await As(wiki, Outsider, PortalPermission.WikiDrafts).Browse.ListCategoryPages("circles", lang: "fr")).Single();
		await Assert.That(row.Title).IsEqualTo("Lost Throne");
		await Assert.That(row.Locked).IsTrue();
	}

	[Test]
	public async Task AListedCategoryIsNamedInTheCategoryList()
	{
		var wiki = InMemoryWikiStore.CreateService();
		var category = (await wiki.CreateAsync("Hidden Council", "Who sits on it.", "#1", WikiNamespace.Category)).Expect<WikiPage>();
		(await wiki.SetMetadataAsync(category.Id, [], published: true)).Expect<WikiPage>();
		(await wiki.SetMembersAsync(WikiRuleTarget.ForPage(category.Id), [new WikiMember(Lead, WikiMemberLevel.Lead)], Lead))
			.Expect<None>();
		var key = WikiHelpers.CategoryKey(category.Slug);

		IReadOnlyList<WikiCategorySummaryDto> Categories(IActionResult result)
			=> ((IEnumerable<WikiCategorySummaryDto>)((OkObjectResult)result).Value!).ToList();

		await Assert.That(Categories(await As(wiki, Outsider).Browse.GetCategories()).Any(c => c.Key == key)).IsFalse();

		(await wiki.SetListedAsync(WikiRuleTarget.ForPage(category.Id), true, Lead)).Expect<None>();
		var listed = Categories(await As(wiki, Outsider).Browse.GetCategories()).Single(c => c.Key == key);
		await Assert.That(listed.Name).IsEqualTo("Hidden Council");
		await Assert.That(listed.HasPage).IsTrue();
	}

	[Test]
	public async Task TheLeadSeesBothPagesUnlocked()
	{
		var (wiki, _, _) = await SeedAsync();
		var rows = Rows(await As(wiki, Lead).Browse.ListCategoryPages("circles"));
		await Assert.That(rows.Select(r => r.Title)).IsEquivalentTo(["Lost Throne", "Staff Plans"]);
		await Assert.That(rows.Any(r => r.Locked)).IsFalse();
	}

	[Test]
	public async Task TheExistenceCheckAnswersLockedForAListedPageOnly()
	{
		var (wiki, listed, unlisted) = await SeedAsync();
		var refs = new ExistsRequest([$"main/{listed.Slug}", $"main/{unlisted.Slug}", "main/no_such_page"]);

		var outsider = (IReadOnlyDictionary<string, string>)((OkObjectResult)await As(wiki, Outsider).Browse.CheckExists(refs)).Value!;
		await Assert.That(outsider[$"main/{listed.Slug}"]).IsEqualTo(WikiLinkStates.Locked);
		await Assert.That(outsider[$"main/{unlisted.Slug}"]).IsEqualTo(WikiLinkStates.Missing);
		await Assert.That(outsider["main/no_such_page"]).IsEqualTo(WikiLinkStates.Missing);

		var lead = (IReadOnlyDictionary<string, string>)((OkObjectResult)await As(wiki, Lead).Browse.CheckExists(refs)).Value!;
		await Assert.That(lead[$"main/{listed.Slug}"]).IsEqualTo(WikiLinkStates.Exists);
		await Assert.That(lead[$"main/{unlisted.Slug}"]).IsEqualTo(WikiLinkStates.Exists);
	}

	[Test]
	public async Task OpeningsAnswerOnlyPagesTheCallerMayRead()
	{
		var (wiki, listed, _) = await SeedAsync();
		var open = (await wiki.CreateAsync("The Navy", "![Flag](/flag.png)\n\n# The Navy\n\nShips, **sails** and [[the sea|Sea]].\n\nMore.\n\n## Ranks {#Ladder}\n\nFive of them.", "#1")).Expect<WikiPage>();
		(await wiki.SetMetadataAsync(open.Id, [], published: true)).Expect<WikiPage>();
		var numbered = (await wiki.CreateAsync("The Navy#Seven", "Seven ships.", "#1")).Expect<WikiPage>();
		(await wiki.SetMetadataAsync(numbered.Id, [], published: true)).Expect<WikiPage>();
		var request = new WikiOpeningsRequest(["The Navy", "The Navy#Seven", "The Navy#Ranks", "The Navy#Nothing", listed.Title, "No Such Page"]);

		var answers = (IReadOnlyDictionary<string, WikiOpeningDto>)((OkObjectResult)await As(wiki, Outsider).Browse.Openings(request)).Value!;
		await Assert.That(answers.Keys).IsEquivalentTo(["The Navy", "The Navy#Seven", "The Navy#Ranks"]);
		await Assert.That(answers["The Navy#Seven"]).IsEqualTo(new WikiOpeningDto("The Navy#Seven", $"/wiki/main/{Uri.EscapeDataString(numbered.Slug)}", "Seven ships."));
		await Assert.That(answers["The Navy"].Opening).IsEqualTo("Ships, sails and the sea.");
		await Assert.That(answers["The Navy"].Href).IsEqualTo($"/wiki/main/{open.Slug}");
		await Assert.That(answers["The Navy#Ranks"]).IsEqualTo(new WikiOpeningDto("Ranks", $"/wiki/main/{open.Slug}#Ladder", "Five of them."));

		var lead = (IReadOnlyDictionary<string, WikiOpeningDto>)((OkObjectResult)await As(wiki, Lead).Browse.Openings(request)).Value!;
		await Assert.That(lead.Keys).Contains(listed.Title);
	}

	[Test]
	public async Task OpeningTheListedPageNamesIt_AndTheUnlistedOneNamesNothing()
	{
		var (wiki, listed, unlisted) = await SeedAsync();
		var reader = As(wiki, Outsider);

		var opened = (ObjectResult)await reader.Pages.GetPage("main", listed.Slug);
		await Assert.That(opened.StatusCode).IsEqualTo(403);
		await Assert.That(opened.Value).IsEqualTo(new WikiRestrictedDto(true, "Lost Throne"));

		var hidden = (ObjectResult)await reader.Pages.GetPage("main", unlisted.Slug);
		await Assert.That(hidden.StatusCode).IsEqualTo(403);
		await Assert.That(hidden.Value).IsEqualTo(new WikiRestrictedDto(true, null));

		await Assert.That(await reader.Revisions.GetRevisions(listed.Slug)).IsTypeOf<NotFoundResult>();
	}

	[Test]
	public async Task TheLeadListsAndUnlistsThroughTheMembersEndpoint_AndAnOutsiderIsRefused()
	{
		var (wiki, _, unlisted) = await SeedAsync();

		await Assert.That(await As(wiki, Outsider).Members.Get(unlisted.Slug)).IsTypeOf<NotFoundResult>();
		// A page the caller cannot see is not found, so the answer does not say that it exists.
		await Assert.That(await As(wiki, Outsider).Members.SetListed(unlisted.Slug, new SetWikiListedRequest(true)))
			.IsTypeOf<NotFoundResult>();

		var put = (WikiPageMembersDto)((OkObjectResult)await As(wiki, Lead).Members.SetListed(unlisted.Slug, new SetWikiListedRequest(true))).Value!;
		await Assert.That(put.Listed).IsTrue();
		await Assert.That(Rows(await As(wiki, Outsider).Browse.ListCategoryPages("circles")).Count).IsEqualTo(2);

		var admin = (WikiPageMembersDto)((OkObjectResult)await As(wiki, "#99", PortalPermission.WikiAdmin).Members
			.SetListed(unlisted.Slug, new SetWikiListedRequest(false))).Value!;
		await Assert.That(admin.Listed).IsFalse();
		await Assert.That(Rows(await As(wiki, Outsider).Browse.ListCategoryPages("circles")).Count).IsEqualTo(1);
	}

	[Test]
	public async Task ThePutSaysNothingOfAPublicPageTheCallerCannotSee()
	{
		var (wiki, _, _) = await SeedAsync();
		var draft = (await wiki.CreateAsync("Unwritten Draft", "Soon.", "#1")).Expect<WikiPage>();
		draft = (await wiki.SetMetadataAsync(draft.Id, [], published: false)).Expect<WikiPage>();
		var open = await PageAsync(wiki, "Town Square", "Everyone reads this.");

		await Assert.That(await Anonymous(wiki).Members.SetListed(draft.Slug, new SetWikiListedRequest(true))).IsTypeOf<NotFoundResult>();
		await Assert.That(await As(wiki, Outsider).Members.SetListed("no_such_page", new SetWikiListedRequest(true))).IsTypeOf<NotFoundResult>();
		await Assert.That(await As(wiki, Outsider).Members.SetListed(open.Slug, new SetWikiListedRequest(true))).IsTypeOf<BadRequestObjectResult>();
	}

	[Test]
	public async Task TheCountsHoldTheLockedPageAsRestricted()
	{
		var (wiki, _, _) = await SeedAsync();
		await PageAsync(wiki, "Town Square", "Everyone reads this.");

		var counts = (WikiPageCountsDto)((OkObjectResult)await As(wiki, Outsider).Browse.GetCounts()).Value!;
		await Assert.That(counts.Total).IsEqualTo(2);
		await Assert.That(counts.Restricted).IsEqualTo(1);
		var row = Rows(await As(wiki, Outsider).Browse.ListCategoryPages("circles")).Single(r => r.Locked);
		await Assert.That(row.UpdatedAt).IsEqualTo(DateTimeOffset.UnixEpoch);
		await Assert.That(string.IsNullOrEmpty(row.Locale)).IsTrue();
	}
}
