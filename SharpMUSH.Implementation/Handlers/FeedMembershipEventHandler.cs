using Mediator;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Handlers;

/// <summary>
/// Raises <see cref="SharpEvents.PlayerFeeds"/> when a connected player's place on a feed changes, as
/// <see cref="ChannelMembershipEventHandler"/> does for channels: only for someone connected, since the event exists
/// to refresh a client.
/// </summary>
public class FeedMembershipEventHandler(IEventService eventService, IConnectionService connectionService)
	: INotificationHandler<FeedMembershipChangedNotification>
{
	public async ValueTask Handle(FeedMembershipChangedNotification notification, CancellationToken cancellationToken)
	{
		var connected = await connectionService.Get(notification.Member).AnyAsync(cancellationToken);
		if (!connected) return;

		await eventService.TriggerEventAsync(SharpEvents.PlayerFeeds,
			null,
			notification.Member.ToString(),
			notification.Cause,
			$"{notification.Kind}/{notification.Key}");
	}
}
