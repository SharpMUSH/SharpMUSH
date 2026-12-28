using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Client.Services.Play;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Play;
using SharpMUSH.Plugins.Tabletop.View;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>The tabletop on the World map, against a server that answers what a test gives it.</summary>
public partial class TabletopOverlayTests : TrackingBunitContext
{
	private static readonly TokenView Ann = new("1", "Ann Vale", 0, 0, 1, true, false, null, false, 100, null, "blue", 6, [new("Stress", 7, 10, null, true, [1, 5])], [new("Dazed", null, null, true)], ["2"]);
	private static readonly TokenView Goblin = new("2", "Goblin", 2, 0, 1, false, false, null, false, 100, null, null, null, [], [], []);

	private static readonly StageView Crypt = new("4/1", "The Old Crypt", "#50", 0, null, false, "Mira", ["Ann"], 0, null, MapSpaces.Square, "one", true, false,
		[Ann, Goblin], [], [new(1, 0, 1, 0, "e", "closed", false)], [[0, 0, 2]], [], [], [new("Stress", 0, 10, "red", true, [1, 5]), new("Armour", 2, 2, null, true, [1])], [new("Dazed", null, null, true, "It loses its next turn."), new("Hexed", "eye", "purple", true)], false);

	/// <summary>The crypt as Mira sees it: every token is hers to move.</summary>
	private static readonly StageView MirasCrypt = Crypt with { Runs = true, Undo = true, Seen = null, Tokens = [Ann with { Character = "#9:1" }, Goblin with { Yours = true }] };

	private static readonly PersonView
		Mira = new("#5:1", "Mira", "storyteller", "4/1", null, false),
		AnnsPlayer = new("#6:1", "Ann", "player", "4/1", null, true),
		Bob = new("#7:1", "Bob", "player", null, null, false),
		Theo = new("#8:1", "Theo", "storyteller", "4/2", null, false);

	private static readonly TabletopGameView Thursday = new("4", "Thursday", false, "4/1", [Mira, AnnsPlayer, Bob, Theo],
		[new("4/1", "The Old Crypt", "#50", 0, null, "Mira", 0), new("4/2", "The Lower Crypt", "#51", 1, null, "Theo", 0)]);

	/// <summary>The same tabletop as Mira sees it, who runs it.</summary>
	private static readonly TabletopGameView MirasThursday = Thursday with { Runs = true, People = [Mira with { You = true }, AnnsPlayer with { You = false }, Bob, Theo] };

	private static readonly ChoiceView AnnsChoice = new("1", [[0, 0, 0, 0], [1, 0, 100, 0], [1, 1, 200, 1]], [new("2", 2, true)],
		[new("Attack", "+attack Goblin", null, null, "Rolls to hit.", true)]);

	/// <summary>The page as the overlay sees it: every request is kept, and answered from <see cref="Answers"/>, the longest address first.</summary>
	private sealed class Host(IPlaySession play) : IMapOverlayHost, IMapSolidsHost
	{
		public List<(string Method, string Address, string? Json)> Asked { get; } = [];
		public Dictionary<string, MapOverlayAnswer> Answers { get; } = [];
		public MapViewState State { get; set; } = new(
			new MapDto(new MapSummaryDto("#50", "Crypt", MapKinds.Coordinates, null), null, [], [], null, false) { Space = new MapSpaceDto(MapSpaces.Square, 0, 0, 4, 4, [0]) },
			[], [new MapViewLevel(0, "Ground")], 0, null, null, []);
		public event Action? Changed;
		public event Action<string>? Centring;
		public IPlaySession Play => play;
		public object Bar { get; } = new();
		public int? Level { get; private set; }
		public string? Reality { get; private set; }

		public IReadOnlyList<MapSolid> Solids { get; private set; } = [];
		public void PutUp(IReadOnlyList<MapSolid> solids) => Solids = solids;
		public void Tell() => Changed?.Invoke();
		public void Centre(string room) => Centring?.Invoke(room);
		public Task<MapCellsDto?> ReadCellsAsync(int level, int left, int bottom, int right, int top) => Task.FromResult<MapCellsDto?>(null);
		public Task ChooseRoomAsync(string room) => Task.CompletedTask;
		public Task ChoosePlaceAsync(MapViewPlace place) => Task.CompletedTask;
		public string? ToneToken(string? tone) => tone is null ? null : "--tone-" + tone;
		public string? IconSvg(string? icon) => null;

