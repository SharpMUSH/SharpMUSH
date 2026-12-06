using SharpMUSH.Library.Models;

namespace SharpMUSH.Library;

/// <summary>
/// The rooms whose drop-to is a place. A room's drop-to shares the home edge (see
/// <see cref="INavigationStore.GetHomedAtAsync"/>, which leaves rooms out), so this is the room-only view of it.
/// </summary>
public interface IDropToStore
{
	/// <summary>The rooms whose drop-to is <paramref name="destination"/>, in no particular order.</summary>
	IAsyncEnumerable<SharpRoom> GetDropToSourcesAsync(DBRef destination, CancellationToken cancellationToken = default);
}
