using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library;

/// <summary>
/// Attributes that store object IDs only (<c>@attribute/objids</c>). Every copy of such an attribute holds the objids of
/// objects that exist: a write stores dbrefs as objids and leaves out any other word and any object that does not exist,
/// and the write that destroys an object takes its objid out of every list.
/// </summary>
public interface IObjidListStore
{
	/// <summary>
	/// Makes the attribute table's entry <paramref name="name"/> store object IDs only, or stops it. Turning it on converts
	/// every existing copy in the same write; when a copy holds a word that is not an object ID, nothing changes and the
	/// answer lists those copies.
	/// </summary>
	ValueTask<ObjidListOutcome> SetAttributeObjidsAsync(string name, bool on, CancellationToken cancellationToken = default);

	/// <summary>The existing copies of <paramref name="name"/> that hold a word which is not an object ID.</summary>
	ValueTask<ObjidListConflicts> FindObjidListConflictsAsync(string name, CancellationToken cancellationToken = default);

	/// <summary><see cref="IRecoverListStore.RetireObjectAsync"/>, answering the lists the object was taken out of.</summary>
	ValueTask<Found<ObjidListChanges>> RetireObjectFromListsAsync(DBRef dbref, DBRef? destroyedBy, CancellationToken cancellationToken = default);

	/// <summary><see cref="IObjectStore.DeleteObjectAsync"/>, answering the lists the object was taken out of.</summary>
	ValueTask<Found<ObjidListChanges>> DeleteObjectFromListsAsync(DBRef dbref, CancellationToken cancellationToken = default);

	/// <summary><see cref="IObjectStore.SetObjectTimestampsAsync"/>, answering the lists that name the object by its new creation time.</summary>
	ValueTask<ObjidListChanges> SetObjectTimestampsInListsAsync(DBRef target, long creationTime, long? modifiedTime = null,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// <see cref="IRecoverListStore.RestoreRecoverEntryAsync"/>, answering the lists it changed: the object's own, which lose
	/// the objects destroyed since. The object is not put back in the lists its destroy took it out of.
	/// </summary>
	ValueTask<Result<RestoredObject>> RestoreObjectWithListsAsync(RecoverRestore restore, CancellationToken cancellationToken = default);
}
