namespace SharpMUSH.Library.Models;

/// <summary>
/// The world's change to a new set of attribute tree separators (<c>@dbconfig/set attribute_tree_separators</c>): every stored
/// attribute name, and every <c>@attribute</c> entry name, holding one of <see cref="Adding"/> is renamed to use <c>`</c> in its place, an object at a time.
/// Kept in the server data, so a restart carries on from <see cref="NextObject"/>.
/// </summary>
/// <param name="Separators">The separators in force once the job is done, and from the moment it starts.</param>
/// <param name="Adding">The characters the job renames: those in <see cref="Separators"/> that were not before.</param>
/// <param name="NextObject">The first object number not yet looked at.</param>
/// <param name="Scanned">Objects looked at so far.</param>
/// <param name="Total">Objects in the world when the job started.</param>
/// <param name="Renamed">Attributes renamed so far.</param>
/// <param name="SkippedCount">Attributes left as they were, every one counted.</param>
/// <param name="Skipped">The first <see cref="AttributeTreeSeparatorJob.SkippedListed"/> of them, with why.</param>
/// <param name="StartedBy">Who started it, as the report names them.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="FinishedAt">When it finished; null while it runs.</param>
public sealed record AttributeTreeSeparatorJob(
	string Separators,
	string Adding,
	int NextObject,
	int Scanned,
	int Total,
	int Renamed,
	int SkippedCount,
	IReadOnlyList<AttributeTreeRenameSkip> Skipped,
	string StartedBy,
	DateTimeOffset StartedAt,
	DateTimeOffset? FinishedAt)
{
	/// <summary>The server data key the job is stored under.</summary>
	public const string StorageKey = "AttributeTreeSeparatorJob";

	/// <summary>How many skipped attributes the job names; the rest are only counted.</summary>
	public const int SkippedListed = 100;

	/// <summary>Whether the job is still renaming.</summary>
	public bool Running => FinishedAt is null;
}

/// <summary>An attribute the job left with its old name, and why.</summary>
/// <param name="Object">The object it is on, as <c>#dbref</c>.</param>
/// <param name="Attribute">Its name, unchanged.</param>
/// <param name="Reason">Why it was not renamed.</param>
public sealed record AttributeTreeRenameSkip(string Object, string Attribute, string Reason);