		public Task ChooseRealityAsync(string reality)
		{
			Reality = reality;
			return Task.CompletedTask;
		}

		public Task ChooseLevelAsync(int level)
		{
			Level = level;
			return Task.CompletedTask;
		}

		public Task<MapOverlayAnswer> SendAsync(string method, string address, string? json = null)
		{
			Asked.Add((method, address, json));
			var known = Answers.Where(answer => $"{method} {address}".StartsWith(answer.Key, StringComparison.Ordinal)).OrderByDescending(answer => answer.Key.Length).ToList();
			return Task.FromResult(known.Count > 0 ? known[0].Value : new MapOverlayAnswer(404, ""));
		}
	}

	private static MapOverlayAnswer Json<T>(T body) => new(200, JsonSerializer.Serialize(body, PlayPackage.ReadOptions));

	private Func<PlayEvent, Task>? _hear;

	private Task HearAsync(string package, object data) =>
		_hear!(new PlayPackage(1, package, 1, JsonSerializer.SerializeToElement(data), PlayOrigin.Live, PlaySender.Unknown, null));

	private Host Game(StageView? view, bool mayUse = false, TabletopGameView? game = null)
	{
		var play = Substitute.For<IPlaySession>();
		play.Subscribe(Arg.Any<PlaySubscription>(), Arg.Do<Func<PlayEvent, Task>>(hear => _hear = hear)).Returns(Substitute.For<IDisposable>());
		JSInterop.Mode = JSRuntimeMode.Loose;
		var host = new Host(play);
		host.Answers["GET api/tabletops?map="] = Json(new TabletopList(view is null ? [] : [new("4", "Thursday", view.Runs)], view is null ? null : "4", mayUse));
		host.Answers["POST api/commands"] = Json(new PortalCommandResponse([], null, false));
		if (view is null) return host;
		host.Answers["GET api/tabletops/4"] = Json(game ?? (view.Runs ? MirasThursday : Thursday));
		host.Answers["GET api/tabletops/4/stages/1"] = Json(view);
		host.Answers["GET api/tabletops/4/stages/1/tokens/1"] = Json(AnnsChoice);
		foreach (var other in new[] { "1/tokens/2", "2/tokens/" }) host.Answers["GET api/tabletops/4/stages/" + other] = Json(new ChoiceView("2", [[2, 0, 0, 0]], [], []));
		return host;
	}

	/// <summary>The overlay, with the places beside and over the map where its panel and its bar go.</summary>
	private IRenderedComponent<IComponent> Open(Host host) => Render(builder =>
	{
		builder.OpenComponent<SectionOutlet>(0);
		builder.AddAttribute(1, nameof(SectionOutlet.SectionId), host);
		builder.CloseComponent();
		builder.OpenComponent<SectionOutlet>(2);
		builder.AddAttribute(3, nameof(SectionOutlet.SectionId), host.Bar);
		builder.CloseComponent();
		builder.OpenComponent<TabletopOverlay>(4);
		builder.AddAttribute(5, nameof(TabletopOverlay.Host), host);
		builder.CloseComponent();
	});

	/// <summary>The last command the page ran.</summary>
	private static string Ran(Host host) =>
		JsonSerializer.Deserialize<PortalCommandRequest>(host.Asked.Last(asked => asked is { Method: "POST", Address: "api/commands" }).Json!, PlayPackage.ReadOptions)!.Command;

	private static IElement Button(IRenderedComponent<IComponent> page, string text) => page.FindAll("button").Single(button => button.TextContent.Trim() == text);

	private static IElement Form(IRenderedComponent<IComponent> page, string button) => page.FindAll("form").Single(form => form.QuerySelector("button")!.TextContent.Trim() == button);

	[Test]
	public async Task AMapShowsNothingToSomebodyWhoHasNoTabletopAndMayNotUseIt()
	{
		var page = Open(Game(null));
		await Assert.That(page.FindAll(".ttop-panel, .ttop-token, .ttop-stage")).IsEmpty();
	}

