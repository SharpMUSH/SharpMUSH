using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Widgets;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Models.Widgets;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Widgets;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Library.Models.Portal.Widgets;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// README §7.4 / board 13: Play is a layout scope (zone RightSidebar) whose default aside is the Here and
/// Exits widgets. The widgets read the play connection's room and act through the page's context.
/// </summary>
public class PlayScopeTests : TrackingBunitContext
{
	private readonly OobChannelStore _store = new();
	private readonly IPlayTerminalService _play = Substitute.For<IPlayTerminalService>();

	public PlayScopeTests()
	{
		Services.AddLocalization();
		Services.AddMudServices();
		JSInterop.Mode = JSRuntimeMode.Loose;
		_play.OobChannels.Returns(_store);
		Services.AddSingleton(_play);
	}

	[Test]
	public async Task Play_IsAScope_WithOnlyTheRightSidebar()
	{
		var scope = LayoutScopes.Find("play");
		await Assert.That(scope).IsNotNull();
		await Assert.That(scope!.Zones).IsEquivalentTo(new[] { WidgetZone.RightSidebar });
	}

	[Test]
	public async Task TheDefaultAside_IsHereThenExitsThenTheMap()
	{
		var layout = new LayoutService(Substitute.For<IHttpClientFactory>(), NullLogger<LayoutService>.Instance).GetDefaultLayout(LayoutScopes.Play);
		await Assert.That(layout.Zones[WidgetZone.RightSidebar].OrderBy(p => p.Order).Select(p => p.WidgetName).ToList())
			.IsEquivalentTo(new[] { "Here", "Exits", "Map" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task TheAsidesWidgets_AreRegistered_ForTheRightSidebarOnly()
	{
		await Assert.That(BuiltInWidgets.Named("Here").AllowedZones).IsEquivalentTo(new[] { WidgetZone.RightSidebar });
		await Assert.That(BuiltInWidgets.Named("Exits").AllowedZones).IsEquivalentTo(new[] { WidgetZone.RightSidebar });
		await Assert.That(BuiltInWidgets.Named("Map").AllowedZones).IsEquivalentTo(new[] { WidgetZone.RightSidebar });
		await Assert.That(BuiltInWidgets.Named("Map").Feature).IsEqualTo(GameFeatures.WorldMap);
	}

	private void PushRoom()
	{
		_store.Set(OobEntryParser.RoomContentsPackage,
			"""{"v":2,"who":[{"dbref":"#312","type":"player","name":"Tomas Reyes","cmd":"look #312","profile":true}]}""");
		_store.Set(OobEntryParser.RoomExitsPackage, """{"v":2,"exits":[{"dbref":"#1210","name":"Harbour Row","aliases":["n"],"cmd":"goto #1210"}]}""");
	}

	/// <summary>Renders <typeparamref name="T"/> on a Play page, as Play's aside does: in front unless told otherwise.</summary>
	private IRenderedComponent<CascadingValue<PlayPageContext>> InPlay<T>(PlayPageContext context, bool inFront = true) where T : IComponent =>
		Render<CascadingValue<PlayPageContext>>(p => p.Add(x => x.Value, context).AddChildContent<CascadingValue<bool>>(front => front
			.Add(x => x.Name, "PlayInFront").Add(x => x.Value, inFront).AddChildContent<T>()));

	/// <summary>
	/// On /client a switch connects the next character before its page replaces this one: a widget on the page reads
	/// the page's session, not the one the tab moves to.
	/// </summary>
	[Test]
	public async Task OnAPlayPage_TheHereWidget_ReadsThePagesSession_NotTheFocusedOne()
	{
		var pageStore = new OobChannelStore();
		pageStore.Set(OobEntryParser.RoomContentsPackage,
			"""{"v":2,"who":[{"dbref":"#401","type":"player","name":"Page Session","cmd":"look #401","profile":true}]}""");
		var pageTerminal = Substitute.For<IPlayTerminalService>();
		pageTerminal.OobChannels.Returns(pageStore);
		var session = new CharacterSession(new PlayTerminalServiceHost(() => pageTerminal), Substitute.For<ICommFeed>(), Substitute.For<IChannelWho>());
		PushRoom();

		var cut = Render<CascadingValue<CharacterSession>>(p => p
			.Add(x => x.Value, session)
			.Add(x => x.IsFixed, true)
			.AddChildContent<HereWidget>());

		await Assert.That(cut.Markup).Contains("Page Session");
		await Assert.That(cut.Markup).DoesNotContain("Tomas Reyes");
	}

	[Test]
	public async Task TheHereWidget_ShowsTheRoom_AndOpensTheSheetThroughThePage()
	{
		RoomOccupant? opened = null;
		PushRoom();
		var cut = InPlay<HereWidget>(new PlayPageContext(o => { opened = o; return Task.CompletedTask; }, _ => Task.CompletedTask));
		await cut.Find(".kit-portrait").ClickAsync();
		await Assert.That(opened?.Name).IsEqualTo("Tomas Reyes");
	}

	[Test]
	public async Task TheExitsWidget_GoesThroughThePage_AndFollowsNewRooms()
	{
		string? sent = null;
		var cut = InPlay<ExitsWidget>(new PlayPageContext(_ => Task.CompletedTask, c => { sent = c; return Task.CompletedTask; }));
		await Assert.That(cut.FindAll(".exit").Count).IsEqualTo(0);
		PushRoom();
		cut.WaitForAssertion(() => cut.Find(".exit"), TimeSpan.FromSeconds(5));
		await cut.Find(".exit button.exit-go").ClickAsync();
		await Assert.That(sent).IsEqualTo("goto #1210");
	}

	[Test]
	public async Task OutsidePlay_TheExitsWidget_TakesNoKeys()
	{
		// Placed on Home or a profile, single-letter exit shortcuts would fire on a page that is not Play.
		PushRoom();
		Render<ExitsWidget>();
		await Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "sharpmushLayout.registerExitKeys")).IsFalse();
		InPlay<ExitsWidget>(new PlayPageContext(_ => Task.CompletedTask, _ => Task.CompletedTask));
		JSInterop.VerifyInvoke("sharpmushLayout.registerExitKeys");
	}

	[Test]
	public async Task OnAPlayPageBehindAnother_TheExitsWidget_TakesNoKeys()
	{
		// In /client a letter must move the character in front, not one whose page is hidden.
		PushRoom();
		InPlay<ExitsWidget>(new PlayPageContext(_ => Task.CompletedTask, _ => Task.CompletedTask), inFront: false);
		await Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "sharpmushLayout.registerExitKeys")).IsFalse();
	}

	[Test]
	public async Task OutsidePlay_AnExitStillGoes_ThroughThePlayConnection()
	{
		PushRoom();
		var cut = Render<ExitsWidget>();
		await cut.Find(".exit button.exit-go").ClickAsync();
		await _play.Received(1).SendAsync("goto #1210");
	}
}
