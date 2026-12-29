using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages.Admin;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Portal.Discord;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Tests.BUnit.Components;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>
/// Admin &gt; Discord: the bot's setup checklist, linked channels, role mappings with what was changed by hand, and
/// linked members; each action goes to <c>api/discord/admin</c> and the page reads everything again.
/// </summary>
public class AdminDiscordPageTests : TrackingBunitContext
{
	private static readonly DateTimeOffset At = new(2026, 10, 15, 9, 0, 0, TimeSpan.Zero);

	private readonly DiscordApi _api = new();
	private readonly ManualTime _time = new();

	public AdminDiscordPageTests()
	{
		var client = Track(new HttpClient(_api) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddLogging()
			.AddSingleton<TimeProvider>(_time)
			.AddSingleton<DiscordAdminService>()
			.AddSingleton<RoleRegistryClient>()
			.AddSingleton<ServerInfoService>(new StubServerInfoService(true, features: [GameFeatures.Discord]))
			.AddLocalization();
		AddAuthorization().SetAuthorized("staff");
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private sealed class DiscordApi : HttpMessageHandler
	{
		public bool Forbidden { get; set; }

		public string ChannelState { get; set; } = "stopped";

		public bool Unrestricted { get; set; }

		public bool RefuseModeChange { get; set; }

		public string Status { get; set; } = "connected";

		public List<string> Calls { get; } = [];

		public DiscordChannelLockView? Lock { get; set; }

		public bool Made { get; set; }

		public string? Category { get; set; }

		/// <summary>The body of the last write to each path, by method and path.</summary>
		public Dictionary<string, string> Bodies { get; } = [];

		public DiscordMapRequest? Mapped { get; private set; }

		public DiscordSettingsRequest? Settings { get; private set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (request.Method != HttpMethod.Get)
			{
				lock (Calls) Calls.Add($"{request.Method} {request.RequestUri.PathAndQuery}");
				if (request.Content is not null)
				{
					var sent = await request.Content.ReadAsStringAsync(cancellationToken);
					lock (Calls) Bodies[$"{request.Method} {path}"] = sent;
				}

				if (path == "/api/discord/admin/roles" && request.Method == HttpMethod.Post)
				{
					Mapped = await request.Content!.ReadFromJsonAsync<DiscordMapRequest>(cancellationToken);
				}

				if (path == "/api/discord/admin/settings")
				{
					Settings = await request.Content!.ReadFromJsonAsync<DiscordSettingsRequest>(cancellationToken);
				}

				if (path.EndsWith("/access", StringComparison.Ordinal))
				{
					if (RefuseModeChange) return Json(new DiscordAdminAnswer("Discord refused the permission update. Retry after fixing Manage Permissions.", "error"));
					using var body = await System.Text.Json.JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
					Unrestricted = body.RootElement.GetProperty("unrestricted").GetBoolean();
				}

				if (path.EndsWith("/resume", StringComparison.Ordinal))
				{
					ChannelState = "ok";
				}

				return Json(new DiscordAdminAnswer("Done.", "ok"));
			}

			if (Forbidden && path.StartsWith("/api/discord/admin", StringComparison.Ordinal))
			{
				return new HttpResponseMessage(HttpStatusCode.Forbidden);
			}

			return path switch
			{
				"/api/discord/admin/connection" => Json(new DiscordConnectionView(Status, "Lantern", "https://discord.com/invite", 1,
					[
						new DiscordSetupStepView("token", "Bot token", true, null, null),
						new DiscordSetupStepView("intents", "Privileged intents", false, "Turn on Server Members Intent.", "https://discord.com/developers"),
					])),
				"/api/discord/admin/channels" => Json(new[]
				{
					new { ChannelId = "1427000000000000001", ChannelName = "rp-general", GuildName = "Test Server",
						Feed = "discord/1427000000000000001", State = ChannelState, Waiting = 0,
						Fault = ChannelState == "stopped" ? "The webhook was deleted twice." : null,
						OpenTo = new[] { "@everyone" }, LinkedAt = At, Unrestricted, Lock, Made },
				}),
				"/api/discord/admin/channels/available" => Json(new List<DiscordTextChannelView>
				{
					new("1427000000000000001", "rp-general", "Test Server", [], true),
					new("1427000000000000002", "ooc", "Test Server", ["Manage Webhooks"], false),
				}),
				"/api/discord/admin/categories" => Json(new DiscordCategoriesView(Category,
					[
						new DiscordCategoryView("500", "Roleplay", "Test Server", null),
						new DiscordCategoryView("501", "Archive", "Test Server", "This category already has 50 channels."),
					])),
				"/api/discord/admin/roles" => Json(new DiscordRolesView(
					[new DiscordRoleMappingView("1427000000000000102", "Approved", "approved", "report", null, 1, At)],
					[new DiscordDriftView("1427000000000000102", "Approved", "approved", "2002", "bob.k", true, At)])),
				"/api/discord/admin/members" => Json(new List<DiscordMemberView>
				{
					new("1001", "grave.dev", "acct-1", "Grave", At),
				}),
				"/api/roles" => new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent("""
						[{"slug":"everyone","name":"Everyone","category":"","color":"","priority":0,"isSystem":true,"permissions":{},"createdAt":0,"updatedAt":0},
						 {"slug":"builder","name":"Builder","category":"","color":"","priority":10,"isSystem":true,"permissions":{},"createdAt":0,"updatedAt":0},
						 {"slug":"wizard","name":"Wizard","category":"","color":"","priority":90,"isSystem":true,"permissions":{},"createdAt":0,"updatedAt":0}]
						""", System.Text.Encoding.UTF8, "application/json"),
				},
				_ => new HttpResponseMessage(HttpStatusCode.NotFound),
			};
		}

		private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
	}

	/// <summary>Time that moves only when the test says: each tick fires every timer once.</summary>
	private sealed class ManualTime : TimeProvider
	{
		private readonly List<(TimerCallback Callback, object? State)> _timers = [];

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			lock (_timers) _timers.Add((callback, state));
			return new Stopped();
		}

		public void Tick()
		{
			(TimerCallback Callback, object? State)[] timers;
			lock (_timers) timers = [.. _timers];
			foreach (var (callback, state) in timers)
			{
				callback(state);
			}
		}

		private sealed class Stopped : ITimer
		{
			public bool Change(TimeSpan dueTime, TimeSpan period) => true;

			public void Dispose()
			{
			}

			public ValueTask DisposeAsync() => ValueTask.CompletedTask;
		}
	}

