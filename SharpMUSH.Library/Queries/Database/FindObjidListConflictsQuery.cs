using Mediator;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Queries.Database;

/// <summary>
/// The copies of <paramref name="Name"/> that hold a word which is not an object ID, so that
/// <c>@attribute/objids</c> would refuse it. Reads every copy; never cached.
/// </summary>
public record FindObjidListConflictsQuery(string Name) : IQuery<ObjidListConflicts>;
