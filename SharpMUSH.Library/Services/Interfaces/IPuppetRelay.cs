using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Where a PUPPET's output goes: what it is told reaches its owner's connections as <c>Name&gt; ...</c>
/// (PennMUSH <c>notify_internal</c>, <c>notify.c:1405-1440</c>). Part of delivery, beside a player's own
/// connections, not of the listener pass, so it covers every kind of message the puppet is told.
/// </summary>
public interface IPuppetRelay
{
	/// <summary>
	/// Relays <paramref name="message"/>, told to <see cref="NotificationContext.Target"/>, to the target's
	/// owner when the target is a puppet and the relay rules allow it. Relayed lines are published on
	/// <paramref name="lane"/>, in order with the notifier's other output to each handle.
	/// </summary>
	ValueTask RelayAsync(NotificationContext context, SharpMessage message, AnySharpObject? sender,
		INotifyService.NotificationType type, HandlePublicationLane lane);
}
