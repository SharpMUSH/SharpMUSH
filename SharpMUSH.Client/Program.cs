using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor.Services;
using SharpMUSH.Client;
using SharpMUSH.Client.Authentication;
using SharpMUSH.Client.Layout;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Navigation;
using SharpMUSH.Client.Services.Play;
using SharpMUSH.Client.Widgets;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

// The markup layers this app can render: MarkupText resolves emitters and codecs through
// MarkupRegistry.Default, which throws until something sets it.
if (!MarkupRegistry.IsConfigured)
{
	// WithHtml(policy): a tag rendered here lands in a browser, so every one is held to the portal's
	// policy as it is written — including markup built before it reached us.
	// WithLayoutImages: a figure()'s picture is shown only when the game's image_hosts allows its host.
	MarkupRegistry.Default = MarkupRegistry.Empty.WithAnsi().WithHtml(TagwrapPolicy.Portal)
		.WithLayoutImages(PortalImagePolicy.Allows).WithListSeparators().WithWebSocketData();
}

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddSharedResourceLocalization();
builder.Services.AddMudServices();
builder.Services.AddLocalizationInterceptor<PortalMudLocalizationInterceptor>();
builder.Services.AddLogging();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WikiMarkdigPipeline>();
builder.Services.AddSingleton<WikiService>();
builder.Services.AddSingleton<WikiAssetService>();
builder.Services.AddSingleton<CharacterDirectoryService>();
builder.Services.AddSingleton<CharacterViewsService>();
builder.Services.AddSingleton<PoseActionsService>();
builder.Services.AddSingleton<ICharacterPictures>(sp => sp.GetRequiredService<CharacterDirectoryService>());
builder.Services.AddScoped<CharacterProfileService>();
builder.Services.AddScoped<SidebarCollapseService>();
builder.Services.AddSingleton<SchemaAppService>();
builder.Services.AddSingleton<ApplicationRegistryClient>();
builder.Services.AddSingleton<BuiltApplicationClient>();
builder.Services.AddSingleton<NavLayoutClient>();
builder.Services.AddScoped<PortalNavigation>();
// Loads + resolves plugin-shipped compiled Blazor components at runtime (gate-guarded server-side; renders
// by reflection only — references zero plugin types). Caches loaded assemblies (no unload, by design).
builder.Services.AddSingleton<PluginComponentLoader>();
builder.Services.AddSingleton<RoleRegistryClient>();
builder.Services.AddSingleton<GalleryService>();
builder.Services.AddSingleton<DiscordAccountService>();
builder.Services.AddSingleton<ConnectedAppsService>();
builder.Services.AddSingleton<DiscordAdminService>();
builder.Services.AddSingleton<MailService>();
// The inbox's unread count and new-mail notices, for the navigation and the Mail sidebar.
builder.Services.AddSingleton<MailWatch>();
// Reads repeated for the acting character, made once for every tab showing it (js/shared-polls.js).
builder.Services.AddSingleton<ISharedPolls, SharedPolls>();
builder.Services.AddSingleton<AppUnreadCounts>();
builder.Services.AddSingleton<ICommHistory, CommHistoryService>();
// Scene data is served by the server API; the WASM client has no local ISceneService
// implementation — reads go through this HTTP service, writes go through a game command.
builder.Services.AddSingleton<SceneService>();
// Commands the portal issues itself, run as the acting character (POST api/commands).
builder.Services.AddSingleton<GameCommandService>();
builder.Services.AddSingleton<PaletteClient>();
builder.Services.AddSingleton<ConfigurationSearchClient>();
builder.Services.AddSingleton<PaletteContext>();
// The pose types (api/scenes/types), read once per acting character; hiding one runs +scene/hide <type>=reading|playing.
builder.Services.AddSingleton<PoseTypeService>();
// The scene details (api/scenes/details): the verse, canon and other fields a scene can carry, read once.
builder.Services.AddSingleton<SceneDetailService>();
builder.Services.AddSingleton<ChannelBrowserService>();
builder.Services.AddSingleton<ICommGroupStore, PlayCommGroupStore>();
builder.Services.AddSingleton<CommGroups>();
builder.Services.AddSingleton<AdminConfigService>();
builder.Services.AddSingleton<ConfigSchemaService>();
builder.Services.AddSingleton<RestrictionsService>();
builder.Services.AddSingleton<ServerInfoService>();
// AppTitle is the game's name: the resource value only until the server has said what the game is called.
builder.Services.AddSingleton<IStringLocalizer<SharedResource>, GameNamedLocalizer>();
builder.Services.AddSingleton<SetupWizardService>();
builder.Services.AddSingleton<PackagesAdminService>();
builder.Services.AddSingleton<BannedNamesService>();
builder.Services.AddSingleton<MsspService>();
builder.Services.AddSingleton<ListingsService>();
builder.Services.AddSingleton<SitelockService>();
builder.Services.AddSingleton<AsciiTranslationsService>();
builder.Services.AddSingleton<SecretsService>();
builder.Services.AddSingleton<AttributeKeysService>();
builder.Services.AddSingleton<DatabaseSettingsService>();
builder.Services.AddSingleton<AdminAccountsService>();
builder.Services.AddSingleton<AdminGuestsService>();
builder.Services.AddSingleton<GameMessagesService>();
builder.Services.AddSingleton<PortalThemesAdminService>();
builder.Services.AddSingleton<LayoutStylesAdminService>();
builder.Services.AddSingleton<AdminCharactersService>();
builder.Services.AddSingleton<AdminAuditService>();
builder.Services.AddSingleton<AdminActivityService>();
builder.Services.AddSingleton<AdminBansService>();
builder.Services.AddSingleton<AdminServerService>();
builder.Services.AddSingleton<RemoteBackupsService>();
// Registers the terminal facades — see AddTerminalServices for the rationale.
builder.Services.AddTerminalServices();
builder.Services.AddSingleton<MushQueryService>();
builder.Services.AddSingleton<ObjectApiService>();
builder.Services.AddSingleton<KeptMaps>();
builder.Services.AddSingleton<WorldMapService>();
builder.Services.AddHttpClient("help", c =>
{
	c.BaseAddress = new Uri(builder.HostEnvironment.BaseAddress);
});
builder.Services.AddSingleton<HelpService>(sp =>
{
	var factory = sp.GetRequiredService<IHttpClientFactory>();
	return new HelpService(factory.CreateClient("help"));
});
// The server's shipped helpfile corpus (/api/help). Distinct from HelpService above, which indexes
// mush-defs.json for the softcode editor's function drawer.
builder.Services.AddSingleton<GameHelpService>();
builder.Services.AddSingleton<SharpCodeHighlighter>();
// The terminals register their own teardown rather than being reached into from the auth service:
// logging out of the portal must end the game-side session, but that is the terminal layer's
// business, and it sits above authentication, not below it.
// The play session resets for a sign-out before the terminals hang up, so it goes first.
builder.Services.AddSingleton<IAccountSessionEndingHandler>(sp => sp.GetRequiredService<PlaySession>());
builder.Services.AddSingleton<IAccountSessionEndingHandler, TerminalSessionTeardown>();
builder.Services.AddSingleton<IAccountSessionEndingHandler, KeptMapsForgetter>();
builder.Services.AddSingleton<AccountAuthService>();
builder.Services.AddSingleton<IAccountAuthState>(sp => sp.GetRequiredService<AccountAuthService>());
builder.Services.AddScoped<OnboardingService>();
builder.Services.AddSingleton<PasskeyInterop>();
builder.Services.AddSingleton<AccountPasskeyService>();
builder.Services.AddSingleton<AccountSecurityClient>();
builder.Services.AddScoped<NativeCharacterCredentialsClient>();
builder.Services.AddSingleton<PushInterop>();
builder.Services.AddSingleton<AccountPushService>();
builder.Services.AddSingleton<PreferencesService>();
builder.Services.AddSingleton<PlaySettings>();
builder.Services.AddSingleton<ConversationArchive>();
// Play's alert rules, kept with its settings on the account, the sounds and notifications they raise, the
// notification sound each kind of line plays, and the unread mark on the tab. The play terminal takes them when they
// are registered (CharacterSession.NewTerminal).
builder.Services.AddSingleton<HighlightRules>();
builder.Services.AddSingleton<SoundPackCatalog>();
builder.Services.AddSingleton<TerminalAlerts>();
builder.Services.AddSingleton<NotificationSounds>();
builder.Services.AddSingleton<TabBadge>();
builder.Services.AddSingleton<SoundShelf>();
builder.Services.AddSingleton<DatabaseConversionService>();
builder.Services.AddSingleton<ThemeService>();
builder.Services.AddSingleton<CharacterLanguage>();
builder.Services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
// The layout style places the portal's parts as the theme paints them; it sets the section menus' starting fold.
builder.Services.AddScoped<LayoutStyleService>();

