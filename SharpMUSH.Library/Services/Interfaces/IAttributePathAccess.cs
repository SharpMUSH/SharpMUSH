using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Whether something kept under an attribute's name, but not in the attribute, may be read or written: an id set
/// (<see cref="IIdSetStore"/>). The answer is the one for an attribute of that name on that object, whether or not there
/// is one: its flags and those of every level above it, and the attribute table's keys. A lock on an attribute tree
/// therefore covers the sets named under it.
/// </summary>
public interface IAttributePathAccess
{
	/// <summary>The full name <paramref name="name"/> stands for, upper case, when <paramref name="executor"/> may write it, else why not.</summary>
	ValueTask<Result<string>> WritablePathAsync(AnySharpObject executor, AnySharpObject obj, string name);

	/// <summary>The full name <paramref name="name"/> stands for, upper case, when <paramref name="executor"/> may read it, else why not.</summary>
	ValueTask<Result<string>> ReadablePathAsync(AnySharpObject executor, AnySharpObject obj, string name);
}
