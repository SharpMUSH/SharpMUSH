using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>
/// Game preferences lists the groups the game's packages declare, each a link to a page of its own that shows that
/// group alone. A value kept as JSON is offered as text only under advanced editing, and Play's own group shows plain
/// controls instead of its stored values.
/// </summary>
public class SettingsPreferencesTests : BunitContext
{
	/// <summary>Whether the game still has its sound pack: a test takes it away to stand for an uninstall.</summary>
	private sealed class PackShelf
	{
		public bool Installed { get; set; } = true;
	}

	private readonly PackShelf _shelf = new();

	/// <summary>Answers <c>api/preferences</c> with two groups, and <c>api/sound-packs</c> with the shelf's pack.</summary>
	private sealed class Groups(PackShelf shelf) : HttpMessageHandler
	{
		private static PreferenceResponse Switch(string key, string label) =>
			new(key, "boolean", label, string.Empty, JsonSerializer.SerializeToElement(true),
				JsonSerializer.SerializeToElement(true), false, [], null, null, null);

		private static readonly PreferenceGroupResponse[] All =
		[
			new("portal.play", "portal", "account", "Play", "How Play looks.", null,
				[Switch("echo", "Echo what I send")], null),
			new("typing.indicator", "typing", "account", "Typing indicator", "Whether others see when you type.", null,
				[Switch("share", "Show others when I am typing"), Switch("show", "See when others are typing")], null),
			new("board.reading", "board", "account", "Boards", "How boards read.", null,
				[Switch("unread_first", "Unread first"),
					new PreferenceResponse("filters", "json", "Filters", string.Empty, JsonSerializer.SerializeToElement(Array.Empty<string>()),
						JsonSerializer.SerializeToElement(Array.Empty<string>()), false, [], null, null, 4096)], null)
		];

		private static readonly SoundPacksResponse Packs = new(
		[
			new SoundPack("rain", "Rain", "rain-sounds",
				[new PackSound("thunder", "Thunder", "/api/wiki-assets/a1/thunder.ogg"), new PackSound("drip", "Drip", "/api/wiki-assets/a2/drip.mp3")])
		]);

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(request.RequestUri!.AbsolutePath switch
			{
				"/api/preferences" => Json(All),
				"/api/sound-packs" => Json(shelf.Installed ? Packs : new SoundPacksResponse([])),
				"/api/applications" => Json(Applications),
				"/http/boards/unread" => Json(new { count = 3 }),
				_ => new HttpResponseMessage(HttpStatusCode.NotFound)
			});

		/// <summary>A Boards application that keeps an unread count, and one that keeps none.</summary>
		private static readonly PortalApplication[] Applications =
		[
			new("boards", "Boards", "forum", "Page", "http/boards/schema", null, null, "Guest", "Community", [], 30,
				UnreadUrl: "http/boards/unread"),
			new("wiki-tools", "Wiki tools", null, "Page", "http/wt/schema", null, null, "Guest", "Build", [], 40)
		];