var registry = new WidgetRegistry();
foreach (var widget in BuiltInWidgets.All)
{
	registry.Register(widget);
}

// Where the server's API lives: same origin as the app itself unless configuration says otherwise
// (the dev launch profile splits the client on http:8080 from the API on https:8081 and opts in via
// appsettings.Development.json). Resolved once here and shared by every API caller below, so the
// answer cannot drift between them.
var apiBaseAddress = ApiBaseAddressResolver.Resolve(
	builder.HostEnvironment.BaseAddress,
	builder.Configuration[ApiBaseAddressResolver.ConfigurationKey]);
// Server file paths (/api/wiki-assets/...) in an <img> resolve against the API, not the page.
SharpMUSH.Client.Components.Kit.ApiUrl.UseBase(apiBaseAddress);
// A dev run's connection server listens apart from the portal (appsettings.Development.json); anything
// else reaches it through the portal's own /ws.
TerminalEndpoint.UseDevAddress(builder.Configuration[TerminalEndpoint.ConfigurationKey]);

// Bridge Widget-kind Dynamic Applications (Area 21) into the layout palette: load the registry once
// per page load (anonymous) and register a synthetic widget per app, rendered by SchemaWidget. The
// catalog is also injected so SchemaWidget can resolve a placement's schema/data routes by slug.
// Started, not awaited: it loads while the runtime renders, rather than holding up the first frame
// for a round trip. See ApplicationCatalog's remarks for why nothing needs it sooner.
var applicationCatalog = ApplicationCatalog.StartLoading(apiBaseAddress, catalog =>
{
	foreach (var widgetApp in catalog.WidgetApps)
	{
		registry.Register(new ApplicationPortalWidget(widgetApp));
	}
});
builder.Services.AddSingleton(applicationCatalog);
builder.Services.AddSingleton<IWidgetRegistry>(registry);
builder.Services.AddSingleton<ILayoutService, LayoutService>();
builder.Services.AddSingleton<ICharacterStateService, CharacterStateService>();
builder.Services.AddSingleton<INotificationService, NotificationService>();
// The hubs live on the API, like every other server call: against the page's own address they reach only
// the standalone client dev host (or a separately hosted portal), which answers the negotiate with a 405.
builder.Services.AddSingleton<IGameHubConnectionFactory>(sp =>
	new GameHubConnectionFactory(
		new Uri(apiBaseAddress, "hubs/game").ToString(),
		sp.GetRequiredService<IAccountAuthState>(),
		// Phase 9: scene realtime is a separate connection to the plugin-owned SceneHub at /hubs/scene.
		new Uri(apiBaseAddress, "hubs/scene").ToString()));
