using Microsoft.Extensions.Logging;
using NSubstitute;
using Quartz;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Services;

public class ScheduledTaskManagementServiceTests
{
	private static IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions> Options()
	{
		var options = Substitute.For<IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions>>();
		options.CurrentValue.Returns(SharpMUSH.Configuration.Options.SharpMUSHOptions.Default());
		return options;
	}

	[Test]
	public async Task ParseTimeInterval_ValidHourInterval_ReturnsCorrectTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, ["1h"])!;

		await Assert.That(result).IsEqualTo(TimeSpan.FromHours(1));
	}

	[Test]
	public async Task ParseTimeInterval_ValidMinuteInterval_ReturnsCorrectTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, ["30m"])!;

		await Assert.That(result).IsEqualTo(TimeSpan.FromMinutes(30));
	}

	[Test]
	public async Task ParseTimeInterval_ValidDayInterval_ReturnsCorrectTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, ["2d"])!;

		await Assert.That(result).IsEqualTo(TimeSpan.FromDays(2));
	}

	[Test]
	public async Task ParseTimeInterval_ComplexInterval_ReturnsCorrectTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, ["1h30m"])!;

		await Assert.That(result).IsEqualTo(TimeSpan.FromMinutes(90));
	}

	[Test]
	public async Task ParseTimeInterval_ZeroString_ReturnsZeroTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, ["0"])!;

		await Assert.That(result).IsEqualTo(TimeSpan.Zero);
	}

	[Test]
	public async Task ParseTimeInterval_EmptyString_ReturnsZeroTimeSpan()
	{
		var method = typeof(ScheduledTaskManagementService).GetMethod("ParseTimeInterval",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

		var result = (TimeSpan)method!.Invoke(null, [""])!;

		await Assert.That(result).IsEqualTo(TimeSpan.Zero);
	}

	[Test]
	public async Task UpdateWarningTimeJob_UpdatesTimeWhenExpired()
	{
		var dataService = Substitute.For<IExpandedObjectDataService>();
		var logger = Substitute.For<ILogger<ScheduledTaskManagementService.UpdateWarningTimeJob>>();
		var jobContext = Substitute.For<IJobExecutionContext>();
		var jobDetail = Substitute.For<IJobDetail>();
		var jobDataMap = new JobDataMap { { "interval", 3600.0 } };

		var now = DateTimeOffset.UtcNow;
		var oldData = new UptimeData(
			StartTime: now.AddHours(-2),
			LastRebootTime: now.AddHours(-2),
			Reboots: 0,
			NextWarningTime: now.AddMinutes(-5),
			NextPurgeTime: now.AddHours(1)
		);

		dataService.GetExpandedServerDataAsync<UptimeData>().Returns(ValueTask.FromResult<UptimeData?>(oldData));
		jobContext.JobDetail.Returns(jobDetail);
		jobDetail.JobDataMap.Returns(jobDataMap);

		var job = new ScheduledTaskManagementService.UpdateWarningTimeJob(dataService, logger);

		await job.Execute(jobContext, jobContext.CancellationToken);

		await dataService.Received(1).SetExpandedServerDataAsync(
			Arg.Is<UptimeData>(d => d.NextWarningTime > now && d.NextWarningTime <= now.AddHours(1.1))
		);
	}

	[Test]
	public async Task UpdateWarningTimeJob_DoesNotUpdateWhenNotExpired()
	{
		var dataService = Substitute.For<IExpandedObjectDataService>();
		var logger = Substitute.For<ILogger<ScheduledTaskManagementService.UpdateWarningTimeJob>>();
		var jobContext = Substitute.For<IJobExecutionContext>();
		var jobDetail = Substitute.For<IJobDetail>();
		var jobDataMap = new JobDataMap { { "interval", 3600.0 } };

		var now = DateTimeOffset.UtcNow;
		var oldData = new UptimeData(
			StartTime: now.AddHours(-2),
			LastRebootTime: now.AddHours(-2),
			Reboots: 0,
			NextWarningTime: now.AddHours(1),
			NextPurgeTime: now.AddHours(1)
		);

		dataService.GetExpandedServerDataAsync<UptimeData>().Returns(ValueTask.FromResult<UptimeData?>(oldData));
		jobContext.JobDetail.Returns(jobDetail);
		jobDetail.JobDataMap.Returns(jobDataMap);

		var job = new ScheduledTaskManagementService.UpdateWarningTimeJob(dataService, logger);

		await job.Execute(jobContext, jobContext.CancellationToken);

		await dataService.DidNotReceive().SetExpandedServerDataAsync(Arg.Any<UptimeData>());
	}

	[Test]
	public async Task UpdateWarningTimeJob_HandlesNullData()
	{
		var dataService = Substitute.For<IExpandedObjectDataService>();
		var logger = Substitute.For<ILogger<ScheduledTaskManagementService.UpdateWarningTimeJob>>();
		var jobContext = Substitute.For<IJobExecutionContext>();
		var jobDetail = Substitute.For<IJobDetail>();
		var jobDataMap = new JobDataMap { { "interval", 3600.0 } };

		dataService.GetExpandedServerDataAsync<UptimeData>().Returns(ValueTask.FromResult<UptimeData?>(null));
		jobContext.JobDetail.Returns(jobDetail);
		jobDetail.JobDataMap.Returns(jobDataMap);

		var job = new ScheduledTaskManagementService.UpdateWarningTimeJob(dataService, logger);

		await job.Execute(jobContext, jobContext.CancellationToken);

		await dataService.DidNotReceive().SetExpandedServerDataAsync(Arg.Any<UptimeData>());
	}

	[Test]
	public async Task UpdatePurgeTimeJob_UpdatesTimeWhenExpired()
	{
		var dataService = Substitute.For<IExpandedObjectDataService>();
		var logger = Substitute.For<ILogger<ScheduledTaskManagementService.UpdatePurgeTimeJob>>();
		var jobContext = Substitute.For<IJobExecutionContext>();
		var jobDetail = Substitute.For<IJobDetail>();
		var jobDataMap = new JobDataMap { { "interval", 3600.0 } };

		var now = DateTimeOffset.UtcNow;
		var oldData = new UptimeData(
			StartTime: now.AddHours(-2),
			LastRebootTime: now.AddHours(-2),
			Reboots: 0,
			NextWarningTime: now.AddHours(1),
			NextPurgeTime: now.AddMinutes(-5)
		);

		dataService.GetExpandedServerDataAsync<UptimeData>().Returns(ValueTask.FromResult<UptimeData?>(oldData));
		jobContext.JobDetail.Returns(jobDetail);
		jobDetail.JobDataMap.Returns(jobDataMap);

		var destructionService = Substitute.For<IObjectDestructionService>();
		var serviceProvider = Substitute.For<IServiceProvider>();
		serviceProvider.GetService(typeof(IMUSHCodeParser)).Returns(Substitute.For<IMUSHCodeParser>());

		var events = Substitute.For<IEventService>();
		var job = new ScheduledTaskManagementService.UpdatePurgeTimeJob(
			dataService, destructionService, events, serviceProvider, Options(), logger);

		await job.Execute(jobContext, jobContext.CancellationToken);

		await dataService.Received(1).SetExpandedServerDataAsync(
			Arg.Is<UptimeData>(d => d.NextPurgeTime > now && d.NextPurgeTime <= now.AddHours(1.1))
		);

		// The deadline moving forward is not the point of the job any more — the purge is.
		await destructionService.Received(1).PurgeAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<CancellationToken>());
		await events.Received(1).TriggerEventAsync(SharpEvents.DbPurge, null);
	}

	[Test]
	public async Task UpdatePurgeTimeJob_DoesNotUpdateWhenNotExpired()
	{
		var dataService = Substitute.For<IExpandedObjectDataService>();
		var logger = Substitute.For<ILogger<ScheduledTaskManagementService.UpdatePurgeTimeJob>>();
		var jobContext = Substitute.For<IJobExecutionContext>();
		var jobDetail = Substitute.For<IJobDetail>();
		var jobDataMap = new JobDataMap { { "interval", 3600.0 } };

		var now = DateTimeOffset.UtcNow;
		var oldData = new UptimeData(
			StartTime: now.AddHours(-2),
			LastRebootTime: now.AddHours(-2),
			Reboots: 0,
			NextWarningTime: now.AddHours(1),
			NextPurgeTime: now.AddHours(1)
		);

		dataService.GetExpandedServerDataAsync<UptimeData>().Returns(ValueTask.FromResult<UptimeData?>(oldData));
		jobContext.JobDetail.Returns(jobDetail);
		jobDetail.JobDataMap.Returns(jobDataMap);

		var destructionService = Substitute.For<IObjectDestructionService>();
		var serviceProvider = Substitute.For<IServiceProvider>();
		serviceProvider.GetService(typeof(IMUSHCodeParser)).Returns(Substitute.For<IMUSHCodeParser>());

		var events = Substitute.For<IEventService>();
		var job = new ScheduledTaskManagementService.UpdatePurgeTimeJob(
			dataService, destructionService, events, serviceProvider, Options(), logger);

		await job.Execute(jobContext, jobContext.CancellationToken);

		await dataService.DidNotReceive().SetExpandedServerDataAsync(Arg.Any<UptimeData>());

		// Before the deadline, nothing is destroyed — this is the guard that keeps the frequent
		// trigger from purging on every tick.
		await destructionService.DidNotReceive().PurgeAsync(Arg.Any<IMUSHCodeParser>(), Arg.Any<CancellationToken>());
		await events.DidNotReceiveWithAnyArgs().TriggerEventAsync(default!, default, default(string[])!);
	}

	/// <summary>
	/// The page-log purge is scheduled whatever the options say, since it reads
	/// <c>page_log_retention_days</c> on every run, and it runs hourly.
	/// </summary>
	[Test]
	public async Task StartAsync_SchedulesThePageLogPurge()
	{
		var scheduler = Substitute.For<IScheduler>();
		var schedulerFactory = Substitute.For<ISchedulerFactory>();
		schedulerFactory.GetScheduler(Arg.Any<CancellationToken>()).Returns(scheduler);
		var service = new ScheduledTaskManagementService(schedulerFactory,
			Microsoft.Extensions.Options.Options.Create(SharpMUSH.Configuration.Options.SharpMUSHOptions.Default()),
			Substitute.For<ILogger<ScheduledTaskManagementService>>());

		await service.StartAsync(CancellationToken.None);

		await scheduler.Received(1).ScheduleJob(
			Arg.Is<IJobDetail>(job => job.Key.Name == "PurgePageLog" && job.JobType == typeof(ScheduledTaskManagementService.PurgePageLogJob)),
			Arg.Is<ITrigger>(trigger => trigger is ISimpleTrigger
				&& ((ISimpleTrigger)trigger).RepeatInterval == ScheduledTaskManagementService.PageLogPurgeInterval),
			Arg.Any<ScheduleJobOptions>(),
			Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task PurgePageLogJob_PurgesThroughThePageLogService()
	{
		var pageLog = Substitute.For<IPageLogService>();
		pageLog.PurgeExpiredAsync(Arg.Any<CancellationToken>()).Returns(new ValueTask<int>(4));
		var job = new ScheduledTaskManagementService.PurgePageLogJob(pageLog,
			Substitute.For<ILogger<ScheduledTaskManagementService.PurgePageLogJob>>());

		await job.Execute(Substitute.For<IJobExecutionContext>(), CancellationToken.None);

		await pageLog.Received(1).PurgeExpiredAsync(Arg.Any<CancellationToken>());
	}
}
