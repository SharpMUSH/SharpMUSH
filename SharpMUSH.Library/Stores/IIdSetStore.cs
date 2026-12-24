using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library;

/// <summary>
/// Named sets of ids and points on objects (<c>@ids</c>, <c>ids()</c>, <c>idscan()</c>): which posts a board has, which a player has
/// read, which places they have been. A set costs what its ids' shape does, never a row per id, and goes with its object when that is destroyed.
/// </summary>
public interface IIdSetStore
{
	/// <summary>The most ids or points one write may put in a set: a map of 1,024 by 1,024.</summary>
	public const long MaxAdded = 1024 * 1024;

	/// <summary>What a write is refused with when it would put in too many.</summary>
	public const string TooManyIds = "#-1 TOO MANY IDS";

	/// <summary>The longest name a set may have, in bytes.</summary>
	public const int MaxNameBytes = 256;

	/// <summary>
	/// Adds, removes or replaces ids in one write. An error when the holder is gone, or when
	/// <paramref name="ids"/> is more than one write may put in (<see cref="MaxAdded"/>, or points too far apart).
	/// </summary>
	ValueTask<Result<IdSetChanged>> ChangeIdSetAsync(IdSetRef set, IdSelection ids, IdSetChange change,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// The object a set belongs to: the one it was given to, else its holder. Whoever controls that object controls the
	/// set. A set given to an object that is gone belongs to its holder.
	/// </summary>
	ValueTask<DBRef> GetIdSetOwnerAsync(IdSetRef set, CancellationToken cancellationToken = default);

	/// <summary>
	/// Gives a set to <paramref name="owner"/>, or back to its holder when that is who it names. The set need not hold
	/// anything, and stays given when it is emptied. An error when either object is gone.
	/// </summary>
	ValueTask<Result<Success>> SetIdSetOwnerAsync(IdSetRef set, DBRef owner, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads and compares sets, all as of one moment. A set nobody made is an empty one, as is one
	/// whose holder's number belongs to another object now.
	/// </summary>
	ValueTask<IdSetScanResult> ScanIdSetsAsync(IdSetScan scan, CancellationToken cancellationToken = default);

	/// <summary>The sets <paramref name="holder"/> has that hold any id or were given to another object, by name.</summary>
	ValueTask<IReadOnlyList<IdSetSummary>> GetIdSetsAsync(DBRef holder, CancellationToken cancellationToken = default);
}