// The commands this browser has sent, for Up and Down in the terminal and the composer.
builder.Services.AddSingleton<CommandHistory>();
builder.Services.AddSingleton<ScreenReaderMode>();
builder.Services.AddSingleton<PlayInputShortcutStore>();
builder.Services.AddSingleton<ConnectionStateService>();
builder.Services.AddSingleton<IConnectionStateService>(sp => sp.GetRequiredService<ConnectionStateService>());
// Same singleton, exposed for scene group join/leave (client-only control surface).
builder.Services.AddSingleton<ISceneHubControl>(sp => sp.GetRequiredService<ConnectionStateService>());
builder.Services.AddSingleton<IPortalVisibility>(sp => sp.GetRequiredService<ConnectionStateService>());
// The notice also follows every package apply, uninstall and rollback, which may add or remove a theme package's themes,
// so the theme chooser reads the game's themes again with the tab's authority.
builder.Services.AddSingleton(sp =>
{
	var auth = sp.GetRequiredService<AccountAuthService>();
	var themes = sp.GetRequiredService<ThemeService>();
	return new PermissionChangeRefresher(sp.GetRequiredService<ConnectionStateService>(), auth, async () =>
	{
		await auth.ReloadAuthorityAsync();
		await themes.ReloadAsync();
	}, sp.GetRequiredService<ILogger<PermissionChangeRefresher>>());
});

builder.Services.AddTransient<AccountSessionBearerHandler>();
builder.Services.AddSingleton<SharpMUSH.Client.Services.Applications.IAppTrafficConsole, SharpMUSH.Client.Services.Applications.JsAppTrafficConsole>();
builder.Services.AddSingleton<BackgroundTerminalView>();
builder.Services.AddTransient<SharpMUSH.Client.Services.Applications.ApplicationTrafficHandler>();
builder.Services.AddScoped<ExternalProviderConfigurationService>();
// The traffic log sits outside the bearer handler, so it never sees the session token.
builder.Services.AddHttpClient("api", c => c.BaseAddress = apiBaseAddress)
	.AddHttpMessageHandler<SharpMUSH.Client.Services.Applications.ApplicationTrafficHandler>()
	.AddHttpMessageHandler<AccountSessionBearerHandler>();

