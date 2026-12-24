using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Throttling;

/// <summary>What a player over a limit is told, and the event raised for it.</summary>
public class ThrottleNoticeServiceTests
{
	private static readonly DBRef Player = new(43, null);

	private readonly INotifyService _notify = Substitute.For<INotifyService>();
	private readonly IEventService _events = Substitute.For<IEventService>();

	private async Task DeliverAsync(params ThrottleNotice[] notices)
	{
		var channel = Channel.CreateUnbounded<ThrottleNotice>();
		foreach (var notice in notices) channel.Writer.TryWrite(notice);
		channel.Writer.Complete();
		var throttles = Substitute.For<IThrottleService>();
		throttles.Notices.Returns(channel.Reader);
		using var service = new ThrottleNoticeService(throttles, _notify, _events, NullLogger<ThrottleNoticeService>.Instance);
		await service.StartAsync(CancellationToken.None);
		await service.ExecuteTask!;
	}

	/// <summary>A command that stops on a function's error, as <c>say</c> does, shows its player nothing else.</summary>
	[Test]
	[Arguments(ThrottleLimit.InputLimit)]
	[Arguments(ThrottleLimit.InputRate)]
	[Arguments(ThrottleLimit.OutputLimit)]
	[Arguments(ThrottleLimit.OutputRate)]
	public async Task EveryLimitIsTold(ThrottleLimit limit)
	{
		await DeliverAsync(new ThrottleNotice(Player, null, limit, 2000, Tell: true, EventCount: 0));

		await _notify.Received(1).Notify(Player, Arg.Any<SharpMessage>(), null, Arg.Any<INotifyService.NotificationType>());
		await Assert.That(ThrottleNoticeService.TextFor(limit, 2000)).Contains("2,000");
		await Assert.That(_events.ReceivedCalls()).IsEmpty();
	}

	[Test]
	public async Task ARefusalAlreadyToldOnlyRaisesTheEvent()
	{
		await DeliverAsync(new ThrottleNotice(Player, null, ThrottleLimit.InputRate, 20, Tell: false, EventCount: 7));

		await Assert.That(_notify.ReceivedCalls()).IsEmpty();
		await _events.Received(1).TriggerEventAsync(SharpEvents.PlayerThrottle, Player, "#43", "", "input_rate", "20", "7");
	}
}