	[Test]
	public async Task ABuilderStartsATabletopAndReadsWhyItWasRefused()
	{
		var host = Game(null, mayUse: true);
		host.Answers["POST api/commands"] = Json(new PortalCommandResponse(["[TABLETOP] Warning: You run 5 tabletops already."], null, false));
		var page = Open(host);
		await Form(page, "Start").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = "Friday" });
		await Form(page, "Start").SubmitAsync();
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/new Friday");
		await Assert.That(page.Find(".ttop-said").TextContent).Contains("You run 5 tabletops already.");
		await Assert.That(Form(page, "Start").QuerySelector("input")!.GetAttribute("value")).IsEqualTo("Friday").Because("it is still to be started");
	}

	[Test]
	public async Task TheMapOnShowIsSetUpAsAStageOfTheTabletopOnShow()
	{
		var host = Game(Crypt with { Runs = true }, mayUse: true);
		var page = Open(host);
		await Form(page, "Set up").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = "Ambush" });
		await Form(page, "Set up").SubmitAsync();
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/stage #50/0=4/Ambush");
	}

	[Test]
	public async Task TheBarShowsWhoIsOnEachStageAndTakesTheReaderThere()
	{
		var host = Game(Crypt);
		var page = Open(host);
		var stages = page.FindAll(".ttop-stage-go");
		await Assert.That(stages.Select(stage => stage.GetAttribute("aria-label"))).IsEquivalentTo(["The Old Crypt: Mira, Ann", "The Lower Crypt: Theo"]);
		await Assert.That(stages[0].GetAttribute("aria-current")).IsEqualTo("true");
		await Assert.That(page.FindAll(".ttop-stage-look")).IsEmpty().Because("only a storyteller looks at a stage without going there");

		host.Answers["GET api/tabletops/4"] = Json(Thursday with { Stage = "4/2" });
		host.Answers["GET api/tabletops/4/stages/2"] = Json(Crypt with { Id = "4/2", Map = "#51", Level = 1 });
		await stages[1].ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/go 4/2");
		await Assert.That(Services.GetRequiredService<NavigationManager>().Uri).EndsWith("map/51?stage=4%2F2");
	}

	[Test]
	public async Task WhoeverIsCalledIsTakenToTheOtherMap()
	{
		var host = Game(Crypt);
		var page = Open(host);
		host.Answers["GET api/tabletops/4"] = Json(Thursday with { Stage = "4/2" });
		host.Answers["GET api/tabletops/4/stages/2"] = Json(Crypt with { Id = "4/2", Map = "#51", Level = 1 });
		await page.InvokeAsync(() => HearAsync("tabletop.place", new { id = "#5:1" }));
		await Assert.That(Services.GetRequiredService<NavigationManager>().Uri).EndsWith("map/51?stage=4%2F2");
	}

	[Test]
	public async Task AStorytellerWhoOnlyLooksAtAStageIsNotTakenElsewhereByACall()
	{
		Services.GetRequiredService<NavigationManager>().NavigateTo("map/50?stage=4%2F2");
		var host = Game(Crypt with { Runs = true });
		host.Answers["GET api/tabletops/4/stages/2"] = Json(Crypt with { Id = "4/2", Runs = true, Name = "The Lower Crypt" });
		var page = Open(host);
		await Assert.That(page.Find(".ttop-head h2").TextContent).IsEqualTo("The Lower Crypt");
		await Assert.That(page.Find(".ttop-hint").TextContent).Contains("You are looking at a stage without being on it.");
		var asked = host.Asked.Count;
		await page.InvokeAsync(() => HearAsync("tabletop.place", new { id = "#5:1" }));
		await Assert.That(host.Asked.Count).IsEqualTo(asked);
		await Button(page, "Back to your stage").ClickAsync(new MouseEventArgs());
		await Assert.That(page.Find(".ttop-head h2").TextContent).IsEqualTo("The Old Crypt");
	}

	[Test]
	public async Task ACallTakesTheStorytellerTheirOwnPlayersAndThoseOnNoStageUnlessTheyUntickSome()
	{
		var host = Game(Crypt with { Runs = true });
		var page = Open(host);
		await Assert.That(Form(page, "Call").QuerySelector("select")!.GetAttribute("value")).IsEqualTo("4/1").Because("the other stage is another storyteller's");
		await Form(page, "Call").QuerySelector("select")!.ChangeAsync(new ChangeEventArgs { Value = "4/2" });
		await Form(page, "Call").SubmitAsync();
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/call 4/2=#5:1,#6:1,#7:1").Because("Theo is there already");

		await Form(page, "Call").QuerySelector("select")!.ChangeAsync(new ChangeEventArgs { Value = "4/2" });
		await Form(page, "Call").QuerySelectorAll("input[type=checkbox]")[2].ChangeAsync(new ChangeEventArgs { Value = false });
		await Form(page, "Call").SubmitAsync();
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/call 4/2=#5:1,#6:1");
		await Assert.That(page.Find(".ttop-typed code").TextContent).IsEqualTo("+tabletop/call The Lower Crypt=Mira,Ann");
	}

	[Test]
	public async Task AStageIsCopiedAndPeopleAreGivenTheirParts()
	{
		var host = Game(Crypt with { Runs = true });
		var page = Open(host);
		await Form(page, "Copy").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = "The Old Crypt, Friday" });
		await Form(page, "Copy").QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });
		await Form(page, "Copy").SubmitAsync();
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/copy/all 4/1=The Old Crypt, Friday");

		await page.Find("select[aria-label='Bob: part']").ChangeAsync(new ChangeEventArgs { Value = "watcher" });
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/member 4/#7:1=watcher");
	}

	[Test]
	public async Task ATokenSaysWhatItIsAndWhereToAScreenReader()
	{
		var page = Open(Game(Crypt));
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-label")).IsEqualTo("Ann Vale at 0, 0, Stress 7/10, Dazed");
		await Assert.That(page.Find("[data-token='1'] .ttop-letters").TextContent.Trim()).IsEqualTo("AV");
		await Assert.That(page.FindAll(".ttop-dark").Count).IsEqualTo(1).Because("what her token doesn't see is dark");
		await Assert.That(page.FindAll("button").Select(button => button.TextContent.Trim())).DoesNotContain("Start turns").And.DoesNotContain("Doors")
			.Because("those are the storyteller's");
	}

	[Test]
	public async Task AReadersOnlyTokenIsChosenAndShowsItsTargetsAndButtons()
	{
		var host = Game(Crypt);
		host.Answers["POST api/commands"] = Json(new PortalCommandResponse(["Ann hits for 4."], null, false));
		var page = Open(host);
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-pressed")).IsEqualTo("true");
		await Assert.That(page.FindAll(".ttop-reach").Count).IsEqualTo(1);
		await Assert.That(page.FindAll(".ttop-aim").Count).IsEqualTo(1);
		await page.Find(".ttop-action").ClickAsync(new MouseEventArgs());
		await Assert.That(host.Asked.Single(asked => asked.Address == "api/commands").Json).Contains("attack Goblin");
		await Assert.That(page.Find(".ttop-says").TextContent).IsEqualTo("Ann hits for 4.");
	}

	[Test]
	public async Task AnActionThatNeedsATargetWaitsForOne()
	{
		var page = Open(Game(Crypt with { Tokens = [Ann with { Targets = [] }, Goblin] }));
		await Assert.That(page.Find(".ttop-action").HasAttribute("disabled")).IsTrue();
		await Assert.That(page.Find(".ttop-action").GetAttribute("title")).IsEqualTo("Choose a target first.");
	}

	[Test]
	public async Task TheArrowKeysWalkATokenAndARefusalIsRead()
	{
		var host = Game(Crypt);
		host.Answers["POST api/commands"] = Json(new PortalCommandResponse(["There is a wall in the way."], null, false));
		var page = Open(host);
		await page.Find("[data-token='1']").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/move 4/1/1=0,1");
		await Assert.That(page.Find(".ttop-says").TextContent).IsEqualTo("There is a wall in the way.");
		var asked = host.Asked.Count;
		await page.Find("[data-token='2']").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
		await Assert.That(host.Asked.Count).IsEqualTo(asked).Because("the goblin isn't theirs to move");
	}

	[Test]
	public async Task ADoorIsOpenedByTheReadersTokenAndChangedWithTheDoorTool()
	{
		var host = Game(Crypt with { Runs = true, Walls = [new(0, 1, 1, 0, "e")] });
		var page = Open(host);
		await Assert.That(page.Find(".ttop-door title").TextContent).IsEqualTo("Closed door");
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/1,0,e=open").Because("a storyteller needs no token beside it");

		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/open 4/1/1=1,0,e");

		await Button(page, "Doors").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/1,0,e=locked");
		await page.Find(".ttop-wall").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/0,1,e=closed");
	}

	[Test]
	public async Task AViewOfTheMapFromTheSideIsAskedToPutUpItsDoors()
	{
		var host = Game(Crypt with { Doors = [new(1, 0, 1, 0, "e", "open", false), new(2, 1, 0, 1, "n", "locked", true)] });
		Open(host);
		await Assert.That(host.Solids).IsEquivalentTo([new MapSolid(1, 0, 1, 0, 0, MapSolidKind.OpenDoor), new MapSolid(2, 1, 0, 1, 0, MapSolidKind.Door)]);
	}

	[Test]
	public async Task APictureThatCannotBeShownLeavesTheTokenItsLetters()
	{
		var page = Open(Game(Crypt with { Tokens = [Ann with { Picture = "/api/images/gone" }] }));
		await Assert.That(page.FindAll("[data-token] .ttop-letters")).IsEmpty();
		await page.Find("[data-token] img").TriggerEventAsync("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
		await Assert.That(page.Find("[data-token] .ttop-letters").TextContent).IsEqualTo("AV");
	}

	[Test]
	public async Task ASecretDoorThatWasPutThereIsTakenAwayWithTheDoorTool()
	{
		var host = Game(Crypt with { Runs = true, Doors = [Crypt.Doors[0] with { State = "secret", Map = false }] });
		var page = Open(host);
		await Button(page, "Doors").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/1,0,e=none");
	}

	private static TabletopOverlay Overlay(IRenderedComponent<IComponent> page) => page.FindComponent<TabletopOverlay>().Instance;

	/// <summary>Right-clicks a token, a door, or a point of the ground when both are null.</summary>
	private static Task Ask(IRenderedComponent<IComponent> page, string? token = null, string? door = null, double x = 0, double y = 0) =>
		page.InvokeAsync(() => Overlay(page).Asked(token, door, x, y, 10, 10));

	private static IElement Item(IRenderedComponent<IComponent> page, string text) => page.FindAll(".ttop-item").Single(item => item.QuerySelector(".ttop-item-name")?.TextContent.Trim() == text);

	private static IEnumerable<string> Items(IRenderedComponent<IComponent> page) => page.FindAll(".ttop-items:not(.ttop-items--sub) .ttop-item-name").Select(item => item.TextContent.Trim());

	[Test]
	public async Task ConditionsAreAMenuOfTheirOwnThatStaysOpen()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		await Ask(page, "2");
		await Item(page, "Conditions").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-items--sub [role=menuitemcheckbox]").Select(item => item.QuerySelector(".ttop-item-name")!.TextContent)).IsEquivalentTo(["Dazed", "Hexed"]).Because("the page knows none but those it is given");
		await Assert.That(Item(page, "Dazed").GetAttribute("title")).IsEqualTo("It loses its next turn.");
		await Item(page, "Hexed").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/condition 4/1/2/Hexed");
		await Assert.That(page.FindAll(".ttop-items--sub").Count).IsEqualTo(1);
	}

	[Test]
	public async Task ATokenWithoutABarIsGivenOneFromTheMenuAndOneThatHasItChangesIt()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		await Ask(page, "2");
		await Item(page, "Bars").ClickAsync(new MouseEventArgs());
		await Assert.That(Item(page, "Armour").GetAttribute("aria-checked")).IsEqualTo("false");
		await Item(page, "Armour").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/bar 4/1/2/Armour=2/2");

		await page.InvokeAsync(() => Overlay(page).Escaped());
		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-card-bar button").Select(button => button.TextContent.Trim())).IsEquivalentTo(["−5", "−1", "+1", "+5"]);
		await page.FindAll(".ttop-card-bar button")[0].ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/bar 4/1/1/Stress=-5");
	}

	[Test]
	public async Task TheCardOfAPlayersOnlyTokenWaitsUntilTheyPressIt()
	{
		var page = Open(Game(Crypt with { Tokens = [Ann with { Targets = [] }, Goblin] }));
		await Assert.That(page.FindAll(".ttop-card[data-open=true]")).IsEmpty().Because("it would cover the squares they can walk to");
		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-card[data-open=true]")).HasSingleItem();
		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-card[data-open=true]")).IsEmpty();
	}

	[Test]
	public async Task ABarAndAConditionOfTheRulesAreChangedWithTheirOwnCommands()
	{
		var ruled = Goblin with
		{
			Yours = true,
			Bars = [new("Wounds", 1, 3, null, false, [1], "+wound <token>=<change>"), new("Shield", 1, 1, null, false, [1])],
			Conditions = [new("Bound", null, null, false)],
		};
		var host = Game(MirasCrypt with { Tokens = [Ann, ruled], Conditions = [new("Hexed", null, null, true, null, "+hex <address>=<state>")] });
		var page = Open(host);
		await page.Find("[data-token='2']").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-card-bar").Count).IsEqualTo(1).Because("nobody said how the shield is changed");
		await page.FindAll(".ttop-card-bar button")[1].ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+wound Goblin=+1");

		await Ask(page, "2");
		await Item(page, "Conditions").ClickAsync(new MouseEventArgs());
		await Assert.That(Item(page, "Bound").HasAttribute("disabled")).IsTrue();
		await Item(page, "Hexed").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+hex 4/1/2=1");
	}

	[Test]
	public async Task WithNothingOnOfferThereIsNoMenuForIt()
	{
		var page = Open(Game(MirasCrypt with { Bars = [], Conditions = [], Tokens = [Goblin with { Yours = true }] }));
		await Ask(page, "2");
		await Assert.That(Items(page)).IsEquivalentTo(["Picture and ring", "Hidden from players", "Remove"]);
	}

	[Test]
	public async Task SeveralTokensMoveTogetherAndTheMenuIsAboutAllOfThem()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		await page.InvokeAsync(() => Overlay(page).Boxed(-1000, -1000, 1000, 1000));
		await Assert.That(page.FindAll("[data-picked]").Count).IsEqualTo(2);
		await page.InvokeAsync(() => Overlay(page).Held("2"));
		var (x, y) = new TabletopShapes(MapSpaces.Square).Centre(2, 1);
		await page.InvokeAsync(() => Overlay(page).Dropped("2", x, y));
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/move 4/1/2,1=2,1").Because("the dragged one goes first");
		await Ask(page, "1");
		await Assert.That(page.Find(".ttop-menu-head").TextContent).IsEqualTo("2 tokens");
		await Item(page, "Remove").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/remove 4/1/2,1").Or.IsEqualTo("+tabletop/quiet/remove 4/1/1,2");
		await Assert.That(page.FindAll(".ttop-menu")).IsEmpty();
	}

	[Test]
	public async Task TheGroundOffersMoreOfWhatStandsThereToTheStorytellerAlone()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		var (x, y) = new TabletopShapes(MapSpaces.Square).Centre(3, 2);
		await Ask(page, x: x, y: y);
		await Assert.That(Items(page)).Contains("Add Goblin").And.Contains("Point here").And.Contains("Measure from here");
		await Item(page, "Add Goblin").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/add 4/1/Goblin=3,2");

		var players = Open(Game(Crypt));
		await Ask(players, x: x, y: y);
		await Assert.That(Items(players)).DoesNotContain("Add Goblin").And.Contains("Point here");
	}

	[Test]
	public async Task ADoorsMenuLocksItForTheStorytellerAlone()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		await Ask(page, door: "1,0,e");
		await Assert.That(Items(page)).IsEquivalentTo(["Open", "Locked", "Secret", "Take the door away"]);
		await Item(page, "Locked").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/1,0,e=locked");

		var players = Open(Game(Crypt));
		await Ask(players, door: "1,0,e");
		await Assert.That(Items(players)).IsEquivalentTo(["Open"]);
	}

	[Test]
	public async Task TheStorytellerSeesTheStageAsAPlayerAndChangesNothingMeanwhile()
	{
		var host = Game(MirasCrypt);
		host.Answers["GET api/tabletops/4/stages/1?as="] = Json(MirasCrypt with { Runs = false, Undo = false, Tokens = [Ann] });
		var page = Open(host);
		await page.Find(".ttop-as select").ChangeAsync(new ChangeEventArgs { Value = "#6:1" });
		await Assert.That(host.Asked[^1].Address).Contains("as=%236%3A1");
		await Assert.That(page.FindAll("[data-token]").Count).IsEqualTo(1);
		await Assert.That(page.Find(".ttop-says").TextContent).IsEqualTo("This is what Ann sees.");
		await Assert.That(page.FindAll(".ttop-tool")).IsEmpty();
		await Ask(page, "1");
		await Assert.That(page.FindAll(".ttop-menu")).IsEmpty();
		await page.Find(".ttop-as select").ChangeAsync(new ChangeEventArgs { Value = "" });
		await Assert.That(page.FindAll("[data-token]").Count).IsEqualTo(2);
	}

	[Test]
	public async Task UndoIsOfferedWhenThereIsSomethingToTakeBack()
	{
		var host = Game(MirasCrypt);
		var page = Open(host);
		await Button(page, "Undo").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/undo 4/1");
		await Assert.That(Button(Open(Game(MirasCrypt with { Undo = false })), "Undo").HasAttribute("disabled")).IsTrue();
		await Assert.That(Open(Game(Crypt)).FindAll(".ttop-tool").Select(tool => tool.TextContent.Trim())).IsEquivalentTo(["Select", "Point", "Measure"]);
	}

	[Test]
	public async Task TheMeasureToolSaysHowFarItIs()
	{
		var page = Open(Game(Crypt));
		await Button(page, "Measure").ClickAsync(new MouseEventArgs());
		var shapes = new TabletopShapes(MapSpaces.Square);
		foreach (var (x, y) in new[] { shapes.Centre(0, 0), shapes.Centre(3, 1) }) await page.InvokeAsync(() => Overlay(page).Pressed(x, y));
		await Assert.That(page.Find(".ttop-note-tag").TextContent).IsEqualTo("3 squares");
	}

	[Test]
	public async Task ATokenIsDressedWithAPictureThatIsInUseAndStandsOutOfItsRing()
	{
		var host = Game(MirasCrypt with { Tokens = [Ann with { Picture = "/ann.png" }, Goblin with { Yours = true }] });
		var page = Open(host);
		await Ask(page, "2");
		await Item(page, "Picture and ring").ClickAsync(new MouseEventArgs());
		await Assert.That(page.FindAll(".ttop-upload")).IsEmpty().Because("the reader may not add to the image library");
		await page.Find(".ttop-pictures button[title='The picture of Ann Vale']").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/set 4/1/2/picture=/ann.png");
		await page.Find(".ttop-swatches button[title=Green]").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/set 4/1/2/tone=green");

		var dressed = Open(Game(MirasCrypt with { Tokens = [Ann with { Picture = "/ann.png", Cutout = true, Scale = 130 }] }));
		await Assert.That(dressed.Find("[data-token='1'] .ttop-art--out").GetAttribute("style")).Contains("1.3");
	}

	[Test]
	public async Task WhatIsHeardIsReadAgainAndPointedAt()
	{
		var host = Game(Crypt);
		var page = Open(host);
		host.Answers["GET api/tabletops/4/stages/1"] = Json(Crypt with { Tokens = [Ann with { X = 1 }, Goblin] });
		await page.InvokeAsync(() => HearAsync("tabletop.changed", new { id = "4/1" }));
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-label")).StartsWith("Ann Vale at 1, 0");
		await page.InvokeAsync(() => HearAsync("tabletop.ping", new { id = "4/1", x = 1, y = 1, name = "Mira" }));
		await Assert.That(page.Find(".ttop-ping-name").TextContent).IsEqualTo("Mira");
	}

	[Test]
	public async Task WhatChangedBeforeAnythingCouldBeHeardIsReadOnceConnected()
	{
		var host = Game(Crypt);
		var page = Open(host);
		host.Answers["GET api/tabletops/4/stages/1"] = Json(Crypt with { Tokens = [Ann with { X = 1 }, Goblin] });
		var connected = PlayState.NotPlaying with { Connection = PlayConnection.Connected };
		await page.InvokeAsync(() => _hear!(new PlayStateChanged(1, PlayState.NotPlaying, connected)));
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-label")).StartsWith("Ann Vale at 1, 0");
	}

	[Test]
	public async Task ATabletopTheReaderGetsAPartInAppears()
	{
		var host = Game(null);
		var page = Open(host);
		await Assert.That(page.FindAll("[data-token]").Count).IsEqualTo(0);
		host.Answers["GET api/tabletops?map="] = Json(new TabletopList([new("4", "Thursday", false)], "4", false));
		host.Answers["GET api/tabletops/4"] = Json(Thursday);
		host.Answers["GET api/tabletops/4/stages/1"] = Json(Crypt);
		await page.InvokeAsync(() => HearAsync("tabletop.changed", new { id = "4/1" }));
		await Assert.That(page.FindAll("[data-token]").Count).IsEqualTo(Crypt.Tokens.Count);
	}

	/// <summary>The crypt's map in two realities, as it is drawn in one of them.</summary>
	private static MapViewState In(MapViewState state, string reality) =>
		state with { Map = state.Map with { Realities = [new("normal", "normal"), new("umbra", "The Umbra")], Reality = reality } };

	[Test]
	[Arguments("umbra", "normal", "umbra")]
	[Arguments(null, "umbra", "normal")]
	public async Task AStageInAnotherRealityIsOfferedAndNotDrawnHere(string? played, string shown, string chosen)
	{
		var host = Game(Crypt with { Reality = played });
		host.State = In(host.State, shown);
		var page = Open(host);
		await Assert.That(page.FindAll(".ttop-token")).IsEmpty();
		await Button(page, "Show the stage").ClickAsync(new MouseEventArgs());
		await Assert.That(host.Reality).IsEqualTo(chosen);

		host.State = In(host.State, chosen);
		await page.InvokeAsync(host.Tell);
		await Assert.That(page.FindAll(".ttop-token")).IsNotEmpty();
	}

	[Test]
	public async Task AStageOnAnotherLevelIsOfferedAndNotDrawnHere()
	{
		var host = Game(Crypt with { Level = 1 });
		var page = Open(host);
		await Assert.That(page.FindAll(".ttop-token")).IsEmpty();
		await Button(page, "Show the stage").ClickAsync(new MouseEventArgs());
		await Assert.That(host.Level).IsEqualTo(1);
	}

	/// <summary>Every language has every word, with the same places for what is filled in.</summary>
	[Test]
	public async Task EveryPortalLanguageHasTheTabletopsWords()
	{
		var english = TabletopWords.For(CultureInfo.InvariantCulture).EnumerateObject().ToDictionary(word => word.Name, word => word.Value.GetString()!);
		foreach (var language in new[] { "bg", "da", "de", "es", "fr", "hr", "hu", "nb", "nl", "pl", "pt-BR", "ro", "ru", "sv", "zh-Hans" })
		{
			var words = TabletopWords.For(CultureInfo.GetCultureInfo(language)).EnumerateObject().ToDictionary(word => word.Name, word => word.Value.GetString()!);
			await Assert.That(words["endTurn"]).IsNotEqualTo(english["endTurn"]).Because(language);
			await Assert.That(words.Keys.Order()).IsEquivalentTo(english.Keys.Order());
			foreach (var (name, text) in words)
				await Assert.That(Places().Matches(text).Select(place => place.Value).Order()).IsEquivalentTo(Places().Matches(english[name]).Select(place => place.Value).Order()).Because($"{language} {name}");
		}
	}

	[GeneratedRegex(@"\{\d\}")]
	private static partial Regex Places();
}
