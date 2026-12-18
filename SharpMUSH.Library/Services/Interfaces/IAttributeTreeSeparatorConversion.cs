using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Changes the world's attribute tree separators (<c>attribute_tree_separators</c>). The option renames stored
/// attributes, so it is not set like other options: <see cref="StartAsync"/> puts the new set in force and renames,
/// in the background, every attribute whose name holds a character it adds.
/// </summary>
public interface IAttributeTreeSeparatorConversion
{
	/// <summary>The characters a running change is still renaming; empty when none is running.</summary>
	string Pending { get; }

	/// <summary>The running change, or the last one to finish; null when the world has never had one.</summary>
	ValueTask<AttributeTreeSeparatorJob?> StatusAsync(CancellationToken cancellationToken = default);

	/// <summary>What <see cref="StartAsync"/> would rename for <paramref name="separators"/>, changing nothing.</summary>
	ValueTask<Result<AttributeTreeSeparatorPreview>> PreviewAsync(string separators, CancellationToken cancellationToken = default);

	/// <summary>
	/// Puts <paramref name="separators"/> in force and starts renaming. Refused while another change runs, or when a
	/// character may not separate a tree.
	/// </summary>
	ValueTask<Result<AttributeTreeSeparatorJob>> StartAsync(string separators, string startedBy,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// The attributes whose values still name a stored attribute with one of <paramref name="removing"/>'s characters
	/// as its separator, such as <c>u(FN.ROLL)</c> for <c>FN`ROLL</c>: code that stops finding what it names once
	/// those characters are no longer separators, since nothing is renamed back.
	/// </summary>
	ValueTask<AttributeTreeSeparatorUses> UsesAsync(string removing, CancellationToken cancellationToken = default);

	/// <summary>Carries on a change a restart stopped.</summary>
	ValueTask ResumeAsync(CancellationToken cancellationToken = default);

	/// <summary>Completes when the running change, if any, has finished. For tests and the portal.</summary>
	Task Completion { get; }
}

/// <summary>What a change of separators would do to the world.</summary>
/// <param name="Separators">The separators asked for.</param>
/// <param name="Adding">The characters that would be renamed.</param>
/// <param name="Objects">Objects holding at least one attribute that would be renamed.</param>
/// <param name="Renames">Attributes that would be renamed.</param>
/// <param name="SkippedCount">Attributes that would keep their names.</param>
/// <param name="Skipped">The first of those, with why.</param>
/// <param name="Removing">The characters that would stop separating trees.</param>
/// <param name="Uses">The code that names attributes with those characters (<see cref="IAttributeTreeSeparatorConversion.UsesAsync"/>).</param>
public sealed record AttributeTreeSeparatorPreview(
	string Separators,
	string Adding,
	int Objects,
	int Renames,
	int SkippedCount,
	IReadOnlyList<AttributeTreeRenameSkip> Skipped,
	string Removing,
	AttributeTreeSeparatorUses Uses);

/// <summary>Attributes whose values name a stored attribute with a separator that is going away.</summary>
/// <param name="Count">How many attributes.</param>
/// <param name="Objects">On how many objects.</param>
/// <param name="Listed">The first of them.</param>
public sealed record AttributeTreeSeparatorUses(int Count, int Objects, IReadOnlyList<AttributeTreeSeparatorUse> Listed)
{
	/// <summary>No code to warn about.</summary>
	public static readonly AttributeTreeSeparatorUses None = new(0, 0, []);
}

/// <summary>One attribute whose value names <paramref name="Names"/>, an attribute stored as a tree.</summary>
/// <param name="Object">The object, as <c>#number</c>.</param>
/// <param name="Attribute">The attribute holding the code.</param>
/// <param name="Names">The first name it types with the separator going away.</param>
public sealed record AttributeTreeSeparatorUse(string Object, string Attribute, string Names);
