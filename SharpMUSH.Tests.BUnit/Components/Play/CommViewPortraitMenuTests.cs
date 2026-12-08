using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Client.Components.Play;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Components.Characters;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// A portrait in a channel or a conversation opens a small menu: Expand image, Go to character, Peek profile and
/// Page. It acts on the character the line's objid names, so a display name that is not theirs still finds them.
/// </summary>
public class CommViewPortraitMenuTests : TrackingBunitContext
{
	private readonly TestCommFeed _feed = new();
	private readonly OobChannelStore _store = new();
	private readonly FakeCommHistory _server = new();
	private readonly List<PortraitTarget> _peeked = [];
	private readonly List<PortraitTarget> _paged = [];

	private static readonly DateTimeOffset Now = new(DateTime.Today.AddHours(12));

	private readonly CharactersApiFake _api;

	public CommViewPortraitMenuTests()
	{
		_api = CharactersApiFake.Install(this).Fake;
		Services.AddSingleton<ICommFeed>(_feed);
		Services.AddSingleton<ICommGroupStore>(new TestCommGroupStore());
		Services.AddSingleton<CommGroups>();
		Services.AddSingleton<IChannelWho>(new ChannelWhoFeed(_store, _server));
	}

	private IRenderedComponent<MudHarness> RenderView(string key, bool withActions = true) =>
		Render<MudHarness>(h => h.AddChildContent<CommView>(p =>
		{
			p.Add(x => x.Key, key);
			if (withActions)
			{
				p.Add(x => x.OnPeek, t => _peeked.Add(t)).Add(x => x.OnPage, t => _paged.Add(t));
			}
		}));

