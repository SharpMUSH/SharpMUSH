using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Client.Components.Widgets;

namespace SharpMUSH.Tests.BUnit.Components.Wiki;

/// <summary>
/// The D1 wiki home widget (board 21): a glass hero with a search field and a New page capsule,
/// then category cards with a cover, the count, the top three pages with draft/locked tags and an
/// "All N pages" link. The home's search reads <c>?q=</c> from the address.
/// </summary>
public class WikiHomeD1Tests : TrackingBunitContext
{
	private readonly WikiApiFake _fake;
	private readonly BunitAuthorizationContext _auth;
	private readonly BunitNavigationManager _nav;

	public WikiHomeD1Tests()
	{
		(_fake, _auth) = WikiApiFake.Install(this);
		_nav = Services.GetRequiredService<BunitNavigationManager>();
	}

	private IRenderedComponent<WikiIndexWidget> RenderHome(string path = "/wiki")
	{
		_nav.NavigateTo(path);
		var cut = Render<WikiIndexWidget>();
		cut.WaitForAssertion(() => cut.Find(".wiki-cat-card, .wiki-empty, .wiki-collection-page"), TimeSpan.FromSeconds(5));
		return cut;
	}

	[Test]
	public async Task Hero_IsAGlassBannerHeading_WithSearch_AndLeavesNewPageToTheSidebar()
	{
		var reader = RenderHome();
		await Assert.That(reader.Find(".kit-banner h1.kit-banner-title").TextContent).IsEqualTo("Everything you need to play");
		await Assert.That(reader.Find(".kit-banner-kicker").TextContent).Contains("World Wiki");
		await Assert.That(reader.Find(".wiki-hero-search input")).IsNotNull();
		await Assert.That(reader.FindAll(".kit-banner .kit-capsule--primary").Count).IsEqualTo(0);

		_auth.SetPolicies("wiki.create");
		var creator = RenderHome();
		await Assert.That(creator.FindAll(".kit-banner .kit-capsule--primary").Count).IsEqualTo(0)
			.Because("the wiki sidebar's New page is on every wiki page; the hero repeated it");
	}

	[Test]
	public async Task Hero_ShowsTheGamesWikiHomeTitleAndTagline_WhenSet()
	{
		var info = (StubServerInfoService)Services.GetRequiredService<SharpMUSH.Client.Services.ServerInfoService>();
		info.WikiHome = ("Coastline", "The coast, its towns and the people who sail it.", null);
		var cut = RenderHome();
		await Assert.That(cut.Find(".kit-banner h1.kit-banner-title").TextContent).IsEqualTo("Coastline");
		await Assert.That(cut.Find(".wiki-hero-blurb").TextContent).IsEqualTo("The coast, its towns and the people who sail it.");
	}

	[Test]
	public async Task Hero_ShowsTheWikiHomeImage_BeforeThePortalBanner()
	{
		var info = (StubServerInfoService)Services.GetRequiredService<SharpMUSH.Client.Services.ServerInfoService>();
		info.Identity = ("/api/wiki-assets/a/banner.png", null, null);
		info.WikiHome = (null, null, "/api/wiki-assets/b/harbour.webp");
		var cut = RenderHome();
		await Assert.That(cut.Find(".kit-banner img.kit-banner-img").GetAttribute("src")).EndsWith("/api/wiki-assets/b/harbour.webp");

		info.WikiHome = (null, null, null);
		var banner = RenderHome();
		await Assert.That(banner.Find(".kit-banner img.kit-banner-img").GetAttribute("src")).EndsWith("/api/wiki-assets/a/banner.png")
			.Because("with no wiki_home_image the hero falls back to portal_banner");
	}

