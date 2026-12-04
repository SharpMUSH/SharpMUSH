using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// What is said when a browser session is held: its socket dropped, and the connection server keeps the session for
/// the tab to come back to (<c>Session:GraceSeconds</c>). The character has partially disconnected, and is said to;
/// when the tab comes back it has reconnected, and when the hold runs out it leaves without that being said twice.
/// The same audiences hear it as hear <see cref="IConnectionAnnounceService"/>'s lines. No hook runs for a hold or a
/// return: ACONNECT and ADISCONNECT stay with the connection itself.
/// </summary>
public interface IConnectionHoldAnnounceService
{
	/// <summary>Says the player has partially disconnected: a session of theirs is held with nobody reading it.</summary>
	ValueTask AnnounceHeldAsync(AnySharpObject player, bool isHiddenConnection);

	/// <summary>Says the player has reconnected: the tab came back to a held session that was said to have gone.</summary>
	ValueTask AnnounceReturnedAsync(AnySharpObject player, bool isHiddenConnection);

	/// <summary>
	/// <see cref="IConnectionAnnounceService.AnnounceDisconnectAsync"/> for a held session that was said to have partially
	/// disconnected: with other connections left that line is not said again, only the hooks run; without, the player
	/// has disconnected and is said to.
	/// </summary>
	ValueTask AnnounceHeldEndedAsync(AnySharpObject player, int remainingConnections, bool isHiddenConnection);
}