	/// <summary>Tomas Reyes, under a display name the directory does not know him by.</summary>
	private void TomasOnPublic(string shownAs = "Tomas (Tom)")
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] = [new("channel", "Public", [], shownAs, "#312:1", "evening, all", Now)];
	}

	private static async Task OpenMenuAsync(IRenderedComponent<MudHarness> cut)
	{
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));
		// The directory's name is in the button's label once it has answered.
		cut.WaitForAssertion(() =>
		{
			if (cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-label") != "Options for Tomas Reyes")
				throw new InvalidOperationException("the directory has not answered yet");
		}, TimeSpan.FromSeconds(5));
		await cut.Find(".comm-group .portrait-menu-button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"), TimeSpan.FromSeconds(5));
	}

	private static List<string> Items(IRenderedComponent<MudHarness> cut) =>
		cut.FindAll(".kit-rowmenu-item").Select(i => i.TextContent.Trim()).ToList();

	[Test]
	public async Task APortrait_IsAButton_ThatOpensTheMenu()
	{
		TomasOnPublic();
		var cut = RenderView("Public");
		await OpenMenuAsync(cut);

		await Assert.That(cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-haspopup")).IsEqualTo("menu");
		await Assert.That(cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-expanded")).IsEqualTo("true");
		await Assert.That(Items(cut)).IsEquivalentTo(
			["Expand image", "Go to character", "Peek profile", "Page"],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task SomeoneWithoutAPicture_HasNoExpandImage()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] = [new("channel", "Public", [], "Wren Halloway", "#314:1", "hello", Now)];
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));
		await cut.Find(".comm-group .portrait-menu-button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"), TimeSpan.FromSeconds(5));

		await Assert.That(Items(cut)).IsEquivalentTo(
			["Go to character", "Peek profile", "Page"],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task PeekAndPage_NameTheCharacterTheObjidNames()
	{
		TomasOnPublic();
		var cut = RenderView("Public");
		await OpenMenuAsync(cut);
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Peek profile").ClickAsync();
		await OpenMenuAsync(cut);
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Page").ClickAsync();

		var tomas = new PortraitTarget("Tomas Reyes", "#312:1", "/api/wiki-assets/t/tomas.jpg");
		await Assert.That(_peeked).IsEquivalentTo([tomas]);
		await Assert.That(_paged).IsEquivalentTo([tomas]);
	}

	[Test]
	public async Task APictureAddedLater_IsOfferedToExpand()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] = [new("channel", "Public", [], "Wren Halloway", "#314:1", "hello", Now)];
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));

		_api.Characters = _api.Characters.Replace(
			"\"objid\":\"#314:1\",", "\"objid\":\"#314:1\",\"image\":\"/api/wiki-assets/w/wren.jpg\",");
		await cut.InvokeAsync(() => Services.GetRequiredService<CharacterDirectoryService>().PicturesChanged());
		await cut.Find(".comm-group .portrait-menu-button").ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (!Items(cut).Contains("Expand image")) throw new InvalidOperationException("no Expand image yet");
		}, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task ChoosingAnItem_ClosesTheMenu()
	{
		TomasOnPublic();
		var cut = RenderView("Public");
		await OpenMenuAsync(cut);
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Peek profile").ClickAsync();

		await Assert.That(cut.FindAll(".kit-rowmenu-item")).IsEmpty();
		await Assert.That(cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-expanded")).IsEqualTo("false");
	}

	[Test]
	public async Task GoToCharacter_OpensTheirProfilePage()
	{
		TomasOnPublic();
		var cut = RenderView("Public");
		await OpenMenuAsync(cut);
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Go to character").ClickAsync();

		var nav = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
		await Assert.That(new Uri(nav.Uri).AbsolutePath).IsEqualTo("/character/Tomas%20Reyes");
	}

	[Test]
	public async Task GoToCharacter_BeforeTheDirectoryAnswers_WaitsForTheirName()
	{
		var gate = new TaskCompletionSource();
		_api.OnRequest = async r =>
		{
			if (r.RequestUri!.AbsolutePath == "/http/characters") await gate.Task;
		};
		TomasOnPublic();
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));
		// Opening asks the directory again, which is held too: the click's handler is still waiting on it.
		var open = cut.Find(".comm-group .portrait-menu-button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"), TimeSpan.FromSeconds(5));
		var go = cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Go to character").ClickAsync();

		var nav = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
		await Assert.That(nav.History).IsEmpty().Because("nothing is known about them yet but the line's display name");
		gate.SetResult();
		await open;
		await go;
		cut.WaitForAssertion(() =>
		{
			if (new Uri(nav.Uri).AbsolutePath != "/character/Tomas%20Reyes") throw new InvalidOperationException(nav.Uri);
		}, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task ALookupThatFailed_IsAskedAgainWhenTheMenuOpens()
	{
		_api.Status["GET /http/characters"] = System.Net.HttpStatusCode.ServiceUnavailable;
		TomasOnPublic();
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-label")).IsEqualTo("Options for Tomas (Tom)");

		_api.Status.Remove("GET /http/characters");
		await cut.Find(".comm-group .portrait-menu-button").ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (!Items(cut).Contains("Expand image")) throw new InvalidOperationException("not asked again yet");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".comm-group .portrait-menu-button").GetAttribute("aria-label")).IsEqualTo("Options for Tomas Reyes");
	}

	[Test]
	public async Task ExpandImage_ShowsTheirPictureInTheViewer()
	{
		TomasOnPublic();
		var cut = RenderView("Public");
		await OpenMenuAsync(cut);
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Expand image").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".kit-viewer img"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".kit-viewer img").GetAttribute("src")).EndsWith("/api/wiki-assets/t/tomas.jpg");
	}

	[Test]
	public async Task SomeoneTheDirectoryDoesNotList_KeepsTheLinesName()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] = [new("channel", "Public", [], "Stranger", "#999:1", "hi", Now)];
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-group .portrait-menu-button"), TimeSpan.FromSeconds(5));
		await cut.Find(".comm-group .portrait-menu-button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"), TimeSpan.FromSeconds(5));
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Trim() == "Page").ClickAsync();

		await Assert.That(_paged).IsEquivalentTo([new PortraitTarget("Stranger", "#999:1", null)]);
	}

	[Test]
	public async Task WithoutPlayBehindIt_TheMenuOffersNoPeekOrPage()
	{
		TomasOnPublic();
		var cut = RenderView("Public", withActions: false);
		await OpenMenuAsync(cut);

		await Assert.That(Items(cut)).IsEquivalentTo(["Expand image", "Go to character"],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AMemberRow_IsOneButton_ThatOpensTheSameMenu()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_server.Who["Public"] = [new("Tomas Reyes", "#312:1")];
		var cut = RenderView("Public");
		cut.WaitForAssertion(() => cut.Find(".comm-member .portrait-menu-button .comm-member-name"), TimeSpan.FromSeconds(5));
		await cut.Find(".comm-member .portrait-menu-button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"), TimeSpan.FromSeconds(5));

		await Assert.That(Items(cut)).Contains("Peek profile");
	}
}
