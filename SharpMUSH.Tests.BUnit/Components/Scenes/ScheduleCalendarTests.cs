using System.Globalization;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Components.Characters;
using AccountCharacter = SharpMUSH.Client.Services.AccountAuthService.CharacterSummary;
using ScenesPage = SharpMUSH.Client.Pages.Scenes;

namespace SharpMUSH.Tests.BUnit.Components.Scenes;

/// <summary>
/// The schedule as a calendar (<c>/scenes?scheduled=1&amp;view=calendar</c>), and the scheduling form's hours when players
/// are free, which the package filling <c>scene/free-times</c> answers.
/// </summary>
public class ScheduleCalendarTests : TrackingBunitContext
{
	private const string Upcoming = "/api/scenes?filter=upcoming&count=200";
	private readonly CharactersApiFake _api;
	private readonly List<string> _asked = [];

	/// <summary>20:00 in 35 days: always one step from the five weeks the calendar opens on, which start with this week.</summary>
	private static DateTime InFiveWeeks => DateTime.Today.AddDays(35).AddHours(20);

	public ScheduleCalendarTests()
	{
		(_api, _, _) = CharactersApiFake.Install(this);
		_api.OnRequest = request =>
		{
			lock (_asked) _asked.Add(request.RequestUri!.PathAndQuery);
			return Task.CompletedTask;
		};
		Services.AddSingleton(Substitute.For<ITerminalService>());
		Services.AddSingleton(sp => new GameCommandService(sp.GetRequiredService<IHttpClientFactory>()));
		_api.Extra["POST /api/commands/eval"] = """{"output":[],"result":"1","truncated":false}""";
		var scene = SceneJson.Scene("S4", "Night of Lamps", status: "new", scheduledFor: new DateTimeOffset(InFiveWeeks).ToUnixTimeMilliseconds());
		_api.Extra[Upcoming] = SceneJson.List(scene, SceneJson.Scene("S5", "Some Day", status: "new"));
		_api.Extra[SceneJson.Scheduled] = SceneJson.List(scene);
	}

	private async Task<IRenderedComponent<ScenesPage>> RenderAsync(string path, bool acting = true)
	{
		Services.AddSingleton(acting
			? await CharactersApiFake.SignedInAsync(this, new AccountCharacter(313, 1, "Ilsa Varn", "PLAYER", IsActing: true))
			: CharactersApiFake.Anonymous(this));
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo(path);
		return Render<ScenesPage>();
	}

	private static void WaitFor(IRenderedComponent<ScenesPage> cut, string selector) =>
		cut.WaitForAssertion(() => cut.Find(selector), TimeSpan.FromSeconds(5));

	[Test]
	public async Task TheSwitch_ShowsTheScheduleAsAListOrACalendar()
	{
		var cut = await RenderAsync("/scenes?scheduled=1", acting: false);
		WaitFor(cut, ".scenes-view");
		var views = cut.FindAll(".scenes-view");
		await Assert.That(views.Select(view => view.TextContent.Trim())).IsEquivalentTo(new[] { "List", "Calendar" });
		await Assert.That(views[0].GetAttribute("aria-current")).IsEqualTo("page");
		await Assert.That(cut.FindAll(".schedule-calendar").Count).IsEqualTo(0);

		Services.GetRequiredService<BunitNavigationManager>().NavigateTo(views[1].GetAttribute("href")!);
		WaitFor(cut, ".schedule-calendar");
		await Assert.That(cut.FindAll(".scenes-view")[1].GetAttribute("aria-current")).IsEqualTo("page");
	}

	[Test]
	public async Task TheCalendar_HasACellForEveryDay_AndTheScenesOnTheirs()
	{
		var cut = await RenderAsync("/scenes?scheduled=1&view=calendar", acting: false);
		WaitFor(cut, ".schedule-calendar");
		await Assert.That(cut.Find(".schedule-calendar-untimed a").TextContent).IsEqualTo("Some Day");

		await Assert.That(cut.FindAll(".schedule-calendar-day").Count).IsEqualTo(35);
		await Assert.That(cut.FindAll(".schedule-calendar-scene").Count).IsEqualTo(0);
		await Assert.That(cut.Find(".schedule-calendar-prev").HasAttribute("disabled")).IsTrue();
		var today = cut.FindAll(".schedule-calendar-day").ToList().FindIndex(day => day.GetAttribute("aria-current") == "date");
		await Assert.That(today).IsBetween(0, 6).Because("the calendar opens on this week");

		await cut.Find(".schedule-calendar-next").ClickAsync();

		var days = cut.FindAll(".schedule-calendar-day");
		await Assert.That(days.Count).IsEqualTo(35);
		await Assert.That(days[today].QuerySelector("a.schedule-calendar-scene")!.GetAttribute("href")).IsEqualTo("/scenes/S4");
		await Assert.That(days[today].TextContent).Contains(InFiveWeeks.ToString("t", CultureInfo.CurrentCulture));
		await Assert.That(days.Where((_, at) => at != today).All(day => day.ClassList.Contains("schedule-calendar-day--empty"))).IsTrue();
		await Assert.That(cut.FindAll(".schedule-calendar-add").Count).IsEqualTo(0).Because("a visitor schedules nothing");
	}

	[Test]
	public async Task ADaysButton_OpensTheFormOnThatDay()
	{
		var cut = await RenderAsync("/scenes?scheduled=1&view=calendar");
		WaitFor(cut, ".schedule-calendar-add");
		await cut.FindAll(".schedule-calendar-add")[4].ClickAsync();

		WaitFor(cut, ".scene-schedule-form");
		await Assert.That(cut.FindComponents<MudBlazor.MudDatePicker>()[0].Instance.Date)
			.IsEqualTo(DateTime.Today.AddDays(4));
	}

