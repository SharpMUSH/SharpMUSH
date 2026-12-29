using System.Net;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>A game of three characters with a theme view and a group view; each route can be made to fail.</summary>
internal sealed class CharacterViewsHandler : HttpMessageHandler
{
	public List<string> Asked { get; } = [];

	public Dictionary<string, string?> Answers { get; } = new()
	{
		["/http/characters"] = """[{"name":"Ann","objid":"#1:1","created":1},{"name":"Bea","objid":"#2:2","created":2},{"name":"Cal","objid":"#3:3","created":3}]""",
		["/http/online"] = "[]",
		["/http/characters/views"] = """[{"key":"group","label":"Group","order":20,"note":"Rank"},{"key":"theme","label":"Theme","order":10},{"key":"sort","label":"Reserved"}]""",
		["/http/characters/view?key=theme"] = """[{"key":"oz","label":"Oz","members":[["#1:1",""],["#2:2",""],["#99:9",""]]},{"key":"","label":"(not set)","members":[["#3:3",""]]}]""",
		["/http/characters/view?key=group"] = """[{"key":"navy","label":"The Navy","heading":"Orders","text":"Ships.","members":[["#2:2","Captain"],["#3:3","Crew"]]},{"key":"house","label":"The House","heading":"Houses","members":null}]""",
	};

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		Asked.Add(request.RequestUri!.AbsolutePath);
		return Task.FromResult(Answers.GetValueOrDefault(request.RequestUri.PathAndQuery) switch
		{
			{ } body => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") },
			null when Answers.ContainsKey(request.RequestUri.PathAndQuery) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
			null => new HttpResponseMessage(HttpStatusCode.NotFound),
		});
	}
}

/// <summary>The Characters page with the views packages offer: cards, chosen cards, orders, and what it says when one fails.</summary>
public class CharactersPageTests : TrackingBunitContext
{
	private readonly CharacterViewsHandler _game = new();

