using SharpMUSH.Library.Maps;
using System.Net;
using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages.Admin.Packages;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

public class PackageBatchReviewTests : BunitContext, IAsyncDisposable
{
	private readonly BatchHandler handler = new();
	private readonly HttpClient client;
	private readonly PackagesAdminService packages;
	private readonly AccountAuthService accountAuth;

	public PackageBatchReviewTests()
	{
		var auth = this.AddAuthorization();
		auth.SetAuthorized("headwiz");
		auth.SetPolicies(PortalPermission.PackagesAdmin);
		client = new(handler) { BaseAddress = new("https://localhost/") };
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(client);
		accountAuth = new(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []);
		packages = new(factory, new StubServerInfoService(guestsEnabled: true), accountAuth);
		Services.AddMudServices().AddSingleton(packages).AddSingleton(new PortalThemesAdminService(factory))
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	[Test]
	[Arguments(false, false, false)]
	[Arguments(true, false, false)]
	[Arguments(false, true, false)]
	[Arguments(false, true, true)]
	public async Task Plugin_off_is_direct_only_without_dependents(bool hasDependents, bool conflict, bool structured)
	{
		handler.BlockPluginOff = conflict;
		handler.StructuredPluginBlocker = structured;
		handler.Plugin = new("example", "Example", "1.0", null, PluginOrigin.BuiltIn,
			PluginBootStatus.Loaded, null, true, PluginPendingChange.None, true, null, 1, 1,
			hasDependents ? ["dependent"] : []);
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackages>());
		host.WaitForAssertion(() => host.FindAll("button.pkg-tab").Single(b => b.TextContent.Contains("PkgPlugins")));
		await host.FindAll("button.pkg-tab").Single(b => b.TextContent.Contains("PkgPlugins")).ClickAsync();
		var previousUri = Services.GetRequiredService<NavigationManager>().Uri;
		await host.Find("button[aria-label='PkgPluginTurnOffNamed(Example)']").ClickAsync();
		if (conflict && !structured)
		{
			await Assert.That(Services.GetRequiredService<NavigationManager>().Uri).IsEqualTo(previousUri);
			await Assert.That(Services.GetRequiredService<MudBlazor.ISnackbar>().ShownSnackbars.Any(s => s.Message == "The plugin state file changed")).IsTrue();
		}
		await Assert.That(handler.PluginChanges).IsEqualTo(hasDependents || conflict ? 0 : 1);
		await Assert.That(packages.Batch.Intents.Count).IsEqualTo(hasDependents || structured ? 1 : 0);
		await Assert.That(host.Markup).DoesNotContain("PkgPluginDisableTitle");
	}

	[Test]
	public async Task Saving_an_install_review_returns_choices_to_the_batch_without_single_apply()
	{
		var intent = new PackageBatchIntent("example", PackageBatchAction.Install, new("official", "example"), "row");
		packages.Batch.Queue(intent);
		var changes = new PackageChangeset("example", null, "1.0", PackageRevisionKind.Install, [], [], [], [], [], []);
		var step = new PackageBatchStep("install-step", intent, "Requested",
			Review: new("example", "1.0", "abc", changes, [], [], []));
		var plan = new PackageBatchPlanResponse([step], [], [], "token", DateTimeOffset.UtcNow.AddMinutes(5));
		packages.Batch.SetPlan(plan);
		handler.Plan = _ => plan;
		Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/packages/review?remote=official&path=example&batchStep=install-step");
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageReview>());
		host.WaitForAssertion(() => host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchSaveChoices"));
		await Assert.That(packages.Batch.IsReviewed("install-step")).IsFalse();
		await host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchSaveChoices").ClickAsync();
		await Assert.That(packages.Batch.IsReviewed("install-step")).IsTrue();
		await Assert.That(handler.SingleApplies).IsEqualTo(0);
		await Assert.That(packages.Batch.ReviewFor("install-step")).IsNotNull();
		await Assert.That(Services.GetRequiredService<NavigationManager>().Uri).EndsWith("/admin/packages/batch");
	}