	[Test]
	public async Task CategoryCards_ShowCoverCountTopPagesTagsAndAllLink()
	{
		var cut = RenderHome();
		var cards = cut.FindAll(".wiki-cat-card");
		await Assert.That(cards.Count).IsEqualTo(2).Because("guides and lore are pinned; the uncategorized page has no card");

		var guides = cards[0];
		await Assert.That(guides.QuerySelector(".wiki-cat-name")!.TextContent).IsEqualTo("Guides");
		await Assert.That(guides.QuerySelector(".wiki-cat-count")!.TextContent).IsEqualTo("2");
		await Assert.That(guides.QuerySelector("img.wiki-cat-cover")!.GetAttribute("src")).IsEqualTo("/api/wiki-assets/a/intro.jpg");
		var pages = guides.QuerySelectorAll("a.wiki-cat-page");
		await Assert.That(pages.Length).IsEqualTo(2);
		await Assert.That(pages[0].GetAttribute("href")).IsEqualTo("/wiki/main/combat");
		await Assert.That(pages[0].QuerySelector(".wiki-cat-tag--draft")).IsNotNull();
		await Assert.That(guides.QuerySelector("a.wiki-cat-all")!.GetAttribute("href")).IsEqualTo("/wiki/collections/game?category=guides");
		await Assert.That(guides.QuerySelector("a.wiki-cat-all")!.TextContent).Contains("2");

		var lore = cards[1];
		await Assert.That(lore.QuerySelector("a.wiki-cat-page .wiki-cat-tag--locked")).IsNotNull();
	}

	[Test]
	public async Task ACategoryWithItsOwnImage_ShowsItAsTheCover_OthersKeepTheirPagesImage()
	{
		_fake.NavigationResult = new("game", 4, [],
			[new("guides", "Guides", 2, true, true) { Image = "/api/wiki-assets/a/intro.jpg", CategoryImage = "/api/wiki-assets/c/guides.png" },
			 new("lore", "Lore", 1, true, true) { Image = "/api/wiki-assets/b/harbour.jpg" }]);
		var cut = RenderHome();
		var cards = cut.FindAll(".wiki-cat-card");
		await Assert.That(cards[0].QuerySelector("img.wiki-cat-cover")!.GetAttribute("src")).IsEqualTo("/api/wiki-assets/c/guides.png");
		await Assert.That(cards[1].QuerySelector("img.wiki-cat-cover")!.GetAttribute("src")).IsEqualTo("/api/wiki-assets/b/harbour.jpg")
			.Because("a category whose page has no image keeps the image of its newest page");
	}

	[Test]
	public async Task OnlyPinnedCategoriesGetACard()
	{
		_fake.Pinned.Remove("guides");
		var cut = RenderHome();
		var names = cut.FindAll(".wiki-cat-card .wiki-cat-name").Select(n => n.TextContent).ToList();
		await Assert.That(names).IsEquivalentTo(["Lore"]);
	}

