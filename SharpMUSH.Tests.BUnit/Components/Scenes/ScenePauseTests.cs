using System.Globalization;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Tests.BUnit.Components.Characters;
using AccountCharacter = SharpMUSH.Client.Services.AccountAuthService.CharacterSummary;

namespace SharpMUSH.Tests.BUnit.Components.Scenes;

/// <summary>
/// Pausing a scene from its page. The owner, acting as its owner, pauses a running scene (with a new time
/// or without) and resumes a paused one, through the same +scene verbs a player types; anyone else sees
/// neither control. A paused scene carries a PAUSED tag on its page and its card.
/// </summary>
public class ScenePauseTests : TrackingBunitContext
{
	private readonly CharactersApiFake _api;
	private readonly List<PortalCommandRequest> _commands = [];

	public ScenePauseTests()
	{
		(_api, _, _) = CharactersApiFake.Install(this);
		_api.OnRequest = async request =>
		{
			if (request.Method != HttpMethod.Post || request.RequestUri!.AbsolutePath != "/api/commands") return;
			var command = (await request.Content!.ReadFromJsonAsync<PortalCommandRequest>())!;
			lock (_commands) _commands.Add(command);
		};
		Services.AddSingleton(Substitute.For<ITerminalService>());
		Services.AddSingleton(sp => new GameCommandService(sp.GetRequiredService<IHttpClientFactory>()));
		_api.Extra["/api/scenes/S1/poses"] = "[]";
	}

	private BunitNavigationManager Nav => Services.GetRequiredService<BunitNavigationManager>();

	/// <summary>What the engine answers: the verb's output and the scene's status after it ran.</summary>
	private void Answer(string status, params string[] output) =>
		_api.Extra["POST /api/commands"] = JsonSerializer.Serialize(
			new PortalCommandResponse(output, status, Truncated: false), JsonSerializerOptions.Web);

	private List<PortalCommandRequest> Commands()
	{
		lock (_commands) return [.. _commands];
	}

	/// <summary>Renders S1's page acting as <paramref name="dbref"/>; SceneJson scenes are owned by #313.</summary>
	private async Task<IRenderedComponent<SceneDetail>> RenderAsActingAsync(int dbref, string status, long? scheduledFor = null)
	{
		_api.Extra["/api/scenes/S1"] = SceneJson.Scene("S1", "Salt Market at Dusk", status: status, scheduledFor: scheduledFor);
		Services.AddSingleton(await CharactersApiFake.SignedInAsync(this, new AccountCharacter(dbref, 1, "Someone", "PLAYER", IsActing: true)));
		Nav.NavigateTo("/scenes/S1");
		var cut = Render<SceneDetail>(p => p.Add(c => c.Id, "S1"));
		cut.WaitForAssertion(() => cut.Find(".kit-page-head h1"), TimeSpan.FromSeconds(5));
		return cut;
	}

