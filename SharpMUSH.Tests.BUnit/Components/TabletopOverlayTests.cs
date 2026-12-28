using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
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

	private static readonly TabletopView Crypt = new("4", "The Old Crypt", "#50", 0, false, "Mira", 0, null, MapSpaces.Square, "one", true,
		[Ann, Goblin], [], [new(1, 0, 1, 0, "closed", false)], [[0, 0, 2]], [], []);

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
		public int? Level { get; private set; }

		public void Tell() => Changed?.Invoke();
		public void Centre(string room) => Centring?.Invoke(room);
		public Task<MapCellsDto?> ReadCellsAsync(int level, int left, int bottom, int right, int top) => Task.FromResult<MapCellsDto?>(null);
		public Task ChooseRoomAsync(string room) => Task.CompletedTask;
		public Task ChoosePlaceAsync(MapViewPlace place) => Task.CompletedTask;
		public string? ToneToken(string? tone) => tone is null ? null : "--tone-" + tone;
		public string? IconSvg(string? icon) => null;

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

	private Host Game(TabletopView? view, bool mayCreate = false)
	{
		var play = Substitute.For<IPlaySession>();
		play.Subscribe(Arg.Any<PlaySubscription>(), Arg.Do<Func<PlayEvent, Task>>(hear => _hear = hear)).Returns(Substitute.For<IDisposable>());
		JSInterop.Mode = JSRuntimeMode.Loose;
		var host = new Host(play);
		host.Answers["GET api/tabletop?map="] = Json(new TabletopList(view is null ? [] : [new(view.Id, view.Name, view.Level, true)], mayCreate));
		if (view is null) return host;
		host.Answers[$"GET api/tabletop/{view.Id}"] = Json(view);
		host.Answers[$"POST api/tabletop/{view.Id}"] = Json(view);
		host.Answers[$"GET api/tabletop/{view.Id}/tokens/1"] = Json(AnnsChoice);
		return host;
	}

	/// <summary>The overlay, with the place beside the map where its panel goes.</summary>
	private IRenderedComponent<IComponent> Open(Host host) => Render(builder =>
	{
		builder.OpenComponent<SectionOutlet>(0);
		builder.AddAttribute(1, nameof(SectionOutlet.SectionId), host);
		builder.CloseComponent();
		builder.OpenComponent<TabletopOverlay>(2);
		builder.AddAttribute(3, nameof(TabletopOverlay.Host), host);
		builder.CloseComponent();
	});

	private static TabletopAsk Sent(Host host) =>
		JsonSerializer.Deserialize<TabletopAsk>(host.Asked.Last(asked => asked.Method == "POST").Json!, PlayPackage.ReadOptions)!;

	[Test]
	public async Task AMapWithoutATabletopShowsNothingToSomebodyWhoMayStartNone()
	{
		var page = Open(Game(null));
		await Assert.That(page.FindAll(".ttop-panel, .ttop-token")).IsEmpty();
	}

	[Test]
	public async Task ABuilderStartsATabletopOnTheLevelOnShow()
	{
		var host = Game(null, mayCreate: true);
		host.Answers["POST api/tabletop?map="] = new MapOverlayAnswer(409, "\"Nothing is painted on level 0 of that map.\"");
		var page = Open(host);
		await page.Find(".ttop-form input").ChangeAsync(new ChangeEventArgs { Value = "Ambush" });
		await page.Find(".ttop-form").SubmitAsync();
		await Assert.That(host.Asked.Last(asked => asked.Method == "POST").Address).EndsWith("&level=0");
		await Assert.That((Sent(host).Verb, Sent(host).Name)).IsEqualTo(("start", "Ambush"));
		await Assert.That(page.Find("[role=alert]").TextContent).IsEqualTo("Nothing is painted on level 0 of that map.");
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
		host.Answers["POST api/tabletop/4"] = new MapOverlayAnswer(409, "There is a wall in the way.");
		var page = Open(host);
		await page.Find("[data-token='1']").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
		await Assert.That((Sent(host).Verb, Sent(host).Token, Sent(host).X, Sent(host).Y)).IsEqualTo(("move", "1", 0, 1));
		await Assert.That(page.Find("[role=alert]").TextContent).IsEqualTo("There is a wall in the way.");
		var asked = host.Asked.Count;
		await page.Find("[data-token='2']").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
		await Assert.That(host.Asked.Count).IsEqualTo(asked).Because("the goblin isn't theirs to move");
	}

	[Test]
	public async Task ADoorIsOpenedByTheReadersTokenAndChangedWithTheDoorTool()
	{
		var host = Game(Crypt with { Runs = true, Walls = [new(0, 1, 1, 0)] });
		var page = Open(host);
		await Assert.That(page.Find(".ttop-door title").TextContent).IsEqualTo("Closed door");
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That((Sent(host).Verb, Sent(host).Token, Sent(host).Value)).IsEqualTo(("door", "1", "open"));

		await page.FindAll("button").Single(button => button.TextContent.Trim() == "Doors").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That((Sent(host).Verb, Sent(host).Value)).IsEqualTo(("set-door", "locked"));
		await page.Find(".ttop-wall").ClickAsync(new MouseEventArgs());
		await Assert.That((Sent(host).Verb, Sent(host).X, Sent(host).Y, Sent(host).Value)).IsEqualTo(("set-door", 0, 1, "closed"));
	}

	[Test]
	public async Task ASecretDoorThatWasPutThereIsTakenAwayWithTheDoorTool()
	{
		var host = Game(Crypt with { Runs = true, Doors = [Crypt.Doors[0] with { State = "secret", Map = false }] });
		var page = Open(host);
		await page.FindAll("button").Single(button => button.TextContent.Trim() == "Doors").ClickAsync(new MouseEventArgs());
		await page.Find(".ttop-door").ClickAsync(new MouseEventArgs());
		await Assert.That((Sent(host).Verb, Sent(host).Value)).IsEqualTo(("set-door", "none"));
	}

	[Test]
	public async Task WhatIsHeardIsReadAgainAndPointedAt()
	{
		var host = Game(Crypt);
		var page = Open(host);
		host.Answers["GET api/tabletop/4"] = Json(Crypt with { Tokens = [Ann with { X = 1 }, Goblin] });
		await page.InvokeAsync(() => HearAsync("tabletop.changed", new { id = "4" }));
		await Assert.That(page.Find("[data-token='1']").GetAttribute("aria-label")).StartsWith("Ann Vale at 1, 0");
		await page.InvokeAsync(() => HearAsync("tabletop.ping", new { id = "4", x = 1, y = 1, name = "Mira" }));
		await Assert.That(page.Find(".ttop-ping-name").TextContent).IsEqualTo("Mira");
	}

	[Test]
	public async Task WhatChangedBeforeAnythingCouldBeHeardIsReadOnceConnected()
	{
		var host = Game(Crypt);
		var page = Open(host);
		host.Answers["GET api/tabletop/4"] = Json(Crypt with { Tokens = [Ann with { X = 1 }, Goblin] });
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
		host.Answers["GET api/tabletop?map="] = Json(new TabletopList([new("4", Crypt.Name, Crypt.Level, true)], false));
		host.Answers["GET api/tabletop/4"] = Json(Crypt);
		await page.InvokeAsync(() => HearAsync("tabletop.changed", new { id = "4" }));
		await Assert.That(page.FindAll("[data-token]").Count).IsEqualTo(Crypt.Tokens.Count);
	}

	[Test]
	public async Task ATabletopOnAnotherLevelIsOfferedAndNotDrawnHere()
	{
		var host = Game(Crypt with { Level = 1 });
		var page = Open(host);
		await Assert.That(page.FindAll(".ttop-token")).IsEmpty();
		await page.FindAll("button").Single(button => button.TextContent.Trim() == "Show that level").ClickAsync(new MouseEventArgs());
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
