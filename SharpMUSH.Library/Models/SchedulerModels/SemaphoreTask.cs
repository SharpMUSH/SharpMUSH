using Quartz;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Models.SchedulerModels;

internal class SemaphoreTask(ITaskScheduler taskScheduler, IOptionsWrapper<SharpMUSHOptions>? configuration = null) : IJob
{
	public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
	{
		var generation = context.MergedJobDataMap.GetLong("Generation");
		try
		{
			// Quartz runs outside the parser: give persistence its own finite deadline and shutdown token.
			var milliseconds = configuration?.CurrentValue.Limit.QueueEntryCpuTime ?? LimitOptions.DefaultQueueEntryCpuTime;
			using var budget = ExecutionBudget.FromMilliseconds(milliseconds == 0 ? 1000 : milliseconds, context.CancellationToken);
			using var scope = budget.Enter();
			await taskScheduler.ReleaseScheduledWork(SchedulerKeys.TriggerPid(context.Trigger.Key.Name), semaphoreTimeout: true, generation: generation);
		}
		catch (Exception exception) when (!context.CancellationToken.IsCancellationRequested)
		{
			// The ledger removes only the current generation after accounting succeeds.
			// Retain this Quartz job for retry without deleting a replacement timer.
			await Task.Delay(TimeSpan.FromSeconds(1), context.CancellationToken);
			throw new JobExecutionException(exception) { RefireImmediately = true };
		}
	}
}
