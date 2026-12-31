using System.Net;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

internal sealed class AdminPackagesApiHandler : HttpMessageHandler
{
	public bool FailInstalled { get; set; }

	/// <summary>Also lists an installed layout style package, <c>layout-gazette</c>.</summary>
	public bool WithLayoutStylePackage { get; set; }

	/// <summary>What <c>api/packages/{id}/update</c> answers, by package; a package not listed gets a 502.</summary>
	public Dictionary<string, PackageUpdateInfo> Updates { get; } = new(StringComparer.Ordinal);

	/// <summary>Holds the update answer of a package listed here until its source completes.</summary>
	public Dictionary<string, TaskCompletionSource> HeldUpdates { get; } = new(StringComparer.Ordinal);

	/// <summary>Also lists an installed theme style package, <c>gentle-motion</c>, whose motion choice the Dusk theme uses.</summary>
	public bool WithThemeStylePackage { get; set; }

	/// <summary>Whether <c>api/themes</c> fails, as a server that cannot read its themes answers.</summary>
	public bool ThemesFail { get; set; }

	/// <summary>The orders the page asked for, by slot.</summary>
	public List<(string Slot, IReadOnlyList<string> Packages)> Orders { get; } = [];

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		=> await AnswerAsync(request, cancellationToken);

	private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		if (request.Method == HttpMethod.Put && path.StartsWith("api/packages/slots/", StringComparison.Ordinal) && path.EndsWith("/order", StringComparison.Ordinal))
		{
			var slot = Uri.UnescapeDataString(path["api/packages/slots/".Length..^"/order".Length]);
			var packages = await request.Content!.ReadFromJsonAsync<List<string>>(cancellationToken) ?? [];
			Orders.Add((slot, packages));
			return new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new PackageSlotOrderResult(slot, packages, []))
			};
		}

		return await SendOtherAsync(request, path);
	}

	private async Task<HttpResponseMessage> UpdateAnswerAsync(string id)
	{
		if (HeldUpdates.TryGetValue(id, out var held)) await held.Task;
		return Updates.TryGetValue(id, out var update)
			? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(update) }
			: new HttpResponseMessage(HttpStatusCode.BadGateway);
	}

	private Task<HttpResponseMessage> SendOtherAsync(HttpRequestMessage request, string path)
	{

		if (request.Method == HttpMethod.Get && path == "api/packages")
		{
			if (FailInstalled) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
			var installed = new List<InstalledPackageDto>
			{
				new(
					new InstalledPackageRecord(
						"who-where",
						"1.2.0",
						"https://example.com/who-where.git",
						null,
						"abc123",
						null,
						DateTimeOffset.UtcNow,
						1),
					ManagedAttributeCount: 3,
					ObjectCount: 2,
					Dependents: []),
				new(
					new InstalledPackageRecord("plus-help", "1.0.0", "https://example.com/help.git", null, "abc123", null, DateTimeOffset.UtcNow, 1),
					ManagedAttributeCount: 1,
					ObjectCount: 1,
					Dependents: ["who-where"],
					Title: "+help")
			};
			if (WithLayoutStylePackage)
			{
				installed.Add(new(
					new InstalledPackageRecord("layout-gazette", "1.1.0", "https://example.com/layouts.git", null, "abc123", null,
						DateTimeOffset.UtcNow, 2, Kind: PackageKind.LayoutStyle),
					ManagedAttributeCount: 0,
					ObjectCount: 0,
					Dependents: []));
			}

			if (WithThemeStylePackage)
			{
				installed.Add(new(
					new InstalledPackageRecord("gentle-motion", "1.0.0", "https://example.com/styles.git", null, "abc123", null,
						DateTimeOffset.UtcNow, 1, Kind: PackageKind.ThemeStyle),
					ManagedAttributeCount: 0,
					ObjectCount: 0,
					Dependents: []));
			}

			var okResponse = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create<IReadOnlyList<InstalledPackageDto>>(installed)
			};
			return Task.FromResult(okResponse);
		}

		if (request.Method == HttpMethod.Get && path.StartsWith("api/packages/", StringComparison.Ordinal) && path.EndsWith("/update", StringComparison.Ordinal))
		{
			var id = Uri.UnescapeDataString(path["api/packages/".Length..^"/update".Length]);
			return UpdateAnswerAsync(id);
		}

		if (request.Method == HttpMethod.Get && path == "api/themes")
		{
			if (ThemesFail)
			{
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
			}

			var phosphor = BuiltInThemes.Phosphor;
			var response = new PortalThemesResponse([
				phosphor,
				new PortalTheme("dusk", "Dusk", true, true, new Dictionary<string, string>(phosphor.Tokens) { [ThemeStyles.Motion] = "gentle-motion/sway" }),
				new PortalTheme("dawn", "Dawn", false, true, BuiltInThemes.Daylight.Tokens)
			], "phosphor", "daylight")
			{
				StyleChoices = [new ThemeStyleChoice("motion", "sway", "Sway", "gentle-motion")]
			};
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) });
		}

		if (request.Method == HttpMethod.Get && path == "api/packages/remotes")
		{
			IReadOnlyList<PackageRemoteRecord> remotes =
			[
				new(BundledPackageSource.RemoteName, BundledPackageSource.SourceRepo, PackageRemoteTrust.Official, null),
				new("who", "https://example.com/who-where.git", PackageRemoteTrust.Official, null)
			];
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(remotes) });
		}

		if (request.Method == HttpMethod.Get && path == "api/packages/slots")
		{
			IReadOnlyList<PackageSlotView> slots =
			[
				new("board/card", "board", PackageSlotKind.Pipeline, PackageSlotForm.Attribute, "1.1.0", "%0 is the card.",
					"#12:1765200000", "SLOT`CARD", null, null,
				[
					new("pins", PackageSlotForm.Attribute, "marks", "TRANSFORM`CARD", null, []),
					new("stamps", PackageSlotForm.Attribute, "marks", "TRANSFORM`CARD`STAMP", null, ["pins"]),
					new("seal", PackageSlotForm.Attribute, "wax", "TRANSFORM`CARD", null, [])
				]),
				new("engine/object", "engine", PackageSlotKind.Listener, PackageSlotForm.Type, "4.0.0", "Told when an object is created.",
					null, null, "SharpMUSH.Library.Plugins.IObjectLifecycleHook", null, [])
			];
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(slots) });
		}

		if (request.Method == HttpMethod.Get && path == "api/packages/plugins")
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new PluginsResponse([], true, false)) });

		if (request.Method == HttpMethod.Get && path.StartsWith("api/packages/", StringComparison.Ordinal) && path.EndsWith("/revisions", StringComparison.Ordinal))
		{
			IReadOnlyList<RevisionDto> revisions =
			[
				new(2, "Upgrade", "1.1.0", "def456", DateTimeOffset.UnixEpoch.AddDays(1)),
				new(1, "Install", "1.0.0", "abc123", DateTimeOffset.UnixEpoch),
			];
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(revisions) });
		}

		if (request.Method == HttpMethod.Get && path == "api/packages/who-where/readme")
		{
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new ReadmeResponse("# who-where", "<h1>who-where readme</h1>"))
			});
		}

		var notFoundResponse = new HttpResponseMessage(HttpStatusCode.NotFound);
		return Task.FromResult(notFoundResponse);
	}
}

