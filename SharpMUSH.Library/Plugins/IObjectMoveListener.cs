using SharpMUSH.Library.Notifications;

namespace SharpMUSH.Library.Plugins;

/// <summary>
/// Hears that an object has moved, once it is where it went: walked, teleported, sent home or put somewhere. For C# code
/// that keeps something about where characters have been. A plugin registers an implementation as a singleton from
/// <see cref="IServiceRegistrar.RegisterServices"/>.
/// </summary>
/// <remarks>
/// The call is made while the mover waits, so an implementation answers at once for a move that does not concern it. One
/// that throws is logged and the next is told; the move stands.
/// </remarks>
public interface IObjectMoveListener
{
	/// <summary>An object moved.</summary>
	ValueTask ObjectMovedAsync(ObjectMovedNotification moved, CancellationToken cancellationToken);
}
