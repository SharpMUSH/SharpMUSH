namespace SharpMUSH.Library.Models.IdSets;

/// <summary>A named set of ids on an object: its objid (or an account's holder) and the set's name, upper case.</summary>
public readonly record struct IdSetRef(DBRef Holder, string Name);

/// <summary>What a write does to a set.</summary>
public enum IdSetChange
{
	Add,
	Remove,
	/// <summary>The set holds the ids given and no others afterwards.</summary>
	Replace,
}

/// <summary>What a write did: how many ids it added and how many it took away.</summary>
public readonly record struct IdSetChanged(long Added, long Removed);

/// <summary>A set an object holds, and how many ids are in it.</summary>
public readonly record struct IdSetSummary(string Name, long Count);

/// <summary>A set name a game has defined, and the object (its objid) whose controllers use the sets of that name.</summary>
public readonly record struct IdSetDefinition(string Name, DBRef Owner);

/// <summary>Which ids to keep of those read: those the other sets hold, or those they do not.</summary>
public enum IdSetFilter
{
	With,
	Without,
}

/// <summary>
/// The ids of any of <paramref name="Sets"/>, inside <paramref name="Within"/>, that any of
/// <paramref name="Others"/> holds or that none of them does.
/// </summary>
/// <param name="MaxBoxes">The most ranges and boxes to answer with; the count covers every id whatever it is.</param>
public sealed record IdSetScan(IReadOnlyList<IdSetRef> Sets, IdSetFilter Filter, IReadOnlyList<IdSetRef> Others,
	IdSelection Within, int MaxBoxes)
{
	/// <summary>One set's own ids, compared with nothing.</summary>
	public static IdSetScan Of(IdSetRef set, IdSelection within, int maxBoxes)
		=> new([set], IdSetFilter.Without, [], within, maxBoxes);
}

/// <summary>
/// What a scan found: ids as ranges in order, then points as boxes, in the order of their lowest left corners: by the
/// last axis, back to y and then x. A box is as wide as its row allows and as tall as the rows after it match.
/// </summary>
/// <param name="First">The first id or point found, or null when there is none.</param>
/// <param name="Last">The last id or point found, or null when there is none.</param>
/// <param name="Truncated">There were more ranges and boxes than the scan asked for.</param>
public sealed record IdSetScanResult(IReadOnlyList<IdBox> Boxes, long Count, IdBox? First, IdBox? Last, bool Truncated);