file static class AdminPackagesTestServices
{
	public static HttpClient AddAdminPackagesTestServices(this BunitContext ctx, AdminPackagesApiHandler? handler = null)
	{
		var apiClient = new HttpClient(handler ?? new AdminPackagesApiHandler())
		{
			BaseAddress = new Uri("https://localhost:8081/")
		};

		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(apiClient);

		ctx.Services
			.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(sp => new PackagesAdminService(sp.GetRequiredService<IHttpClientFactory>(),
				new StubServerInfoService(guestsEnabled: true)))
			.AddSingleton<PortalThemesAdminService>()
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();

		ctx.JSInterop.Mode = JSRuntimeMode.Loose;
		return apiClient;
	}
}

/// <summary>
/// Razor reads <c>v@p.Package.Version</c> as an email address, not a code transition, so
/// AdminPackages.razor has to spell it <c>v@(p.Package.Version)</c>.
/// </summary>
public class AdminPackagesPageTests : BunitContext, IAsyncDisposable
{
	private readonly HttpClient ownedHttpClient;
	private readonly AdminPackagesApiHandler api = new();
	private BunitAuthorizationContext Auth { get; }

	public AdminPackagesPageTests()
	{
		Auth = this.AddAuthorization();
		Auth.SetAuthorized("headwiz");
		Auth.SetPolicies(PortalPermission.PackagesAdmin);
		ownedHttpClient = this.AddAdminPackagesTestServices(api);
	}

