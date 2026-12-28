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
	private static readonly TokenView Ann = new("1", "Ann Vale", 0, 0, 1, true, false, null, "blue", 6, [new("HP", 7, 10, null)], [new("Prone", null, null)], ["2"]);
	private static readonly TokenView Goblin = new("2", "Goblin", 2, 0, 1, false, false, null, null, null, [], [], []);

	private static readonly StageView Crypt = new("4/1", "The Old Crypt", "#50", 0, null, false, "Mira", ["Ann"], 0, null, MapSpaces.Square, "one", true, false,
		[Ann, Goblin], [], [new(1, 0, 1, 0, "e", "closed", false)], [[0, 0, 2]], [], []);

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
	private sealed class Host(IPlaySession play) : IMapOverlayHost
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
		await page.InvokeAsync(() => HearAsync("tabletop.called", new { id = "4/2" }));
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
		await page.InvokeAsync(() => HearAsync("tabletop.called", new { id = "4/1" }));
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
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-label")).IsEqualTo("Ann Vale at 0, 0, HP 7/10, Prone");
		await Assert.That(page.Find("[data-token='1'] .ttop-face").TextContent.Trim()).IsEqualTo("AV");
		await Assert.That(page.FindAll(".ttop-dark").Count).IsEqualTo(1).Because("what her token doesn't see is dark");
		await Assert.That(page.FindAll("button").Select(button => button.TextContent.Trim())).DoesNotContain("Start turns").And.DoesNotContain("Doors")
			.Because("those are the storyteller's");
	}

	[Test]
	public async Task AChosenTokenShowsItsTargetsAndButtons()
	{
		var host = Game(Crypt);
		host.Answers["POST api/commands"] = Json(new PortalCommandResponse(["Ann hits for 4."], null, false));
		var page = Open(host);
		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-pressed")).IsEqualTo("true");
		await Assert.That(page.FindAll(".ttop-reach").Count).IsEqualTo(1);
		await Assert.That(page.FindAll(".ttop-aim").Count).IsEqualTo(1);
		await page.Find(".ttop-action").ClickAsync(new MouseEventArgs());
		await Assert.That(host.Asked.Single(asked => asked.Address == "api/commands").Json).Contains("attack Goblin");
		await Assert.That(page.Find(".ttop-said").TextContent).IsEqualTo("Ann hits for 4.");
	}

	[Test]
	public async Task AnActionThatNeedsATargetWaitsForOne()
	{
		var page = Open(Game(Crypt with { Tokens = [Ann with { Targets = [] }, Goblin] }));
		await page.Find("[data-token='1']").ClickAsync(new MouseEventArgs());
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
		await Assert.That(page.Find(".ttop-said").TextContent).IsEqualTo("There is a wall in the way.");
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
	public async Task ASecretDoorThatWasPutThereIsTakenAwayWithTheDoorTool()
	{
		var host = Game(Crypt with { Runs = true, Doors = [Crypt.Doors[0] with { State = "secret", Map = false }] });
		var page = Open(host);
		await Button(page, "Doors").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That(Ran(host)).IsEqualTo("+tabletop/quiet/door 4/1/1,0,e=none");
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