	private void ServeTimes(string? body = null)
	{
		_api.Extra["/api/scenes/details"] = """{"details":[],"problems":[],"freeTimes":"http/availability/scene"}""";
		var from = new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();
		// Two-hour scenes in half-hour slots. Ann is free all week, Bea from 18:00 on the second day to its end.
		var (evening, midnight) = (SlotOf(DateTime.Today.AddDays(1).AddHours(18)), SlotOf(DateTime.Today.AddDays(2)));
		var bea = string.Concat(Enumerable.Range(0, 340).Select(slot => slot >= evening && slot < midnight ? '1' : '0'));
		var answer = body ?? $$"""
			{"from":{{from}},"step":1800,"length":7200,"people":[{"name":"Ann","free":"{{new string('1', 340)}}"},{"name":"Bea","free":"{{bea}}"}],
			 "unset":["Cleo"],"missing":["Nobody"],"more":0,"error":""}
			""";
		_api.Extra[$"/http/availability/scene?names=&from={from}"] = answer;
	}

	/// <summary>The half hour since today began, in time gone by, so a clock change in between is counted.</summary>
	private static int SlotOf(DateTime local) =>
		(int)((new DateTimeOffset(local) - new DateTimeOffset(DateTime.Today)).TotalMinutes / 30);

	private async Task<IRenderedComponent<ScenesPage>> OpenTimesAsync()
	{
		var cut = await RenderAsync("/scenes?scheduled=1&view=calendar");
		WaitFor(cut, "button.scene-schedule-open");
		await cut.Find("button.scene-schedule-open").ClickAsync();
		WaitFor(cut, ".scene-schedule-free");
		await cut.Find(".scene-schedule-free").ClickAsync();
		return cut;
	}

	[Test]
	public async Task TheForm_ShowsHowManyAreFreeEachHour_AndAnHourSetsTheTime()
	{
		ServeTimes();
		var cut = await OpenTimesAsync();
		WaitFor(cut, ".free-times-table");

		var tomorrow = cut.FindAll(".free-times-table tbody tr")[1].QuerySelectorAll("td");
		await Assert.That(tomorrow[17].TextContent.Trim()).IsEqualTo("1");
		await Assert.That(tomorrow[18].TextContent.Trim()).IsEqualTo("2");
		await Assert.That(tomorrow[22].TextContent.Trim()).IsEqualTo("2");
		await Assert.That(tomorrow[23].TextContent.Trim()).IsEqualTo("1").Because("a scene of two hours would outlast Bea's evening");
		var notes = string.Join('\n', cut.FindAll(".free-times-note").Select(note => note.TextContent));
		await Assert.That(notes).Contains("Cleo").And.Contains("Nobody").And.Contains("2 h");

		await tomorrow[17].QuerySelector("input")!.ChangeAsync(true);

		await Assert.That(cut.Find(".free-times-free").TextContent).Contains("Ann").And.DoesNotContain("Bea");
		await Assert.That(cut.Find(".free-times-busy").TextContent).Contains("Bea");
		await Assert.That(cut.FindComponents<MudBlazor.MudDatePicker>()[0].Instance.Date)
			.IsEqualTo(DateTime.Today.AddDays(1));

		await cut.Find(".free-times-invite").ClickAsync();
		await Assert.That(cut.Find(".scene-schedule-invite input").GetAttribute("value")).IsEqualTo("Ann");
		await Assert.That(cut.FindAll(".free-times-invite").Count).IsEqualTo(0);
	}

	[Test]
	public async Task TheForm_SaysWhyItCannotShowTheTimes()
	{
		ServeTimes("""{"error":"Name 9 players at most."}""");
		var cut = await OpenTimesAsync();
		WaitFor(cut, ".free-times-error");
		await Assert.That(cut.Find(".free-times-error").TextContent).Contains("Name 9 players at most.");
	}

	[Test]
	public async Task ARequestThatFailed_IsAskedAgain()
	{
		_api.Extra["/api/scenes/details"] = """{"details":[],"problems":[],"freeTimes":"http/availability/scene"}""";
		var cut = await OpenTimesAsync();
		WaitFor(cut, ".free-times-error");

		ServeTimes();
		await cut.Find(".scene-schedule-form input").InputAsync("Night of Lamps");
		WaitFor(cut, ".free-times-table");
	}

	[Test]
	public async Task WithoutThePackage_TheFormOffersNoFreeTimes()
	{
		var cut = await RenderAsync("/scenes?scheduled=1");
		WaitFor(cut, "button.scene-schedule-open");
		await cut.Find("button.scene-schedule-open").ClickAsync();
		WaitFor(cut, ".scene-schedule-form");
		await Assert.That(cut.FindAll(".scene-schedule-free").Count).IsEqualTo(0);
	}

	/// <summary>A week whose clock changes is counted in instants, so the slot is the one the moment falls in.</summary>
	[Test]
	public async Task AStartBeforeOrPastTheAnswer_IsNotFree()
	{
		var from = DateTimeOffset.FromUnixTimeSeconds(1_792_368_000);
		var ann = new FreePerson("Ann", "1111");
		var times = new FreeTimes(from.ToUnixTimeSeconds(), 1800, 3600, [ann], [], [], 0, "");
		await Assert.That(times.IsFree(ann, from)).IsTrue();
		await Assert.That(times.IsFree(ann, from.AddHours(1))).IsTrue();
		await Assert.That(times.IsFree(ann, from.AddMinutes(90))).IsFalse();
		await Assert.That(times.IsFree(ann, from.AddMinutes(-30))).IsFalse();
	}
}
