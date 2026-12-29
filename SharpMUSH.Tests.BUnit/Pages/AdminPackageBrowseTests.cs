using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Pages.Admin.Packages;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

public class AdminPackageBrowseTests : BunitContext
{
	private const string Repo = "https://example.com/packages.git";
	private readonly BrowseApiHandler api = new();
	private readonly HttpClient client;

	public AdminPackageBrowseTests()
	{
		client = new HttpClient(api) { BaseAddress = new Uri("https://localhost/") };
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(client);
		Services.AddMudServices().AddSingleton(factory)
			.AddSingleton(new PackagesAdminService(factory, new StubServerInfoService(true)))
			.AddEchoLocalizer();
		JSInterop.Mode = JSRuntimeMode.Loose;
		Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/packages/browse?remote=official");
	}

	[Test]
	[Arguments("1.0.0", Repo, "tools", false)]
	[Arguments("0.9.0", Repo, "tools", false)]
	[Arguments("1.0.0", "https://example.com/other.git", "tools", true)]
	[Arguments("1.0.0", Repo, "other-path", true)]
	public async Task Installed_id_shows_actual_version_and_origin_without_disabling_review(
		string version, string repo, string path, bool differentOrigin)
	{
		api.Installed = [Installed(version, repo, path)];
		var cut = RenderBrowse();
		await Assert.That(cut.Find(".lib-installed").TextContent).Contains($"PkgBrowseInstalled({version})");
		await Assert.That(cut.Markup.Contains("PkgBrowseInstalledOrigin")).IsEqualTo(differentOrigin);
		if (differentOrigin)
			await Assert.That(cut.Markup).Contains($"PkgBrowseInstalledOrigin({repo}, {path})");
		await cut.FindAll("button").Single(b => b.TextContent == "PkgReviewInstall").ClickAsync();
		await Assert.That(Services.GetRequiredService<NavigationManager>().Uri)
			.Contains("/admin/packages/review?remote=official&path=tools&version=1.0.0");
	}

	[Test]
	[Arguments(null, "PkgBatchQueueInstall")]
	[Arguments("1.0.0", "PkgBatchQueueReinstall")]
	[Arguments("0.9.0", "PkgBatchQueueChange(1.0.0)")]
	public async Task The_queue_button_says_what_queueing_does_to_an_installed_package(string? installed, string label)
	{
		api.Installed = installed is null ? [] : [Installed(installed, Repo, "tools")];
		var cut = RenderBrowse();
		await Assert.That(cut.Find(".lib-row .pkg-btn-primary").TextContent.Trim()).IsEqualTo(label);
	}

	[Test]
	public async Task Tile_sets_can_be_narrowed_down_by_scale()
	{
		api.Packages =
		[
			new("tools", "tools", "1.0.0", "Tools", [], Contents: PackageContents.Softcode),
			new("roads", "roads", "1.0.0", "Roads", [], Contents: PackageContents.TileMap) { Scales = [TileScales.Overworld, TileScales.District] },
			new("rooms", "rooms", "1.0.0", "Rooms", [], Contents: PackageContents.TileMap) { Scales = [TileScales.Room] },
		];
		var cut = RenderBrowse();
		await Assert.That(cut.FindAll(".lib-scales")).IsEmpty();
		await Assert.That(cut.FindAll(".lib-row")).Count().IsEqualTo(3);

		await cut.Find(".lib-chip--tilemap").ClickAsync();
		await Assert.That(cut.FindAll(".lib-scales .lib-chip").Select(chip => chip.TextContent))
			.IsEquivalentTo(["NavMapScaleAny", "NavMapScaleoverworld", "NavMapScaledistrict", "NavMapScaleroom"]);
		await Assert.That(cut.FindAll(".lib-row")).Count().IsEqualTo(2);

		await cut.FindAll(".lib-scales .lib-chip").Single(chip => chip.TextContent == "NavMapScaleroom").ClickAsync();
		await Assert.That(cut.Find(".lib-row").TextContent).Contains("rooms");
		await Assert.That(cut.FindAll(".lib-row")).Count().IsEqualTo(1);

		await cut.FindAll(".lib-chip").First(chip => chip.TextContent == "PkgBrowseAnyKind").ClickAsync();
		await Assert.That(cut.FindAll(".lib-row")).Count().IsEqualTo(3);
	}

