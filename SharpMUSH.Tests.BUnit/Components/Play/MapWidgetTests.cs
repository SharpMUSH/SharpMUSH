using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Components.Widgets;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Models.Widgets;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Tests.BUnit.Pages;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>The small map beside the game: it follows the character this page plays, and walks as if typed.</summary>
public class MapWidgetTests : TrackingBunitContext
{
	private readonly WorldMapApiHandler _api = new();
	private readonly OobChannelStore _store = new();
	private readonly IPlayTerminalService _play = Substitute.For<IPlayTerminalService>();
	private readonly IAccountAuthState _auth = Substitute.For<IAccountAuthState>();
	private readonly List<string> _sent = [];

	public MapWidgetTests()
	{
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(Track(new HttpClient(_api) { BaseAddress = new Uri("https://localhost:8081/") }));
		var serverInfo = new StubServerInfoService(false, features: [GameFeatures.WorldMap]);
		_play.OobChannels.Returns(_store);
		_play.Identity.Returns(new TerminalIdentity("1", "#5:100"));
		_auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 100, "Sailor", ""));
		Services.AddMudServices().AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>()
			.AddSingleton(factory).AddSingleton(_auth).AddSingleton(_play).AddSingleton<ServerInfoService>(serverInfo)
			.AddSingleton(new WorldMapService(factory, serverInfo)).AddSingleton<TimeProvider>(new Stopped());
		JSInterop.Mode = JSRuntimeMode.Loose;
		_api.Here = new("#10", "Quay", WorldMapApiHandler.Harbour);
		_api.HarbourNow = WorldMapApiHandler.HarbourMap;
		Enter("#10");
	}

	/// <summary>No wait is ever over.</summary>
	private sealed class Stopped : TimeProvider
	{
		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => Substitute.For<ITimer>();
	}

	private void Enter(string room) => _store.Set(OobEntryParser.RoomInfoPackage, $$"""{"v":2,"dbref":"{{room}}","objid":"{{room}}:1","name":"Somewhere"}""");

	private async Task<IRenderedComponent<MapWidget>> ShownAsync(bool sheet = false)
	{
		var cut = Draw(sheet);
		await cut.InvokeAsync(() => cut.Instance.InView(true));
		return cut;
	}

	private IRenderedComponent<MapWidget> Draw(bool sheet = false) => Render<MapWidget>(parameters => parameters
		.AddCascadingValue(new PlayPageContext(_ => Task.CompletedTask, command => { _sent.Add(command); return Task.CompletedTask; }, InSheet: sheet)));

	[Test]
	public async Task ItShowsTheMapTheCharacterIsOnAndFollowsThem()
	{
		var cut = await ShownAsync();
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await Assert.That(cut.Find(".kit-card-title").TextContent).IsEqualTo("Harbour");
		await Assert.That(cut.Find(".map-widget-whole").GetAttribute("href")).IsEqualTo("/map/50");
		await Assert.That(cut.Find(".map-room--here").TextContent).Contains("Quay");

		_api.Here = new("#11", "Lighthouse", WorldMapApiHandler.Harbour);
		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Here = "#11" };
		Enter("#11");

		cut.WaitForAssertion(() => cut.Find(".map-room--here").TextContent.MarkupMatches("Lighthouse"));
	}

	[Test]
	public async Task ARoomChosenIsWalkedToByACommandInTheGame()
	{
		var cut = await ShownAsync();
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Lighthouse")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-widget-room .kit-capsule"));
		await cut.Find(".map-widget-room .kit-capsule").ClickAsync();

		await Assert.That(_sent).IsEquivalentTo([WorldMapApiHandler.ToLighthouse.Command!]);
		await Assert.That(cut.FindAll(".map-widget-room")).IsEmpty();
	}

	[Test]
	public async Task StairsShowTheRoomTheyLeadToAndTheCharacterStaysWhereTheyAre()
	{
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Quay", [0, 0, 0], null), new("#11", "Loft", [0, 0, 1], null)],
			[new("#20", "Up", [], "#10", "#11", null), new("#21", "Down", [], "#11", "#10", null)], "#10", false)
		{ Tiles = new("land/overworld") { OwnSet = "land/overworld" } };
		_api.StairsOf = level => level == 0 ? [new("#10", "#11", true, 1, 1)] : [new("#11", "#10", false, 1, 1)];
		var cut = await ShownAsync();
		cut.WaitForAssertion(() => cut.Find(".map-stair"));

		await cut.Find(".map-stair").ClickAsync();

		cut.WaitForAssertion(() => cut.Find("button.map-room--selected[data-room-id='#11']"));
		cut.WaitForAssertion(() => cut.Find(".map-stair[data-stair='#11']"));
		await Assert.That(_sent).IsEmpty();
	}

	[Test]
	public async Task OnNoMapThereIsNoCardAndTheRoomSheetSaysSo()
	{
		_api.Here = new("#10", "Quay", null);

		var card = await ShownAsync();
		var sheet = await ShownAsync(sheet: true);

		sheet.WaitForAssertion(() => sheet.Find(".kit-empty"));
		await Assert.That(sheet.Markup).Contains("WidMapNone");
		await Assert.That(card.FindAll(".kit-card")).IsEmpty();
	}

	[Test]
	public async Task TheMapOfAnotherCharacterIsNeverShown()
	{
		_play.Identity.Returns(new TerminalIdentity("1", "#6:100"));

		var cut = await ShownAsync();

		await Assert.That(cut.FindAll(".map-room")).IsEmpty().Because("maps are read as the character the tab acts as, and this page plays someone else");
	}

	[Test]
	public async Task NothingIsReadWhileItIsOutOfView()
	{
		var cut = Draw();
		await Assert.That(cut.FindAll(".map-room")).IsEmpty();

		await cut.InvokeAsync(() => cut.Instance.InView(true));

		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
	}

	[Test]
	public async Task TheCenterButtonBringsTheCharactersRoomToTheMiddle()
	{
		var cut = await ShownAsync();
		cut.WaitForAssertion(() => cut.Find(".map-widget-centre button"));
		await Assert.That(cut.Find(".map-frame").HasAttribute("data-mini")).IsTrue();
		var before = JSInterop.Invocations["SharpMUSH.mapCentre"].Count;

		await cut.Find(".map-widget-centre button").ClickAsync();

		cut.WaitForAssertion(() => JSInterop.VerifyInvoke("SharpMUSH.mapCentre", before + 1));
		await Assert.That(JSInterop.Invocations["SharpMUSH.mapCentre"][^1].Arguments[4]).IsEqualTo(false).Because("the view glides back");
	}

	[Test]
	public async Task TheCenterButtonComesBackFromAnotherLevel()
	{
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Quay", [0, 0, 0], null), new("#11", "Loft", [0, 0, 1], null)],
			[new("#20", "Up", [], "#10", "#11", null)], "#10", false)
		{ Tiles = new("land/overworld") { OwnSet = "land/overworld" } };
		_api.StairsOf = level => level == 0 ? [new("#10", "#11", true, 1, 1)] : [new("#11", "#10", false, 1, 1)];
		var cut = await ShownAsync();
		cut.WaitForAssertion(() => cut.Find(".map-stair"));
		await cut.Find(".map-stair").ClickAsync();
		cut.WaitForAssertion(() => cut.Find("button.map-room[data-room-id='#11']"));

		await cut.Find(".map-widget-centre button").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-room--here[data-room-id='#10']"));
	}

	[Test]
	public async Task ACharacterTheMapDoesNotShowHasNoCenterButton()
	{
		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Here = null };

		var cut = await ShownAsync();

		cut.WaitForAssertion(() => cut.Find(".map-room"));
		await Assert.That(cut.FindAll(".map-widget-centre")).IsEmpty();
	}

	[Test]
	public async Task ALoaderShowsWhilePicturesAreReadAndTheMapCanBeUsedMeanwhile()
	{
		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Tiles = new("land/overworld") { OwnSet = "land/overworld" } };
		_api.PicturesHeld = new();
		var cut = await ShownMeanwhileAsync();
		cut.WaitForAssertion(() => cut.Find(".map-loading--on"));

		await cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Lighthouse")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-widget-room"));
		_api.PicturesHeld.SetResult();

		cut.WaitForAssertion(() => cut.Find(".map-loading:not(.map-loading--on)"));
	}

	/// <summary>The widget in view, without waiting for its reads.</summary>
	private Task<IRenderedComponent<MapWidget>> ShownMeanwhileAsync()
	{
		var cut = Draw();
		_ = cut.InvokeAsync(() => cut.Instance.InView(true));
		return Task.FromResult(cut);
	}
}
