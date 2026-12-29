using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Models;

/// <summary>One list of object IDs the server changed: the object that holds it, the attribute's full name and both values.</summary>
public sealed record ObjidListChange(DBRef Holder, string Name, MString OldValue, MString NewValue);

/// <summary>The lists of object IDs one write changed.</summary>
public sealed record ObjidListChanges(IReadOnlyList<ObjidListChange> Changes);

/// <summary>An object put back from the recover list, and the lists of object IDs that changed with it.</summary>
public sealed record RestoredObject(DBRef Objid, ObjidListChanges Lists);

/// <summary>A copy of an attribute that cannot become a list of object IDs, and the first word that prevents it.</summary>
public sealed record ObjidListConflict(DBRef Holder, string Word);

/// <summary>The copies that cannot become lists of object IDs: the first <see cref="Shown"/> of them, and how many there are.</summary>
public sealed record ObjidListConflicts(IReadOnlyList<ObjidListConflict> Copies, int Total)
{
	/// <summary>How many copies <see cref="Copies"/> names at most.</summary>
	public const int Shown = 20;
}

/// <summary>The entry as it now is, and how many copies of the attribute objects hold and how many of those changed.</summary>
public sealed record ObjidListSet(SharpAttributeEntry Entry, int Copies, int Changed);

/// <summary>What <c>@attribute/objids</c> did: changed the entry, found copies it cannot convert, or found no entry.</summary>
public union ObjidListOutcome(ObjidListSet, ObjidListConflicts, NotFound);
