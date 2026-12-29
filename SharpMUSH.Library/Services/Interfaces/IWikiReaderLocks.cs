using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// The locks a wiki page, category or namespace requires a reader to pass (<see cref="Models.Wiki.WikiRequirementEntry"/>).
/// Each is judged as if it were set on the master room, so an evaluation or attribute lock never reads what the reader
/// could write on themselves.
/// </summary>
public interface IWikiReaderLocks
{
	/// <summary>
	/// Those of <paramref name="required"/> that the object at <paramref name="dbref"/> passes; none when there is no such object.
	/// </summary>
	ValueTask<IReadOnlySet<string>> PassedAsync(string dbref, IReadOnlyCollection<string> required, CancellationToken ct = default);

	/// <summary>
	/// <paramref name="key"/> with each object it names replaced by its objid, found as the character at
	/// <paramref name="actorDbref"/> finds it; an error saying why when it is not a lock.
	/// </summary>
	ValueTask<Result<string>> BindAsync(string key, string actorDbref, CancellationToken ct = default);

	/// <summary><paramref name="key"/> with each object it names shown by name and dbref, as the character at <paramref name="viewerDbref"/> sees it.</summary>
	ValueTask<string> DescribeAsync(string key, string viewerDbref, CancellationToken ct = default);
}