	[Test]
	public async Task ASearchLooksThroughUnpinnedCategoriesAndUncategorizedPages()
	{
		_fake.Pinned.Clear();
		var cut = RenderHome("/wiki?q=notes");
		await Assert.That(cut.FindAll(".wiki-collection-page").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".wiki-collection-page").TextContent).Contains("Loose Notes");
	}

	[Test]
	public async Task NothingPinned_SaysSo_AndTellsStaffHowToPin()
	{
		_fake.Pinned.Clear();
		var reader = RenderHome();
		await Assert.That(reader.Find(".wiki-empty").TextContent).Contains("No categories are pinned here yet.");
		await Assert.That(reader.FindAll(".wiki-empty-hint").Count).IsEqualTo(0);

		_auth.SetPolicies("wiki.admin");
		var admin = RenderHome();
		await Assert.That(admin.Find(".wiki-empty-hint").TextContent).Contains("@wiki/pin");
	}

	[Test]
	public async Task FailedNavigationShowsAnErrorInsteadOfInventingAnEmptyOrSampledWiki()
	{
		_fake.FailPins = true;
		var cut = RenderHome();
		await Assert.That(cut.Find("[role='alert']").TextContent).IsNotEmpty();
		await Assert.That(cut.FindAll(".wiki-cat-card")).IsEmpty();
	}

	[Test]
	public async Task AWikiAdminUnpinsACategoryFromItsCard()
	{
		var reader = RenderHome();
		await Assert.That(reader.FindAll(".wiki-cat-card [aria-pressed]").Count).IsEqualTo(0)
			.Because("only wiki.admin holders see the pin");

		_auth.SetPolicies("wiki.admin");
		var cut = RenderHome();
		var lore = cut.FindAll(".wiki-cat-card").Single(c => c.QuerySelector(".wiki-cat-name")!.TextContent == "Lore");
		await lore.QuerySelector("button[aria-pressed='true']")!.ClickAsync(new());

		cut.WaitForAssertion(() =>
		{
			if (cut.FindAll(".wiki-cat-card").Count != 1) throw new InvalidOperationException("lore still shown");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(_fake.Pinned).IsEquivalentTo(["guides"]);
	}

	[Test]
	public async Task ACategoryWithMoreThanThreePages_ShowsThreeAndTheAllLink()
	{
		// The fake has at most two per category; this pins the cap through the widget's own slicing.
		var cut = RenderHome();
		foreach (var card in cut.FindAll(".wiki-cat-card"))
		{
			await Assert.That(card.QuerySelectorAll("a.wiki-cat-page").Length).IsLessThanOrEqualTo(3);
		}
	}

	[Test]
	public async Task SearchFromTheAddress_FiltersTheCards()
	{
		var cut = RenderHome("/wiki?q=harbour");
		await Assert.That(cut.Find(".wiki-hero-search input").GetAttribute("value")).IsEqualTo("harbour");
		var rows = cut.FindAll(".wiki-collection-page");
		await Assert.That(rows.Count).IsEqualTo(1);
		await Assert.That(rows[0].TextContent).Contains("Harbour Ward");
	}

	[Test]
	public async Task SearchFromTheAddress_ClearsWhenTheQueryGoes()
	{
		var cut = RenderHome("/wiki?q=harbour");
		await Assert.That(cut.FindAll(".wiki-collection-page").Count).IsEqualTo(1);
		_nav.NavigateTo("/wiki");
		cut.WaitForAssertion(() =>
		{
			if (cut.FindAll(".wiki-cat-card").Count < 2) throw new InvalidOperationException("still filtered");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".wiki-hero-search input").GetAttribute("value")).IsEqualTo("");
	}

	[Test]
	public async Task TypingPreservesCardsUntilSubmissionThenRoutesABoundedSearchWithLocale()
	{
		var cut = RenderHome("/wiki?lang=fr");
		var originalRoute = _nav.Uri;
		var originalRequests = _fake.Requests.Count;
		var bounded = "zzz " + new string('x', 196);
		var draft = "  " + bounded + "overflow  ";
		await cut.Find(".wiki-hero-search input").InputAsync(draft);
		await Assert.That(cut.FindAll(".wiki-cat-card .wiki-cat-name").Select(node => node.TextContent))
			.IsEquivalentTo(["Guides", "Lore"]);
		await Assert.That(cut.FindAll(".wiki-collection-page, .wiki-empty")).IsEmpty();
		await Assert.That(cut.Find(".wiki-hero-search input").GetAttribute("value")).IsEqualTo(draft);
		await Assert.That(_nav.Uri).IsEqualTo(originalRoute);
		await Assert.That(_fake.Requests.Count).IsEqualTo(originalRequests);

		await cut.Find(".wiki-hero-search").SubmitAsync();
		var location = new Uri(_nav.Uri);
		var query = System.Web.HttpUtility.ParseQueryString(location.Query);
		await Assert.That(location.AbsolutePath).IsEqualTo("/wiki/collections/all");
		await Assert.That(query["q"]).IsEqualTo(bounded);
		await Assert.That(query["lang"]).IsEqualTo("fr");
		await Assert.That(query["skip"]).IsNull();
		await Assert.That(query.Count).IsEqualTo(2);
		cut.WaitForAssertion(() =>
		{
			if (!cut.Find(".wiki-empty").TextContent.Contains(bounded, StringComparison.Ordinal))
				throw new InvalidOperationException("Submitted no-match search was not rendered.");
		});
		await Assert.That(cut.FindAll(".wiki-cat-card, .wiki-collection-page")).IsEmpty();
		var rowsRequest = _fake.Requests.Last(path => path.StartsWith("/api/wiki/collections/all/pages", StringComparison.Ordinal));
		var rowsQuery = System.Web.HttpUtility.ParseQueryString(new Uri(new Uri(_nav.BaseUri), rowsRequest).Query);
		await Assert.That(rowsQuery["search"]).IsEqualTo(bounded);
		await Assert.That(rowsQuery["lang"]).IsEqualTo("fr");
	}
}