	[Test]
	public async Task A_chosen_scale_is_dropped_when_the_packages_loaded_next_do_not_have_it()
	{
		PackageRepoEntry Tiles(string id, params string[] scales) => new(id, id, "1.0.0", id, [], Contents: PackageContents.TileMap) { Scales = scales };
		api.Packages = [Tiles("roads", TileScales.Overworld), Tiles("rooms", TileScales.Room)];
		var cut = RenderBrowse();
		await cut.Find(".lib-chip--tilemap").ClickAsync();
		await cut.FindAll(".lib-scales .lib-chip").Single(chip => chip.TextContent == "NavMapScaleroom").ClickAsync();

		await BrowseAgainAsync();
		await Assert.That(cut.FindAll(".lib-row")).Count().IsEqualTo(1).Because("the same packages keep the choice");

		api.Packages = [Tiles("stars", TileScales.Galactic)];
		await BrowseAgainAsync();
		await Assert.That(cut.FindAll(".lib-scales")).IsEmpty();
		await Assert.That(cut.Find(".lib-row").TextContent).Contains("stars");

		Task BrowseAgainAsync() => cut.FindAll("button").Single(button => button.TextContent.Trim() == "PkgRefreshAndBrowse").ClickAsync();
	}

	[Test]
	public async Task Needed_packages_are_marked_installed_or_missing()
	{
		api.Packages = [new("tools", "tools", "1.0.0", "Tools", [], DependsOn: ["dice", "plus-help"])];
		api.Installed = [Installed("1.0.0", Repo, "dice") with { Package = Installed("1.0.0", Repo, "dice").Package with { Id = "dice" } }];
		var cut = RenderBrowse();
		var needs = cut.FindAll(".lib-need").ToDictionary(n => n.TextContent.Trim());
		await Assert.That(needs.Keys).IsEquivalentTo(["dice", "plus-help"]);
		await Assert.That(needs["dice"].ClassList).DoesNotContain("lib-need--missing");
		await Assert.That(needs["plus-help"].ClassList).Contains("lib-need--missing");
		await Assert.That(needs["plus-help"].GetAttribute("title")).IsEqualTo("PkgBrowseNeedMissing(plus-help)");
	}

	[Test]
	public async Task Needed_packages_are_not_called_missing_when_the_installed_list_failed()
	{
		api.Packages = [new("tools", "tools", "1.0.0", "Tools", [], DependsOn: ["dice"])];
		api.FailInstalled = true;
		var cut = RenderBrowse();
		await Assert.That(cut.Find(".lib-need").ClassList).DoesNotContain("lib-need--missing");
	}

	[Test]
	[Arguments("tools")]
	[Arguments(null)]
	public async Task Uninstalled_and_unparseable_entries_have_no_installed_marker(string? packageId)
	{
		api.Installed = [Installed("1.0.0", Repo, "tools") with { Package = Installed("1.0.0", Repo, "tools").Package with { Id = packageId is null ? "tools" : "another-package" } }];
		api.PackageId = packageId;
		var cut = RenderBrowse();
		await Assert.That(cut.FindAll(".lib-installed")).IsEmpty();
		if (packageId is null)
			await Assert.That(cut.Markup).Contains("PkgManifestParseFailed");
	}

