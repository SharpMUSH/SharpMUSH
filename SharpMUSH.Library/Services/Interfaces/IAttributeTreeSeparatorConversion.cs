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
public sealed record AttributeTreeSeparatorPreview(
	string Separators,
	string Adding,
	int Objects,
	int Renames,
	int SkippedCount,
	IReadOnlyList<AttributeTreeRenameSkip> Skipped);