	[TUnit.Core.Test]
	public async Task Successful_plugin_inventory_remains_accessible_when_softcode_inventory_fails()
	{
		api.FailInstalled = true;
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-installed-error"));
		await host.FindAll(".pkg-tab").Single(button => button.TextContent.Contains("PkgPlugins")).ClickAsync();
		await Assert.That(host.Markup).Contains("PkgNoPlugins");
		await Assert.That(host.FindAll(".pkg-installed-error")).IsEmpty();
		await host.FindAll(".pkg-tab").Single(button => button.TextContent.Contains("PkgInstalled")).ClickAsync();
		await Assert.That(host.FindAll(".pkg-installed-error")).Count().IsEqualTo(1);
	}

	[TUnit.Core.Test]
	public async Task Failed_inventory_is_not_reported_as_no_installed_packages_and_can_retry()
	{
		api.FailInstalled = true;
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-installed-error"));
		await Assert.That(host.Markup).DoesNotContain("PkgNoneInstalled");
		api.FailInstalled = false;
		await host.Find(".pkg-installed-retry").ClickAsync();
		host.WaitForAssertion(() => host.Find(".pkg-row"));
		await Assert.That(host.FindAll(".pkg-installed-error")).IsEmpty();
	}

	[TUnit.Core.Test]
	public async Task Installed_view_exposes_the_shared_change_queue()
	{
		var host = Render<MudHarness>(p => p
			.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		await Assert.That(host.Markup).Contains("PkgBatchQueue");
	}

	[TUnit.Core.Test]
	public async Task Browse_and_installed_views_share_editable_intents_without_duplicate_targets()
	{
		var service = Services.GetRequiredService<PackagesAdminService>();
		service.Batch.Queue(new("who-where", PackageBatchAction.Uninstall));
		service.Batch.Queue(new("WHO-WHERE", PackageBatchAction.Install, new("official", "apps/who", "2.0")));
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		await Assert.That(service.Batch.Intents.Count).IsEqualTo(1);
		await Assert.That(host.Markup).Contains("apps/who");
		await host.Find("button[aria-label='PkgBatchRemoveNamed(WHO-WHERE)']").ClickAsync();
		await Assert.That(service.Batch.Intents.Count).IsEqualTo(0);
		await Assert.That(host.Markup).Contains("PkgBatchEmpty");
	}

	[TUnit.Core.Test]
	public async Task Opening_the_page_checks_every_installed_package_for_an_update()
	{
		api.Updates["who-where"] = new("1.2.0", "1.3.0", "def456", UpdateAvailable: true, PathChangedAtHead: false, InstalledTagMoved: false);
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());

		host.WaitForAssertion(() =>
		{
			if (host.FindAll("[data-stat='updates'] .adm-stat-sub").SingleOrDefault()?.TextContent != "PkgUpdatesNotChecked(1)")
				throw new InvalidOperationException("update checks not finished yet");
		});
		await Assert.That(host.Find("[data-stat='updates'] .adm-stat-value").TextContent).IsEqualTo("1");
		await Assert.That(host.Find("[data-stat='updates']").ClassList).Contains("adm-stat--warn");
		await Assert.That(host.Markup).Contains("PkgVersionAvailable(1.3.0)");

		await host.FindAll(".pkg-tab").Single(button => button.TextContent.Contains("PkgUpdates")).ClickAsync();
		await Assert.That(host.FindAll(".pkg-row").Count).IsEqualTo(1);
		await Assert.That(host.Find(".pkg-row").TextContent).Contains("who-where");
	}