		private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK)
		{
			Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
		};
	}

	public SettingsPreferencesTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		var auth = Substitute.For<IAccountAuthState>();
		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 1, "Ann", "PLAYER", IsActing: true));
		Services.AddSingleton(auth);
		// Signed in as nobody in particular: the applications admit guests, and the counts are read for the acting character.
		AddAuthorization();
		Services.AddHttpClient("api", client => client.BaseAddress = new Uri("https://game.example/"))
			.ConfigurePrimaryHttpMessageHandler(() => new Groups(_shelf));
		Services.AddSingleton<PreferencesService>();
		Services.AddSingleton(sp => new AccountAuthService(sp.GetRequiredService<IHttpClientFactory>(),
			sp.GetRequiredService<IJSRuntime>(), NullLogger<AccountAuthService>.Instance, []));
		Services.AddSingleton<PlaySettings>();
		Services.AddSingleton<HighlightRules>();
		Services.AddSingleton<TerminalAlerts>();
		Services.AddSingleton<NotificationSounds>();
		Services.AddSingleton<ApplicationRegistryClient>();
		Services.AddSingleton<SchemaAppService>();
		Services.AddSingleton<AppUnreadCounts>();
		Services.AddSingleton<TabBadge>();
		Services.AddSingleton<SoundPackCatalog>();
		Services.AddSingleton<SoundShelf>();
		Services.AddSingleton<PlayInputShortcutStore>();
		Services.AddSingleton<ICommGroupStore, PlayCommGroupStore>();
		Services.AddSingleton<CommGroups>();
		Services.AddSingleton<ScreenReaderMode>();
		Services.AddSingleton<TerminalLog>();
		Services.AddSingleton<ICommFeed>(new TestCommFeed());
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	[Test]
	public async Task TheListLinksEachGroupToItsOwnPage_AndShowsNoSettings()
	{
		var cut = Render<SettingsPreferences>();
		cut.WaitForElement(".settings-prefs-entry");

		await Assert.That(cut.FindAll("a.settings-prefs-entry").Select(a => a.GetAttribute("href")).ToList())
			.IsEquivalentTo(["/settings/preferences/portal/play", "/settings/preferences/typing/indicator", "/settings/preferences/board/reading"]);
		await Assert.That(cut.FindAll(".settings-prefs-item")).IsEmpty();
	}

	[Test]
	public async Task AGroupsPage_ShowsThatGroupAlone_WithAWayBack()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "typing").Add(x => x.Name, "indicator"));
		cut.WaitForElement(".settings-prefs-item");

		await Assert.That(cut.FindAll(".settings-prefs-item").Select(li => li.GetAttribute("data-key")).ToList())
			.IsEquivalentTo(["share", "show"]);
		await Assert.That(cut.Find(".kit-page-title").TextContent.Trim()).IsEqualTo("Typing indicator");
		await Assert.That(cut.Find("a.settings-prefs-back").GetAttribute("href")).IsEqualTo("/settings/preferences");
		await Assert.That(cut.FindAll(".settings-prefs-entry")).IsEmpty();
	}

	[Test]
	public async Task AJsonValue_IsOfferedAsTextOnlyUnderAdvancedEditing()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "board").Add(x => x.Name, "reading"));
		cut.WaitForElement(".settings-prefs-item[data-key=filters]");

		await Assert.That(cut.FindAll(".settings-prefs-item[data-key=filters] textarea")).IsEmpty();
		await Assert.That(cut.Find(".settings-prefs-item[data-key=filters]").TextContent).Contains("PrefJsonAdvancedOnly");
		await Assert.That(cut.Find(".settings-prefs-item[data-key=filters]").TextContent).DoesNotContain("PrefDefault")
			.Because("the default is JSON too");
		await Assert.That(cut.Markup).DoesNotContain("PrefResetAll").Because("resetting the group would reset the hidden JSON too");

		await cut.Find("input[name=advanced]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

		cut.WaitForElement(".settings-prefs-item[data-key=filters] textarea");
		await Assert.That(cut.Markup).Contains("PrefResetAll");
		await Assert.That(cut.Find(".settings-prefs-item[data-key=filters]").TextContent).Contains("PrefDefault");
	}

	[Test]
	public async Task PlaysGroup_ShowsPlainControls_AndItsStoredValuesOnlyUnderAdvancedEditing()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForElement(".play-prefs");

		await Assert.That(cut.FindAll(".play-prefs-item").Select(li => li.GetAttribute("data-key")).ToList())
			.IsEquivalentTo(["echo", "hide-pages", "hide-channels", "input-examples", "story-portraits", "story-names", "story-times", "story-text-size",
				"comm-times", "comm-classic", "sounds", "sound-pages", "sound-channels", "sound-activity", "sound-quiet", "sound-volume",
				"sound-background", "badge", "badge-sources", "highlights", "shortcuts", "commgroups", "screen-reader", "keep-logs"]);
		await Assert.That(cut.Find("input[name=echo]").HasAttribute("checked")).IsFalse().Because("echo starts off");
		await Assert.That(cut.Find("input[name=sounds]").HasAttribute("checked")).IsFalse().Because("notification sounds start off");
		await Assert.That(cut.Find("input[name=sound-background]").HasAttribute("checked")).IsTrue()
			.Because("turned on, they sound only for a character out of sight");
		await Assert.That(cut.FindAll("textarea")).IsEmpty();
		await Assert.That(cut.FindAll(".settings-prefs-item")).IsEmpty();

		await cut.Find("input[name=advanced]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

		cut.WaitForElement(".settings-prefs-item[data-key=echo]");
		await Assert.That(cut.FindAll(".play-prefs")).IsEmpty();
	}

	[Test]
	public async Task TheSoundChoices_WaitForTheSoundsToBeTurnedOn()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForElement(".play-prefs-item[data-key=sound-pages]");
		var preview = () => cut.Find(".play-prefs-item[data-key=sound-pages] button.mud-icon-button");

		await Assert.That(preview().HasAttribute("disabled")).IsTrue().Because("the sounds start off");

		await cut.Find("input[name=sounds]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

		cut.WaitForState(() => !preview().HasAttribute("disabled"));
		await preview().ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		var played = JSInterop.Invocations.Where(i => i.Identifier == "SharpMUSH.Alerts.preview").ToList();
		await Assert.That(played.Count).IsEqualTo(1);
		await Assert.That(played[0].Arguments[0]).IsEqualTo("Chime").Because("a page chimes until another sound is chosen");
		await Assert.That(played[0].Arguments[1]).IsEqualTo(60);
	}

	/// <summary>The sources the card offers a switch for, by key, and whether each is on.</summary>
	private static (string Source, bool On, bool Disabled)[] Sources(IRenderedComponent<SettingsPreferences> cut)
		=> cut.FindAll("[data-key=badge-sources] [data-source]")
			.Select(li => (li.GetAttribute("data-source")!, li.QuerySelector("input")!.HasAttribute("checked"), li.QuerySelector("input")!.HasAttribute("disabled")))
			.ToArray();

	[Test]
	public async Task TheTabsUnreadMark_StartsOn_WithASwitchPerSource_AndTurningItOffClearsIt()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForElement("input[name=badge]");
		cut.WaitForState(() => cut.FindAll("[data-source='app:boards']").Count > 0);
		var badge = Services.GetRequiredService<TabBadge>();

		await Assert.That(cut.Find("input[name=badge]").HasAttribute("checked")).IsTrue().Because("the mark starts on");
		await Assert.That(Sources(cut)).IsEquivalentTo(new[]
		{
			("pages", true, false), ("channels", false, false), ("mail", true, false), ("app:boards", true, false)
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("an application that keeps no count gets no switch");

		await cut.Find("input[name=badge]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false });

		cut.WaitForState(() => !badge.Current.On);
		await Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "SharpMUSH.TabBadge.clear")).IsEqualTo(1)
			.Because("a mark already on the tab goes as soon as it is turned off");
		cut.WaitForAssertion(() => Sources(cut).All(s => s.Disabled).ShouldBeTrue());
	}

	[Test]
	public async Task ASourceSwitch_SavesThatSourceAlone()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForState(() => cut.FindAll("[data-source='app:boards']").Count > 0);
		var badge = Services.GetRequiredService<TabBadge>();

		await cut.Find("input[name='badge-source-channels']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
		cut.WaitForState(() => badge.Current.Counts(TabBadgeSources.Channels));
		await cut.Find("input[name='badge-source-app:boards']").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false });
		cut.WaitForState(() => !badge.Current.Counts(TabBadgeSources.App("boards")));

		await Assert.That(badge.Current.Sources).IsEquivalentTo(new Dictionary<string, bool> { ["channels"] = true, ["app:boards"] = false });
		await Assert.That(Sources(cut).Select(s => (s.Source, s.On)).ToArray()).IsEquivalentTo(new[]
		{
			("pages", true), ("channels", true), ("mail", true), ("app:boards", false)
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>Play's preferences with the sounds on, and the dialogs they open.</summary>
	private async Task<(IRenderedComponent<SettingsPreferences> Page, IRenderedComponent<MudDialogProvider> Dialogs)> SoundsOnAsync()
	{
		var dialogs = Render<MudDialogProvider>();
		var page = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		page.WaitForElement("input[name=sounds]");
		await page.Find("input[name=sounds]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
		page.WaitForState(() => !page.Find("button[name=sound-channels]").HasAttribute("disabled"));
		return (page, dialogs);
	}

	/// <summary>Opens the channel sound's picker, once the game's packs are read.</summary>
	private static Task OpenChannelPickerAsync(IRenderedComponent<SettingsPreferences> page, IRenderedComponent<MudDialogProvider> dialogs)
	{
		// Not awaited: the click's handler waits on the picker until it closes.
		_ = page.Find("button[name=sound-channels]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		dialogs.WaitForState(() => dialogs.FindAll(".picker-tile[data-key='rain/thunder']").Count > 0);
		return Task.CompletedTask;
	}

	private static string[] Sections(IRenderedComponent<MudDialogProvider> dialogs)
		=> dialogs.FindAll(".picker-section").Select(s => s.GetAttribute("data-section")!).ToArray();

	private static string[] Tiles(IRenderedComponent<MudDialogProvider> dialogs, string section)
		=> dialogs.FindAll($".picker-section[data-section={section}] .picker-tile").Select(t => t.GetAttribute("data-key")!).ToArray();

	[Test]
	public async Task TheSoundPicker_ShowsPlaysOwnSounds_ThenEachInstalledPacks_WithTheChosenOneMarked()
	{
		var (page, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(page, dialogs);

		await Assert.That(Sections(dialogs)).IsEquivalentTo(new[] { "builtin", "pack-rain" }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("nothing is starred or chosen yet");
		await Assert.That(Tiles(dialogs, "builtin")).IsEquivalentTo(
			new[] { "None", "Chime", "Ping", "Knock", "Bell", "Pop", "Rise", "Chirp", "Tweet", "Warble" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(Tiles(dialogs, "pack-rain")).IsEquivalentTo(new[] { "rain/thunder", "rain/drip" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(dialogs.FindAll(".picker-tile-choose[aria-current=true]").Select(b => b.ParentElement!.GetAttribute("data-key")).ToArray())
			.IsEquivalentTo(new[] { "None" }).Because("a channel line plays nothing until a sound is chosen");
		await Assert.That(dialogs.FindAll(".picker-rail-button").Count).IsEqualTo(2);
	}

	[Test]
	public async Task TheSoundPickersSearch_FindsASoundByItsNameOrItsPack()
	{
		var (page, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(page, dialogs);

		await dialogs.InvokeAsync(() => dialogs.FindComponents<MudTextField<string>>().Single(f => f.Instance.Class == "picker-search")
			.Instance.ValueChanged.InvokeAsync("bird"));
		await Assert.That(Sections(dialogs)).IsEquivalentTo(new[] { "builtin" });
		await Assert.That(Tiles(dialogs, "builtin")).IsEquivalentTo(new[] { "Chirp", "Tweet", "Warble" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);

		await dialogs.InvokeAsync(() => dialogs.FindComponents<MudTextField<string>>().Single(f => f.Instance.Class == "picker-search")
			.Instance.ValueChanged.InvokeAsync("rain"));
		await Assert.That(Tiles(dialogs, "pack-rain")).IsEquivalentTo(new[] { "rain/thunder", "rain/drip" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);

		await dialogs.InvokeAsync(() => dialogs.FindComponents<MudTextField<string>>().Single(f => f.Instance.Class == "picker-search")
			.Instance.ValueChanged.InvokeAsync("zzz"));
		await Assert.That(dialogs.Find(".picker-empty").TextContent).IsEqualTo("SoundPickerNoMatch(zzz)");
	}

	[Test]
	public async Task ATilesPlayButton_PlaysTheSound_WithoutChoosingIt()
	{
		var (page, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(page, dialogs);

		await dialogs.Find(".picker-tile[data-key='rain/thunder'] .sound-tile-play").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

		var played = JSInterop.Invocations.Where(i => i.Identifier == "SharpMUSH.Alerts.preview").ToList();
		await Assert.That(played.Select(p => p.Arguments[0]).ToArray()).IsEquivalentTo(new object?[] { "/api/wiki-assets/a1/thunder.ogg" });
		await Assert.That(dialogs.FindAll(".picker").Count).IsEqualTo(1).Because("playing a sound leaves the picker open");
		await Assert.That(Services.GetRequiredService<NotificationSounds>().Current.Channels).IsEqualTo("None");
	}

	[Test]
	public async Task ClickingATile_ChoosesItsSound_ClosesThePicker_AndListsItAsRecentlyUsed()
	{
		var (page, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(page, dialogs);

		await dialogs.Find(".picker-tile[data-key='rain/thunder'] .picker-tile-choose").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

		dialogs.WaitForState(() => dialogs.FindAll(".picker").Count == 0);
		await Assert.That(Services.GetRequiredService<NotificationSounds>().Current.Channels).IsEqualTo("rain/thunder");
		page.WaitForAssertion(() => page.Find("button[name=sound-channels]").TextContent.Contains("Thunder").ShouldBeTrue());

		await OpenChannelPickerAsync(page, dialogs);
		await Assert.That(Sections(dialogs)[0]).IsEqualTo("recent");
		await Assert.That(Tiles(dialogs, "recent")).IsEquivalentTo(new[] { "rain/thunder" });
	}

	[Test]
	public async Task ATilesStar_KeepsTheSoundInFavorites_FirstInThePicker()
	{
		var (page, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(page, dialogs);

		await dialogs.Find(".picker-section[data-section=builtin] .picker-tile[data-key=Warble] .sound-tile-star")
			.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

		dialogs.WaitForState(() => Sections(dialogs).FirstOrDefault() == "favorites");
		await Assert.That(Tiles(dialogs, "favorites")).IsEquivalentTo(new[] { "Warble" });
		await Assert.That(dialogs.Find(".picker-section[data-section=favorites] .sound-tile-star").GetAttribute("aria-pressed")).IsEqualTo("true");

		await dialogs.Find(".picker-section[data-section=favorites] .sound-tile-star").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		dialogs.WaitForState(() => !Sections(dialogs).Contains("favorites"));
	}

	[Test]
	public async Task ASoundTheGameNoLongerHas_StaysChosen_AndSaysTheUsualSoundPlays()
	{
		var (first, dialogs) = await SoundsOnAsync();
		await OpenChannelPickerAsync(first, dialogs);
		await dialogs.Find(".picker-tile[data-key='rain/thunder'] .picker-tile-choose").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		dialogs.WaitForState(() => dialogs.FindAll(".picker").Count == 0);
		await Assert.That(first.Find(".play-prefs-item[data-key=sound-channels]").TextContent).DoesNotContain("PrefPlaySoundMissingNote");

		_shelf.Installed = false;
		await Services.GetRequiredService<SoundPackCatalog>().ReloadAsync();
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForAssertion(() => cut.Find(".play-prefs-item[data-key=sound-channels]").TextContent
			.Contains("PrefPlaySoundMissingNote").ShouldBeTrue());

		var row = cut.Find(".play-prefs-item[data-key=sound-channels]").TextContent;
		await Assert.That(row).Contains("rain/thunder").Because("the note names the sound the game no longer has");
		await Assert.That(cut.Find("button[name=sound-channels]").TextContent).Contains("PrefPlaySoundMissing");
		await Assert.That(Services.GetRequiredService<NotificationSounds>().Current.Channels)
			.IsEqualTo("rain/thunder").Because("the choice is kept, so the sound comes back if the pack does");
	}

	[Test]
	public async Task AGroupThereIsNot_SaysSo()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "typing").Add(x => x.Name, "missing"));
		cut.WaitForAssertion(() => cut.Markup.Contains("PrefGroupMissing").ShouldBeTrue());

		await Assert.That(cut.FindAll(".settings-prefs-item")).IsEmpty();
	}
}

file static class AssertionShim
{
	public static void ShouldBeTrue(this bool value)
	{
		if (!value) throw new InvalidOperationException("Not yet.");
	}
}
