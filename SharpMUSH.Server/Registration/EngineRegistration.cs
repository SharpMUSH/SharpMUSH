using Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpMUSH.CodeAnalysis;
using SharpMUSH.CodeAnalysis.Catalog;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Hubs;
using SharpMUSH.Server.Services;
using Quartz;
using Serilog;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation;
using SharpMUSH.Implementation.Commands;
using SharpMUSH.Implementation.Functions;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Behaviors;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.DatabaseConversion;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.NATS;
using Microsoft.Extensions.Caching.Memory;
using ZiggyCreatures.Caching.Fusion;
using TaskScheduler = SharpMUSH.Library.Services.TaskScheduler;
namespace SharpMUSH.Server.Registration;

/// <summary>
/// The game engine and what it runs on: the services the parser, commands and functions resolve,
/// the options and logging stack, the message bus, the caches and the job scheduler.
/// </summary>
internal static class EngineRegistration
{
	/// <summary>Game services: permissions, movement, attributes, speech, locks, packages, plugins, the wiki.</summary>
	public static IServiceCollection AddSharpMushEngine(
		this IServiceCollection services, IConfiguration configuration, string natsUrl)
	{
		services.AddSingleton<PasswordHasher<string>, PasswordHasher<string>>(_ => new PasswordHasher<string>()
		/*
		 * PennMUSH Password Compatibility - IMPLEMENTED
		 *
		 * SharpMUSH uses PBKDF2 with HMAC-SHA512, 128-bit salt, 256-bit subkey, 100000 iterations
		 * for new passwords.
		 *
		 * PennMUSH uses SHA1 in password_hash, stored as: V:ALGO:HASH:TIMESTAMP
		 * - V: Version number (Currently 2)
		 * - ALGO: Digest algorithm (Default is SHA1)
		 * - HASH: Salted hash (first 2 chars are salt prepended to plaintext before hashing)
		 * - TIMESTAMP: Unix timestamp when password was set
		 *
		 * Salt characters: abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789
		 *
		 * The PasswordService now supports both formats:
		 * - Verification: Detects PennMUSH format and uses SHA1/SHA256 verification as needed
		 * - New passwords: Always use modern PBKDF2 (more secure)
		 *
		 * Users with imported PennMUSH passwords should reset their passwords for better security,
		 * but can still log in with their old passwords until they do.
		 */
		);
		services.AddSingleton<IPasswordService, PasswordService>();
		services.AddSingleton<SharpMUSH.Library.Reality.RealityPolicy>();
		services.AddSingleton<SharpMUSH.Library.Reality.RealityAdministration>();
		services.AddSingleton<SharpMUSH.Library.Tags.ObjectTagRegistry>();
		services.AddSingleton<SharpMUSH.Library.Reality.IRealityPolicy>(sp => sp.GetRequiredService<SharpMUSH.Library.Reality.RealityPolicy>());
		services.AddSingleton<SharpMUSH.Library.Reality.IRealityLayers>(sp => sp.GetRequiredService<SharpMUSH.Library.Reality.RealityPolicy>());
		services.AddSingleton<PermissionService>();
		services.AddSingleton<IPermissionService>(sp => sp.GetRequiredService<PermissionService>());
		services.AddSingleton<IChannelPermissionService>(sp => sp.GetRequiredService<PermissionService>());
		services.AddSingleton<QueueDiagnosticsRecorder>();
		services.AddSingleton<IQueueDiagnosticsRecorder>(sp => sp.GetRequiredService<QueueDiagnosticsRecorder>());
		services.AddSingleton<ITelemetryInvocationObserver>(sp => sp.GetRequiredService<QueueDiagnosticsRecorder>());
		services.AddSingleton<IQueueDiagnosticsService, QueueDiagnosticsService>();
		services.AddHostedService<Services.QueueProfileCollector>();
		services.AddSingleton<ITelemetryService, TelemetryService>();

		services.AddSingleton<IConnectionStateStore>(sp =>
		{
			var logger = sp.GetRequiredService<ILogger<NatsConnectionStateStore>>();
			return NatsConnectionStateStore.CreateAsync(natsUrl, logger).GetAwaiter().GetResult();
		});

		services.AddSingleton<ILocalizationService, LocalizationService>();
		services.AddSingleton<IPuppetRelay, PuppetRelay>();
		services.AddSingleton<IHearFormatService, HearFormatService>();
		services.AddSingleton<IThrottleService>(sp => new ThrottleService(sp.GetRequiredService<Mediator.IMediator>(),
			sp.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>(),
			sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ThrottleService>>(),
			sp.GetService<TimeProvider>() ?? TimeProvider.System));
		services.AddSingleton<Services.ConnectionThrottle>();
		services.AddSingleton<INotifyService, NotifyService>();
		services.AddSingleton<ILocateService, LocateService>();
		services.AddSingleton<IMoveService, MoveService>();
		services.AddSingleton<IDidItService, DidItService>();
		services.AddSingleton<IMsspReportService, Implementation.Services.MsspReportService>();
		services.AddSingleton<IConnectionTrafficService, Implementation.Services.ConnectionTrafficService>();
		services.AddSingleton<ILookService, LookService>();
		services.AddSingleton<IObjectDestructionService, ObjectDestructionService>();
		services.AddSingleton<IRecoverListService, RecoverListService>();
		services.AddSingleton<IExpandedObjectDataService, ExpandedObjectDataService>();
		services.AddSingleton<IAttributeService, AttributeService>();
		services.AddSingleton<IAttributeIndexBuilder, AttributeIndexBuilder>();
		services.AddSingleton<IAttributeTreeSeparatorConversion>(sp => new AttributeTreeSeparatorConversion(
			sp.GetRequiredService<Mediator.IMediator>(), sp.GetRequiredService<SharpMUSH.Library.IExpandedDataStore>(),
			sp.GetRequiredService<IConfigOptionWriter>(), sp.GetService<TimeProvider>() ?? TimeProvider.System,
			sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AttributeTreeSeparatorConversion>>(),
			sp.GetRequiredService<IAttributeIndexBuilder>()));
		services.AddSingleton<IWikiFactIndexBuilder, WikiFactIndexBuilder>();
		services.AddSingleton<IEngineCommandInvoker, EngineCommandInvoker>();
		services.AddSingleton<IRelationshipCycleChecker, RelationshipCycleChecker>();
		services.AddSingleton<IObjectNameService, ObjectNameService>();
		services.AddSingleton<IFlagAndPowerService, FlagAndPowerService>();
		services.AddSingleton<IObjectRelationshipService, ObjectRelationshipService>();
		// One scheduler, seen through the four questions callers ask of it.
		services.AddSingleton<QueueLoad>();
		services.AddSingleton<TaskScheduler>();
		services.AddSingleton<ITaskScheduler>(sp => sp.GetRequiredService<TaskScheduler>());
		services.AddSingleton<ISemaphoreQueue>(sp => sp.GetRequiredService<TaskScheduler>());
		services.AddSingleton<ITaskQueueControl>(sp => sp.GetRequiredService<TaskScheduler>());
		services.AddSingleton<ITaskQueueReader>(sp => sp.GetRequiredService<TaskScheduler>());
		services.AddSingleton<IQueueControlService, QueueControlService>();
		services.AddSingleton<ILoginFailureTracker, LoginFailureTracker>();
		services.AddSingleton<IConnectionService, ConnectionService>();
		services.AddSingleton<IHostNameResolver, DnsHostNameResolver>();
		services.AddSingleton<IHostNameLookup, HostNameLookup>();
		services.AddSingleton<InputSessionService>();
		services.AddSingleton<IInputSessionService>(sp => sp.GetRequiredService<InputSessionService>());
		services.AddSingleton<IFormInputSessions>(sp => sp.GetRequiredService<InputSessionService>());
		services.AddSingleton<SharpMUSH.Implementation.Services.FormService>();
		services.AddSingleton<IFormPromptHandler>(sp => sp.GetRequiredService<SharpMUSH.Implementation.Services.FormService>());
		services.AddSingleton<ApplicationDraftService>();
		// The command palette: each character's context stack in memory, what a typed line used pushed
		// onto it, and the entries the palette offers (docs/design/command-palette.md).
		services.AddSingleton<IContextStack, ContextStack>();
		services.AddSingleton<ISystemNames, SystemNames>();
		services.AddSingleton<ContextUse>();
		services.AddSingleton<ICommandPermission, Implementation.Services.CommandPermission>();
		services.AddSingleton<IPaletteService, Implementation.Services.PaletteService>();
		services.AddHostedService<Services.InputSessionTimeoutService>();
		services.AddSingleton<IOttStore, InMemoryOttStore>();
		services.AddSingleton<HubConnectionRegistry>();
		services.AddSingleton<IVisibleWorldProjection, VisibleWorldProjection>();
		services.AddSingleton<CommTextComposer>();
		services.AddSingleton<FeedPortalReader>();
		services.AddSingleton<IRoomEventDispatcher, RoomEventDispatcher>();
		services.AddSingleton<IAccountSessionStore, DatabaseAccountSessionStore>();
		services.AddSingleton<IAccountService, AccountService>();
		services.AddSingleton<PreferenceService>();
		services.AddSingleton<IPreferenceService>(provider => provider.GetRequiredService<PreferenceService>());
		services.AddSingleton<IVersionedPreferenceWriter>(provider => provider.GetRequiredService<PreferenceService>());
		// Unconditional (not gated on JWT config) — AuthController's account-login/register and
		// AdminAccountsController's Wizard gate need it even when JWT auth isn't configured.
		services.AddSingleton<AccountClaimsService>();
		services.AddSingleton<BearerAccountResolver>();
		// Kept separate from AccountClaimsService so AccountService — which computes nothing but
		// must invalidate whenever it links or unlinks a character — can depend on it without
		// closing a cycle back through IAccountService. Library stays off Server.
		services.AddSingleton<IAccountClaimsInvalidator, AccountClaimsInvalidator>();
		// Gates AuthController/SetupController/GameHub on sitelock rules (!connect/!create/!guest).
		services.AddSingleton<SitelockGuard>();
		// Passkey (WebAuthn) registration and sign-in beside account passwords.
		services.TryAddSingleton(TimeProvider.System);
		services.AddSingleton<Server.Authentication.Passkeys.PasskeyRelyingParty>();
		services.AddSingleton<Server.Authentication.Passkeys.PasskeyCeremonyStore>();
		services.AddSingleton<Server.Authentication.Passkeys.PasskeyService>();
		services.AddSingleton<BanEnforcementService>();
		// Library-layer call sites (AccountService, SitelockController) depend on IBanEnforcer, not
		// the concrete Server-layer BanEnforcementService, so Library stays off Server.
		services.AddSingleton<IBanEnforcer>(sp => sp.GetRequiredService<BanEnforcementService>());
		services.AddHostedService<BootstrapService>();
		// Poses and scenes counted for the staff activity reports; ActivityFlushService writes them.
		services.AddSingleton<IActivityLedger, ActivityLedger>();
		services.AddSingleton<IActivityReportService, ActivityReportService>();
		services.TryAddSingleton(TimeProvider.System);
		services.AddSingleton<IMemoStore, MemoStore>();
		services.AddSingleton<SetupService>();
		services.AddSingleton<GameFeatureService>();
		services.AddSingleton<StarterWikiService>();
		services.AddSingleton<StarterWorldService>();
		services.AddSingleton<StaffLevelService>();
		services.AddSingleton<IGameFeatureReader>(sp => sp.GetRequiredService<GameFeatureService>());
		services.AddScoped<OnboardingPresentationService>();
		services.AddScoped<Services.BuiltApplicationRegistration>();
		services.AddScoped<OnboardingCapabilityService>();
		services.AddScoped<AdministratorChecklistDetector>();
		services.AddScoped<IOnboardingCommandProbe, OnboardingCommandProbe>();
		services.AddSingleton<HandlerSetupService>();
		services.AddSingleton<MushCnfImportService>();
		services.AddSingleton<Implementation.Services.ConfiguredAliasImport>();
		// Secrets the server holds for itself, encrypted with the Data Protection key ring; a plugin
		// declares the ones it reads with a SecretDefinition singleton of its own.
		services.AddSingleton(_ => SecretStoreOptions.FromEnvironment());
		services.AddSingleton(SecretDefinition.SqlPassword);
		services.AddSingleton(SecretDefinition.EmailPassword);
		services.AddSingleton(SecretDefinition.IntermudPassword);
		// Directory listings: mu*index (SHARPMUSH_MUINDEX_URL, else mu-index.com) and Intermud-3.
		services.AddHttpClient(Services.Listings.MuIndexClient.HttpClientName, client =>
		{
			client.BaseAddress = new Uri(Environment.GetEnvironmentVariable("SHARPMUSH_MUINDEX_URL") is { Length: > 0 } muIndexUrl
				? muIndexUrl.TrimEnd('/') + "/"
				: Services.Listings.MuIndexClient.DefaultBaseAddress);
			client.Timeout = TimeSpan.FromSeconds(15);
			client.DefaultRequestHeaders.UserAgent.ParseAdd($"SharpMUSH/{SharpMUSH.Implementation.Generated.VersionInfo.SharpMUSHVersion}");
		});
		services.AddSingleton<Services.Listings.MuIndexClient>();
		services.AddSingleton<Services.Listings.Intermud.IntermudService>();
		services.AddHostedService(sp => sp.GetRequiredService<Services.Listings.Intermud.IntermudService>());
		services.AddSingleton<Services.Listings.DirectoryListingService>();
		services.AddHostedService<Services.Listings.DirectoryListingRefreshService>();
		services.AddSingleton<SharpMUSH.Library.Email.IEmailService, Services.SmtpEmailService>();
		services.AddSingleton<ISecretStore, SecretStore>();
		// Web push: the VAPID key (a secret made on first use), the sender, and which portal tabs are in view.
		services.Configure<Services.WebPushOptions>(configuration.GetSection(Services.WebPushOptions.Section));
		services.AddSingleton(Services.WebPushService.VapidSecret);
		services.AddSingleton<Services.WebPushService>();
		services.AddSingleton<SharpMUSH.Library.Push.IWebPushService>(sp => sp.GetRequiredService<Services.WebPushService>());
		services.AddHostedService(sp => sp.GetRequiredService<Services.WebPushService>());
		services.AddSingleton<SharpMUSH.Library.Push.IPortalPresence, SharpMUSH.Library.Push.PortalPresence>();
		services.AddSingleton<ISqlService, SqlService>();
		services.AddSingleton<IPackageManifestService, PackageManifestService>();
		services.AddSingleton<IPackagePlanService, PackagePlanService>();
		// Parser-layer runner for package AINSTALL/AUPDATE softcode; required by PackageInstallService.
		services.AddSingleton<IPackageLifecycleRunner, SharpMUSH.Implementation.Services.PackageLifecycleRunner>();
		// The plugin-package installer and the host's SHARPMUSH_PLUGIN_INSTALL switch (on unless set to false).
		services.AddSingleton(_ => PluginInstallOptions.FromEnvironment());
		services.AddSingleton<IPluginPackageInstaller, PluginPackageInstaller>();
		services.AddSingleton<SharpMUSH.Library.Applications.UiPackageStore>();
		// The authorization server: apps staff register, players' grants, and the tokens apps act with (api/oauth).
		// Apps that describe themselves at an https client_id are read through a client that reaches only public addresses.
		var privateMetadataHosts = configuration.GetSection(Services.ClientMetadataFetcher.PrivateHostsKey).Get<string[]>() ?? [];
		services.AddHttpClient(Services.ClientMetadataFetcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
			.ConfigurePrimaryHttpMessageHandler(() => Services.ClientMetadataFetcher.Handler(privateMetadataHosts));
		services.AddSingleton<SharpMUSH.Library.OAuth.IClientMetadataFetcher, Services.ClientMetadataFetcher>();
		services.AddSingleton<SharpMUSH.Library.OAuth.OAuthService>();
		services.AddSingleton<SharpMUSH.Library.OAuth.IOAuthService>(sp => sp.GetRequiredService<SharpMUSH.Library.OAuth.OAuthService>());
		services.AddSingleton<SharpMUSH.Library.OAuth.IOAuthAppReview>(sp => sp.GetRequiredService<SharpMUSH.Library.OAuth.OAuthService>());
		// The Packages page's Plugins tab and @plugin: what runs, turning plugins on and off, and portal uploads.
		services.AddSingleton<Services.PluginAdministrationService>();
		services.AddSingleton<IPluginAdministration>(sp => sp.GetRequiredService<Services.PluginAdministrationService>());
		services.AddSingleton<Services.PluginUploadStore>();
		// Newer versions of the bundled packages, published beside this server's release (SHARPMUSH_BUNDLED_UPDATES_URL).
		services.AddHttpClient(Services.BundledPackageUpdates.HttpClientName, client =>
		{
			client.Timeout = TimeSpan.FromSeconds(10);
			client.DefaultRequestHeaders.UserAgent.ParseAdd($"SharpMUSH/{SharpMUSH.Implementation.Generated.VersionInfo.SharpMUSHVersion}");
		});
		services.AddSingleton(sp => Services.BundledPackageUpdateOptions.Parse(
			Environment.GetEnvironmentVariable(Services.BundledPackageUpdateOptions.Variable), sp.GetRequiredService<EngineVersion>()));
		services.AddSingleton<Services.BundledPackageUpdates>();
		services.AddSingleton<Services.PackageManifestResolver>();
		services.AddSingleton<Services.PackageBatchRunRegistry>();
		services.AddScoped<Services.PackageBatchService>();
		services.AddSingleton<IServerRestart, Services.ServerRestartService>();
		// Serves a managed plugin's compiled UI assembly bytes to the WASM client, re-verifying them against
		// the Phase-4 install-time SHA-256 sidecar before serving. The PluginsUiController gates it on
		// allow_browser_code; this provider enforces the hash/traversal guards regardless. It reads the installed
		// plugins' directory, where the installer writes the assembly and its sidecar (#2874).
		services.AddSingleton<IPluginUiAssemblyProvider>(sp =>
			new FileSystemPluginUiAssemblyProvider(
				sp.GetRequiredService<ILogger<FileSystemPluginUiAssemblyProvider>>(),
				sp.GetRequiredService<PluginDirectories>().Installed));
		services.AddSingleton<Services.MapViewCatalog>();
		// One process-wide lock every package operation holds from its registry read to its last write (#1484).
		services.AddSingleton<IPackageOperationGate, PackageOperationGate>();
		// A package's roles, permissions, categories and @job schedules (manifest format 1.2).
		services.AddSingleton<IPackageDeclarationService, PackageDeclarationService>();
		services.AddSingleton<IPackageSettingService, PackageSettingService>();
		services.AddPackageWriteTransactions<SharpMUSH.Database.Lightning.LightningDatabase>();
		services.AddSingleton<IPackageWikiService, PackageWikiService>();
		services.AddSingleton(EngineVersion.Parse(Implementation.Generated.VersionInfo.SharpMUSHVersion));
		// Wrapped so every portal tab reads its permissions again after a package changes roles or grants.
		services.AddSingleton<PackageInstallService>();
		services.AddSingleton<IPackagePrivilegeService>(sp => sp.GetRequiredService<PackageInstallService>());
		services.AddSingleton<IPackageSlotOrderService>(sp => sp.GetRequiredService<PackageInstallService>());
		// Tile map packages (kind: tile_map) add the tile sets the World map is drawn with. Theme style packages (kind: theme_style) add choices to the theme editor's style settings. Sound pack packages (kind: sound_pack), layout style packages (kind: layout_style) and theme packages (kind: theme) install
		// their sound packs, layout styles and themes beside the game's; every other kind goes on to the installer,
		// through the step that stores the pictures a package's wiki pages show (images:).
		services.AddSingleton<IPackageInstallService>(sp => new PermissionNoticePackageInstallService(
			new Implementation.Services.TileMapPackageInstallService(
			new Implementation.Services.ThemeStylePackageInstallService(
			new Implementation.Services.SoundPackPackageInstallService(
			new Implementation.Services.LayoutPackageInstallService(
			new Implementation.Services.ThemePackageInstallService(
				new Implementation.Services.WikiImagePackageInstallService(
					sp.GetRequiredService<PackageInstallService>(),
					sp.GetRequiredService<IPackageRegistryService>(),
					sp.GetRequiredService<IWikiAssetService>(),
					sp.GetRequiredService<IWikiService>(),
					sp.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>(),
					sp.GetRequiredService<IConfigOptionWriter>(),
					sp.GetRequiredService<ILogger<Implementation.Services.WikiImagePackageInstallService>>()),
				sp.GetRequiredService<IPackageRegistryService>(),
				sp.GetRequiredService<IPackageOperationGate>(),
				sp.GetRequiredService<Implementation.Services.PortalThemeService>(),
				sp.GetRequiredService<IWikiAssetService>(),
				sp.GetRequiredService<EngineVersion>(),
				sp.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>(),
				sp.GetRequiredService<ILogger<Implementation.Services.ThemePackageInstallService>>()),
				sp.GetRequiredService<IPackageRegistryService>(),
				sp.GetRequiredService<IPackageOperationGate>(),
				sp.GetRequiredService<Implementation.Services.PortalLayoutStyleService>(),
				sp.GetRequiredService<EngineVersion>()),
				sp.GetRequiredService<IPackageRegistryService>(),
				sp.GetRequiredService<IPackageOperationGate>(),
				sp.GetRequiredService<Implementation.Services.SoundPackService>(),
				sp.GetRequiredService<IWikiAssetService>(),
				sp.GetRequiredService<EngineVersion>(),
				sp.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>(),
				sp.GetRequiredService<ILogger<Implementation.Services.SoundPackPackageInstallService>>()),
				sp.GetRequiredService<IPackageRegistryService>(),
				sp.GetRequiredService<IPackageOperationGate>(),
				sp.GetRequiredService<Implementation.Services.ThemeStyleChoiceService>(),
				sp.GetRequiredService<Implementation.Services.PortalThemeService>(),
				sp.GetRequiredService<IWikiAssetService>(),
				sp.GetRequiredService<EngineVersion>(),
				sp.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>(),
				sp.GetRequiredService<ILogger<Implementation.Services.ThemeStylePackageInstallService>>()),
				sp.GetRequiredService<IPackageRegistryService>(),
				sp.GetRequiredService<IPackageOperationGate>(),
				sp.GetRequiredService<Implementation.Services.TileMapService>(),
				sp.GetRequiredService<EngineVersion>()),
			sp.GetRequiredService<PortalPermissionNotices>()));
		// Portal package operations run as queue entries, after a pre-operation backup (#1332, #1333).
		services.AddSingleton<IPackageOperationRunner, PackageOperationRunner>();
		services.AddSingleton<IPackageAuthoringService, PackageAuthoringService>();
		services.AddSingleton<IPackageSourceService>(sp =>
			new Services.GitPackageSourceService(sp.GetRequiredService<IPackageManifestService>(),
				cacheRoot: Services.GitPackageSourceService.FolderForWorld(sp.GetRequiredService<LightningWorldPath>().Value,
					Environment.GetEnvironmentVariable(Services.GitPackageSourceService.PathVariable)),
				secrets: sp.GetRequiredService<ISecretStore>(),
				registry: sp.GetRequiredService<IPackageRegistryService>(),
				packageGate: sp.GetRequiredService<IPackageOperationGate>(),
				fetchReuse: Services.GitPackageSourceService.ServerFetchReuse));
		services.AddSingleton<ICommunicationService, CommunicationService>();
		services.AddSingleton<SpeechService>();
		services.AddSingleton<ILockService, LockService>();
		services.AddSingleton<IGameBroadcastService, GameBroadcastService>();
		services.AddSingleton<ConnectionAnnounceService>();
		services.AddSingleton<IConnectionAnnounceService>(sp => sp.GetRequiredService<ConnectionAnnounceService>());
		services.AddSingleton<IConnectionHoldAnnounceService>(sp => sp.GetRequiredService<ConnectionAnnounceService>());
		services.AddSingleton<IChannelBroadcastService, Implementation.Services.ChannelBroadcastService>();
		services.AddSingleton<IGameMessageService, Implementation.Services.GameMessageService>();
		services.AddSingleton<Implementation.Services.ThemeStyleChoiceService>();
		services.AddSingleton<Implementation.Services.PortalThemeService>();
		services.AddSingleton<IPortalThemeService>(sp => sp.GetRequiredService<Implementation.Services.PortalThemeService>());
		services.AddSingleton<Implementation.Services.PortalLayoutStyleService>();
		services.AddSingleton<IPortalLayoutStyleService>(sp => sp.GetRequiredService<Implementation.Services.PortalLayoutStyleService>());
		services.AddSingleton<Implementation.Services.SoundPackService>();
		services.AddSingleton<Implementation.TileMaps.ITilePictureCodec, Services.TilePictureCodec>();
		services.AddSingleton<Implementation.Services.TileMapService>();
		services.AddSingleton<Implementation.Services.MapPictureStore>();
		services.AddSingleton<Implementation.Services.PluginMapEffectCatalog>();
		services.AddSingleton<Implementation.Services.MapEffectCatalog>();
		services.AddSingleton<Implementation.Services.MapSoftcode>();
		services.AddSingleton<Implementation.Services.MapPictureService>();
		services.AddSingleton<Implementation.Services.MapMarkService>();
		services.AddSingleton<Implementation.Services.TimeOfDayService>();
		services.AddSingleton<ILayoutThemeService, Implementation.Services.LayoutThemeService>();
		services.AddSingleton<IHouseLookService, Implementation.Services.HouseLookService>();
		services.AddSingleton<IConfigOptionWriter, ConfigOptionWriter>();
		services.AddSingleton<IBooleanExpressionParser, BooleanExpressionParser>();
		services.AddSingleton<ICommandDiscoveryService, CommandDiscoveryService>();
		services.AddSingleton<ISortService, SortService>();
		services.AddSingleton<IHookService, HookService>();
		services.AddSingleton<IFreedObjectCleanup, FreedObjectHookCleanup>();
		// Forgets the hooks, global functions and added commands that target objects which are going
		// (package uninstall, the PennMUSH import's package removal). Reached through Lazy<T>: it holds
		// the command library, which reaches nearly every service.
		services.AddSingleton<Implementation.Services.RuntimeRegistrationService>();
		services.AddSingleton<IRuntimeRegistrationService>(sp => sp.GetRequiredService<Implementation.Services.RuntimeRegistrationService>());
		// The commands packages declare (commands:), added again on every boot (PackageCommandBootstrapService).
		services.AddSingleton<IPackageCommandRegistrar>(sp => sp.GetRequiredService<Implementation.Services.RuntimeRegistrationService>());
		services.AddSingleton<IEventService, EventService>();
		services.AddSingleton<IBackupRunner, BackupRunner>();
		services.AddSingleton<IFeedService, FeedService>();
		// Inbound HTTP: run http_handler <METHOD> attributes as commands (see help sharphttp).
		services.AddSingleton<IHttpOutputCapture, HttpOutputCapture>();
		services.AddSingleton<IHttpHandlerCommandDispatcher, HttpHandlerCommandService>();
		// Portal commands (POST api/commands): run as the session's character, its output copied back.
		services.AddSingleton<ICommandOutputCapture, CommandOutputCapture>();
		services.AddSingleton<IPipeOutputCapture, PipeOutputCapture>();
		// dbg: each player's running trace, so dbg/stop finds it.
		services.AddSingleton<DebugTraces>();
		services.Configure<PortalCommandOptions>(configuration.GetSection(PortalCommandOptions.Section));
		services.AddSingleton<IPortalCommandService, PortalCommandService>();
		services.AddSingleton<PortalBatchRuns>();
		services.AddSingleton<IWarningService, WarningService>();
		services.AddSingleton<IChannelMessageIdSource, ChannelMessageIdSource>();
		services.AddSingleton<IPageLogService, PageLogService>();
		services.AddSingleton<IConfigConflictService, ConfigConflictService>();
		services.AddSingleton<ConfigHelpTopicIndex>();
		services.AddSingleton<IAuditLog, AuditLog>();
		services.AddSingleton<IChannelBufferService, FeedChannelBufferService>();
		services.AddSingleton<IListenPatternMatcher, ListenPatternMatcher>();
		services.AddSingleton<IListenerRoutingService, ListenerRoutingService>();
		services.AddSingleton<PennMUSHDatabaseParser>();
		services.AddSingleton<IPennMUSHDatabaseConverter, PennMUSHDatabaseConverter>();
		services.AddIsolatedDatabaseImports();

		// Wiki subsystem — WikiStoreService over concrete MediatorWikiStore; handlers use the provider IWikiStore.
		// RegisterDatabaseProvider composes the facade without replacing the provider registration.
		services.AddSingleton<WikiMarkdigPipeline>();

		// Locale fallback rules (pure) and the one localized-read service every reader path goes through.
		services.AddSingleton<IWikiLocaleResolver, WikiLocaleResolver>();
		services.AddSingleton<IWikiLocalizationService, WikiLocalizationService>();

		// Who may read, create, edit and delete which wiki page: the portal, @wiki and the wiki functions all ask here.
		services.AddSingleton<ICharacterBiographyControl, CharacterBiographyControl>();
		services.AddSingleton<IWikiReaderRoles, WikiReaderRoles>();
		services.AddSingleton<IWikiReaderLocks, WikiReaderLocks>();
		services.AddSingleton<IWikiAccessService, WikiAccessService>();
		// A page's ::: embed blocks, answered for each reader when it is shown.
		services.AddSingleton<IWikiEmbedService, WikiEmbedService>();
		services.AddSingleton<WikiMemberChanges>();
		services.AddSingleton<IWikiMembersService, WikiMembersService>();

		// Package, application, layout and role registries are the database provider too
		// (see RegisterDatabaseProvider).
		services.AddSingleton<IPermissionResolver, PermissionResolver>();
		services.AddSingleton<IAdministrativeCapabilityService, AdministrativeCapabilityService>();
		// Role changes go through the auditing decorator, so every one from either surface is recorded once, then
		// through the one that tells every portal tab when a role's or permission's meaning changed.
		services.AddSingleton<RoleManagementService>();
		services.AddSingleton<AuditingRoleManagementService>();
		services.AddSingleton<PortalPermissionNotices>();
		services.AddSingleton<Library.Plugins.IAccountChangeListener>(sp => sp.GetRequiredService<PortalPermissionNotices>());
		services.AddSingleton<IRoleManagementService>(sp => new PermissionNoticeRoleManagementService(
			sp.GetRequiredService<AuditingRoleManagementService>(), sp.GetRequiredService<PortalPermissionNotices>()));
		services.AddSingleton<SharpMUSH.Library.Services.RecurringJobs.IRecurringJobService, SharpMUSH.Library.Services.RecurringJobs.RecurringJobService>();
		services.AddSingleton<SharpMUSH.Library.Services.Snapshots.IObjectSnapshotService, SharpMUSH.Library.Services.Snapshots.ObjectSnapshotService>();
		services.AddHttpContextAccessor();
		services.AddTransient<Microsoft.AspNetCore.Authentication.IClaimsTransformation, FreshPermissionClaimsTransformation>();
		services.AddSingleton<IWikiAssetService, Server.Services.FileSystemWikiAssetService>();
		services.AddSingleton<IWikiImageSizes, Server.Services.WikiAssetImageSizes>();
		services.AddSingleton<Server.Services.PngPictureService>();

		// Scene subsystem — ISceneService is NO LONGER implemented by core providers. It is registered by
		// the Scene plugin's IServiceRegistrar (ScenePlugin.RegisterServices -> services.AddSceneSystem),
		// which builds its storage over the host-shared Lightning storage accessor registered above and
		// wraps it with any registered behaviors. Removing the plugin leaves core with no scene storage.

		// Pre-render cache for bot-facing static HTML (backed by the shared IMemoryCache from FusionCache setup).
		services.AddMemoryCache();
		services.AddSingleton<Server.Services.IPrerenderCacheService, Server.Services.PrerenderCacheService>();
		services.AddSingleton<Server.Services.SitemapCache>();
		// One name lookup per distinct editor per request, for the wiki DTOs' LastEditedBy / EditorName.
		services.AddScoped<Server.Services.IWikiNameResolver, Server.Services.WikiNameResolver>();

		services.AddSingleton<ITextFileService, Implementation.Services.TextFileService>();
		services.AddSingleton<ILocalizedTextFileService, Implementation.Services.LocalizedTextFileService>();
		// Shared by the in-game HELP/NEWS/AHELP commands and the portal's /api/help endpoints, so a
		// topic resolves identically at a telnet prompt and in a browser.
		services.AddSingleton<IHelpTopicResolver, Implementation.Services.HelpTopicResolver>();

		// oob() and @oob share one sender.
		services.AddSingleton<Implementation.Services.IOutOfBandDelivery, Implementation.Services.OutOfBandDelivery>();
		services.AddSingleton<ILibraryProvider<FunctionDefinition>, Functions>();
		services.AddNativeCharacterCredentials();
		services.AddSingleton<ILibraryProvider<CommandDefinition>, Commands>();
		// In-memory registry of global user-defined functions (@function). Not persisted:
		// durability comes from re-running @function on boot via the @STARTUP attribute pass.
		services.AddSingleton<IUserDefinedFunctionService, UserDefinedFunctionService>();
		// Writes function_restrictions into that registry's built-in restriction overlay.
		services.AddSingleton<ConfiguredFunctionRestrictions>();
		services.AddSingleton(x => x.GetService<ILibraryProvider<FunctionDefinition>>()!.Get());
		services.AddSingleton(x => x.GetService<ILibraryProvider<CommandDefinition>>()!.Get());

		// Generic "plugins changed" notifier: after a plugin unload/reload, the PluginManager fires this to
		// broadcast ReceivePluginsChanged to every connected portal client, which forces a hard browser refresh
		// (the only way to reclaim a compiled component assembly loaded into the WASM runtime). Registered
		// before the PluginManager so its optional IPluginChangeNotifier ctor param resolves.
		services.AddSingleton<IPluginChangeNotifier, Server.Services.SignalRPluginChangeNotifier>();
		// C# plugin loader: discovers plugins/ DLLs at boot and registers their [SharpCommand]/[SharpFunction]
		// into the live command/function libraries with IsSystem=true (see PluginBootstrapService below).
		services.AddSingleton<IPluginManager, Implementation.Services.PluginManager>();
		// Phase 2b engine-extension hooks: the dispatcher the engine consults at its command/object seams,
		// reading the hook buckets the PluginCatalog collected. (Connection hooks are wired as
		// IConnectionService.ListenState listeners by PluginBootstrapService.)
		services.AddSingleton<IPluginHookDispatcher, Implementation.Services.PluginHookDispatcher>();

		return services;
	}

	/// <summary>Strongly-typed options, the Mediator pipeline, the parser and the shared HTTP clients.</summary>
	public static IServiceCollection AddSharpMushOptions(this IServiceCollection services, string colorFile)
	{
		services.AddSingleton<IOptionsFactory<SharpMUSHOptions>, OptionsService>();
		services.AddSingleton<IOptionsFactory<ColorsOptions>, ReadColorsOptionsFactory>();
		services.AddSingleton<ConfigurationReloadService>();
		services.AddSingleton<IOptionsChangeTokenSource<SharpMUSHOptions>>(sp =>
			sp.GetRequiredService<ConfigurationReloadService>());
		services.AddSingleton<ObjectVersions>();
		services.AddSingleton<SharpMUSH.Implementation.Visitors.ExecutorDebugFlags>();
		services.AddSingleton<SharpMUSH.Implementation.Parsing.SoftcodeParseCache>();
		services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(CacheInvalidationBehavior<,>));
		services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(QueryCachingBehavior<,>));
		services.AddSingleton(typeof(IStreamPipelineBehavior<,>), typeof(StreamQueryCachingBehavior<,>));
		services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(UnkeptQueryBehavior<,>));
		services.AddSingleton(typeof(IStreamPipelineBehavior<,>), typeof(UnkeptStreamQueryBehavior<,>));
		services.AddSingleton<IMUSHCodeParser, MUSHCodeParser>();
		// Lazy<T> for the services only reachable through a cycle: the lock service owns the expression
		// parser, and the locate and attribute services reach the lock service through permissions.
		services.AddTransient(typeof(Lazy<>), typeof(Library.Services.LazyService<>));
		services.AddSingleton<ILockEvaluationServices, Implementation.Services.LockEvaluationServices>();
		// Shared MUSH code intelligence — the single source of truth behind both the
		// Language Server (for editors) and the in-server MCP tools (for agents/tooling).
		services.AddSingleton<IMushCodeAnalyzer, MushCodeAnalyzer>();
		services.AddOptions<AnalysisExecutionOptions>().BindConfiguration("Mcp").BindConfiguration("Analysis");
		services.AddSingleton(provider => new AnalysisExecutor(provider.GetRequiredService<IOptions<AnalysisExecutionOptions>>(), provider.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping));
		services.AddSingleton<IAnalysisSessionFactory, SharpMUSH.Server.Services.AnalysisSessionFactory>();
		services.AddSingleton<IAnalysisCatalog>(provider =>
		{
			var parser = provider.GetRequiredService<SharpMUSH.Library.ParserInterfaces.IMUSHCodeParser>();
			return new LiveAnalysisCatalog(parser.FunctionLibrary, parser.CommandLibrary,
				provider.GetRequiredService<IUserDefinedFunctionService>(), provider.GetRequiredService<ILockService>());
		});
		services.AddSingleton<IValidateService, ValidateService>();
		services.AddKeyedSingleton(nameof(colorFile), colorFile);
		services.AddOptions<SharpMUSHOptions>().ValidateOnStart();
		// ValidateSharpOptions, not the generated validator directly: it delegates to the generated one and
		// adds the checks the generator cannot express (currently Wiki.DefaultLocale being a real culture).
		// Registering the generated validator here would silently skip those.
		//
		// Singleton, because the only thing that resolves it is the singleton OptionsService — see its
		// remarks for why that factory runs the validators itself. A scoped validator is a captive
		// dependency of a singleton factory, and nothing noticed while nothing ran it.
		services.AddSingleton<IValidateOptions<SharpMUSHOptions>, ValidateSharpOptions>();
		// The default locks are checked against the lock grammar, which SharpMUSH.Configuration cannot reach.
		services.AddSingleton<IValidateOptions<SharpMUSHOptions>, Implementation.Services.ValidateDefaultLocks>();
		services.AddOptions<ColorsOptions>().ValidateOnStart();
		services.AddSingleton<IOptionsWrapper<SharpMUSHOptions>, Library.Services.OptionsWrapper<SharpMUSHOptions>>();
		services.AddSingleton<IOptionsWrapper<ColorsOptions>, Library.Services.OptionsWrapper<ColorsOptions>>();
		services.AddHttpClient();
		services.AddHttpClient("api")
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
			{
				AutomaticDecompression = System.Net.DecompressionMethods.GZip
																 | System.Net.DecompressionMethods.Deflate
																 | System.Net.DecompressionMethods.Brotli
			});
		// @http with a secret in its headers: no redirects, so the secret goes only to the host it is bound to.
		services.AddHttpClient(SharpMUSH.Implementation.Commands.Commands.SecretHttpClient)
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
			{
				AllowAutoRedirect = false,
				AutomaticDecompression = System.Net.DecompressionMethods.GZip
																 | System.Net.DecompressionMethods.Deflate
																 | System.Net.DecompressionMethods.Brotli
			});
		// Web push: a subscription may name any https endpoint, so pushes go through a client that reaches only public
		// addresses (and the operator's WebPush:PrivateHosts), with no redirects.
		services.AddHttpClient(Services.WebPushService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
			.ConfigurePrimaryHttpMessageHandler(sp => Services.ClientMetadataFetcher.Handler(
				sp.GetRequiredService<IOptions<Services.WebPushOptions>>().Value.PrivateHosts));
		services.AddMediator();

		return services;
	}

	/// <summary>Serilog, read from configuration, replacing the default providers.</summary>
	public static IServiceCollection AddSharpMushLogging(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddLogging(logging =>
		{
			logging.ClearProviders();

			var loggerConfig = new LoggerConfiguration()
				.ReadFrom.Configuration(configuration);

			logging.AddSerilog(loggerConfig.CreateLogger());
		});

		return services;
	}

	/// <summary>NATS, joined as the main process rather than as a bridge client.</summary>
	public static IServiceCollection AddSharpMushMessaging(this IServiceCollection services, string natsUrl)
	{
		services.AddNatsMainProcessMessaging(
			options => { options.Url = natsUrl; },
			x =>
			{
				x.AddConsumer<Consumers.TelnetInputConsumer, TelnetInputMessage>();
				x.AddConsumer<Consumers.WebSocketInputConsumer, WebSocketInputMessage>();
				x.AddConsumer<Consumers.InputRefusedConsumer, InputRefusedMessage>();
				x.AddConsumer<Consumers.GMCPSignalConsumer, GMCPSignalMessage>();
				x.AddConsumer<Consumers.GMCPNegotiatedConsumer, GMCPNegotiatedMessage>();
				x.AddConsumer<Consumers.GMCPSupportsConsumer, GMCPSupportsMessage>();
				x.AddConsumer<Consumers.ClientIdentityConsumer, ClientIdentityMessage>();
				x.AddConsumer<Consumers.ClientTimeZoneConsumer, ClientTimeZoneMessage>();
				x.AddConsumer<Consumers.FormSentConsumer, FormSentMessage>();
				x.AddConsumer<Consumers.MSDPUpdateConsumer, MSDPUpdateMessage>();
				x.AddConsumer<Consumers.NAWSUpdateConsumer, NAWSUpdateMessage>();
				x.AddConsumer<Consumers.ConnectionEstablishedConsumer, ConnectionEstablishedMessage>();
				x.AddConsumer<Consumers.ConnectionClosedConsumer, ConnectionClosedMessage>();
				x.AddConsumer<Consumers.SessionResumeConsumer, SessionResumeRequestMessage>();
				x.AddConsumer<Consumers.SessionRecallConsumer, SessionRecallRequestMessage>();
				x.AddConsumer<Consumers.SessionResumedConsumer, SessionResumedMessage>();
				x.AddConsumer<Consumers.SessionDetachedConsumer, SessionDetachedMessage>();
				x.AddConsumer<Consumers.PuebloNegotiatedConsumer, PuebloNegotiatedMessage>();
				x.AddConsumer<Consumers.MxpNegotiatedConsumer, MxpNegotiatedMessage>();
				x.AddConsumer<Consumers.TerminalTypeNegotiatedConsumer, TerminalTypeNegotiatedMessage>();
				x.AddConsumer<Consumers.TerminalReportConsumer, TerminalReportMessage>();
				x.AddConsumer<Consumers.TelnetNegotiatedConsumer, TelnetNegotiatedMessage>();
				x.AddConsumer<Consumers.MSSPReportRequestConsumer, MSSPReportRequestMessage>();
				x.AddConsumer<Consumers.TelnetListenersConsumer, TelnetListenersMessage>();
				x.AddConsumer<Consumers.ConnectionTrafficReportConsumer, ConnectionTrafficReportMessage>();
			});

		// The engine cache. Its own bounded memory cache rather than the registered one (which the
		// prerender service shares), and the per-query profiles applied by the caching behaviours -
		// see CacheEntryProfile for the fail-safe rule. The registered default is the Tagged profile,
		// the one that can never serve stale: an ad-hoc caller that only sets a duration (the account
		// claims cache, invalidated by tag when a ban or role change lands) inherits everything else
		// from here, and must not inherit fail-safe. Only the caching behaviour hands out the Object

		return services;
	}

	/// <summary>
	/// FusionCache — the shared cache and the dedicated compiled-expression one — and Quartz. Quartz
	/// runs a single thread on purpose: serial execution is what gives the command queue PennMUSH's
	/// FIFO ordering.
	/// </summary>
	public static IServiceCollection AddSharpMushCachingAndScheduling(this IServiceCollection services)
	{
		// profile, and only to queries whose invalidation is by key.
		services.AddFusionCache()
			.TryWithAutoSetup()
			.WithMemoryCache(_ => new MemoryCache(new MemoryCacheOptions
			{
				SizeLimit = CacheEntryProfiles.MemoryCacheSizeLimit,
				CompactionPercentage = CacheEntryProfiles.MemoryCacheCompactionPercentage,
			}))
			.WithDefaultEntryOptions(CacheEntryProfiles.Tagged)
			// With any logger at all, FusionCache builds an operation-id string for every call, hits
			// included, and every tag check is a call. Under the Error level appsettings sets for it, the
			// only messages left are serializer and plugin errors, and this memory-only cache has neither.
			.WithoutLogger();

		// Dedicated cache for compiled boolean-lock expressions.
		// Uses a size-limited memory cache (max 1024 entries, 25% compaction) so rarely-used
		// entries are evicted first under memory pressure while hot entries stay resident.
		services.AddFusionCache(Startup.CompiledExpressionsCacheName)
			.WithMemoryCache(_ => new MemoryCache(new MemoryCacheOptions
			{
				SizeLimit = 1024,
				CompactionPercentage = 0.25,
			}))
			.AsKeyedServiceByCacheName();

		// The answers @respond/cache keeps, bounded by their size in bytes.
		services.AddFusionCache(HttpResponseCache.CacheName)
			.WithMemoryCache(_ => new MemoryCache(new MemoryCacheOptions { SizeLimit = HttpResponseCache.MaxBytes }))
			.AsKeyedServiceByCacheName();
		services.AddSingleton<HttpResponseCache>();
		services.AddQuartz(x =>
		{
			x.UseInMemoryStore();
			// Serial execution ensures FIFO queue ordering, matching PennMUSH behavior
			// where the command queue processes one entry at a time.
			x.UseDefaultThreadPool(tp => tp.MaxConcurrency = 1);
		});
		// Single web credential: the account-session token. AccountSession is the default
		// scheme in production; DebugAuth remains the dev default (auto-admin). MushBasic

		return services;
	}
}
