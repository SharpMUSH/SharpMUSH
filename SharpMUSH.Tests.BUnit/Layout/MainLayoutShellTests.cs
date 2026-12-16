using System.Net;
using System.Net.Http.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Layout;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Widgets;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Widgets;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Layout;

file sealed class ShellHandler : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		=> Task.FromResult(request.RequestUri!.AbsolutePath.TrimStart('/') switch
		{
			"api/setup/status" => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { needsSetup = false }) },
			_ => new HttpResponseMessage(HttpStatusCode.NotFound),
		});
}

/// <summary>
/// The layout style picks the shell MainLayout hosts: Rail's icon rail, Masthead's top bar, Codex's contents column
/// with "On this page", Console's strip with the game docked under the page, or one of the app-like shells (Workbench,
/// Tabs, Tiles, Windows) that keep open pages and give the game a pane or a window of its own. Every shell keeps the
/// .phosphor-main > .phosphor-page chain; /client keeps the rail whatever the style.
/// </summary>
public class MainLayoutShellTests : TrackingBunitContext
{
	public MainLayoutShellTests()
	{
		var apiClient = Track(new HttpClient(new ShellHandler()) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(apiClient);

		var layouts = Substitute.For<ILayoutService>();
		layouts.GetLayoutAsync(Arg.Any<string>()).Returns(Task.FromResult(new LayoutConfiguration(
			new Dictionary<WidgetZone, List<WidgetPlacement>>(),
			new LayoutSettings(LeftSidebarEnabled: false, RightSidebarEnabled: false))));

		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		Services.AddSingleton(factory);
		Services.AddSingleton(layouts);
		Services.AddSingleton<IWidgetRegistry>(new WidgetRegistry());
		Services.AddSingleton(new ApplicationCatalog([]));
		Services.AddSingleton(new ApplicationRegistryClient(factory, NullLogger<ApplicationRegistryClient>.Instance));
		Services.AddSingleton(new AccountAuthService(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []));
		Services.AddSingleton(Substitute.For<IConnectionStateService>());
		Services.AddSingleton<TerminalResumeStore>();
		Services.AddSingleton<CharacterSwitchService>();
		Services.AddTestCharacterSessions();
		Services.AddSingleton<TerminalLoginService>();
		Services.AddSingleton<PaletteClient>();
		Services.AddSingleton<ConfigurationSearchClient>();
		Services.AddSingleton<PaletteContext>();
		Services.AddSingleton<ClientCharacters>();
		var terminal = new TerminalServiceHost(() => Substitute.For<ITerminalService>());
		Services.AddSingleton(terminal);
		Services.AddSingleton<ITerminalService>(terminal);
		var playTerminal = new PlayTerminalServiceHost(() => Substitute.For<IPlayTerminalService>());
		Services.AddSingleton(playTerminal);
		Services.AddSingleton<IPlayTerminalService>(playTerminal);
		var hostEnv = Substitute.For<Microsoft.AspNetCore.Components.WebAssembly.Hosting.IWebAssemblyHostEnvironment>();
		hostEnv.Environment.Returns("Production");
		Services.AddSingleton(hostEnv);
		JSInterop.Mode = JSRuntimeMode.Loose;
		_auth = AddAuthorization();
	}

	private readonly BunitAuthorizationContext _auth;

	/// <summary>Renders the portal at <paramref name="path"/> with <paramref name="styleId"/> as the game default.</summary>
	private async Task<IRenderedComponent<MainLayout>> RenderAsync(string styleId, string path = "/wiki")
	{
		await Services.GetRequiredService<LayoutStyleService>().AdoptAsync(
			new PortalLayoutStylesResponse(BuiltInLayoutStyles.All, styleId, []));
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo(path);
		var cut = Render<MainLayout>();
		cut.WaitForElement(".phosphor-main > .phosphor-page", TimeSpan.FromSeconds(5));
		return cut;
	}

	private static AngleSharp.Dom.IElement Shell(IRenderedComponent<MainLayout> cut) => cut.Find(".phosphor-shell");

	[Test]
	public async Task RailIsTheShellOfAGameThatChoseNone()
	{
		var cut = await RenderAsync(BuiltInLayoutStyles.RailId);

		await Assert.That(Shell(cut).GetAttribute("data-shell")).IsEqualTo(LayoutShells.Rail);
		await Assert.That(Shell(cut).GetAttribute("data-width")).IsEqualTo(LayoutStyleChoices.Full);
		await Assert.That(cut.FindAll(".phosphor-masthead, .phosphor-codex, .phosphor-sitefooter")).IsEmpty();
	}

	[Test]
	public async Task MastheadPutsTheSiteMenuInATopBarAndAFooterUnderThePage()
	{
		var cut = await RenderAsync("masthead");

		await Assert.That(Shell(cut).GetAttribute("data-shell")).IsEqualTo(LayoutShells.Masthead);
		await Assert.That(Shell(cut).GetAttribute("data-width")).IsEqualTo(LayoutStyleChoices.Wide);
		await Assert.That(cut.FindAll("header.phosphor-masthead:not(.phosphor-masthead--strip)").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-main > .phosphor-sitefooter").Count).IsEqualTo(1);
	}

	[Test]
	public async Task CodexListsTheMenuDownTheSideWithOnThisPage()
	{
		var cut = await RenderAsync("codex");

		await Assert.That(Shell(cut).GetAttribute("data-width")).IsEqualTo(LayoutStyleChoices.Reading);
		await Assert.That(cut.FindAll("nav.phosphor-codex").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll("aside.phosphor-toc").Count).IsEqualTo(1);
	}

	private void SignIn()
	{
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.loggedOut").SetResult(null);
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.sessionToken").SetResult("session-token-1");
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.username").SetResult("iris");
	}

	[Test]
	public async Task ConsoleDocksTheGameUnderThePageAndHasNoTabBar()
	{
		SignIn();
		var cut = await RenderAsync("console");
		cut.WaitForElement(".phosphor-terminal-host--docked", TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll("header.phosphor-masthead.phosphor-masthead--strip").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked textarea.term-input").Count).IsEqualTo(1)
			.Because("the docked game takes input on every page");
		await Assert.That(cut.FindAll("nav.phosphor-bottomnav")).IsEmpty();
	}

	[Test]
	[Arguments("masthead")]
	[Arguments("console")]
	[Arguments("tiles")]
	[Arguments("tabs")]
	public async Task ATopBarShowsTheNavigationGroupsAndBuildAndManageWithNoMenuOfItsOwn(string styleId)
	{
		_auth.SetAuthorized("staff");
		_auth.SetPolicies("layout.admin");
		var cut = await RenderAsync(styleId);
		cut.WaitForState(() => cut.FindAll("nav a[href^='/admin/']").Count > 0, TimeSpan.FromSeconds(5));

		var bar = cut.Find("header:is(.phosphor-masthead, .phosphor-tilebar, .phosphor-tabstrip)");
		await Assert.That(bar.QuerySelectorAll("nav.phosphor-masthead-nav").Length).IsEqualTo(1);
		await Assert.That(bar.QuerySelectorAll(".phosphor-masthead-build").Length).IsEqualTo(1);
		await Assert.That(bar.TextContent).DoesNotContain("NavMenuLabel")
			.Because("the groups are the menu; the bar adds no Menu button of its own");
	}

	[Test]
	public async Task AVisitorUnderConsoleKeepsTheWholeWindow()
	{
		var cut = await RenderAsync("console");

		await Assert.That(cut.FindAll("header.phosphor-masthead--strip").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked")).IsEmpty();
	}

	[Test]
	public async Task PlayIsNotDockedUnderItself()
	{
		SignIn();
		var cut = await RenderAsync("console", "/play");

		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked")).IsEmpty();
		await Assert.That(Shell(cut).GetAttribute("data-width")).IsEqualTo(LayoutStyleChoices.Full);
	}

	[Test]
	public async Task TheMultiCharacterClientKeepsTheRail()
	{
		var cut = await RenderAsync("masthead", "/client");

		await Assert.That(Shell(cut).GetAttribute("data-shell")).IsEqualTo(LayoutShells.Rail);
		await Assert.That(cut.FindAll(".phosphor-masthead")).IsEmpty();
	}
	[Test]
	public async Task WorkbenchHasAnActivityBarTabsOverThePageTheGameBesideItAndAStatusBar()
	{
		SignIn();
		var cut = await RenderAsync(BuiltInLayoutStyles.WorkbenchId);
		cut.WaitForElement(".phosphor-terminal-host--docked", TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll("nav.phosphor-activitybar").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll("aside.phosphor-sidepanel").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll("footer.phosphor-statusbar").Count).IsEqualTo(1);
		cut.WaitForAssertion(() => cut.Find(".phosphor-content-col > nav.phosphor-pagetabs a[href='/wiki'][aria-current='page']"));
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked textarea.term-input").Count).IsEqualTo(1)
			.Because("the game's group takes input beside every page");
	}

	[Test]
	public async Task HidingTheGameInTheWorkbenchKeepsItOutOfThePage()
	{
		SignIn();
		await Services.GetRequiredService<WorkspaceService>().ShowGameAsync(false);
		var cut = await RenderAsync(BuiltInLayoutStyles.WorkbenchId);

		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked")).IsEmpty();
	}

	[Test]
	public async Task TabsPutTheOpenPagesOverThePageUnderTheSiteMenu()
	{
		var cut = await RenderAsync(BuiltInLayoutStyles.TabsId);

		await Assert.That(Shell(cut).GetAttribute("data-shell")).IsEqualTo(LayoutShells.Tabs);
		cut.WaitForAssertion(() => cut.Find(".phosphor-content-col > nav.phosphor-pagetabs a[href='/wiki'][aria-current='page']"));
		await Assert.That(cut.FindAll("header.phosphor-tabstrip nav.phosphor-masthead-nav").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked")).IsEmpty();
	}

	[Test]
	public async Task ClosingTheTabShownGoesToTheTabBesideIt()
	{
		var cut = await RenderAsync(BuiltInLayoutStyles.TabsId);
		var nav = Services.GetRequiredService<BunitNavigationManager>();
		nav.NavigateTo("/mail");
		cut.WaitForAssertion(() => cut.Find(".phosphor-pagetab--on a[href='/mail']"));

		await cut.Find(".phosphor-pagetab--on .phosphor-pagetab-close").ClickAsync();

		cut.WaitForState(() => new Uri(nav.Uri).AbsolutePath == "/wiki");
		await Assert.That(cut.FindAll(".phosphor-pagetab a[href='/mail']")).IsEmpty();
	}

	[Test]
	public async Task TilesSetTheGameBesideThePageUntilTheBoardSaysOtherwise()
	{
		SignIn();
		var cut = await RenderAsync(BuiltInLayoutStyles.TilesId);
		cut.WaitForElement(".phosphor-terminal-host--docked", TimeSpan.FromSeconds(5));

		await Assert.That(Shell(cut).GetAttribute("data-board")).IsEqualTo(TileBoards.Beside);
		await Assert.That(cut.FindAll("header.phosphor-tilebar [aria-pressed='true']").Count).IsEqualTo(1);

		await cut.InvokeAsync(() => Services.GetRequiredService<WorkspaceService>().SetBoardAsync(TileBoards.PageOnly));

		cut.WaitForState(() => cut.FindAll(".phosphor-terminal-host--docked").Count == 0);
		await Assert.That(Shell(cut).GetAttribute("data-board")).IsEqualTo(TileBoards.PageOnly);
	}

	[Test]
	public async Task WindowsPutThePageAndTheGameInWindowsOverATaskbar()
	{
		SignIn();
		var cut = await RenderAsync(BuiltInLayoutStyles.WindowsId);
		cut.WaitForElement(".phosphor-terminal-host--docked", TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll("nav.phosphor-desktop").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll("footer.phosphor-taskbar a.phosphor-taskbar-start[href='/']").Count).IsEqualTo(1)
			.Because("the taskbar starts with the link home, not a menu of its own");
		await Assert.That(cut.FindAll("footer.phosphor-taskbar .phosphor-taskbar-window").Count).IsEqualTo(2);
		await Assert.That(cut.FindAll(".phosphor-content-col > .phosphor-pane-bar[data-window='page']").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked > .phosphor-pane-bar[data-window='game']").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-content-col > aside.phosphor-pagebar").Count).IsEqualTo(1)
			.Because("a section's menu sits in the page's window");
	}

	[Test]
	public async Task MinimisingAWindowMarksTheShell()
	{
		SignIn();
		var cut = await RenderAsync(BuiltInLayoutStyles.WindowsId);
		cut.WaitForElement(".phosphor-terminal-host--docked", TimeSpan.FromSeconds(5));

		await cut.Find(".phosphor-pane-bar[data-window='game'] button[aria-label='NavWindowMinimise']").ClickAsync();

		cut.WaitForState(() => Shell(cut).GetAttribute("data-game-down") == "true");
		await Assert.That(cut.FindAll(".phosphor-terminal-host--docked").Count).IsEqualTo(1)
			.Because("a minimised game stays connected");
	}

	[Test]
	[Arguments("Home — SharpMUSH", "Home")]
	[Arguments("home — Wiki — SharpMUSH", "home — Wiki")]
	[Arguments("Play", "Play")]
	public async Task APageTitleLosesTheGameName(string title, string expected) =>
		await Assert.That(WorkspaceService.PageTitle(title)).IsEqualTo(expected);

	[Test]
	[Arguments("/", "Home")]
	[Arguments("/wiki/main/house-rules", "House rules")]
	[Arguments("/scenes?tab=active", "Scenes")]
	public async Task APageIsNamedFromItsAddressUntilItNamesItself(string href, string expected) =>
		await Assert.That(WorkspaceService.FallbackTitle(href, "Home")).IsEqualTo(expected);

	[Test]
	public async Task MovingIntoWindowsHandsTheSectionMenuOverWithoutTwoOutlets()
	{
		var cut = await RenderAsync(BuiltInLayoutStyles.RailId);
		await Assert.That(cut.FindAll(".phosphor-shell > aside.phosphor-pagebar").Count).IsEqualTo(1);

		await cut.InvokeAsync(() => Services.GetRequiredService<LayoutStyleService>().AdoptAsync(
			new PortalLayoutStylesResponse(BuiltInLayoutStyles.All, BuiltInLayoutStyles.WindowsId, [])));

		cut.WaitForState(() => cut.FindAll(".phosphor-content-col > aside.phosphor-pagebar").Count == 1);
		await Assert.That(cut.FindAll(".phosphor-shell > aside.phosphor-pagebar")).IsEmpty();
	}
}