	[Test]
	public async Task TheOwner_PausesARunningScene_WithTheVerbAPlayerTypes()
	{
		var cut = await RenderAsActingAsync(313, "active");

		await cut.Find(".scene-detail-pause").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-pause-submit"), TimeSpan.FromSeconds(5));

		Answer("paused");
		_api.Extra["/api/scenes/S1"] = SceneJson.Scene("S1", "Salt Market at Dusk", status: "paused");
		await cut.Find(".scene-pause-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-detail-paused"), TimeSpan.FromSeconds(5));
		var sent = Commands().Single();
		await Assert.That(sent.Command).IsEqualTo("+scene/pause S1").Because("no new time was chosen");
		await Assert.That(sent.Result).IsEqualTo("scene(S1,status)");
		await Assert.That(sent.Character).IsEqualTo("#313:1");
		await Assert.That(cut.FindAll(".scene-pause").Count).IsEqualTo(0).Because("the form closes once the scene is paused");
		await Assert.That(cut.FindAll(".scene-detail-resume").Count).IsEqualTo(1).Because("a paused scene is resumed from the same place");
	}

	[Test]
	public async Task TheOwner_ResumesAPausedScene()
	{
		var due = DateTimeOffset.UtcNow.AddDays(2);
		var cut = await RenderAsActingAsync(313, "paused", due.ToUnixTimeMilliseconds());

		await Assert.That(cut.Find(".scene-detail-paused").TextContent.Trim()).IsEqualTo("PAUSED");
		await Assert.That(cut.Find(".scene-detail-scheduled").TextContent).IsEqualTo(SharpMUSH.Client.Components.Kit.DateDisplay.DateTime(due));

		Answer("active");
		_api.Extra["/api/scenes/S1"] = SceneJson.Scene("S1", "Salt Market at Dusk", status: "active");
		await cut.Find(".scene-detail-resume").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-detail-live"), TimeSpan.FromSeconds(5));
		await Assert.That(Commands().Single().Command).IsEqualTo("+scene/start S1");
	}

	[Test]
	public async Task ARefusal_IsShown_AndTheSceneStaysAsItWas()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-pause").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-pause-submit"), TimeSpan.FromSeconds(5));

		Answer("active", "You do not own that scene.");
		await cut.Find(".scene-pause-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-action-error"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-action-error").TextContent).Contains("You do not own that scene.");
		await Assert.That(cut.FindAll(".scene-detail-live").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".scene-pause").Count).IsEqualTo(1).Because("the form stays open to try again");
	}

	[Test]
	[Arguments("active")]
	[Arguments("paused")]
	public async Task SomeoneElse_SeesNeitherControl(string status)
	{
		var cut = await RenderAsActingAsync(314, status);

		await Assert.That(cut.FindAll(".scene-detail-pause").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll(".scene-detail-resume").Count).IsEqualTo(0);
	}

	[Test]
	public async Task AFinishedScene_HasNoControls()
	{
		var cut = await RenderAsActingAsync(313, "finished");

		await Assert.That(cut.FindAll(".scene-detail-pause").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll(".scene-detail-resume").Count).IsEqualTo(0);
	}

	[Test]
	public async Task TheOwner_EditsThePitch_AndThePageShowsIt()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await Assert.That(cut.FindAll(".scene-detail-pitch").Count).IsEqualTo(0);

		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-edit-title input").GetAttribute("value")).IsEqualTo("Salt Market at Dusk")
			.Because("the form opens on the scene as it is");
		await cut.Find(".scene-edit-pitch textarea").ChangeAsync("Masks and music; a feud.");

		Answer("Masks and music; a feud.", "Pitch set for scene S1.");
		_api.Extra["/api/scenes/S1"] = SceneJson.Scene("S1", "Salt Market at Dusk", summary: "Masks and music; a feud.");
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-detail-pitch"), TimeSpan.FromSeconds(5));
		var sent = Commands().Single();
		await Assert.That(sent.Command).IsEqualTo("+scene/pitch S1=Masks and music%; a feud.")
			.Because("only what changed is sent, naming the scene, with the semicolon kept from ending the command");
		await Assert.That(sent.Result).IsEqualTo("scene(S1,summary)");
		await Assert.That(sent.Character).IsEqualTo("#313:1");
		await Assert.That(cut.Find(".scene-detail-pitch").TextContent).IsEqualTo("Masks and music; a feud.");
		await Assert.That(cut.FindAll(".scene-edit").Count).IsEqualTo(0).Because("the form closes once it is saved");
	}

	[Test]
	public async Task TheOwner_MakesTheScenePrivate()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await cut.Find(".scene-edit-public input").ChangeAsync(false);

		Answer("0", "Scene S1 is now private.");
		_api.Extra["/api/scenes/S1"] = SceneJson.Scene("S1", "Salt Market at Dusk", isPublic: false);
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForState(() => cut.FindAll(".scene-edit").Count == 0, TimeSpan.FromSeconds(5));
		await Assert.That(Commands().Single().Command).IsEqualTo("+scene/private S1");
	}

	[Test]
	public async Task AnEditTheGameRefuses_IsShown_AndTheFormStaysOpen()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await cut.Find(".scene-edit-title input").ChangeAsync("Ash and Salt");

		Answer("Salt Market at Dusk", "That scene is not yours to change. Its owner or a wizard can do it.");
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-action-error"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-action-error").TextContent).Contains("not yours to change");
		await Assert.That(Commands().Single().Command).IsEqualTo("+scene/title S1=Ash and Salt");
		await Assert.That(cut.FindAll(".scene-edit").Count).IsEqualTo(1);
	}

	[Test]
	public async Task AGameWithoutPrivateScenes_HasNoSwitchForThem()
	{
		_api.Extra["/api/scenes/details"] = """{"details":[],"problems":[],"privateScenes":false}""";
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-invite-only"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".scene-edit-public").Count).IsEqualTo(0);
	}

	[Test]
	public async Task TheOwner_SetsADetail_FromTheEditForm_WithPlusSceneSet()
	{
		_api.Extra["/api/scenes/details"] = """
			{"details":[{"key":"verse","label":"Verse","hint":"The setting or universe.","choices":[],"many":false,"listed":true,"order":10}],
			 "problems":[]}
			""";
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-detail input"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-edit-form").TextContent).Contains("The setting or universe.").Because("the hint helps the owner fill it in");
		await cut.Find(".scene-edit-detail input").ChangeAsync("Marvel");

		Answer("Marvel");
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForState(() => cut.FindAll(".scene-edit").Count == 0, TimeSpan.FromSeconds(5));
		var sent = Commands().Single();
		await Assert.That(sent.Command).IsEqualTo("+scene/set S1/verse=Marvel");
		await Assert.That(sent.Result).IsEqualTo("scene(S1,verse)");
	}

	[Test]
	public async Task GoingToAnotherScene_ClosesTheForm()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));

		_api.Extra["/api/scenes/S2"] = SceneJson.Scene("S2", "Ash and Salt");
		_api.Extra["/api/scenes/S2/poses"] = "[]";
		cut.Render(p => p.Add(c => c.Id, "S2"));

		cut.WaitForState(() => cut.Find(".kit-page-head h1").TextContent.Contains("Ash and Salt"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".scene-edit").Count).IsEqualTo(0)
			.Because("the form held the other scene's values, and saving them would write them onto this one");
	}

	[Test]
	public async Task SomeoneElse_CannotEdit()
	{
		var cut = await RenderAsActingAsync(314, "active");
		await Assert.That(cut.FindAll(".scene-detail-edit").Count).IsEqualTo(0);
	}

	[Test]
	public async Task AScheduledScene_CanBeAddedToACalendar()
	{
		var start = new DateTimeOffset(2030, 3, 4, 18, 30, 0, TimeSpan.Zero);
		var cut = await RenderAsActingAsync(314, "scheduled", start.ToUnixTimeMilliseconds());

		var google = cut.Find(".scene-calendar-google").GetAttribute("href")!;
		await Assert.That(google).StartsWith("https://calendar.google.com/calendar/render?action=TEMPLATE");
		await Assert.That(google).Contains("&text=Salt%20Market%20at%20Dusk");
		await Assert.That(google).Contains("&dates=20300304T183000Z/20300304T203000Z");
		await Assert.That(google).Contains("&location=The%20Salt%20Market");

		var ics = cut.Find(".scene-calendar-ics");
		await Assert.That(ics.GetAttribute("download")).IsEqualTo("scene-S1.ics");
		var href = ics.GetAttribute("href")!;
		await Assert.That(href).StartsWith("data:text/calendar;charset=utf-8,");
		var file = Uri.UnescapeDataString(href["data:text/calendar;charset=utf-8,".Length..]);
		await Assert.That(file).Contains("DTSTART:20300304T183000Z\r\n");
		await Assert.That(file).Contains("SUMMARY:Salt Market at Dusk\r\n");
		await Assert.That(file).Contains("URL:http://localhost/scenes/S1\r\n");
	}

	[Test]
	[Arguments("active")]
	[Arguments("finished")]
	public async Task ASceneThatIsNotWaiting_HasNoCalendarLinks(string status)
	{
		var cut = await RenderAsActingAsync(314, status, new DateTimeOffset(2030, 3, 4, 18, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
		await Assert.That(cut.FindAll(".scene-calendar").Count).IsEqualTo(0);
	}

	[Test]
	public async Task TheSchedule_IsAnAgendaByDayAndTime_WithPausedScenesLast()
	{
		var first = new DateTimeOffset(2030, 3, 4, 18, 30, 0, TimeSpan.Zero);
		var second = first.AddDays(1);
		_api.Extra[SceneJson.Scheduled] = SceneJson.List(
			SceneJson.Scene("S4", "Night of Lamps", status: "scheduled", room: "", scheduledFor: first.ToUnixTimeMilliseconds(),
				summary: "Every lamp on the quay is lit at once."),
			SceneJson.Scene("S5", "The Harbour Ball", status: "paused", scheduledFor: second.ToUnixTimeMilliseconds()),
			SceneJson.Scene("S1", "Salt Market at Dusk", status: "paused"));
		Services.AddSingleton(CharactersApiFake.Anonymous(this));
		Nav.NavigateTo("/scenes?scheduled=1");
		var cut = Render<SharpMUSH.Client.Pages.Scenes>();

		cut.WaitForAssertion(() => cut.Find(".schedule-row"), TimeSpan.FromSeconds(5));
		var days = cut.FindAll(".schedule-day-head").Select(h => h.TextContent.Trim()).ToList();
		await Assert.That(string.Join(" | ", days)).IsEqualTo(string.Join(" | ",
			first.ToLocalTime().ToString("D", CultureInfo.CurrentCulture),
			second.ToLocalTime().ToString("D", CultureInfo.CurrentCulture),
			"Paused, no time set")).Because("each day is a heading, and the scenes with no time close the agenda");

		var rows = cut.FindAll(".schedule-row");
		await Assert.That(rows[0].QuerySelector(".schedule-time")!.TextContent).IsEqualTo(first.ToLocalTime().ToString("t", CultureInfo.CurrentCulture));
		await Assert.That(rows[0].QuerySelector(".schedule-title")!.GetAttribute("href")).IsEqualTo("/scenes/S4");
		await Assert.That(rows[0].QuerySelector(".schedule-pitch")!.TextContent).IsEqualTo("Every lamp on the quay is lit at once.");
		await Assert.That(rows[0].TextContent).DoesNotContain("No room yet").Because("a scheduled scene has no room until it starts");
		await Assert.That(rows[1].QuerySelector(".schedule-pitch")).IsNull().Because("a scene with no pitch shows none");
		await Assert.That(rows[0].QuerySelector(".schedule-meta")!.TextContent).Contains("Hosted by Ilsa Varn");
		await Assert.That(rows[1].QuerySelector(".schedule-paused")!.TextContent.Trim()).IsEqualTo("PAUSED");
		await Assert.That(rows[2].QuerySelector(".schedule-title")!.TextContent).IsEqualTo("Salt Market at Dusk");
		await Assert.That(cut.FindAll(".scene-card").Count).IsEqualTo(0).Because("the schedule has cards of its own, by day, not the archive's");
	}

	/// <summary>
	/// Today and tomorrow are named as such; a scene whose time came without it starting is marked late; and
	/// a full page of scenes says the list stops there.
	/// </summary>
	[Test]
	public async Task TheSchedule_NamesTodayAndTomorrow_MarksALateScene_AndSaysWhenItIsFull()
	{
		var now = DateTimeOffset.Now;
		var endOfToday = new DateTimeOffset(now.Date.AddDays(1).AddSeconds(-1), now.Offset);
		var tomorrowNoon = new DateTimeOffset(now.Date.AddDays(1).AddHours(12), now.Offset);
		var later = Enumerable.Range(0, 47).Select(i => SceneJson.Scene($"L{i}", $"Later {i}", status: "scheduled", room: "",
			scheduledFor: now.AddDays(3 + i).ToUnixTimeMilliseconds()));
		_api.Extra[SceneJson.Scheduled] = SceneJson.List([
			SceneJson.Scene("S7", "Running Behind", status: "scheduled", room: "", scheduledFor: now.AddMinutes(-5).ToUnixTimeMilliseconds()),
			SceneJson.Scene("S8", "Last Bell", status: "scheduled", room: "", scheduledFor: endOfToday.ToUnixTimeMilliseconds()),
			SceneJson.Scene("S9", "Morning Market", status: "scheduled", room: "", scheduledFor: tomorrowNoon.ToUnixTimeMilliseconds()),
			.. later]);
		Services.AddSingleton(CharactersApiFake.Anonymous(this));
		Nav.NavigateTo("/scenes?scheduled=1");
		var cut = Render<SharpMUSH.Client.Pages.Scenes>();

		cut.WaitForAssertion(() => cut.Find(".schedule-row"), TimeSpan.FromSeconds(5));
		var days = cut.FindAll(".schedule-day-head").Select(h => h.TextContent.Trim()).ToList();
		await Assert.That(days).Contains($"Today · {endOfToday.ToString("D", CultureInfo.CurrentCulture)}");
		await Assert.That(days).Contains($"Tomorrow · {tomorrowNoon.ToString("D", CultureInfo.CurrentCulture)}");

		var rows = cut.FindAll(".schedule-row");
		await Assert.That(rows[0].QuerySelector(".schedule-late")).IsNotNull().Because("its time came and it has not started");
		await Assert.That(rows[2].QuerySelector(".schedule-late")).IsNull();
		await Assert.That(cut.Find(".scenes-list-capped").TextContent).Contains("50");
	}

	/// <summary>
	/// The edit form shows the scene's invitations as chips: closing one withdraws it, names typed are invited, and
	/// the invite-only switch sets the joining policy. Each goes out as the verb a player types, read back from the
	/// scene, and the page lists who is invited.
	/// </summary>
	[Test]
	public async Task TheOwner_ManagesInvitations_FromTheEditForm()
	{
		_api.Extra["/api/scenes/S1/invitations"] = """[{"playerDbref":"#320","playerName":"Odo"},{"playerDbref":"#321","playerName":"Kira"}]""";
		_api.OnRequest = async request =>
		{
			if (request.Method != HttpMethod.Post || request.RequestUri!.AbsolutePath != "/api/commands") return;
			var command = (await request.Content!.ReadFromJsonAsync<PortalCommandRequest>())!;
			lock (_commands) _commands.Add(command);
			var result = command.Command switch
			{
				"+scene/policy S1=invite-only" => "invite-only",
				"+scene/uninvite S1=#320" => "0",
				"+scene/invite S1=Quark" or "+scene/invite S1=Rom" => "1",
				_ => "?"
			};
			Answer(result);
		};
		var cut = await RenderAsActingAsync(313, "active");
		cut.WaitForAssertion(() => cut.Find(".scene-detail-invited"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-detail-invited").TextContent).Contains("Odo").And.Contains("Kira");

		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".scene-edit-invited-chip").Count).IsEqualTo(2);
		await cut.Find(".scene-edit-invite-only input").ChangeAsync(true);
		var odo = cut.FindComponents<MudBlazor.MudChip<string>>().Single(c => c.Markup.Contains("Odo"));
		await cut.InvokeAsync(() => odo.Instance.OnClose.InvokeAsync(odo.Instance));
		await Assert.That(cut.FindAll(".scene-edit-invited-chip").Count).IsEqualTo(1).Because("a closed chip is withdrawn on save");
		await cut.Find(".scene-edit-invite input").InputAsync("Quark, Rom, kira");

		_api.Extra["/api/scenes/S1/invitations"] = """[{"playerDbref":"#321","playerName":"Kira"},{"playerDbref":"#322","playerName":"Quark"},{"playerDbref":"#323","playerName":"Rom"}]""";
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForState(() => cut.FindAll(".scene-edit").Count == 0, TimeSpan.FromSeconds(5));
		var sent = Commands();
		await Assert.That(string.Join(" | ", sent.Select(c => c.Command)))
			.IsEqualTo("+scene/policy S1=invite-only | +scene/uninvite S1=#320 | +scene/invite S1=Quark | +scene/invite S1=Rom")
			.Because("Kira already holds an invitation, so she is not invited again");
		await Assert.That(string.Join(" | ", sent.Select(c => c.Result).Skip(1)))
			.IsEqualTo("member(scene(S1,invited),#320) | t(member(scene(S1,invited),num(*Quark))) | t(member(scene(S1,invited),num(*Rom)))");
		await Assert.That(cut.Find(".scene-detail-invited").TextContent).Contains("Quark").And.DoesNotContain("Odo");
	}

	/// <summary>A player the game would not invite is named, and the form stays open with that name alone.</summary>
	[Test]
	public async Task AnInvitationTheGameRefuses_IsShown()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await cut.Find(".scene-edit-invite input").InputAsync("Nobody, Quark");

		_api.OnRequest = async request =>
		{
			if (request.Method != HttpMethod.Post || request.RequestUri!.AbsolutePath != "/api/commands") return;
			var command = (await request.Content!.ReadFromJsonAsync<PortalCommandRequest>())!;
			lock (_commands) _commands.Add(command);
			if (command.Command == "+scene/invite S1=Nobody") Answer("0", "No such player: Nobody");
			else Answer("1", "Invited Quark to scene S1.");
		};
		_api.Extra["/api/scenes/S1/invitations"] = """[{"playerDbref":"#322","playerName":"Quark"}]""";
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-action-error"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-action-error").TextContent).IsEqualTo("No such player: Nobody")
			.Because("only the refusal is shown, not the lines of the invitations that went out");
		await Assert.That(Commands().Select(c => c.Command)).Contains("+scene/invite S1=Quark")
			.Because("a name the game refuses stops no other");
		await Assert.That(cut.Find(".scene-edit-invite input").GetAttribute("value")).IsEqualTo("Nobody")
			.Because("the form keeps only the names still to invite");
	}

	/// <summary>
	/// Invitations that went out but a list that could not be read again: the page says so, keeps the last list it
	/// knew and leaves the form open, rather than closing as if the list it shows were current.
	/// </summary>
	[Test]
	public async Task AnInvitationListThatCannotBeReadAgain_IsReported()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await cut.Find(".scene-edit-invite input").InputAsync("Quark");

		Answer("1", "Invited Quark to scene S1.");
		_api.Status["GET /api/scenes/S1/invitations"] = System.Net.HttpStatusCode.InternalServerError;
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".scene-action-error"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-action-error").TextContent).IsEqualTo("Saved, but the invitation list could not be read again. Reload the page to see it.");
		await Assert.That(Commands().Select(c => c.Command)).Contains("+scene/invite S1=Quark");
		await Assert.That(cut.FindAll(".scene-edit").Count).IsEqualTo(1).Because("the form stays open on what was typed");
	}

	/// <summary>The scene itself could not be read again after a save: the invitation list is still read again.</summary>
	[Test]
	public async Task TheInvitationListIsReadAgain_WhenTheSceneIsNot()
	{
		var cut = await RenderAsActingAsync(313, "active");
		await cut.Find(".scene-detail-edit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".scene-edit-submit"), TimeSpan.FromSeconds(5));
		await cut.Find(".scene-edit-invite input").InputAsync("Quark");

		Answer("1", "Invited Quark to scene S1.");
		_api.Status["GET /api/scenes/S1"] = System.Net.HttpStatusCode.InternalServerError;
		_api.Extra["/api/scenes/S1/invitations"] = """[{"playerDbref":"#322","playerName":"Quark"}]""";
		await cut.Find(".scene-edit-submit").ClickAsync();

		cut.WaitForState(() => cut.FindAll(".scene-edit").Count == 0, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".scene-detail-invited").TextContent).Contains("Quark");
	}
}
