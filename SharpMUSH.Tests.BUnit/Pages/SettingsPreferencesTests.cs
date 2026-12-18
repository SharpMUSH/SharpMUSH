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
				_ => new HttpResponseMessage(HttpStatusCode.NotFound)
			});

		private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK)
		{
			Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
		};
	}

	public SettingsPreferencesTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		Services.AddSingleton(Substitute.For<IAccountAuthState>());
		Services.AddHttpClient("api", client => client.BaseAddress = new Uri("https://game.example/"))
			.ConfigurePrimaryHttpMessageHandler(() => new Groups(_shelf));
		Services.AddSingleton<PreferencesService>();
		Services.AddSingleton(sp => new AccountAuthService(sp.GetRequiredService<IHttpClientFactory>(),
			sp.GetRequiredService<IJSRuntime>(), NullLogger<AccountAuthService>.Instance, []));
		Services.AddSingleton<PlaySettings>();
		Services.AddSingleton<HighlightRules>();
		Services.AddSingleton<TerminalAlerts>();
		Services.AddSingleton<NotificationSounds>();
		Services.AddSingleton<SoundPackCatalog>();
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
			.IsEquivalentTo(["echo", "hide-pages", "hide-channels", "input-examples", "story-portraits", "story-names", "story-times",
				"comm-times", "comm-classic", "sounds", "sound-pages", "sound-channels", "sound-activity", "sound-quiet", "sound-volume",
				"sound-background", "highlights", "shortcuts", "commgroups", "screen-reader", "keep-logs"]);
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

	[Test]
	public async Task EachSoundChoice_ListsTheInstalledPacksSoundsAfterPlaysOwn()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForElement(".play-prefs-item[data-key=sound-channels]");
		var choices = () => cut.FindComponents<MudSelect<string>>()
			.Single(s => s.Instance.UserAttributes.TryGetValue("name", out var name) && (string?)name == "sound-channels")
			.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value).ToArray();

		cut.WaitForState(() => choices().Contains("rain/thunder"));

		await Assert.That(choices()).IsEquivalentTo(
			new[] { "None", "Chime", "Ping", "Knock", "Bell", "Pop", "Rise", "Chirp", "Tweet", "Warble", "rain/thunder", "rain/drip" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ASoundTheGameNoLongerHas_StaysChosen_AndSaysTheUsualSoundPlays()
	{
		var first = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		var channels = () => first.FindComponents<MudSelect<string>>()
			.Single(s => s.Instance.UserAttributes.TryGetValue("name", out var name) && (string?)name == "sound-channels");
		first.WaitForState(() => channels().FindComponents<MudSelectItem<string>>().Any(i => i.Instance.Value == "rain/thunder"));
		await first.InvokeAsync(() => channels().Instance.ValueChanged.InvokeAsync("rain/thunder"));
		await Assert.That(first.Find(".play-prefs-item[data-key=sound-channels]").TextContent).DoesNotContain("PrefPlaySoundMissingNote");

		_shelf.Installed = false;
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "portal").Add(x => x.Name, "play"));
		cut.WaitForAssertion(() => cut.Find(".play-prefs-item[data-key=sound-channels]").TextContent
			.Contains("PrefPlaySoundMissingNote").ShouldBeTrue());

		var row = cut.Find(".play-prefs-item[data-key=sound-channels]").TextContent;
		await Assert.That(row).Contains("rain/thunder").Because("the note names the sound the game no longer has");
		await Assert.That(cut.FindComponents<MudSelect<string>>()
				.Single(s => s.Instance.UserAttributes.TryGetValue("name", out var name) && (string?)name == "sound-channels")
				.Instance.Value)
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