if (builder.HostEnvironment.IsDevelopment())
{
	builder.Services.AddScoped<AuthenticationStateProvider, DebugAuthStateProvider>();
}
else
{
	builder.Services.AddScoped<AuthenticationStateProvider, AccountAuthStateProvider>();
}

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorizationCore(options => options.AddPolicy(BuildNavCatalog.OverviewPolicy, policy => policy
	.RequireAuthenticatedUser()
	.RequireAssertion(context => BuildNavCatalog.MayOpenOverview(context.User))));
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

var app = builder.Build();
app.Services.AttachPlayTerminalFeeds();
// Listening before the command terminal connects, so the first mail.new is not missed.
app.Services.GetRequiredService<MailWatch>();
// Reading application counts from the start, so the nav and the tab have them before a page asks.
app.Services.GetRequiredService<AppUnreadCounts>();
// The tab's mark watches mail and application counts rise from the start, not from the first line Play hears.
app.Services.GetRequiredService<TabBadge>();

var jsRuntime = app.Services.GetRequiredService<IJSRuntime>();
var storedLocale = await jsRuntime.GetItemAsync(BrowserStore.Local, CharacterLanguage.StorageKey);
CultureInfo culture;
try
{
	culture = new CultureInfo(storedLocale ?? "en");
}
catch (CultureNotFoundException)
{
	culture = new CultureInfo("en");
	await jsRuntime.RemoveItemAsync(BrowserStore.Local, CharacterLanguage.StorageKey);
}
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

// Listening before the session is restored, so the character it binds brings its own language: a LOCALE the
// portal speaks and this tab does not yet switches the portal to it (CharacterLanguage).
app.Services.GetRequiredService<CharacterLanguage>();

// Restore this tab's account session now, while the runtime renders, rather than when the first
// authenticated request asks for it. InitAsync caches its task, so every later caller awaits this
// same run. (No readiness check here: the server hands out the portal only once the game is ready —
// see PortalStartupPage in SharpMUSH.Server.)
_ = app.Services.GetRequiredService<AccountAuthService>().InitAsync();

// Reads the tab's role and grants again whenever the server says a role change reached this account.
app.Services.GetRequiredService<PermissionChangeRefresher>();

// Web push: whether this tab is in view and which character it plays, and the character a tab opened from a
// notification asks for. Started here so a tab reports from its first render; nothing waits on it.
_ = app.Services.GetRequiredService<PushInterop>().StartAsync();

// The game's name, logos and guide as the server wrote them into index.html, so the first render is already the
// game's (GameLogo, GameNamedLocalizer) rather than SharpMUSH's until api/server-info answers. A page without
// them (the standalone client dev server) starts from SharpMUSH's own.
var serverInfo = app.Services.GetRequiredService<ServerInfoService>();
try
{
	serverInfo.Seed(await jsRuntime.InvokeAsync<SharpMUSH.Library.Models.Portal.PortalBootIdentity?>("SharpMUSH.bootIdentity"));
}
catch (JSException ex)
{
	app.Services.GetRequiredService<ILogger<Program>>().LogWarning(ex, "Could not read the game's identity from the page");
}

// The game's name, asked now so the first page's titles name the game once its own reads come back
// (GameNamedLocalizer). The shell asks the same cached read for the guest and application links.
_ = serverInfo.GameNameAsync();

// The last theme applied in this browser, read before the first render so ThemeProvider renders it once
// instead of rendering the default and then re-rendering the whole tree in the stored one. The game's
// themes and the character's own accent follow in the background.
var themeService = app.Services.GetRequiredService<ThemeService>();
await themeService.InitializeAsync();
// The same for the layout style: the last one this browser used, then the game's in the background.
await app.Services.GetRequiredService<LayoutStyleService>().InitializeAsync();
// Leaving Play lets go of the theme it held for the page (ThemeService.HoldPage); a load straight onto another page
// in the same tab, typed or bookmarked, never left Play, so it lets go here.
if (!SharpMUSH.Client.Layout.ShellRouting.IsPlayRoute(app.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri))
{
	themeService.ReleasePage();
}

// index.html is served with a static lang="en", so without this the document keeps
// claiming English whichever locale was picked: custom.css selects the CJK mono stack on
// :lang(zh), and a screen reader chooses its voice from the same attribute. The picker
// reloads the page on switch, so stamping it once at startup is enough. Failing to stamp it
// leaves the static "en", which is no reason to keep the portal from starting.
try
{
	await jsRuntime.InvokeVoidAsync("document.documentElement.setAttribute", "lang", culture.Name);
}
catch (JSException ex)
{
	app.Services.GetRequiredService<ILogger<Program>>().LogWarning(ex, "Could not set the document language to {Culture}", culture.Name);
}

await app.RunAsync();
