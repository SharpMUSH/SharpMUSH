using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Tests.Server.Controllers;

namespace SharpMUSH.Tests.Wiki;

/// <summary>What a <c>/</c> in a page's name means, and who is told about the pages around one.</summary>
public class WikiSubpagesTests
{
	[Test]
	public async Task NamesAbove_AreEachLevel_OutermostFirst()
	{
		await Assert.That(string.Join(' ', WikiSubpages.NamesAbove("a/b/c"))).IsEqualTo("a a/b");
		await Assert.That(WikiSubpages.NamesAbove("a")).IsEmpty();
	}

	/// <summary>A middle level nobody wrote does not hide what is below it.</summary>
	[Test]
	public async Task DirectlyBelow_SkipsALevelWithNoPage()
		=> await Assert.That(string.Join(' ', WikiSubpages.DirectlyBelow("a", ["a/b", "a/b/c", "a/x/y", "a/x/y/z"]))).IsEqualTo("a/b a/x/y");

	[Test]
	[Arguments("House/Rules", "house/rules", "house", "Rules")]
	[Arguments("House/Rooms/Attic", "house/rooms/attic", "house", "Rooms/Attic")]
	[Arguments("What we ask", "house/rules", "house", "What we ask")]
	[Arguments("House", "house", null, "House")]
	public async Task Label_IsTheTitleAfterThePageAbove(string title, string slug, string? above, string expected)
		=> await Assert.That(WikiSubpages.Label(title, slug, above)).IsEqualTo(expected);

	[Test]
	[Arguments("House//Rules", "a name on both sides")]
	[Arguments("House/", "a name on both sides")]
	[Arguments("House / Rules", "no spaces around")]
	[Arguments("House/..", "cannot be '.' or '..'")]
	[Arguments("House/Edit", "cannot be named 'edit'")]
	[Arguments("House/history", "cannot be named 'history'")]
	[Arguments("House/revision/12", "cannot be named 'revision/12'")]
	public async Task APageCannotBeCreatedUnderANameTheWebsiteCannotOpen(string title, string problem)
	{
		var created = await InMemoryWikiStore.CreateService().CreateAsync(title, "text", "#1");

		await Assert.That(created.Expect<Error<string>>().Value).Contains(problem);
	}

	[Test]
	[Arguments("Edit")]
	[Arguments("House/Editors")]
	[Arguments("House/Revision")]
	public async Task ANameThatOnlyLooksLikeAnAddressIsFine(string title)
		=> await Assert.That((await InMemoryWikiStore.CreateService().CreateAsync(title, "text", "#1")).Expect<WikiPage>().Title).IsEqualTo(title);

	[Test]
	[Arguments("house/rules", "house/rules", null)]
	[Arguments("house/rules/edit", "house/rules", "edit")]
	[Arguments("house/rules/revision/3", "house/rules", "revision/3")]
	[Arguments("house/rules/revision/last", "house/rules/revision/last", null)]
	[Arguments("edit", "edit", null)]
	public async Task SplitAction_TakesTheActionOffTheEnd(string tail, string slug, string? action)
		=> await Assert.That(WikiSubpages.SplitAction(tail)).IsEqualTo((slug, action));

	/// <summary>The website's page answer: places in name order, and nothing about a draft to someone who may not read it.</summary>
	[Test]
	public async Task ThePageAnswer_CarriesOnlyTheReadablePagesAroundIt()
	{
		var storage = InMemoryWikiStore.CreateService();
		foreach (var title in new[] { "House", "House/Rules", "House/Rules/Pets", "House/Rooms/Attic" })
			(await storage.CreateAsync(title, "text", "#1")).Expect<WikiPage>();
		var secrets = (await storage.CreateAsync("House/Secrets", "text", "#1")).Expect<WikiPage>();
		await storage.SetMetadataAsync(secrets.Id, [], published: false);
		(await storage.CreateAsync("Houseboat/Deck", "text", "#1")).Expect<WikiPage>();
		var (wiki, _) = WikiControllerTestHarness.Build(storage, authenticated: true, "#42");

		var house = await PageAsync(wiki, "house");
		await Assert.That(string.Join(" · ", house.Subpages.Select(page => page.Title))).IsEqualTo("Rooms/Attic · Rules");
		await Assert.That(house.SubpageTotal).IsEqualTo(2);
		await Assert.That(house.Above).IsEmpty();

		var pets = await PageAsync(wiki, "house/rules/pets");
		await Assert.That(string.Join(" > ", pets.Above.Select(page => $"{page.Title}={page.Slug}"))).IsEqualTo("House=house > Rules=house/rules");
	}

	private static async Task<SharpMUSH.Library.API.WikiPageDto> PageAsync(WikiEndpoints wiki, string slug)
		=> (SharpMUSH.Library.API.WikiPageDto)((Microsoft.AspNetCore.Mvc.OkObjectResult)await wiki.Pages.GetPage("main", slug)).Value!;
}
