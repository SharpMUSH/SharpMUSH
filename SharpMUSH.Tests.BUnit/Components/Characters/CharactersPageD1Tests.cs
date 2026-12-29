using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace SharpMUSH.Tests.BUnit.Components.Characters;

/// <summary>
/// /characters in the D1 kit: the plain header with the count, category chips, and the directory as
/// portrait tiles. The address filters it: <c>?q=</c> by name, <c>?online=1</c> to who is online,
/// <c>?new=1</c> to the last fortnight's characters.
/// </summary>
public class CharactersPageD1Tests : TrackingBunitContext
{
	private readonly BunitNavigationManager _nav;

	private readonly CharactersApiFake _fake;

	public CharactersPageD1Tests()
	{
		_fake = CharactersApiFake.Install(this).Fake;
		Services.AddSingleton(CharactersApiFake.Anonymous(this));
		_nav = Services.GetRequiredService<BunitNavigationManager>();
	}

	private IRenderedComponent<SharpMUSH.Client.Pages.Characters> RenderAt(string path)
	{
		_nav.NavigateTo(path);
		var cut = Render<SharpMUSH.Client.Pages.Characters>();
		cut.WaitForAssertion(() => cut.Find(".char-grid .kit-portrait, .char-empty"), TimeSpan.FromSeconds(5));
		return cut;
	}

	private static List<string> Names(IRenderedComponent<SharpMUSH.Client.Pages.Characters> cut) =>
		cut.FindAll(".char-grid .kit-portrait .kit-portrait-label").Select(e => e.TextContent).ToList();

	[Test]
	public async Task Retry_ReplacesFailureWithDirectory_AndKeepsSearch()
	{
		var roster = _fake.Characters;
		_fake.Characters = "invalid JSON";
		var cut = RenderAt("/characters?q=ilsa");
		await Assert.That(cut.FindAll(".char-grid .kit-portrait").Count).IsEqualTo(0);

		_fake.Characters = roster;
		await cut.Find(".char-retry").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".char-grid .kit-portrait"));

		await Assert.That(Names(cut)).IsEquivalentTo(new[] { "Ilsa Varn" });
		await Assert.That(cut.Find("#character-search").GetAttribute("value")).IsEqualTo("ilsa");
	}

	/// <summary>
	/// A game with thousands of characters: the first 300 are drawn, and more each time the end of them is reached. The
	/// count and the search cover all of them.
	/// </summary>
	[Test]
	public async Task ALongDirectory_IsDrawnInParts()
	{
		_fake.Characters = System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(1, 700).Select(n =>
			new { name = $"Player {n:000}", objid = $"#{n}:1700000000000", created = 1700000000000, category = "", image = "" }));
		var cut = RenderAt("/characters");
		await Assert.That(cut.Find(".kit-page-desc").TextContent).Contains("700");
		await Assert.That(Names(cut).Count).IsEqualTo(300);

		await cut.Find(".char-more button").ClickAsync();
		await Assert.That(Names(cut).Count).IsEqualTo(600);
		await cut.FindComponent<SharpMUSH.Client.Components.Characters.MoreAsSeen>().Instance.InView(true);
		await Assert.That(Names(cut).Count).IsEqualTo(700);
		await Assert.That(cut.FindAll(".char-more").Count).IsEqualTo(0);

		await cut.Find("#character-search").InputAsync("Player 699");
		await Assert.That(Names(cut)).IsEquivalentTo(new[] { "Player 699" });
		await cut.Find("#character-search").InputAsync("");
		await Assert.That(Names(cut).Count).IsEqualTo(300);
	}

	[Test]
	public async Task TheDirectory_IsAPlainHeaderAndPortraitTiles()
	{
		var cut = RenderAt("/characters");
		await Assert.That(cut.Find(".kit-page-head h1").TextContent).IsEqualTo("Characters");
		await Assert.That(Names(cut).Count).IsEqualTo(5);
		var tomas = cut.FindAll(".char-grid a.kit-portrait").Single(a => a.TextContent.Contains("Tomas Reyes"));
		await Assert.That(tomas.GetAttribute("href")).IsEqualTo("/character/Tomas%20Reyes");
		await Assert.That(tomas.QuerySelector("img")!.GetAttribute("src")).IsEqualTo("/api/wiki-assets/t/tomas.jpg");
	}

	[Test]
	public async Task CategoryChips_Filter()
	{
		var cut = RenderAt("/characters");
		await cut.FindAll(".kit-chips button").Single(b => b.TextContent == "Guard").ClickAsync();
		await Assert.That(Names(cut)).IsEquivalentTo(new[] { "Dace Kellan", "Wren Halloway" });
	}

	[Test]
	public async Task TheAddress_FiltersByNameOnlineAndNew()
	{
		await Assert.That(Names(RenderAt("/characters?q=ilsa"))).IsEquivalentTo(new[] { "Ilsa Varn" });
		await Assert.That(Names(RenderAt("/characters?online=1"))).IsEquivalentTo(new[] { "Tomas Reyes", "Wren Halloway" });
		await Assert.That(Names(RenderAt("/characters?new=1"))).IsEquivalentTo(new[] { "Magister Oake", "Wren Halloway" });
	}

	[Test]
	public async Task Online_IsMatchedByObjid_NotByName()
	{
		_fake.Characters = """
			[{"name":"Tomas Reyes","objid":"#312:1","created":1,"category":""},
			 {"name":"Tomas Reyes","objid":"#412:1","created":1,"category":""}]
			""";
		_fake.Online = """[{"name":"Tomas Reyes","objid":"#412:1","created":1,"category":""}]""";

		var all = RenderAt("/characters");
		await Assert.That(all.FindAll(".char-grid .kit-portrait--highlight").Count).IsEqualTo(1)
			.Because("only #412 is connected; the other Tomas shares the name, not the presence");
		await Assert.That(Names(RenderAt("/characters?online=1")).Count).IsEqualTo(1);
	}
}
