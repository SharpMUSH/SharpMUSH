using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Sends game-wide messages to connected players, each a <c>[GAME]</c> notice (<c>GameNotice</c>).
/// Mirrors PennMUSH's broadcast() / flag_broadcast() from src/bsd.c.
/// Examples: "[GAME] Shutdown by {name}", "[GAME] Backup complete.", connect/disconnect messages.
/// </summary>
public interface IGameBroadcastService
{
	/// <summary>
	/// Broadcast a message to all connected (logged-in) players.
	/// Equivalent to PennMUSH's <c>flag_broadcast(0, 0, T("..."))</c>.
	/// </summary>
	ValueTask BroadcastAsync(SharpMessage message);

	/// <summary>
	/// Broadcast a message only to connected players who have a specific flag.
	/// Equivalent to PennMUSH's <c>flag_broadcast("WIZARD", 0, T("..."))</c>.
	/// </summary>
	/// <param name="flagName">Flag that the recipient must have (e.g., "WIZARD").</param>
	/// <param name="message">The message text to send.</param>
	ValueTask BroadcastToFlagAsync(string flagName, SharpMessage message);

	/// <summary>
	/// Broadcast a message to connected players who have any flag in <paramref name="anyOfFlags"/>
	/// (or unconditionally, if null) AND have <paramref name="requiredFlag"/>.
	/// Equivalent to PennMUSH's <c>flag_broadcast("ROYALTY WIZARD", "HEAR_CONNECT", T("..."))</c>.
	/// </summary>
	/// <param name="anyOfFlags">Optional "any of these" flag group; null means no restriction on this group.</param>
	/// <param name="requiredFlag">Flag that the recipient must have (e.g., "HEAR_CONNECT"); empty requires none.</param>
	/// <param name="message">The message text to send.</param>
	ValueTask BroadcastToFlagAsync(IReadOnlyCollection<string>? anyOfFlags, string requiredFlag, SharpMessage message);

	/// <summary>
	/// Broadcast a shutdown or reboot notification to all connected players.
	/// Uses <see cref="SharpMUSH.Library.Definitions.ErrorMessages.Notifications"/> constants.
	/// </summary>
	/// <param name="adminName">Name of the admin initiating the action.</param>
	/// <param name="isReboot">True for reboot, false for shutdown.</param>
	ValueTask BroadcastShutdownAsync(string adminName, bool isReboot);
}
