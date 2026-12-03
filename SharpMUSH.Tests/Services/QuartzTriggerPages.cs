using Quartz;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <c>IScheduler.GetTriggerKeys</c> is an extension over <see cref="IScheduler.QueryTriggers"/>, so a substitute
/// scheduler answers the query with a single page holding these keys.
/// </summary>
internal static class QuartzTriggerPages
{
	public static PagedResult<TriggerHeader> Of(IEnumerable<TriggerKey> keys) =>
		new(keys.Select(key => new TriggerHeader(key, new JobKey(key.Name, key.Group), null, "simple", TriggerState.Normal,
			DateTimeOffset.UnixEpoch, null, null, null, null, 5, null, null, 0)).ToList(), false, null);
}
