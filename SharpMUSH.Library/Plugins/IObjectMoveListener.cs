using SharpMUSH.Library.Notifications;

namespace SharpMUSH.Library.Plugins;

/// <summary>
/// Called after an object has moved: walked, teleported, sent home or put somewhere. For C# code
/// that keeps something about where characters have been. A plugin registers an implementation as a singleton from
/// <see cref="IServiceRegistrar.RegisterServices"/>.
/// </summary>
/// <remarks>
/// The call is made while the mover waits, so an implementation returns at once for a move that does not concern it. An exception
/// is logged, the other listeners are still called, and the move is not undone.
/// </remarks>
public interface IObjectMoveListener
{
	/// <summary>An object moved.</summary>
	ValueTask ObjectMovedAsync(ObjectMovedNotification moved, CancellationToken cancellationToken);
}
