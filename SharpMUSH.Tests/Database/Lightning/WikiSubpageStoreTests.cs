using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>The pages directly below a page, read from the name index alone.</summary>
public class WikiSubpageStoreTests : LightningDatabaseFixture
{
	private async Task PageAsync(string slug, string ns = "main", bool published = true) =>
		(await Db.CreatePageAsync(new WikiPage("", slug, slug, ns, "body", "<p>body</p>", "body", "#1", "#1",
			DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1)
		{ Published = published })).Expect<WikiPage>();

	private async Task<string> BelowAsync(string slug, WikiVisibility visibility, int take = 10)
	{
		var list = await Db.GetSubpagesAsync("main", slug, take, visibility);
		return $"{list.Total}: {string.Join(' ', list.Pages.Select(page => page.Slug))}";
	}

	[Test]
	public async Task Subpages_AreTheNearestReadablePagesBelow_InNameOrder()
	{
		foreach (var slug in new[] { "house", "house/rules", "house/rules/pets", "house/rooms/attic", "house/été", "houseboat", "houseboat/deck", "house_rules" })
			await PageAsync(slug);
		await PageAsync("house/art", ns: "help");
		await PageAsync("house/cellar", published: false);
		await PageAsync("house/cellar/wine");

		await Assert.That(await BelowAsync("house", WikiVisibility.All)).IsEqualTo("4: house/cellar house/rooms/attic house/rules house/été");
		await Assert.That(await BelowAsync("house", WikiVisibility.PublishedOnly)).IsEqualTo("4: house/cellar/wine house/rooms/attic house/rules house/été")
			.Because("a page below one the reader may not read is listed under the nearest page they may");
		await Assert.That(await BelowAsync("house", WikiVisibility.All, take: 2)).IsEqualTo("4: house/cellar house/rooms/attic");
		await Assert.That(await BelowAsync("house/rules", WikiVisibility.All)).IsEqualTo("1: house/rules/pets");
		await Assert.That(await BelowAsync("house/rules/pets", WikiVisibility.All)).IsEqualTo("0: ");
	}

	[Test]
	public async Task ADeletedSubpageIsGone()
	{
		await PageAsync("shop");
		await PageAsync("shop/hours");
		await Db.DeletePageAsync((await Db.GetPageBySlugAsync("main", "shop/hours")).Expect<WikiPage>().Id);

		await Assert.That(await BelowAsync("shop", WikiVisibility.All)).IsEqualTo("0: ");
	}
}
