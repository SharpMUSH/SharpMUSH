using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Plugins;

namespace SharpMUSH.Implementation.Handlers;

/// <summary>Tells every <see cref="IObjectMoveListener"/> of a move, in turn; one that throws is logged and skipped.</summary>
public class ObjectMoveListenerHandler(Lazy<IEnumerable<IObjectMoveListener>> listeners, ILogger<ObjectMoveListenerHandler> logger)
	: INotificationHandler<ObjectMovedNotification>
{
	public async ValueTask Handle(ObjectMovedNotification notification, CancellationToken cancellationToken)
	{
		foreach (var listener in listeners.Value)
		{
			try
			{
				await listener.ObjectMovedAsync(notification, cancellationToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Move listener {Listener} failed on {Object}", listener.GetType().Name, notification.Target.Object().DBRef);
			}
		}
	}
}
