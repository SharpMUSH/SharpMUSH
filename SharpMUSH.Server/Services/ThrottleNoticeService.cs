using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Globalization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Tells players they are over a limit and raises <c>PLAYER`THROTTLE</c>. Apart from the evaluation that went over it, so
/// neither counts against the player's own limits.
/// </summary>
public sealed class ThrottleNoticeService(IThrottleService throttles, INotifyService notify, IEventService events,
	ILogger<ThrottleNoticeService> logger) : BackgroundService
{
	/// <summary>What a player over <paramref name="limit"/> is told.</summary>
	public static string TextFor(ThrottleLimit limit, uint value)
	{
		var number = value.ToString("N0", CultureInfo.InvariantCulture);
		return limit switch
		{
			ThrottleLimit.InputLimit => $"That was longer than the {number} characters you may send at once, so it was not run.",
			ThrottleLimit.InputRate => $"You may send {number} lines a minute. That was not run. Wait a moment, then send it again.",
			ThrottleLimit.OutputLimit => $"One of your functions produced more than {number} characters, so it was stopped.",
			_ => $"You may send other people {number} characters a minute. What you just sent did not reach them. Wait a moment, then send it again."
		};
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		await foreach (var notice in throttles.Notices.ReadAllAsync(stoppingToken))
		{
			try
			{
				await DeliverAsync(notice);
			}
			catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
			{
				logger.LogWarning(ex, "Could not deliver a throttle notice for {Player}", notice.Player);
			}
		}
	}

	private async ValueTask DeliverAsync(ThrottleNotice notice)
	{
		// A function over output_limit has already returned its error where the player can see it.
		if (notice.Tell && notice.Limit != ThrottleLimit.OutputLimit)
		{
			var text = NoticeMarkup.Message("GAME", TextFor(notice.Limit, notice.Value), NoticeKind.Warn);
			if (notice.Player is { } player) await notify.Notify(player, text, sender: null);
			else if (notice.Handle is { } handle) await notify.Notify(handle, text, sender: null);
		}

		if (notice.EventCount > 0)
			await events.TriggerEventAsync(SharpEvents.PlayerThrottle, notice.Player,
				notice.Player?.ToString() ?? "",
				notice.Handle?.ToString(CultureInfo.InvariantCulture) ?? "",
				ThrottleLimits.NameOf(notice.Limit),
				notice.Value.ToString(CultureInfo.InvariantCulture),
				notice.EventCount.ToString(CultureInfo.InvariantCulture));
	}
}