	[Test]
	public async Task Refresh_reloads_installed_state()
	{
		var cut = RenderBrowse();
		await Assert.That(cut.FindAll(".lib-installed")).IsEmpty();
		api.Installed = [Installed("0.9.0", Repo, "tools")];
		await cut.FindAll("button").Single(b => b.TextContent == "PkgRefreshAndBrowse").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".lib-installed"));
		await Assert.That(cut.Find(".lib-installed").TextContent).Contains("PkgBrowseInstalled(0.9.0)");
	}

	[Test]
	public async Task Installed_api_failure_clears_stale_markers_and_shows_status_warning()
	{
		api.Installed = [Installed("1.0.0", Repo, "tools")];
		var cut = RenderBrowse();
		api.FailInstalled = true;
		await cut.FindAll("button").Single(b => b.TextContent == "PkgRefreshAndBrowse").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".pkg-installed-warning"));
		await Assert.That(cut.FindAll(".lib-installed")).IsEmpty();
		await Assert.That(cut.Find(".pkg-installed-warning").TextContent).Contains("PkgBrowseInstalledUnavailable");
		await Assert.That(cut.Markup).Contains("Test installed status failure");
		await Assert.That(cut.Markup).Contains("PkgReviewInstall");
	}

	[Test]
	public async Task Queueing_a_bridge_queues_what_it_joins_that_is_neither_installed_nor_queued()
	{
		api.Packages =
		[
			new("sheet", "sheet", "1.0.0", "A sheet", [new("1.0.0", "sheet/v1.0.0", "abc123")], Category: "Game System", Subcategory: "Fate",
				DependsOn: ["dice"]),
			new("chargen", "chargen", "1.0.0", "Chargen", [new("1.0.0", "chargen/v1.0.0", "abc123")]),
			new("sheet-chargen", "sheet-chargen", "1.0.0", "Bridge", [new("1.0.0", "sheet-chargen/v1.0.0", "abc123")], Category: "Game System",
				Subcategory: "Fate", Bridge: true, DependsOn: ["sheet", "chargen"])
		];
		api.Catalogue = [new("dice", "dice", "1.0.0", "Dice", [])];
		api.Installed = [Installed("1.0.0", Repo, "chargen") with { Package = Installed("1.0.0", Repo, "chargen").Package with { Id = "chargen" } }];
		var cut = RenderBrowse();
		await cut.FindAll(".lib-addons-toggle").Single().ClickAsync();
		var bridge = cut.FindComponents<LibraryPackageRow>().Single(r => r.Instance.Entry.PackageId == "sheet-chargen");
		await bridge.InvokeAsync(() => bridge.Instance.OnQueue.InvokeAsync());
		var packages = Services.GetRequiredService<PackagesAdminService>();
		await Assert.That(packages.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["sheet-chargen", "sheet", "dice"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(packages.Batch.Intents.Single(i => i.TargetId == "sheet").Source?.Version).IsEqualTo("1.0.0");
		await Assert.That(packages.Batch.Intents.Single(i => i.TargetId == "dice").Source).IsEqualTo(new PackageBatchSource("bundled", "dice"))
			.Because("a dependency this remote does not list comes from the bundled catalogue");
		await Assert.That(cut.FindAll(".pkg-batch-meta").Select(meta => meta.QuerySelector("span")!.TextContent))
			.IsEquivalentTo(["PkgBatchRequestedChange", "PkgBatchNeededBy(sheet-chargen)", "PkgBatchNeededBy(sheet)"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>A package from one source names another source for what it needs, as a private map does for the library's tile sets.</summary>
	[Test]
	public async Task Queueing_a_package_queues_what_it_needs_from_the_other_sources_it_names()
	{
		api.Remotes = [.. api.Remotes, new("library", LibraryRepo, PackageRemoteTrust.Official, null)];
		api.Packages =
		[
			new("land", "land", "1.0.0", "A land", [], DependsOn: ["rooms", "roads", "walls"])
			{
				DependencySources = new Dictionary<string, PackageSourceHint>
				{
					["rooms"] = new(LibraryRepo, "rooms/", "main"),
					["roads"] = new("https://example.com/unknown.git", "roads/", null)
				}
			},
			new("rooms", "rooms", "0.1.0", "A copy in the wrong place", [])
		];
		api.Library = [new("rooms", "rooms", "2.1.0", "Rooms", [new("2.0.0", "rooms/v2.0.0", "abc123")]), new("roads", "roads", "1.0.0", "Not where land says", [])];
		api.Catalogue = [new("roads", "roads", "1.0.0", "Roads", [])];
		api.Installed = [Installed("1.0.0", Repo, "walls") with { Package = Installed("1.0.0", Repo, "walls").Package with { Id = "walls" } }];
		var cut = RenderBrowse();
		await QueueAsync(cut, "land");

		var batch = Services.GetRequiredService<PackagesAdminService>().Batch;
		await Assert.That(batch.Intents.Select(i => i.Source)).IsEquivalentTo(new PackageBatchSource?[]
			{ new("official", "land"), new("library", "rooms", "2.0.0"), new("bundled", "roads") }, TUnit.Assertions.Enums.CollectionOrdering.Matching);

		batch.Remove(batch.Intents[0].ClientIntentId!);
		await Assert.That(batch.Intents).IsEmpty().Because("nothing in the queue needs them any more");
	}

	[Test]
	public async Task A_needed_package_stays_queued_while_another_package_needs_it_or_somebody_asked_for_it()
	{
		api.Packages =
		[
			new("east", "east", "1.0.0", "East", [], DependsOn: ["tiles", "dice"]), new("west", "west", "1.0.0", "West", [], DependsOn: ["tiles", "dice"]),
			new("tiles", "tiles", "1.0.0", "Tiles", []), new("dice", "dice", "1.0.0", "Dice", [])
		];
		var cut = RenderBrowse();
		await QueueAsync(cut, "dice");
		await QueueAsync(cut, "east");
		await QueueAsync(cut, "west");
		var batch = Services.GetRequiredService<PackagesAdminService>().Batch;
		await Assert.That(batch.NeededBy(Id("tiles"))).IsEquivalentTo(["east", "west"]);

		batch.Remove(Id("east"));
		await Assert.That(batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["dice", "tiles", "west"]);
		batch.Remove(Id("west"));
		await Assert.That(batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["dice"]);

		string Id(string package) => batch.Intents.Single(i => i.TargetId == package).ClientIntentId!;
	}

	private const string LibraryRepo = "https://example.com/library.git";

	private static async Task QueueAsync(IRenderedComponent<AdminPackageBrowse> cut, string package)
	{
		var row = cut.FindComponents<LibraryPackageRow>().Single(r => r.Instance.Entry.PackageId == package);
		await row.InvokeAsync(() => row.Instance.OnQueue.InvokeAsync());
	}

	[Test]
	public async Task A_bridge_keeps_its_kinds_icon_with_a_bridge_badge()
	{
		api.Packages =
		[
			new("sheet", "sheet", "1.0.0", "A sheet", []),
			new("sheet-help", "sheet-help", "1.0.0", "Bridge", [], Bridge: true, DependsOn: ["sheet", "plus-help"])
		];
		var cut = RenderBrowse();
		await cut.FindAll(".lib-addons-toggle").Single().ClickAsync();

		var rows = cut.FindComponents<LibraryPackageRow>().ToDictionary(r => r.Instance.Entry.PackageId!);
		await Assert.That(rows["sheet-help"].Find(".pkg-row-icon").ClassList).Contains("pkg-kind-softcode");
		await Assert.That(rows["sheet-help"].FindAll(".pkg-row-bridge")).Count().IsEqualTo(1);
		await Assert.That(rows["sheet-help"].Find(".pkg-row-icon-wrap").GetAttribute("title")).StartsWith("PkgKindBridgeOf(");
		await Assert.That(rows["sheet"].FindAll(".pkg-row-bridge")).IsEmpty();
	}

	[Test]
	public async Task The_dependency_graph_draws_the_listed_packages_with_what_they_need()
	{
		api.Packages =
		[
			new("sheet", "sheet", "1.0.0", "A sheet", [], Title: "Fate sheet", DependsOn: ["dice"]),
			new("sheet-help", "sheet-help", "1.0.0", "Bridge", [], Bridge: true, DependsOn: ["sheet", "plus-help"]),
			new("tools", "tools", "1.0.0", "Tools", [])
		];
		api.Installed = [Installed("1.0.0", Repo, "dice") with { Package = Installed("1.0.0", Repo, "dice").Package with { Id = "dice" } }];
		var cut = RenderBrowse();

		await cut.FindAll(".lib-views .lib-chip")[1].ClickAsync();

		var graph = cut.FindComponent<PackageGraph>().Instance;
		await Assert.That(graph.Nodes.Select(n => (n.Id, n.State, n.Bridge))).IsEquivalentTo(new[]
		{
			("sheet", PackageGraphState.Available, false),
			("sheet-help", PackageGraphState.Available, true),
			("tools", PackageGraphState.Available, false),
			("dice", PackageGraphState.Installed, false),
			("plus-help", PackageGraphState.Missing, false),
		});
		await Assert.That(cut.FindAll(".lib-row")).IsEmpty().Because("the graph replaces the list");
		await Assert.That(cut.Find(".pkg-graph-node[aria-label^='PkgGraphNodeLabel(Fate sheet,']").ClassList).Contains("pkg-graph-node--available");

		await cut.Find("input[name=library-search]").InputAsync("help");
		await Assert.That(cut.FindComponent<PackageGraph>().Instance.Nodes.Select(n => n.Id).Order())
			.IsEquivalentTo(new[] { "dice", "plus-help", "sheet", "sheet-help" }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("a filtered graph keeps what its packages need");
	}

	[Test]
	public async Task Remote_failure_stays_visible_until_successful_retry()
	{
		api.FailRemotes = true;
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageBrowse>());
		var cut = host.FindComponent<AdminPackageBrowse>();
		cut.WaitForAssertion(() => cut.Find(".pkg-remotes-error"));
		await Assert.That(cut.FindAll(".lib-row")).IsEmpty();
		api.FailRemotes = false;
		await cut.Find(".pkg-remotes-retry").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".lib-row"));
		await Assert.That(cut.FindAll(".pkg-remotes-error")).IsEmpty();
	}

	[Test]
	public async Task Remote_management_failures_stop_loading_and_retry_each_source()
	{
		api.FailRemotes = true;
		api.FailCommunity = true;
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageRemotes>());
		var cut = host.FindComponent<AdminPackageRemotes>();
		cut.WaitForAssertion(() => cut.Find(".pkg-community-error"));
		await Assert.That(cut.FindAll(".pkg-remotes-error")).Count().IsEqualTo(1);
		await Assert.That(cut.Markup).DoesNotContain("PkgNoCommunityRepos");
		api.FailRemotes = false;
		api.FailCommunity = false;
		await cut.Find(".pkg-remotes-retry").ClickAsync();
		await cut.Find(".pkg-community-retry").ClickAsync();
		await Assert.That(cut.FindAll(".pkg-remotes-error, .pkg-community-error")).IsEmpty();
		await Assert.That(cut.Find(".pkg-remotes-table").TextContent).Contains("official");
		await Assert.That(cut.Markup).Contains("PkgNoCommunityRepos");
	}

	[Test]
	public async Task The_remotes_show_while_the_community_directory_is_still_loading()
	{
		api.CommunityHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var cut = RenderRemotes();
		await Assert.That(cut.Find(".pkg-remotes-table").TextContent).Contains("official");
		await Assert.That(cut.Markup).DoesNotContain("PkgNoCommunityRepos");

		api.CommunityHeld.SetResult();
		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("PkgNoCommunityRepos"))
				throw new InvalidOperationException("community directory not shown yet");
		});
	}

	[Test]
	public async Task A_remote_without_a_token_reads_as_public()
	{
		var cut = RenderRemotes();
		await Assert.That(cut.Find(".pkg-remote-access").TextContent).Contains("PkgAccessPublic");
	}

	[Test]
	public async Task A_remote_whose_sign_in_could_not_be_read_is_not_called_public()
	{
		api.FailTokens = true;
		var cut = RenderRemotes();
		await Assert.That(cut.Find(".pkg-remote-access").TextContent).Contains("PkgAccessUnknown");
		await Assert.That(cut.Markup).DoesNotContain("PkgAccessPublic");

		await cut.Find(".pkg-token-edit").ClickAsync();
		await Assert.That(cut.FindAll(".pkg-token-remove")).Count().IsEqualTo(1);
	}

	[Test]
	public async Task A_remote_with_a_token_says_since_when_and_names_its_secret()
	{
		api.Tokens = [new("official", "packages.remote.official", SecretSource.Stored, null, new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero))];
		var cut = RenderRemotes();
		var access = cut.Find(".pkg-remote-access .pkg-access");
		await Assert.That(access.TextContent).Contains("PkgAccessTokenSince(2026-12-03)");
		await Assert.That(access.GetAttribute("title")).IsEqualTo("PkgAccessTokenSecret(packages.remote.official)");
	}

	[Test]
	public async Task Saving_a_token_sends_it_once_and_reads_the_remote_straight_away()
	{
		var cut = RenderRemotes();
		await cut.Find(".pkg-token-edit").ClickAsync();
		await cut.Find(".pkg-token-value input").InputAsync("github_pat_11SECRET");
		await cut.Find(".pkg-token-save").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".pkg-remote-check"));
		await Assert.That(api.SavedToken).IsEqualTo("github_pat_11SECRET");
		await Assert.That(cut.Find(".pkg-remote-check").TextContent).Contains("PkgTokenChecked(official, 1)");
		await Assert.That(cut.Markup).DoesNotContain("github_pat_11SECRET");
		await Assert.That(cut.FindAll(".pkg-token-editor")).IsEmpty();
	}

	[Test]
	public async Task A_token_the_remote_refuses_says_why_beside_the_list()
	{
		api.BrowseFailure = "Remote 'official' (https://example.com/packages.git): the access token was refused.";
		var cut = RenderRemotes();
		await cut.Find(".pkg-token-edit").ClickAsync();
		await cut.Find(".pkg-token-value input").InputAsync("github_pat_11EXPIRED");
		await cut.Find(".pkg-token-save").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".pkg-remote-check"));
		await Assert.That(cut.Find(".pkg-remote-check").TextContent).Contains("the access token was refused");
		await Assert.That(cut.Find(".pkg-remote-check").ClassList).Contains("mud-alert-text-error");
	}

	private IRenderedComponent<AdminPackageRemotes> RenderRemotes()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageRemotes>());
		var cut = host.FindComponent<AdminPackageRemotes>();
		cut.WaitForAssertion(() => cut.Find(".pkg-remotes-table"));
		return cut;
	}

	[After(Test)]
	public void DisposeClient() => client.Dispose();

	[Test]
	[Arguments(0, null)]
	[Arguments(1, "PkgNoReleaseTagsSome")]
	[Arguments(2, "PkgNoReleaseTags")]
	public async Task Missing_release_tags_are_said_once_above_the_lists(int untagged, string? note)
	{
		PackageVersionTag[] tags = [new("1.0.0", "v1.0.0", "abc123")];
		api.Packages = [new("a", "a", "1.0.0", "A", untagged > 0 ? [] : tags), new("b", "b", "1.0.0", "B", untagged > 1 ? [] : tags)];
		var cut = RenderBrowse();
		var notes = cut.FindAll("#lib-untagged");
		await Assert.That(notes.Count).IsEqualTo(note is null ? 0 : 1);
		if (note is not null)
			await Assert.That(notes[0].TextContent.Trim()).IsEqualTo(note);
		foreach (var row in cut.FindAll(".lib-row"))
			await Assert.That(row.TextContent).DoesNotContain("PkgNoReleaseTags");
	}

	[Test]
	public async Task A_row_leads_with_its_name_and_description_and_keeps_the_rest_under_details()
	{
		api.Packages = [new("tools", "tools", "1.1.0", "Useful tools", [new("1.0.0", "tools/v1.0.0", "abc123")], Title: "Tools")];
		var cut = RenderBrowse();
		var row = cut.Find(".lib-row .pkg-row");
		await Assert.That(row.QuerySelector(".pkg-row-head .pkg-row-name")!.TextContent).IsEqualTo("Tools");
		await Assert.That(row.QuerySelector(".pkg-row-desc")!.TextContent).IsEqualTo("Useful tools");
		var details = row.QuerySelector("details.pkg-row-details")!;
		await Assert.That(details.HasAttribute("open")).IsFalse();
		await Assert.That(details.QuerySelector(".pkg-row-id")!.TextContent).IsEqualTo("tools");
		await Assert.That(details.TextContent).Contains("v1.1.0");
		await Assert.That(row.QuerySelector(".pkg-row-head")!.TextContent).DoesNotContain("v1.1.0");
		await Assert.That(row.QuerySelectorAll(".pkg-row-actions button[aria-label^='PkgShowReadme']")).IsEmpty();
		await Assert.That(row.QuerySelector(".pkg-row-actions button[aria-label='NavRowMore(Tools)']")).IsNotNull();
	}

	/// <summary>With several remotes and none named in the address, the official library starts selected.</summary>
	[Test]
	public async Task Without_a_remote_in_the_address_the_official_library_is_selected()
	{
		api.Remotes =
		[
			new("bundled", "bundled:sharpmush", PackageRemoteTrust.Official, null),
			new("mine", "https://example.com/mine.git", PackageRemoteTrust.Community, null),
			new("official", OfficialPackageRemote.Url, PackageRemoteTrust.Official, null)
		];
		Services.GetRequiredService<NavigationManager>().NavigateTo("/admin/packages/browse");
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageBrowse>());
		var cut = host.FindComponent<AdminPackageBrowse>();
		var browse = cut.WaitForElement("button.pkg-btn-primary");
		await Assert.That(browse.HasAttribute("disabled")).IsFalse();
		await browse.ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".lib-row"));
	}

	private IRenderedComponent<AdminPackageBrowse> RenderBrowse()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageBrowse>());
		var cut = host.FindComponent<AdminPackageBrowse>();
		cut.WaitForAssertion(() => cut.Find(".lib-row"));
		return cut;
	}

	private static InstalledPackageDto Installed(string version, string repo, string path) =>
		new(new InstalledPackageRecord("tools", version, repo, path, "abc123", null, DateTimeOffset.UtcNow, 1), 0, 0, []);

	private sealed class BrowseApiHandler : HttpMessageHandler
	{
		public IReadOnlyList<InstalledPackageDto> Installed { get; set; } = [];
		public bool FailInstalled { get; set; }
		public bool FailRemotes { get; set; }
		public bool FailCommunity { get; set; }
		public bool FailTokens { get; set; }

		/// <summary>When set, the community directory answers only once this completes.</summary>
		public TaskCompletionSource? CommunityHeld { get; set; }
		public string? PackageId { get; set; } = "tools";
		public IReadOnlyList<PackageRepoEntry>? Packages { get; set; }
		public IReadOnlyList<PackageRepoEntry> Catalogue { get; set; } = [];
		public IReadOnlyList<PackageRepoEntry> Library { get; set; } = [];
		public IReadOnlyList<PackageRemoteRecord> Remotes { get; set; } = [new("official", Repo, PackageRemoteTrust.Official, null)];
		public IReadOnlyList<RemoteTokenStatus> Tokens { get; set; } = [];
		public string? SavedToken { get; private set; }
		public string? BrowseFailure { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			if (CommunityHeld is { } held)
			{
				// Every answer arrives later than the page asks, as over a network, so the page renders in between.
				await Task.Yield();
				if (path == "/api/packages/community")
					await held.Task.WaitAsync(cancellationToken);
			}
			if (request.Method == HttpMethod.Put && path == "/api/packages/remotes/official/token")
			{
				SavedToken = (await request.Content!.ReadFromJsonAsync<RemoteTokenRequest>(cancellationToken))!.Value;
				var status = new RemoteTokenStatus("official", "packages.remote.official", SecretSource.Stored, null, new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero));
				Tokens = [status];
				return Json(status);
			}

			return path switch
			{
				"/api/packages/remotes/tokens" when FailTokens => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
				"/api/packages/remotes/tokens" => Json(Tokens),
				"/api/packages/remotes/official/browse" when BrowseFailure is { } failure =>
					new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent(failure) },
				"/api/packages/community" when FailCommunity => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
				"/api/packages/community" => Json(new CommunityReposResponse([], [])),
				"/api/packages/remotes" when FailRemotes => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
				"/api/packages/remotes" => Json(Remotes),
				"/api/packages/remotes/official/browse" => Json(new PackageRepoSnapshot("official", Repo, "abc123",
					Packages ?? [new("tools", PackageId, "1.1.0", "Useful tools", [new("1.0.0", "tools/v1.0.0", "abc123")])])),
				"/api/packages/remotes/library/browse" => Json(new PackageRepoSnapshot("library", LibraryRepo, "abc123", Library)),
				"/api/packages/remotes/bundled/browse" => Json(new PackageRepoSnapshot("bundled", "bundled", "abc123", Catalogue)),
				"/api/packages" when FailInstalled => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
				{ Content = new StringContent("Test installed status failure") },
				"/api/packages" => Json(Installed),
				_ => new HttpResponseMessage(HttpStatusCode.NotFound)
			};
		}

		private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
	}
}
