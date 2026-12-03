using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using System.Text.RegularExpressions;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Hosted service that manages scheduled task timings for warnings and purges using Quartz.NET.
/// Schedules recurring jobs to update NextWarningTime and NextPurgeTime in the UptimeData based on configuration intervals.
/// </summary>
public partial class ScheduledTaskManagementService(
	ISchedulerFactory schedulerFactory,
	IOptions<SharpMUSHOptions> options,
	ILogger<ScheduledTaskManagementService> logger) : IHostedService
{
	private readonly TimeSpan _warnInterval = ParseTimeInterval(options.Value.Warning.WarnInterval);
	private readonly TimeSpan _purgeInterval = ParseTimeInterval(options.Value.Dump.PurgeInterval);
	private IScheduler? _scheduler;

	/// <summary>
	/// Parses a PennMUSH time interval string like "1h", "10m1s", "5d" into a TimeSpan.
	/// Returns TimeSpan.Zero if the string is "0" or invalid.
	/// </summary>
	private static TimeSpan ParseTimeInterval(string interval)
	{
		if (string.IsNullOrWhiteSpace(interval) || interval == "0")
		{
			return TimeSpan.Zero;
		}

		var totalSeconds = 0.0;
		var matches = TimeIntervalRegex().Matches(interval);

		foreach (Match match in matches)
		{
			if (!double.TryParse(match.Groups[1].Value, out var value))
			{
				continue;
			}

			var unit = match.Groups[2].Value;
			totalSeconds += unit switch
			{
				"d" => value * 86400,
				"h" => value * 3600,
				"m" => value * 60,
				"s" => value,
				_ => 0
			};
		}

		return totalSeconds > 0 ? TimeSpan.FromSeconds(totalSeconds) : TimeSpan.Zero;
	}

	[GeneratedRegex(@"(\d+(?:\.\d+)?)(d|h|m|s)", RegexOptions.IgnoreCase)]
	private static partial Regex TimeIntervalRegex();

	public async Task StartAsync(CancellationToken cancellationToken)
	{
		logger.LogInformation(
			"Scheduled task management service started - warn_interval: {WarnInterval}, purge_interval: {PurgeInterval}",
			_warnInterval, _purgeInterval);

		_scheduler = await schedulerFactory.GetScheduler(cancellationToken);

		if (_warnInterval > TimeSpan.Zero)
		{
			var warningJob = JobBuilder.Create<UpdateWarningTimeJob>()
				.WithIdentity("UpdateWarningTime", "ScheduledTaskManagement")
				.UsingJobData("interval", _warnInterval.TotalSeconds)
				.Build();

			// Calculate check interval - shorter intervals need more frequent checks, but cap at 1 minute
			var checkInterval = _warnInterval < TimeSpan.FromMinutes(1) ? _warnInterval : TimeSpan.FromMinutes(1);
			if (checkInterval < TimeSpan.FromSeconds(10))
			{
				checkInterval = TimeSpan.FromSeconds(10);
			}

			var warningTrigger = TriggerBuilder.Create()
				.WithIdentity("UpdateWarningTimeTrigger", "ScheduledTaskManagement")
				.StartAt(DateTimeOffset.UtcNow.AddSeconds(10)) // Wait for StartupHandler
				.WithSimpleSchedule(x => x
					.WithInterval(checkInterval)
					.RepeatForever())
				.Build();

			await _scheduler.ScheduleJob(warningJob, warningTrigger, cancellationToken: cancellationToken);
			logger.LogInformation("Scheduled warning time update job with interval: {Interval}", checkInterval);
		}

		if (_purgeInterval > TimeSpan.Zero)
		{
			var purgeJob = JobBuilder.Create<UpdatePurgeTimeJob>()
				.WithIdentity("UpdatePurgeTime", "ScheduledTaskManagement")
				.UsingJobData("interval", _purgeInterval.TotalSeconds)
				.Build();

			// Calculate check interval - shorter intervals need more frequent checks, but cap at 1 minute
			var checkInterval = _purgeInterval < TimeSpan.FromMinutes(1) ? _purgeInterval : TimeSpan.FromMinutes(1);
			if (checkInterval < TimeSpan.FromSeconds(10))
			{
				checkInterval = TimeSpan.FromSeconds(10);
			}

			var purgeTrigger = TriggerBuilder.Create()
				.WithIdentity("UpdatePurgeTimeTrigger", "ScheduledTaskManagement")
				.StartAt(DateTimeOffset.UtcNow.AddSeconds(10)) // Wait for StartupHandler
				.WithSimpleSchedule(x => x
					.WithInterval(checkInterval)
					.RepeatForever())
				.Build();

			await _scheduler.ScheduleJob(purgeJob, purgeTrigger, cancellationToken: cancellationToken);
			logger.LogInformation("Scheduled purge time update job with interval: {Interval}", checkInterval);
		}

		// Always scheduled: page_log_retention_days is read on every run, so @config/set takes effect at the
		// next one, and pages kept while page_log was on still expire after it is turned off.
		var pageLogJob = JobBuilder.Create<PurgePageLogJob>()
			.WithIdentity("PurgePageLog", "ScheduledTaskManagement")
			.Build();
		var pageLogTrigger = TriggerBuilder.Create()
			.WithIdentity("PurgePageLogTrigger", "ScheduledTaskManagement")
			.StartAt(DateTimeOffset.UtcNow.AddMinutes(1))
			.WithSimpleSchedule(x => x
				.WithInterval(PageLogPurgeInterval)
				.RepeatForever())
			.Build();
		await _scheduler.ScheduleJob(pageLogJob, pageLogTrigger, cancellationToken: cancellationToken);

		// Always scheduled, for the same reason: recover_keep_players and recover_keep_objects are read on every run.
		var recoverJob = JobBuilder.Create<ExpireRecoverListJob>()
			.WithIdentity("ExpireRecoverList", "ScheduledTaskManagement")
			.Build();
		var recoverTrigger = TriggerBuilder.Create()
			.WithIdentity("ExpireRecoverListTrigger", "ScheduledTaskManagement")
			.StartAt(DateTimeOffset.UtcNow.AddMinutes(2))
			.WithSimpleSchedule(x => x
				.WithInterval(RecoverListExpiryInterval)
				.RepeatForever())
			.Build();
		await _scheduler.ScheduleJob(recoverJob, recoverTrigger, cancellationToken: cancellationToken);
	}

	/// <summary>How often logged pages past <c>page_log_retention_days</c> are deleted.</summary>
	public static readonly TimeSpan PageLogPurgeInterval = TimeSpan.FromHours(1);

	/// <summary>How often recover entries past <c>recover_keep_players</c> or <c>recover_keep_objects</c> are purged.</summary>
	public static readonly TimeSpan RecoverListExpiryInterval = TimeSpan.FromHours(1);

	public async Task StopAsync(CancellationToken cancellationToken)
	{
		if (_scheduler != null)
		{
			logger.LogInformation("Scheduled task management service stopping");
			// Jobs will be cleaned up by Quartz shutdown
		}
		await Task.CompletedTask;
	}

	/// <summary>
	/// Quartz job that deletes logged pages older than <c>page_log_retention_days</c> (nothing at -1). See
	/// <see cref="IPageLogService.PurgeExpiredAsync"/>.
	/// </summary>
	[DisallowConcurrentExecution]
	public class PurgePageLogJob(IPageLogService pageLog, ILogger<PurgePageLogJob> logger) : IJob
	{
		public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
		{
			try
			{
				var purged = await pageLog.PurgeExpiredAsync(context.CancellationToken);
				if (purged > 0)
				{
					logger.LogInformation("Deleted {Count} logged page copies past page_log_retention_days", purged);
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Error purging the page log");
			}
		}
	}

	/// <summary>
	/// Quartz job that purges recover entries past their retention. See <see cref="IRecoverListService.ExpireAsync"/>.
	/// </summary>
	public class ExpireRecoverListJob(IRecoverListService recoverList, ILogger<ExpireRecoverListJob> logger) : IJob
	{
		public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
		{
			try
			{
				await recoverList.ExpireAsync(DateTimeOffset.UtcNow, context.CancellationToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Error expiring the recover list");
			}
		}
	}

	/// <summary>
	/// Quartz job that updates the NextWarningTime in UptimeData.
	/// </summary>
	public class UpdateWarningTimeJob(
		IExpandedObjectDataService dataService,
		ILogger<UpdateWarningTimeJob> logger) : IJob
	{
		public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
		{
			try
			{
				var interval = TimeSpan.FromSeconds(context.JobDetail.JobDataMap.GetDouble("interval"));
				var data = await dataService.GetExpandedServerDataAsync<UptimeData>();

				if (data == null)
				{
					logger.LogWarning("UptimeData not found - skipping warning time update");
					return;
				}

				var now = DateTimeOffset.UtcNow;
				if (data.NextWarningTime <= now)
				{
					var newWarningTime = now + interval;
					data = data with { NextWarningTime = newWarningTime };
					await dataService.SetExpandedServerDataAsync(data);
					logger.LogInformation("Updated NextWarningTime to {Time}", newWarningTime);
				}
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "Error updating warning time");
			}
		}
	}

	/// <summary>
	/// Quartz job that runs the purge cycle and schedules the next one — PennMUSH's
	/// <c>purge_interval</c> timer (<c>src/timers.c</c> calling <c>purge()</c>).
	/// </summary>
	/// <remarks>
	/// The trigger fires far more often than <c>purge_interval</c> (see StartAsync's checkInterval),
	/// so <c>NextPurgeTime</c> is the real gate: the purge runs only when that deadline has passed,
	/// and the deadline is pushed forward first so a purge that outlives its own interval cannot
	/// stack up behind itself.
	/// </remarks>
	public class UpdatePurgeTimeJob(
		IExpandedObjectDataService dataService,
		IObjectDestructionService destructionService,
		IEventService eventService,
		IServiceProvider serviceProvider,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		ILogger<UpdatePurgeTimeJob> logger) : IJob
	{
		public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
		{
			try
			{
				var interval = TimeSpan.FromSeconds(context.JobDetail.JobDataMap.GetDouble("interval"));
				var data = await dataService.GetExpandedServerDataAsync<UptimeData>();

				if (data == null)
				{
					logger.LogWarning("UptimeData not found - skipping purge");
					return;
				}

				var now = DateTimeOffset.UtcNow;
				if (data.NextPurgeTime > now)
				{
					return;
				}

				var newPurgeTime = now + interval;
				await dataService.SetExpandedServerDataAsync(data with { NextPurgeTime = newPurgeTime });

				var parser = serviceProvider.GetRequiredService<IMUSHCodeParser>();
				var freed = await destructionService.PurgeAsync(parser, context.CancellationToken);

				logger.LogInformation("Purge freed {Freed} object(s); next purge at {Time}", freed, newPurgeTime);

				// PennMUSH spec: db`purge, after the scheduled purge only, never after a manual @purge.
				await eventService.TriggerEventAsync(SharpEvents.DbPurge, null);

				// Penn's timed dbck() and dump (src/timer.c:175, 235) warn about disconnected rooms and remind
				// players set ON-VACATION. SharpMUSH has neither timer, so they ride on the purge cycle.
				var options = configuration.CurrentValue;
				await ConnectedRoomCheck.WarnOwnersAsync(serviceProvider.GetRequiredService<IMediator>(),
					serviceProvider.GetRequiredService<INotifyService>(),
					serviceProvider.GetRequiredService<IPermissionService>(),
					serviceProvider.GetRequiredService<IConnectionService>(),
					new DBRef((int)options.Database.BaseRoom), options.Database.ExitsConnectRooms);
				await serviceProvider.GetRequiredService<IGameBroadcastService>()
					.BroadcastToFlagAsync("ON-VACATION", ErrorMessages.Notifications.OnVacationReminder);
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "Error running the purge cycle");
			}
		}
	}
}