	private IRenderedComponent<MudHarness> RenderPage(string ready = ".adm-discord-connection")
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<AdminDiscord>());
		cut.WaitForAssertion(() => cut.Find(ready), TimeSpan.FromSeconds(5));
		return cut;
	}

	[Test]
	public async Task ShowsTheChecklist_Channels_Mappings_Drift_AndMembers()
	{
		var cut = RenderPage();

		var steps = cut.FindAll(".adm-discord-step");
		await Assert.That(steps.Select(step => step.GetAttribute("data-step"))).IsEquivalentTo(new[] { "token", "intents" });
		await Assert.That(steps[0].ClassList).Contains("adm-discord-step--done");
		await Assert.That(steps[1].TextContent).Contains("Turn on Server Members Intent.");
		await Assert.That(cut.Find(".adm-discord-invite").GetAttribute("href")).IsEqualTo("https://discord.com/invite");

		await Assert.That(cut.Find(".adm-discord-channels .adm-discord-row").GetAttribute("data-channel")).IsEqualTo("1427000000000000001");
		await Assert.That(cut.Find(".adm-discord-fault").TextContent).Contains("The webhook was deleted twice.");
		await Assert.That(cut.FindAll(".adm-discord-open").Count).IsEqualTo(1).Because("@everyone may still post there");
		await Assert.That(cut.Find(".adm-discord-roles .adm-discord-row").GetAttribute("data-role")).IsEqualTo("1427000000000000102");
		await Assert.That(cut.Find(".adm-discord-drift .adm-discord-row").TextContent).Contains("bob.k");
		await Assert.That(cut.Find(".adm-discord-members .adm-discord-row").TextContent).Contains("Grave");
	}

	/// <summary>A reconnect finishes after the request that asked for it; the page follows it without a reload.</summary>
	[Test]
	public async Task WhileConnecting_ThePageReadsTheConnectionAgainUntilItSettles()
	{
		_api.Status = "connecting";
		var cut = RenderPage();
		await Assert.That(cut.Find(".adm-discord-status").TextContent).Contains("connecting");

		_api.Status = "connected";
		_time.Tick();
		cut.WaitForAssertion(() =>
		{
			if (cut.Find(".adm-discord-status").TextContent.Trim() != "connected")
			{
				throw new InvalidOperationException("still connecting");
			}
		}, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task ResumingAStoppedChannel_PostsAndReadsItAgain()
	{
		var cut = RenderPage();

		await cut.Find("button.adm-discord-resume").ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (cut.FindAll("button.adm-discord-resume").Count != 0) throw new InvalidOperationException("still stopped");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(_api.Calls).Contains("POST /api/discord/admin/channels/1427000000000000001/resume");
	}

	[Test]
	public async Task ChannelAccessCanBeOpenedAndRestrictedAgain()
	{
		var cut = RenderPage();
		await cut.Find("button.adm-discord-unrestrict").ClickAsync();
		cut.WaitForAssertion(() => cut.Find("button.adm-discord-restrict"), TimeSpan.FromSeconds(5));
		await Assert.That(_api.Unrestricted).IsTrue();
		await Assert.That(cut.FindAll(".adm-discord-open").Count).IsEqualTo(0).Because("intentional unrestricted access is not permission drift");
		await Assert.That(_api.Calls).Contains("PUT /api/discord/admin/channels/1427000000000000001/access");

		await cut.Find("button.adm-discord-restrict").ClickAsync();
		cut.WaitForAssertion(() => cut.Find("button.adm-discord-unrestrict"), TimeSpan.FromSeconds(5));
		await Assert.That(_api.Unrestricted).IsFalse();
	}

	[Test]
	public async Task FailedPermissionChangeKeepsTheCurrentModeAndRetryControl()
	{
		_api.Unrestricted = true;
		_api.RefuseModeChange = true;
		var cut = RenderPage();
		await cut.Find("button.adm-discord-restrict").ClickAsync();
		cut.WaitForAssertion(() =>
		{
			if (!_api.Calls.Contains("PUT /api/discord/admin/channels/1427000000000000001/access"))
				throw new InvalidOperationException("mode update not sent");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(_api.Unrestricted).IsTrue();
		await Assert.That(cut.FindAll("button.adm-discord-restrict").Count).IsEqualTo(1);
	}

	private void Sent(IRenderedComponent<MudHarness> cut, string call) => cut.WaitForAssertion(() =>
	{
		lock (_api.Calls)
		{
			if (!_api.Calls.Contains(call)) throw new InvalidOperationException($"{call} not sent: {string.Join(", ", _api.Calls)}");
		}
	}, TimeSpan.FromSeconds(5));

	[Test]
	public async Task ALockedChannel_ShowsItsLock_AndWhoElseSeesIt()
	{
		_api.Lock = new DiscordChannelLockView("role^group-navy", true, 3, null, ["Admin"]);

		var cut = RenderPage();

		await Assert.That(cut.Find(".adm-discord-lock").TextContent).Contains("3 members see it on Discord.");
		await Assert.That(cut.Find(".adm-discord-lock code").TextContent).IsEqualTo("role^group-navy");
		await Assert.That(cut.Find(".adm-discord-lock").TextContent).Contains("on Discord. Lock: role^group-navy");
		await Assert.That(cut.Find(".adm-discord-also").TextContent).Contains("Admin can also see it");
		await Assert.That(cut.FindAll("button.adm-discord-restrict").Count).IsEqualTo(0);
		await Assert.That(cut.Find("button.adm-discord-unlock").TextContent).Contains("Remove lock");
		await cut.Find("button.adm-discord-refresh").ClickAsync();
		Sent(cut, "POST /api/discord/admin/channels/1427000000000000001/refresh");
	}

	[Test]
	public async Task ALockAPackageSet_NamesThePackagesObject()
	{
		_api.Lock = new DiscordChannelLockView("LOCK`READ/1", true, 3, null, []) { SetBy = "Discord Channels" };

		var cut = RenderPage();

		await Assert.That(cut.Find(".adm-discord-lock").TextContent).Contains("3 members see it on Discord. Set by Discord Channels in the game.");
		await Assert.That(cut.Find(".adm-discord-lock").TextContent).DoesNotContain("LOCK`READ");
	}

	[Test]
	public async Task ALockDiscordHasNotTaken_SaysNothingIsPosted_AndWhy()
	{
		_api.Lock = new DiscordChannelLockView("role^group-navy", false, 0, "Missing Permissions", []);

		var cut = RenderPage();

		await Assert.That(cut.Find(".adm-discord-lock").TextContent).Contains("Nothing is posted there yet");
		await Assert.That(cut.Markup).Contains("Missing Permissions");
	}

	[Test]
	public async Task WhoSeesIt_SavesTheLock()
	{
		var cut = RenderPage();

		await cut.Find("button.adm-discord-who").ClickAsync();
		await cut.Find(".adm-discord-lock-text input").InputAsync("role^approved");
		await cut.Find("button.adm-discord-lock-save").ClickAsync();

		const string call = "PUT /api/discord/admin/channels/1427000000000000001/lock";
		Sent(cut, call);
		await Assert.That(_api.Bodies[call]).Contains("role^approved");
		cut.WaitForState(() => cut.FindAll(".adm-discord-lock-form").Count == 0, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task ChoosingACategory_SavesIt()
	{
		var cut = RenderPage();
		await Assert.That(cut.FindAll(".adm-discord-make-name").Count).IsEqualTo(0).Because("no category is chosen");

		await cut.InvokeAsync(() => cut.FindComponent<MudBlazor.MudRadioGroup<string>>().Instance.ValueChanged.InvokeAsync("500"));
		Sent(cut, "PUT /api/discord/admin/categories");
		await Assert.That(_api.Bodies["PUT /api/discord/admin/categories"]).Contains("500");
	}

	[Test]
	public async Task MakingAChannel_SendsItsNameAndLock()
	{
		_api.Category = "500";
		var cut = RenderPage(".adm-discord-make-name input");
		await cut.Find(".adm-discord-make-name input").InputAsync("navy");
		await cut.Find(".adm-discord-make-lock input").InputAsync("role^group-navy");
		await cut.Find("button.adm-discord-make-save").ClickAsync();
		Sent(cut, "POST /api/discord/admin/channels/made");
		await Assert.That(_api.Bodies["POST /api/discord/admin/channels/made"]).Contains("navy").And.Contains("role^group-navy");
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task OnlyAChannelTheBotMade_CanBeDeletedOnDiscord(bool made)
	{
		_api.Made = made;
		var cut = RenderPage();

		await Assert.That(cut.FindAll("button.adm-discord-delete").Count).IsEqualTo(0).Because("it is offered only after Unlink");
		await cut.Find("button.adm-discord-unlink").ClickAsync();

		await Assert.That(cut.FindAll("button.adm-discord-delete").Count).IsEqualTo(made ? 1 : 0);
		await Assert.That(cut.FindAll("button.adm-discord-who").Count).IsEqualTo(0).Because("only the choices about unlinking are offered");
		if (!made) return;
		await Assert.That(cut.Find(".adm-discord-delete-hint").TextContent).Contains("Discord cannot undo that");
		await cut.Find("button.adm-discord-delete").ClickAsync();
		Sent(cut, "DELETE /api/discord/admin/channels/1427000000000000001/made?name=rp-general");
	}

	[Test]
	public async Task MappingARole_SendsTheGameRoleAndTheDiscordRole()
	{
		var cut = RenderPage();

		await cut.Find(".adm-discord-map-discord input").InputAsync("@Builders");
		// No select is open in a test, so the game role goes in through the select's own field.
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()
			.Single(select => select.Instance.Class?.Contains("adm-discord-map-role") == true)
			.Instance.ValueChanged.InvokeAsync("builder"));
		await cut.Find("button.adm-discord-map").ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (_api.Mapped is null) throw new InvalidOperationException("not mapped yet");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(_api.Mapped).IsEqualTo(new DiscordMapRequest("builder", "@Builders"));
	}

	[Test]
	public async Task Wizard_AsksToShowStaffOnDiscord()
	{
		var cut = RenderPage();

		await Assert.That(cut.FindAll(".adm-discord-map-confirm").Count).IsEqualTo(0);
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()
			.Single(select => select.Instance.Class?.Contains("adm-discord-map-role") == true)
			.Instance.ValueChanged.InvokeAsync("wizard"));

		cut.WaitForAssertion(() => cut.Find(".adm-discord-map-confirm"), TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task TurningOnBanMirroring_PutsTheSetting()
	{
		var cut = RenderPage();

		await cut.InvokeAsync(() => cut.FindComponent<MudBlazor.MudSwitch<bool>>().Instance.ValueChanged.InvokeAsync(true));

		cut.WaitForAssertion(() =>
		{
			if (_api.Settings is null) throw new InvalidOperationException("not set yet");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(_api.Settings).IsEqualTo(new DiscordSettingsRequest(true));
		await Assert.That(_api.Calls).Contains("PUT /api/discord/admin/settings");
	}

	[Test]
	public async Task WithoutDiscordAdmin_SaysWhatItNeeds()
	{
		_api.Forbidden = true;

		var cut = RenderPage(".adm-discord-forbidden");

		await Assert.That(cut.FindAll(".adm-discord-connection").Count).IsEqualTo(0);
	}
}