	[Test]
	public async Task A_tile_map_package_shows_land_drawn_with_each_set_and_why_one_is_blocked()
	{
		var intent = new PackageBatchIntent("land", PackageBatchAction.Install, new("official", "land"), "row");
		packages.Batch.Queue(intent);
		var changes = new PackageChangeset("land", null, "1.0", PackageRevisionKind.Install, [], [], [], [], [], [])
		{
			TileMaps = [new("overworld", "Overworld", PackageThemeAction.Add, "data:image/png;base64,AAAA"), new("moon", "Moon", PackageThemeAction.Blocked, null, "tiles/dust.png is missing")],
			MapEffects = [new(new("petals", MapEffectGround.Anywhere, [MapField.Number("strength", 0, 100, 70)], [new(MapDrawing.Particles)]) { Name = "Cherry blossom" }, PackageThemeAction.Add)],
		};
		var plan = new PackageBatchPlanResponse([new("install-step", intent, "Requested", Review: new("land", "1.0", "abc", changes, [], [], []))],
			[], [], "token", DateTimeOffset.UtcNow.AddMinutes(5));
		packages.Batch.SetPlan(plan);
		handler.Plan = _ => plan;
		Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/packages/review?remote=official&path=land&batchStep=install-step");
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageReview>());
		host.WaitForAssertion(() => host.Find("#pkg-tile-maps"));

		await Assert.That(host.Find("#pkg-tile-maps img").GetAttribute("src")).IsEqualTo("data:image/png;base64,AAAA");
		await Assert.That(host.Find(".pkg-tile-map-blocked").TextContent).Contains("tiles/dust.png is missing");
		await Assert.That(host.Find("#pkg-map-effects").TextContent).Contains("Cherry blossom").And.Contains("land/petals");
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Only_install_steps_needing_choices_require_a_final_review(bool settingsChange)
	{
		var intent = new PackageBatchIntent("example", PackageBatchAction.Install, new("official", "example"), "row");
		packages.Batch.Queue(intent);
		var changes = new PackageChangeset("example", null, "1.0", PackageRevisionKind.Install, [], [], [], [], [], [],
			Settings: settingsChange ? [new("messages_object", PackageSettingAction.Set, null, "#12", "Creates object")] : []);
		handler.Plan = _ => new([new("install-step", intent, "Requested", Review: new("example", "1.0", "abc", changes, [], [], []))],
			[], [], "token", DateTimeOffset.UtcNow.AddMinutes(5));
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() => host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchApply"));
		await Assert.That(host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchApply").HasAttribute("disabled")).IsEqualTo(settingsChange);
	}

	/// <summary>An update, say, can need a package its installed version did not; a plugin it needs running still waits to be added.</summary>
	[Test]
	public async Task The_review_queues_the_installs_a_queued_package_needs()
	{
		packages.Batch.Queue(new("land", PackageBatchAction.Install, new("official", "land")));
		var rooms = new PackageBatchProposal(new("rooms", PackageBatchAction.Install, new("library", "rooms")), "land requires rooms");
		var plugin = new PackageBatchProposal(new("world", PackageBatchAction.PluginOn), "land requires plugin world running.");
		handler.Plan = request => new([.. request.Intents.Select(i => new PackageBatchStep(i.TargetId, i, "Explicitly requested"))],
			request.Intents.Any(i => i.TargetId == "rooms") ? [plugin] : [rooms, plugin], [], null, null)
		{ Needs = new Dictionary<string, IReadOnlyList<string>> { ["land"] = ["rooms"] } };
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() => host.FindAll("button").Single(b => b.TextContent.Contains("PkgBatchAddChange")));

		await Assert.That(packages.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["land", "rooms"]);
		await Assert.That(host.FindAll(".pkg-batch-steps .pkg-batch-meta").Select(meta => meta.QuerySelector("span")!.TextContent))
			.IsEquivalentTo(["Explicitly requested", "PkgBatchNeededBy(land)"]);
	}

