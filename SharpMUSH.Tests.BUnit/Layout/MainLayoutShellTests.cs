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

file sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
	public override DateTimeOffset GetUtcNow() => now;
	public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>
/// The layout style picks the shell MainLayout hosts: Rail's icon rail, Masthead's top bar, Broadsheet's nameplate and section bar, Codex's contents column
/// with "On this page", or Console's strip with the game docked under the page. Every shell keeps the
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
		Services.AddSingleton<TimeProvider>(new FixedTime(new DateTimeOffset(2026, 3, 14, 12, 0, 0, TimeSpan.Zero)));
		JSInterop.Mode = JSRuntimeMode.Loose;
		AddAuthorization();
	}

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
	public async Task BroadsheetSetsTheGameAsANewspaperFrontWithTheDateAndItsPicture()
	{
		var cut = await RenderAsync("broadsheet", "/");

		await Assert.That(Shell(cut).GetAttribute("data-shell")).IsEqualTo(LayoutShells.Broadsheet);
		await Assert.That(Shell(cut).GetAttribute("data-front")).IsEqualTo(LayoutStyleChoices.Picture);
		await Assert.That(Shell(cut).ClassList).Contains("phosphor-shell--home");
		await Assert.That(cut.FindAll("header.phosphor-broadsheet.phosphor-broadsheet--front").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".phosphor-broadsheet-date").GetAttribute("datetime")).IsEqualTo("2026-03-14");
		await Assert.That(cut.FindAll("nav.phosphor-broadsheet-sections").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-masthead, .phosphor-codex").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll(".phosphor-main > .phosphor-sitefooter").Count).IsEqualTo(1);
	}

	[Test]
	public async Task BroadsheetSetsTheNameplateSmallerAwayFromHome()
	{
		var cut = await RenderAsync("broadsheet");

		await Assert.That(cut.FindAll("header.phosphor-broadsheet").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".phosphor-broadsheet--front").Count).IsEqualTo(0);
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
}
