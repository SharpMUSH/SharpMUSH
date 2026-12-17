using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Whether a write to an attribute that already exists would be accepted, asked before the write: what an editor
/// shows as read-only. The answer comes from the same gates
/// <see cref="IAttributeService"/>'s <c>SetAttributeAsync</c> applies, so a reader never sees an attribute as writable that the write then refuses.
/// </summary>
public interface IAttributeWriteAccess
{
	/// <summary>
	/// The long names of the <paramref name="attributes"/>, stored on <paramref name="obj"/>, that
	/// <paramref name="executor"/> may give a new value: control or the attribute's write key, then the attribute flags
	/// of every level of its path.
	/// </summary>
	ValueTask<IReadOnlySet<string>> WritableAttributesAsync(AnySharpObject executor, AnySharpObject obj,
		IReadOnlyCollection<SharpAttribute> attributes);
}