	private IRenderedComponent<Characters> Open(string address)
	{
		var client = Track(new HttpClient(_game) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		JSInterop.Mode = JSRuntimeMode.Loose;
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(new ServerInfoService(factory))
			.AddSingleton(new CharacterDirectoryService(factory, NullLogger<CharacterDirectoryService>.Instance))
			.AddSingleton<ICharacterPictures>(sp => sp.GetRequiredService<CharacterDirectoryService>())
			.AddSingleton(new CharacterViewsService(factory, NullLogger<CharacterViewsService>.Instance))
			.AddSingleton(new AccountAuthService(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []))
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		Services.GetRequiredService<NavigationManager>().NavigateTo(address);
		var cut = Render<Characters>();
		cut.WaitForState(() => cut.FindAll("[aria-busy=true]").Count == 0, TimeSpan.FromSeconds(5));
		return cut;
	}

	private string Address => new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery;

	/// <summary>The buttons of the row with this name, the one that is on in brackets.</summary>
	private static string Row(IRenderedComponent<Characters> cut, string name) =>
		string.Join(", ", cut.FindAll($"[role=radiogroup][aria-label={name}] button")
			.Select(b => b.GetAttribute("aria-checked") == "true" ? $"[{b.TextContent}]" : b.TextContent));

	private static Task Press(IRenderedComponent<Characters> cut, string row, string button) =>
		cut.FindAll($"[role=radiogroup][aria-label={row}] button").Single(b => b.TextContent == button).ClickAsync();

	private static string Texts(IRenderedComponent<Characters> cut, string selector) =>
		string.Join(", ", cut.FindAll(selector).Select(e => string.Join(' ', e.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));

	[TUnit.Core.Test]
	public async Task ThePlainPageListsEveryoneAndOffersTheViewsInOrder()
	{
		var cut = Open("/characters");
		await Assert.That(Texts(cut, ".kit-portrait-name")).IsEqualTo("Ann, Bea, Cal");
		await Assert.That(Row(cut, "NavCharShowBy")).IsEqualTo("[NavCharShowByName], Theme, Group");
		await Assert.That(Row(cut, "NavCharSort")).IsEqualTo("[NavCharSortName], NavCharSortNewest, NavCharSortOnline");
		await Assert.That(cut.FindAll("select")).IsEmpty();

		await Press(cut, "NavCharShowBy", "Theme");
		await Assert.That(Address).IsEqualTo("/characters?by=theme");
		cut.WaitForState(() => cut.FindAll(".char-card").Count == 2);
		// #99 is on the card but not in the directory, so it is neither counted nor drawn.
		await Assert.That(Texts(cut, ".char-card-top")).IsEqualTo("Oz2, (not set)1");
	}

	[TUnit.Core.Test]
	public async Task ACardOpensItsCharactersUnderTheirRanks()
	{
		var cut = Open("/characters?by=group");
		await Assert.That(Texts(cut, ".char-heading")).IsEqualTo("Orders, Houses");
		await Assert.That(cut.FindAll(".char-card-link").Select(a => a.GetAttribute("href"))).IsEquivalentTo(["/characters?group=navy"]);
		await Assert.That(cut.Markup).Contains("NavCharMembersPrivate");

		Services.GetRequiredService<NavigationManager>().NavigateTo("/characters?group=navy");
		cut.WaitForState(() => cut.FindAll(".char-pill").Count == 1);
		await Assert.That(Texts(cut, ".char-heading")).IsEqualTo("Captain 1, Crew 1");
		await Assert.That(Row(cut, "NavCharSort")).StartsWith("[Rank], ");
		await Assert.That(Texts(cut, ".char-about")).IsEqualTo("Ships.");
		// Taking the only card away goes back to the cards.
		await Assert.That(cut.Find(".char-pill-x").GetAttribute("href")).IsEqualTo("/characters?by=group");
	}

	[TUnit.Core.Test]
	public async Task ACardLinksToTheWikiPageItsReaderCanReadAndBorrowsItsOpening()
	{
		_game.Answers["/http/characters/view?key=group"] = """[{"key":"navy","label":"The Navy","text":"Ships.","page":"The Navy","members":[["#2:2","Captain"]]},{"key":"watch","label":"The Watch","text":"","page":"Orders#The Watch","members":[["#3:3","Crew"]]},{"key":"spies","label":"The Spies","page":"Secret","members":[["#1:1",""]]}]""";
		_game.Answers["/api/wiki/openings"] = """{"The Navy":{"title":"The Navy","href":"/wiki/main/the_navy","opening":"Founded in the flood."},"Orders#The Watch":{"title":"The Watch","href":"/wiki/main/orders#the-watch","opening":"Lamps, dusk to dawn."}}""";
		var cut = Open("/characters?by=group");
		await Assert.That(Texts(cut, ".char-card-text")).IsEqualTo("Ships., Lamps, dusk to dawn.");
		await Assert.That(cut.FindAll(".char-card-page").Select(a => a.GetAttribute("href")))
			.IsEquivalentTo(["/wiki/main/the_navy", "/wiki/main/orders#the-watch"]);

		Services.GetRequiredService<NavigationManager>().NavigateTo("/characters?group=watch");
		cut.WaitForState(() => cut.FindAll(".char-pill").Count == 1);
		await Assert.That(Texts(cut, ".char-about")).IsEqualTo("Lamps, dusk to dawn.");
		await Assert.That(cut.Find(".char-wiki").GetAttribute("href")).IsEqualTo("/wiki/main/orders#the-watch");
	}

	[TUnit.Core.Test]
	public async Task ManyPagesAreAskedForInBatches()
	{
		var cards = Enumerable.Range(1, WikiOpeningsRequest.MaxPages + 1).Select(n => $$"""{"key":"g{{n}}","label":"G{{n}}","page":"P{{n}}","members":[["#1:1",""]]}""");
		_game.Answers["/http/characters/view?key=group"] = $"[{string.Join(',', cards)}]";
		_game.Answers["/api/wiki/openings"] = """{"P1":{"title":"P1","href":"/wiki/main/p1","opening":"One."}}""";
		var cut = Open("/characters?by=group");
		await Assert.That(cut.FindAll(".char-card-page").Count).IsEqualTo(1);
		await Assert.That(_game.Asked.Count(path => path == "/api/wiki/openings")).IsEqualTo(2);
	}

	[TUnit.Core.Test]
	public async Task CardsStandWithoutTheWikiWhenItFails()
	{
		_game.Answers["/http/characters/view?key=group"] = """[{"key":"navy","label":"The Navy","text":"Ships.","page":"The Navy","members":[["#2:2","Captain"]]}]""";
		_game.Answers["/api/wiki/openings"] = null;
		var cut = Open("/characters?by=group");
		await Assert.That(Texts(cut, ".char-card-text")).IsEqualTo("Ships.");
		await Assert.That(cut.FindAll(".char-card-page")).IsEmpty();
	}

	[TUnit.Core.Test]
	public async Task ChosenCardsCombine()
	{
		var cut = Open("/characters?theme=oz&group=navy");
		await Assert.That(Texts(cut, ".kit-portrait-name")).IsEqualTo("Bea");

		await Assert.That(cut.FindAll("[role=radiogroup][aria-label=NavCharShowBy]")).IsEmpty();

		Services.GetRequiredService<NavigationManager>().NavigateTo("/characters?theme=oz");
		await Press(cut, "NavCharShowBy", "Group");
		await Assert.That(Address).IsEqualTo("/characters?theme=oz&by=group");
		cut.WaitForState(() => cut.FindAll(".char-card").Count > 0);
		await Assert.That(Texts(cut, ".char-card-top")).IsEqualTo("The Navy1");
	}

	[TUnit.Core.Test]
	public async Task APrivateCardsAddressSaysItsMembersArePrivate()
	{
		var cut = Open("/characters?group=house");
		await Assert.That(Texts(cut, ".char-empty")).IsEqualTo("NavCharMembersPrivate");
		await Assert.That(cut.FindAll(".kit-portrait")).IsEmpty();
	}

	[TUnit.Core.Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task WithoutViewsThePageIsTheDirectory(bool routeMissing)
	{
		if (routeMissing) _game.Answers.Remove("/http/characters/views");
		else _game.Answers["/http/characters/views"] = null;
		var cut = Open("/characters?theme=oz");
		await Assert.That(Texts(cut, ".kit-portrait-name")).IsEqualTo("Ann, Bea, Cal");
		await Assert.That(cut.FindAll(".char-sort, .kit-chip, .char-pill")).IsEmpty();
	}

	[TUnit.Core.Test]
	public async Task AViewThatCannotBeReadSaysSoAndCanBeTriedAgain()
	{
		_game.Answers["/http/characters/view?key=theme"] = "#-1 FUNCTION INVOCATION LIMIT EXCEEDED";
		var cut = Open("/characters?by=theme");
		await Assert.That(Texts(cut, ".char-empty")).Contains("WidUnavailable");

		_game.Answers["/http/characters/view?key=theme"] = "[]";
		await cut.Find(".char-retry").ClickAsync();
		cut.WaitForState(() => cut.Markup.Contains("NoCharactersFound"));
	}
}