	[TUnit.Core.Test]
	public async Task Check_for_updates_asks_every_package_again()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() =>
		{
			if (host.FindAll("[data-stat='updates'] .adm-stat-sub").SingleOrDefault()?.TextContent != "PkgUpdatesNotChecked(2)")
				throw new InvalidOperationException("first checks not finished yet");
		});

		api.Updates["plus-help"] = new("1.0.0", "1.1.0", "def456", UpdateAvailable: true, PathChangedAtHead: false, InstalledTagMoved: false);
		api.Updates["who-where"] = new("1.2.0", "1.2.0", "abc123", UpdateAvailable: false, PathChangedAtHead: false, InstalledTagMoved: false);
		await host.FindAll("button").Single(button => button.TextContent.Contains("PkgCheckAll")).ClickAsync();

		host.WaitForAssertion(() =>
		{
			if (host.Find("[data-stat='updates'] .adm-stat-value").TextContent != "1")
				throw new InvalidOperationException("second checks not finished yet");
		});
		await Assert.That(host.FindAll("[data-stat='updates'] .adm-stat-sub")).IsEmpty();
		await Assert.That(host.Find("[data-stat='updates']").ClassList).DoesNotContain("adm-stat--warn");
	}

	[TUnit.Core.Test]
	public async Task Running_checks_show_a_spinner_on_the_header_button_and_on_each_row_still_waiting()
	{
		api.Updates["plus-help"] = new("1.0.0", "1.0.0", "abc123", UpdateAvailable: false, PathChangedAtHead: false, InstalledTagMoved: false);
		var help = api.HeldUpdates["plus-help"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var who = api.HeldUpdates["who-where"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());

		WaitForBusyRows(2);
		await Assert.That(CheckAllIsBusy()).IsTrue();

		help.SetResult();
		WaitForBusyRows(1);
		await Assert.That(host.FindAll(".pkg-row-check").Count).IsEqualTo(1);
		await Assert.That(CheckAllIsBusy()).IsTrue();

		// A check that fails hands its row the button back.
		who.SetResult();
		WaitForBusyRows(0);
		await Assert.That(CheckAllIsBusy()).IsFalse();
		await Assert.That(host.Find(".pkg-row-check").HasAttribute("disabled")).IsFalse();

		// The row's own Check spins on that row, not on the page's button.
		var again = api.HeldUpdates["who-where"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var pressed = host.InvokeAsync(() => host.Find(".pkg-row-check").ClickAsync());
		WaitForBusyRows(1);
		await Assert.That(CheckAllIsBusy()).IsFalse();
		again.SetResult();
		await pressed;
		WaitForBusyRows(0);

		bool CheckAllIsBusy()
		{
			var button = host.FindAll("button").Single(b => b.TextContent.Contains("PkgCheckAll"));
			return button.GetAttribute("aria-busy") == "true" && button.QuerySelector(".mud-progress-circular") is not null;
		}

		void WaitForBusyRows(int count) => host.WaitForAssertion(() =>
		{
			if (host.FindAll(".pkg-row").Count != 2
				|| host.FindAll(".pkg-row-check[aria-busy='true'][disabled] .mud-progress-circular").Count != count)
				throw new InvalidOperationException($"not {count} rows checking yet");
		});
	}

	[TUnit.Core.Test]
	public async Task A_row_with_a_newer_release_queues_it_from_the_remote_it_came_from()
	{
		api.Updates["who-where"] = new("1.2.0", "1.3.0", "def456", UpdateAvailable: true, PathChangedAtHead: true, InstalledTagMoved: false);
		var service = Services.GetRequiredService<PackagesAdminService>();
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-row-update"));

		// who-where sits at its repository's root, so the update is queued from the root. The newer release already says
		// the branch moved on.
		await Assert.That(host.Markup).DoesNotContain("PkgDevDrift");
		await Assert.That(host.Find(".pkg-row-update").TextContent.Trim()).IsEqualTo("PkgQueueUpdate(1.3.0)");

		await host.Find(".pkg-row-update").ClickAsync();
		var intent = service.Batch.Intents.Single();
		await Assert.That(intent.TargetId).IsEqualTo("who-where");
		await Assert.That(intent.Action).IsEqualTo(PackageBatchAction.Install);
		await Assert.That(intent.Source).IsEqualTo(new PackageBatchSource("who", "", "1.3.0"));
		await Assert.That(host.Find(".pkg-row-update").TextContent.Trim()).IsEqualTo("PkgUpdateQueued(1.3.0)");
		await Assert.That(host.Find(".pkg-row-update").HasAttribute("disabled")).IsTrue();

		// Taking it out of the queue, as the queue's own remove button does, offers it again.
		service.Batch.Remove(intent.ClientIntentId!);
		host.WaitForAssertion(() =>
		{
			if (host.Find(".pkg-row-update").HasAttribute("disabled"))
				throw new InvalidOperationException("row still shows the update queued");
		});
		await Assert.That(host.Find(".pkg-row-update").TextContent.Trim()).IsEqualTo("PkgQueueUpdate(1.3.0)");
	}

	[TUnit.Core.Test]
	public async Task Update_all_queues_every_newer_release_and_opens_the_review()
	{
		api.Updates["who-where"] = new("1.2.0", "1.3.0", "def456", UpdateAvailable: true, PathChangedAtHead: false, InstalledTagMoved: false);
		// No remote serves help.git any more, so there is nowhere to update it from.
		api.Updates["plus-help"] = new("1.0.0", "1.1.0", "def456", UpdateAvailable: true, PathChangedAtHead: false, InstalledTagMoved: false);
		var service = Services.GetRequiredService<PackagesAdminService>();
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-row-update"));

		await host.FindAll("button").Single(button => button.TextContent.Contains("PkgUpdateAll")).ClickAsync();

		await Assert.That(service.Batch.Intents.Select(i => i.TargetId)).IsEquivalentTo(["who-where"]);
		await Assert.That(Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri)
			.EndsWith("/admin/packages/batch");
	}

	[TUnit.Core.Test]
	public async Task Says_once_why_newer_bundled_versions_could_not_be_looked_up()
	{
		api.Updates["who-where"] = new("1.2.0", "1.2.0", null, false, false, false) { SourceProblem = "github.com answered 502." };
		api.Updates["plus-help"] = new("1.0.0", "1.0.0", null, false, false, false) { SourceProblem = "github.com answered 502." };

		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-source-problem"));

		await Assert.That(host.FindAll(".pkg-source-problem").Count).IsEqualTo(1);
		await Assert.That(host.Find(".pkg-source-problem").TextContent).Contains("github.com answered 502.");
	}

	[TUnit.Core.Test]
	public async Task RendersInstalledVersion_NotTheLiteralExpressionText()
	{
		var host = Render<MudHarness>(p => p
			.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		var cut = host.FindComponent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>();

		host.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("who-where"))
				throw new InvalidOperationException("package rows not rendered yet");
		});

		await Assert.That(cut.Markup).Contains("v1.2.0");
		await Assert.That(cut.Markup).DoesNotContain("@p.Package.Version");
	}

	[TUnit.Core.Test]
	public async Task Dependencies_tab_draws_what_each_installed_package_needs()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-tab"));

		await host.FindAll(".pkg-tab").Single(t => t.TextContent.Contains("PkgDependencies")).ClickAsync();

		var graph = host.FindComponent<SharpMUSH.Client.Pages.Admin.Packages.PackageGraph>().Instance;
		await Assert.That(graph.Edges).IsEquivalentTo(new[] { new SharpMUSH.Client.Models.PackageDependencyGraph.Edge("who-where", "plus-help") });
		await Assert.That(graph.Nodes.Select(n => (n.Label, n.State))).IsEquivalentTo(new[]
		{
			("+help", SharpMUSH.Client.Models.PackageGraphState.Installed),
			("who-where", SharpMUSH.Client.Models.PackageGraphState.Installed),
		});
		await Assert.That(host.FindAll(".pkg-graph-edge").Count).IsEqualTo(1);
	}

	[TUnit.Core.Test]
	public async Task Slots_tab_lists_each_slot_with_its_fillers_in_order()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-tab"));

		await host.FindAll(".pkg-tab").Single(t => t.TextContent.Contains("PkgSlots")).ClickAsync();
		host.WaitForAssertion(() => host.Find(".slot-fillers"));

		await Assert.That(host.FindAll(".slot-fillers li .slot-filler-package").Select(e => e.TextContent).SequenceEqual(["pins", "stamps", "seal"]))
			.IsTrue();
		await Assert.That(host.Find(".slot-fillers").TextContent).Contains("marks/TRANSFORM`CARD");
		await Assert.That(host.Find(".slot-fillers").TextContent).Contains("PkgSlotNeeds(pins)");
		await Assert.That(host.Markup).Contains("PkgSlotKeptIn(#12:1765200000/SLOT`CARD)");
		await Assert.That(host.Markup).Contains("PkgSlotEmpty");
		await Assert.That(host.Markup).Contains("PkgSlotSinceContract(4.0.0)");
	}

	/// <summary>The arrows send the order the admin wants; one that would put a package above what it needs is off.</summary>
	[TUnit.Core.Test]
	public async Task Slots_tab_arrows_send_the_new_order_and_never_lift_a_package_above_what_it_needs()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>());
		host.WaitForAssertion(() => host.Find(".pkg-tab"));
		await host.FindAll(".pkg-tab").Single(t => t.TextContent.Contains("PkgSlots")).ClickAsync();
		host.WaitForAssertion(() => host.Find(".slot-filler-move"));

		await Assert.That(host.Find("button[aria-label='PkgSlotMoveUp(stamps)']").HasAttribute("disabled")).IsTrue()
			.Because("stamps needs pins, so it cannot run before it");
		await Assert.That(host.Find("button[aria-label='PkgSlotMoveDown(pins)']").HasAttribute("disabled")).IsTrue();
		await Assert.That(host.Find("button[aria-label='PkgSlotMoveUp(pins)']").HasAttribute("disabled")).IsTrue();

		await host.Find("button[aria-label='PkgSlotMoveDown(stamps)']").ClickAsync();

		host.WaitForState(() => api.Orders.Count == 1);
		await Assert.That(api.Orders.Single().Slot).IsEqualTo("board/card");
		await Assert.That(api.Orders.Single().Packages).IsEquivalentTo(new[] { "pins", "seal", "stamps" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>An installed package's README, in its row's menu, opens as the server rendered it.</summary>
	[TUnit.Core.Test]
	public async Task ReadmeButton_ShowsTheInstalledPackagesReadme()
	{
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<MudHarness>(1);
			builder.AddAttribute(2, nameof(MudHarness.ChildContent), (Microsoft.AspNetCore.Components.RenderFragment)(b =>
			{
				b.OpenComponent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>(0);
				b.CloseComponent();
			}));
			builder.CloseComponent();
		});
		const string menu = "button[aria-label='NavRowMore(who-where)']";
		cut.WaitForAssertion(() => cut.Find(menu), TimeSpan.FromSeconds(5));

		await cut.Find(menu).ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgShowReadme(who-where)", StringComparison.Ordinal)),
			TimeSpan.FromSeconds(5));
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgShowReadme(who-where)", StringComparison.Ordinal)).ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("<h1>who-where readme</h1>"))
				throw new InvalidOperationException("README not shown yet");
		}, TimeSpan.FromSeconds(5));
	}

	[TUnit.Core.Test]
	[TUnit.Core.Arguments("who-where", true)]
	[TUnit.Core.Arguments("layout-gazette", false)]
	public async Task History_offers_rollback_only_for_packages_the_server_can_roll_back(string package, bool offered)
	{
		api.WithLayoutStylePackage = true;
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<MudHarness>(1);
			builder.AddAttribute(2, nameof(MudHarness.ChildContent), (Microsoft.AspNetCore.Components.RenderFragment)(b =>
			{
				b.OpenComponent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>(0);
				b.CloseComponent();
			}));
			builder.CloseComponent();
		});
		var menu = $"button[aria-label='NavRowMore({package})']";
		cut.WaitForAssertion(() => cut.Find(menu), TimeSpan.FromSeconds(5));

		await cut.Find(menu).ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgRevisionHistory", StringComparison.Ordinal)),
			TimeSpan.FromSeconds(5));
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgRevisionHistory", StringComparison.Ordinal)).ClickAsync();

		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("PkgRevisionLine(1,"))
				throw new InvalidOperationException("Revisions not shown yet");
		}, TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll("button").Any(b => b.TextContent.Contains("PkgRollBack", StringComparison.Ordinal))).IsEqualTo(offered);
	}

	[TUnit.Core.Test]
	public async Task Uninstalling_a_theme_style_package_names_the_themes_that_use_its_choices()
	{
		api.WithThemeStylePackage = true;
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<MudHarness>(1);
			builder.AddAttribute(2, nameof(MudHarness.ChildContent), (Microsoft.AspNetCore.Components.RenderFragment)(b =>
			{
				b.OpenComponent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>(0);
				b.CloseComponent();
			}));
			builder.CloseComponent();
		});
		var menu = "button[aria-label='NavRowMore(gentle-motion)']";
		cut.WaitForAssertion(() => cut.Find(menu), TimeSpan.FromSeconds(5));

		await cut.Find(menu).ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgUninstall", StringComparison.Ordinal)),
			TimeSpan.FromSeconds(5));
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgUninstall", StringComparison.Ordinal)).ClickAsync();

		cut.WaitForAssertion(() => cut.Find("#pkg-uninstall-theme-users"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find("#pkg-uninstall-theme-users").TextContent).IsEqualTo("PkgUninstallThemeStyleUsers(Dusk)");
	}

	[TUnit.Core.Test]
	public async Task Uninstalling_a_theme_style_package_says_when_its_themes_cannot_be_read()
	{
		api.WithThemeStylePackage = true;
		api.ThemesFail = true;
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<MudHarness>(1);
			builder.AddAttribute(2, nameof(MudHarness.ChildContent), (Microsoft.AspNetCore.Components.RenderFragment)(b =>
			{
				b.OpenComponent<SharpMUSH.Client.Pages.Admin.Packages.AdminPackages>(0);
				b.CloseComponent();
			}));
			builder.CloseComponent();
		});
		var menu = "button[aria-label='NavRowMore(gentle-motion)']";
		cut.WaitForAssertion(() => cut.Find(menu), TimeSpan.FromSeconds(5));

		await cut.Find(menu).ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgUninstall", StringComparison.Ordinal)),
			TimeSpan.FromSeconds(5));
		await cut.FindAll(".kit-rowmenu-item").Single(i => i.TextContent.Contains("PkgUninstall", StringComparison.Ordinal)).ClickAsync();

		cut.WaitForAssertion(() => cut.Find("#pkg-uninstall-theme-users-error"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find("#pkg-uninstall-theme-users-error").TextContent).StartsWith("PkgUninstallThemeStyleUsersFailed(");
		await Assert.That(cut.FindAll("#pkg-uninstall-theme-users")).IsEmpty();
	}

	public new async ValueTask DisposeAsync()
	{
		ownedHttpClient.Dispose();
		await base.DisposeAsync();
	}
}
