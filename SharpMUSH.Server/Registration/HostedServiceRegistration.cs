using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Server.Services;
using Quartz;
using SharpMUSH.Library.Services.Interfaces;
namespace SharpMUSH.Server.Registration;

/// <summary>
/// The background services the host starts. Order matters in one place and is commented where it
/// does: plugins load before softcode packages and startup attributes run.
/// </summary>
internal static class HostedServiceRegistration
{
	/// <summary>Bootstrap, reconciliation, monitoring, scheduled work and the conversion worker.</summary>
	public static IServiceCollection AddSharpMushHostedServices(this IServiceCollection services)
	{
		services.AddQuartzHostedService();
		services.AddHostedService<StartupHandler>();
		// Load C# plugins before softcode packages/startup attributes run, so plugin commands/functions
		// are present in the libraries when later bootstrap stages execute.
		services.AddHostedService<Services.PluginBootstrapService>();
		// The installed packages' commands (commands:), after plugin commands and before the restrictions that may name them.
		services.AddHostedService<Services.PackageCommandBootstrapService>();
		// Apply configured command_restrictions here and nowhere else: after plugin commands are in the
		// library, so a restriction naming one is not skipped, and before any service runs softcode, so
		// a command a restriction disables cannot be used by boot @STARTUP (#1224).
		services.AddHostedService<Services.CommandRestrictionBootstrapService>();
		// function_restrictions, in the same window for the same reasons.
		services.AddHostedService<Services.FunctionRestrictionBootstrapService>();
		// One instance: the PennMUSH importer reinstalls through it the bundled packages it clears.
		services.AddSingleton<Services.DefaultPackagesBootstrapService>();
		services.AddSingleton<IBundledPackageBootstrap>(sp => sp.GetRequiredService<Services.DefaultPackagesBootstrapService>());
		services.AddHostedService(sp => sp.GetRequiredService<Services.DefaultPackagesBootstrapService>());
		// Each package object's privilege: on the role it is under the game's staff roles, once the bundled packages are in.
		services.AddHostedService<Services.PackagePrivilegeBootstrapService>();
		services.AddHostedService<Services.DefaultApplicationsBootstrapService>();
		// The game's own layout themes, before softcode can name one.
		services.AddHostedService<Services.LayoutThemeBootstrapService>();
		// dict_file's words, for suggest(words, ...).
		services.AddSingleton<Services.DictionaryWordsBootstrapService>();
		services.AddHostedService(sp => sp.GetRequiredService<Services.DictionaryWordsBootstrapService>());
		// Run @STARTUP on all objects at boot — registered after the other bootstrap services so
		// any objects/attributes they seed already exist. Re-establishes in-memory @function regs.
		services.AddHostedService<Services.StartupAttributeBootstrapService>();
		// Attribute indexes a restart interrupted carry on building where they stopped.
		services.AddHostedService<Services.AttributeIndexResumeService>();
		// A change of attribute tree separators a restart interrupted carries on renaming.
		services.AddHostedService<Services.AttributeTreeSeparatorResumeService>();
		// The wiki's fact index builds, or carries on building, in the background.
		services.AddHostedService<Services.WikiFactIndexStartupService>();
		services.AddHostedService<Services.ProtectedNumbersService>();
		// What the health endpoints and the portal's startup page read; the bridge reports into it.
		services.AddSingleton<ServerReadiness>();
		services.AddHostedService<NatsBridgeService>();
		services.AddHostedService<Services.ConnectionReconciliationService>();
		services.AddHostedService<Services.ConnectionLoggingService>();
		services.AddHostedService<Services.HealthMonitoringService>();
		services.AddHostedService<Services.ScheduledTaskManagementService>();
		services.AddHostedService<Services.HistoryRetentionScheduleService>();
		services.AddHostedService<Services.StorageCapacityMetrics>();
		services.AddHostedService<Services.FeedUpkeepService>();
		services.AddHostedService<Services.CompressionUpkeepService>();
		services.AddHostedService<Services.WarningCheckService>();
		services.AddHostedService<Services.WorldBackupScheduleService>();
		services.AddSingleton<Services.RemoteBackupCoordinator>();
		services.AddSingleton(Services.RemoteBackupCoordinator.Password);
		services.AddSingleton(Services.RemoteBackupCoordinator.AccountId);
		services.AddSingleton(Services.RemoteBackupCoordinator.AccountKey);
		services.AddHostedService<Services.RemoteBackupScheduleService>();
		services.AddSingleton(provider => new Services.ComponentUpdateCoordinator(
			new Services.UpdateAgentToken(
				provider.GetRequiredService<IConfiguration>()["SHARPMUSH_UPDATE_AGENT_TOKEN"],
				provider.GetRequiredService<IConfiguration>()["SHARPMUSH_UPDATE_AGENT_TOKEN_FILE"]),
			provider.GetService<TimeProvider>() ?? TimeProvider.System,
			provider.GetRequiredService<IGameBroadcastService>(),
			provider.GetRequiredService<IWorldBackupService>() as IUpdateBackupService,
			provider.GetRequiredService<ILogger<Services.ComponentUpdateCoordinator>>(),
			provider.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping));
		services.AddHostedService<Services.InactivityCheckService>();
		services.AddHostedService<Services.SignalEventsService>();
		services.AddHostedService<Services.RecurringJobRunner>();
		services.AddHostedService<Services.ExpiredSessionSweepService>();
		services.AddHostedService<Services.OAuthTokenSweepService>();
		services.AddHostedService<Services.ThrottleNoticeService>();
		services.AddHostedService<Services.ActivityFlushService>();
		services.AddHostedService<Services.BanExpiryService>();
		// One instance: MSSPReportRequestConsumer asks it to send.
		services.AddSingleton<Services.MsspReportPublisher>();
		services.AddHostedService(sp => sp.GetRequiredService<Services.MsspReportPublisher>());

		// Configure OpenTelemetry Metrics with GKE/Kubernetes-aware resource detection

		return services;
	}
}