	/// <summary>The page queues from what a remote lists; the release that is queued has the last word on what it needs.</summary>
	[Test]
	public async Task The_review_corrects_what_was_queued_for_others()
	{
		packages.Batch.Queue(new("east", PackageBatchAction.Install, new("official", "east")));
		packages.Batch.Queue(new("west", PackageBatchAction.Install, new("official", "west")));
		packages.Batch.QueueNeeded(new("tiles", PackageBatchAction.Install, new("official", "tiles")), "east");
		packages.Batch.QueueNeeded(new("unneeded", PackageBatchAction.Install, new("official", "unneeded")), "east");
		handler.Plan = request => new([.. request.Intents.Select(i => new PackageBatchStep(i.TargetId, i, "Explicitly requested"))], [], [], null, null)
		{ Needs = new Dictionary<string, IReadOnlyList<string>> { ["east"] = ["tiles"], ["west"] = ["tiles"], ["tiles"] = [] } };
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() => host.FindAll(".pkg-batch-steps .pkg-batch-meta"));

		await Assert.That(packages.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["east", "west", "tiles"]);
		packages.Batch.Remove(packages.Batch.Intents.Single(i => i.TargetId == "east").ClientIntentId!);
		await Assert.That(packages.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["west", "tiles"]);
		packages.Batch.Remove(packages.Batch.Intents.Single(i => i.TargetId == "west").ClientIntentId!);
		await Assert.That(packages.Batch.Intents).IsEmpty();
	}

	[Test]
	public async Task Packages_that_need_each_other_leave_with_the_last_one_asked_for()
	{
		packages.Batch.Queue(new("land", PackageBatchAction.Install, new("official", "land")));
		packages.Batch.QueueNeeded(new("rooms", PackageBatchAction.Install, new("official", "rooms")), "land");
		packages.Batch.QueueNeeded(new("doors", PackageBatchAction.Install, new("official", "doors")), "rooms");
		packages.Batch.QueueNeeded(packages.Batch.Intents[1], "doors");
		packages.Batch.Remove(packages.Batch.Intents[0].ClientIntentId!);
		await Assert.That(packages.Batch.Intents).IsEmpty();
	}

	[Test]
	public async Task A_needed_package_somebody_then_chooses_stays()
	{
		var tiles = new PackageBatchIntent("tiles", PackageBatchAction.Install, new("official", "tiles", "1.0.0"));
		packages.Batch.Queue(new("land", PackageBatchAction.Install, new("official", "land")));
		packages.Batch.QueueNeeded(tiles, "land");
		packages.Batch.Queue(tiles);
		packages.Batch.Remove(packages.Batch.Intents[0].ClientIntentId!);
		await Assert.That(packages.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["tiles"]);
	}

	[Test]
	public async Task Proposed_prerequisite_is_added_only_after_the_admin_selects_it()
	{
		packages.Batch.Queue(new("dependent", PackageBatchAction.Uninstall));
		handler.Plan = request => request.Intents.Count == 1
			? new([new("dependent-step", request.Intents[0], "Requested")],
				[new(new("prerequisite", PackageBatchAction.Uninstall), "Required first")],
				[new("dependent", "dependent", "Review dependent removal")], null, null)
			: new(request.Intents.Select(i => new PackageBatchStep(i.TargetId, i, "Accepted")).ToList(), [], [], "review", DateTimeOffset.UtcNow.AddMinutes(5));
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() => host.FindAll("button").Single(b => b.TextContent.Contains("PkgBatchAddChange")));
		await Assert.That(packages.Batch.Intents.Count).IsEqualTo(1);
		await host.FindAll("button").Single(b => b.TextContent.Contains("PkgBatchAddChange")).ClickAsync();
		await Assert.That(packages.Batch.Intents.Count).IsEqualTo(2);
		await Assert.That(handler.Plans.Last().Intents.Select(i => i.TargetId).ToList()).Contains("prerequisite");
	}

	[Test]
	public async Task Partial_results_preserve_completed_failed_and_unrun_steps_and_review_links()
	{
		packages.Batch.Run = new("run", PackageBatchRunState.Partial,
			[new("a", new("a", PackageBatchAction.Uninstall), PackageBatchStepState.Completed),
			new("b", new("b", PackageBatchAction.Install), PackageBatchStepState.Failed, "Conflict"),
			new("c", new("c", PackageBatchAction.Install), PackageBatchStepState.NeedsReview, ReviewUrl: "/admin/packages/review?remote=official&path=c"),
			new("d", new("d", PackageBatchAction.Install), PackageBatchStepState.Unrun)]);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await Assert.That(host.Markup).Contains("PkgBatchRunPartial");
		await Assert.That(host.Markup).Contains("PkgBatchStepCompleted");
		await Assert.That(host.Markup).Contains("PkgBatchStepFailed");
		await Assert.That(host.Markup).Contains("PkgBatchStepUnrun");
		await Assert.That(host.FindAll("button").Any(b => b.TextContent.Trim() == "PkgReview")).IsTrue();
		await Assert.That(host.Markup).DoesNotContain("PkgBatchRunCompleted");
	}

	[Test]
	[Arguments("remove")]
	[Arguments("edit")]
	[Arguments("reorder")]
	[Arguments("configure")]
	[Arguments("logout")]
	[Arguments("dispose")]
	public async Task A_late_plan_cannot_restore_a_token_after_draft_or_authority_changes(string change)
	{
		packages.Batch.Queue(new("a", PackageBatchAction.Uninstall));
		packages.Batch.SetPlan(new([new("a", packages.Batch.Intents[0], "Requested")], [], [], null, null));
		handler.WaitForPlan = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() =>
		{
			if (handler.Plans.Count == 0) throw new InvalidOperationException("plan request not sent");
		});
		switch (change)
		{
			case "remove": packages.Batch.Remove(packages.Batch.Intents[0].ClientIntentId!); break;
			case "edit": packages.Batch.Queue(new("a", PackageBatchAction.Install, new("official", "a", "2.0"))); break;
			case "reorder":
				packages.Batch.Queue(new("b", PackageBatchAction.PluginOff));
				packages.Batch.Remove(packages.Batch.Intents[0].ClientIntentId!);
				packages.Batch.Queue(new("a", PackageBatchAction.Uninstall));
				break;
			case "configure": packages.Batch.SaveReview(new("a", ConfigureAnswers: new() { ["password"] = "private-value" })); break;
			case "logout": await accountAuth.LogoutAsync(); break;
			case "dispose": await host.FindComponent<PackageBatchReview>().Instance.DisposeAsync(); break;
		}
		handler.WaitForPlan.SetResult();
		host.WaitForAssertion(() =>
		{
			if (host.FindAll(".mud-progress-linear").Count != 0) throw new InvalidOperationException("plan still pending");
		});
		await Assert.That(packages.Batch.Plan?.ReviewToken).IsNull();
		await Assert.That(host.FindAll("button").Any(b => b.TextContent.Contains("PkgBatchApply") && !b.HasAttribute("disabled"))).IsFalse();
	}

	[Test]
	public async Task Lost_status_is_unknown_and_never_claims_completion()
	{
		packages.Batch.Run = new("lost", PackageBatchRunState.Running,
			[new("a", new("a", PackageBatchAction.Uninstall), PackageBatchStepState.Running)]);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		host.WaitForAssertion(() =>
		{
			if (!host.Markup.Contains("PkgBatchUnknownOutcome")) throw new InvalidOperationException("unknown outcome not shown");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(host.Markup).Contains("PkgBatchRunUnknown");
		await Assert.That(host.Markup).DoesNotContain("PkgBatchRunCompleted");
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task Inflight_or_unknown_admission_survives_navigation_without_a_new_plan(bool loseResponse, bool refreshActualState)
	{
		packages.Batch.Queue(new("a", PackageBatchAction.PluginOff));
		handler.WaitForApply = new(TaskCreationOptions.RunContinuationsAsynchronously);
		handler.LoseFirstApplyResponse = loseResponse;
		var first = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		var submit = first.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchApply").ClickAsync();
		await handler.ApplyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await first.FindComponent<PackageBatchReview>().Instance.DisposeAsync();
		first.Render(p => p.AddChildContent("<span>Another page</span>"));
		first.Render(p => p.AddChildContent<PackageBatchReview>());
		var reopened = first;
		try
		{
			await Assert.That(handler.Plans.Count).IsEqualTo(1);
			await Assert.That(reopened.FindAll("button").Any(b => b.TextContent.Trim() == "PkgBatchApply" && !b.HasAttribute("disabled"))).IsFalse();
		}
		finally { handler.WaitForApply.TrySetResult(); await submit; }
		if (loseResponse)
		{
			await Assert.That(packages.Batch.Run).IsNull();
			await Assert.That(reopened.Markup).Contains("PkgBatchUnknownOutcome");
			await Assert.That(reopened.FindAll("button").Any(b => b.TextContent.Trim() == "PkgBatchApply" && !b.HasAttribute("disabled"))).IsFalse();
		}
		if (loseResponse && refreshActualState)
		{
			await reopened.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchReviewRemaining").ClickAsync();
			await Assert.That(handler.ActualStateReads).IsEquivalentTo(["/api/packages", "/api/packages/plugins"]);
			await Assert.That(handler.Plans.Count).IsEqualTo(2);
			await Assert.That(handler.ApplyTokens.Count).IsEqualTo(1);
			await Assert.That(packages.Batch.AdmissionBlocked).IsFalse();
		}
		else if (loseResponse)
		{
			await reopened.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchRecoverAdmission").ClickAsync();
			await Assert.That(handler.ApplyTokens.Count).IsEqualTo(2);
			await Assert.That(handler.ApplyTokens[1]).IsEqualTo(handler.ApplyTokens[0]);
			await Assert.That(handler.Plans.Count).IsEqualTo(1);
		}
		else await Assert.That(handler.ApplyTokens.Count).IsEqualTo(1);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Accepted_running_admission_survives_browse_or_central_draft_edits(bool throughBrowse)
	{
		packages.Batch.Queue(new("tools", PackageBatchAction.Install, new("official", "tools", "0.9.0")));
		var original = packages.Batch.Intents.Single();
		handler.WaitForApply = new(TaskCreationOptions.RunContinuationsAsynchronously);
		handler.WaitForStatus = new(TaskCreationOptions.RunContinuationsAsynchronously);
		handler.ApplyState = PackageBatchRunState.Running;
		handler.StatusRunId = "admitted";
		handler.StatusSteps = [new("original-step", original, PackageBatchStepState.Completed)];
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		var revision = packages.Batch.Revision;
		var submit = host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchApply").ClickAsync();
		await handler.ApplyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		try
		{
			if (throughBrowse)
			{
				await host.FindComponent<PackageBatchReview>().Instance.DisposeAsync();
				Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/packages/browse?remote=official");
				host.Render(p => p.AddChildContent<AdminPackageBrowse>());
				host.WaitForAssertion(() => host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchQueued"));
				var row = host.FindComponent<LibraryPackageRow>();
				await row.InvokeAsync(() => row.Instance.VersionChanged.InvokeAsync("1.0.0"));
				host.Render(p => p.AddChildContent<PackageBatchReview>());
			}
			else packages.Batch.Queue(new("tools", PackageBatchAction.Uninstall));
			await Assert.That(packages.Batch.Revision).IsGreaterThan(revision);
		}
		finally { handler.WaitForApply.TrySetResult(); await submit; }
		await Assert.That(packages.Batch.Run?.Id).IsEqualTo("admitted");
		await Assert.That(packages.Batch.Run?.State).IsEqualTo(PackageBatchRunState.Running);
		await Assert.That(host.Markup).Contains("PkgBatchRunRunning");
		await Assert.That(host.Markup).DoesNotContain("PkgBatchUnknownOutcome");
		await Assert.That(packages.Batch.Intents.Any(i => i.TargetId == "tools")).IsTrue();
		await Assert.That(await packages.PlanBatchAsync(packages.Batch.Request()) is ApiFailure).IsTrue();
		await Assert.That(await packages.ApplyBatchAsync("another-token") is ApiFailure).IsTrue();
		await Assert.That(handler.Plans.Count).IsEqualTo(1);
		await Assert.That(handler.ApplyTokens.Count).IsEqualTo(1);
		await Assert.That(host.FindAll("button").Any(b => b.TextContent.Trim() == "PkgBatchApply" && !b.HasAttribute("disabled"))).IsFalse();
		await handler.StatusReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		packages.Batch.Queue(new("later", PackageBatchAction.PluginOff));
		handler.WaitForStatus.TrySetResult();
		host.WaitForAssertion(() =>
		{
			if (packages.Batch.Run?.State != PackageBatchRunState.Completed) throw new InvalidOperationException("completion was discarded after another draft edit");
		}, TimeSpan.FromSeconds(5));
		var edited = packages.Batch.Intents.Single(i => i.TargetId == "tools");
		await Assert.That(edited.ClientIntentId).IsEqualTo(original.ClientIntentId);
		await Assert.That(edited.Action).IsEqualTo(throughBrowse ? PackageBatchAction.Install : PackageBatchAction.Uninstall);
		await Assert.That(edited.Source?.Version).IsEqualTo(throughBrowse ? "1.0.0" : null);
		await Assert.That(packages.Batch.Run?.Id).IsEqualTo("admitted");
		await Assert.That(packages.Batch.Intents.Any(i => i.TargetId == "later")).IsTrue();
	}

	[Test]
	public async Task An_accepted_run_updates_the_current_page_after_navigation()
	{
		packages.Batch.Queue(new("a", PackageBatchAction.PluginOff));
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await host.InvokeAsync(() => packages.Batch.Run = new("accepted", PackageBatchRunState.Pending, []));
		host.WaitForAssertion(() =>
		{
			if (!host.Markup.Contains("PkgBatchRunPending")) throw new InvalidOperationException("accepted run not observed");
		});
		await Assert.That(host.FindAll("button").Any(b => b.TextContent.Contains("PkgBatchApply") && !b.HasAttribute("disabled"))).IsFalse();
	}

	[Test]
	public async Task Result_review_replans_remaining_changes_and_opens_the_new_batch_step()
	{
		packages.Batch.Queue(new("a", PackageBatchAction.Uninstall));
		packages.Batch.Queue(new("b", PackageBatchAction.Install, new("official", "b")));
		var failed = packages.Batch.Intents[1];
		packages.Batch.Run = new("run", PackageBatchRunState.Partial,
			[new("done", packages.Batch.Intents[0], PackageBatchStepState.Completed),
			new("old-step", failed, PackageBatchStepState.NeedsReview, ReviewUrl: "/admin/packages/review?remote=official&path=b")]);
		var changes = new PackageChangeset("b", null, "1.0", PackageRevisionKind.Install, [], [], [], [], [], []);
		handler.Plan = request => new([new(handler.Plans.Count == 1 ? "initial-step" : "fresh-step", request.Intents[0], "Requested",
			Review: new("b", "1.0", "abc", changes, [], [], []))], [], [], "token", DateTimeOffset.UtcNow.AddMinutes(5));
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgReview").ClickAsync();
		await Assert.That(handler.Plans.Count).IsEqualTo(2);
		await Assert.That(handler.Plans.Last().Intents.Select(i => i.TargetId).ToList()).IsEquivalentTo(["b"]);
		await Assert.That(Services.GetRequiredService<NavigationManager>().Uri).Contains("batchStep=fresh-step");
		await Assert.That(handler.SingleApplies).IsEqualTo(0);
	}

	[Test]
	public async Task A_new_draft_does_not_display_a_cached_completed_run()
	{
		packages.Batch.Run = new("old-run", PackageBatchRunState.Completed, []);
		packages.Batch.Queue(new("new-package", PackageBatchAction.Uninstall));
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await Assert.That(packages.Batch.Run).IsNull();
		await Assert.That(host.Markup).DoesNotContain("PkgBatchRunCompleted");
	}

	[Test]
	public async Task Disposing_progress_cancels_its_read_without_cancelling_the_accepted_run()
	{
		handler.WaitForStatus = new(TaskCreationOptions.RunContinuationsAsynchronously);
		packages.Batch.Run = new("run", PackageBatchRunState.Running, []);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await handler.StatusReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await host.FindComponent<PackageBatchReview>().Instance.DisposeAsync();
		await Assert.That(handler.StatusCancelled).IsTrue();
		await Assert.That(packages.Batch.Run?.State).IsEqualTo(PackageBatchRunState.Running);
	}

	[Test]
	public async Task A_late_progress_response_after_logout_does_not_restore_the_previous_run()
	{
		handler.WaitForStatus = new(TaskCreationOptions.RunContinuationsAsynchronously);
		packages.Batch.Run = new("run", PackageBatchRunState.Running, []);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await handler.StatusReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await accountAuth.LogoutAsync();
		handler.WaitForStatus.SetResult();
		await handler.StatusReadReturned.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await host.FindComponent<PackageBatchReview>().Instance.DisposeAsync();
		await Assert.That(packages.Batch.Run).IsNull();
	}

	[Test]
	public async Task Retry_plans_actual_remaining_intent_without_reapplying_completed_steps()
	{
		packages.Batch.Queue(new("a", PackageBatchAction.Uninstall));
		packages.Batch.Queue(new("b", PackageBatchAction.PluginOff));
		packages.Batch.Run = new("run", PackageBatchRunState.AwaitingRestart,
			[new("a", packages.Batch.Intents[0], PackageBatchStepState.Completed),
			new("b", packages.Batch.Intents[1], PackageBatchStepState.AwaitingRestart)]);
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await host.FindAll("button").Single(b => b.TextContent.Contains("PkgBatchReviewAgain")).ClickAsync();
		await Assert.That(handler.Plans.Last().Intents.Select(i => i.TargetId).ToList()).IsEquivalentTo(["b"]);
		await Assert.That(handler.Applies).IsEqualTo(0);
	}

	/// <summary>A batch refused before any step ran offers one way on: a new review of the same changes.</summary>
	[Test]
	public async Task A_refused_batch_can_be_reviewed_again()
	{
		packages.Batch.Queue(new("b", PackageBatchAction.Install, new("official", "b")));
		packages.Batch.Run = new("run", PackageBatchRunState.Failed,
			[new("b", packages.Batch.Intents[0], PackageBatchStepState.Unrun)], "New commits reached the source of b after the review.");
		var host = Render<MudHarness>(p => p.AddChildContent<PackageBatchReview>());
		await Assert.That(host.FindAll("a").Any(a => a.TextContent.Trim() == "PkgBatchReview")).IsFalse()
			.Because("the queue card's review link would lead back to this page");
		var before = handler.Plans.Count;
		await host.FindAll("button").Single(b => b.TextContent.Trim() == "PkgBatchReviewAgain").ClickAsync();
		await Assert.That(handler.Plans.Count).IsEqualTo(before + 1);
		await Assert.That(handler.Plans.Last().Intents.Select(i => i.TargetId).ToList()).IsEquivalentTo(["b"]);
		await Assert.That(packages.Batch.Run).IsNull();
		await Assert.That(host.Markup).DoesNotContain("PkgBatchRunFailed");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task Changed_affected_state_does_not_reuse_an_uninstall_confirmation(bool sameVersionAndRevision)
	{
		packages.Batch.Queue(new("a", PackageBatchAction.Uninstall));
		packages.Batch.ConfirmUninstall("a", "1.0", 1);
		packages.Batch.SetPlan(new([new("old", packages.Batch.Intents[0], "Requested", "1.0", 1)], [], [], null, null));
		await Assert.That(packages.Batch.ReviewFor("old")?.ConfirmUninstall is true).IsTrue();
		packages.Batch.SetPlan(new([new("new", packages.Batch.Intents[0], "Changed", sameVersionAndRevision ? "1.0" : "2.0", sameVersionAndRevision ? 1 : 2)], [], [], null, null));
		await Assert.That(packages.Batch.ReviewFor("old")).IsNull();
		await Assert.That(packages.Batch.ReviewFor("new")).IsNull();
	}

	[Test]
	public async Task Batch_resources_resolve_and_format_under_every_declared_locale()
	{
		var neutral = SharedResources.Manager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
		var keys = neutral.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key)
			.Where(k => k.StartsWith("PkgBatch", StringComparison.Ordinal)).ToList();
		await Assert.That(keys.Count).IsGreaterThan(30);
		foreach (var locale in PortalLocales.Codes)
		{
			var culture = CultureInfo.GetCultureInfo(locale);
			foreach (var key in keys)
			{
				var value = SharedResources.Manager.GetString(key, culture);
				await Assert.That(string.IsNullOrWhiteSpace(value)).IsFalse();
				_ = string.Format(culture, value!, "example", 1);
			}
		}
	}

	public new async ValueTask DisposeAsync()
	{
		packages.Dispose();
		client.Dispose();
		await base.DisposeAsync();
	}

	private sealed class BatchHandler : HttpMessageHandler
	{
		public List<PackageBatchPlanRequest> Plans { get; } = [];
		public int Applies { get; private set; }
		public int SingleApplies { get; private set; }
		public int PluginChanges { get; private set; }
		public bool BlockPluginOff { get; set; }
		public bool StructuredPluginBlocker { get; set; }
		public TaskCompletionSource? WaitForApply { get; set; }
		public TaskCompletionSource ApplyStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public List<string> ApplyTokens { get; } = [];
		public bool LoseFirstApplyResponse { get; set; }
		public PackageBatchRunState ApplyState { get; set; } = PackageBatchRunState.Completed;
		public List<string> ActualStateReads { get; } = [];
		public TaskCompletionSource? WaitForPlan { get; set; }
		public TaskCompletionSource? WaitForStatus { get; set; }
		public TaskCompletionSource StatusReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource StatusReadReturned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public bool StatusCancelled { get; private set; }
		public string StatusRunId { get; set; } = "run";
		public IReadOnlyList<PackageBatchStepProgress> StatusSteps { get; set; } = [];

		public PluginStatusDto? Plugin { get; set; }

		public Func<PackageBatchPlanRequest, PackageBatchPlanResponse> Plan { get; set; } = request =>
			new(request.Intents.Select(i => new PackageBatchStep(i.TargetId, i, "Requested")).ToList(), [], [], "review", DateTimeOffset.UtcNow.AddMinutes(5));

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (path == "/api/packages/remotes")
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { new PackageRemoteRecord("official", "https://example.com/packages.git", PackageRemoteTrust.Official, null) }) };
			if (path == "/api/packages/remotes/official/browse")
				return new(HttpStatusCode.OK)
				{
					Content = JsonContent.Create(new PackageRepoSnapshot("official", "https://example.com/packages.git", "abc123",
					[new("tools", "tools", "1.1.0", "Useful tools", [new("1.0.0", "tools/v1.0.0", "abc123")])]))
				};
			if (path == "/api/packages")
			{
				ActualStateReads.Add(path);
				return new(HttpStatusCode.OK) { Content = JsonContent.Create<IReadOnlyList<InstalledPackageDto>>([]) };
			}
			if (path == "/api/packages/plugins")
			{
				ActualStateReads.Add(path);
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(new PluginsResponse(Plugin is null ? [] : [Plugin], true, false)) };
			}
			if (path == "/api/packages/plugins/example/disable" && Plugin is { } plugin)
			{
				if (BlockPluginOff) return new(HttpStatusCode.Conflict)
				{
					Content = StructuredPluginBlocker ? JsonContent.Create(new PluginStateBlockers([], ["dependent-plugin"])) : new StringContent("The plugin state file changed")
				};
				PluginChanges++;
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(new PluginChangeResponse(plugin with { Enabled = false }, [], [])) };
			}
			if (path == "/api/packages/apply") SingleApplies++;
			if (request.RequestUri!.AbsolutePath == "/api/packages/batches/plan")
			{
				var body = (await request.Content!.ReadFromJsonAsync<PackageBatchPlanRequest>(cancellationToken))!;
				Plans.Add(body);
				if (WaitForPlan is { } wait) await wait.Task;
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(Plan(body)) };
			}
			if (request.Method == HttpMethod.Get && path.StartsWith("/api/packages/batches/", StringComparison.Ordinal) && WaitForStatus is { } status)
			{
				StatusReadStarted.TrySetResult();
				try { await status.Task.WaitAsync(cancellationToken); }
				catch (OperationCanceledException) { StatusCancelled = true; throw; }
				StatusReadReturned.TrySetResult();
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(new PackageBatchRunResponse(StatusRunId, PackageBatchRunState.Completed, StatusSteps)) };
			}
			if (request.RequestUri.AbsolutePath == "/api/packages/batches/apply")
			{
				Applies++;
				var apply = (await request.Content!.ReadFromJsonAsync<PackageBatchApplyRequest>(cancellationToken))!;
				ApplyTokens.Add(apply.ReviewToken);
				ApplyStarted.TrySetResult();
				if (WaitForApply is { } pending) await pending.Task;
				if (LoseFirstApplyResponse && Applies == 1) throw new HttpRequestException("Response lost after admission");
				return new(HttpStatusCode.OK) { Content = JsonContent.Create(new PackageBatchRunResponse("admitted", ApplyState, [])) };
			}
			return new(HttpStatusCode.Gone) { Content = new StringContent("Progress expired") };
		}
	}
}
