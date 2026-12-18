namespace SharpMUSH.Library.API;

/// <summary>
/// The settings that rename stored data, as <c>api/admin/database-settings</c> reads them: today only the attribute
/// tree separators, and the last change of them.
/// </summary>
/// <param name="TreeSeparators">The extra characters in force beside <c>`</c>; empty for none.</param>
/// <param name="Allowed">The characters that may be chosen.</param>
/// <param name="Change">The running change, or the last one to finish; null when there has been none.</param>
public sealed record DatabaseSettingsDto(string TreeSeparators, string Allowed, TreeSeparatorChangeDto? Change);

/// <summary>A change of tree separators: what it renames, how far it has got, and what kept its name.</summary>
public sealed record TreeSeparatorChangeDto(
	string Separators,
	string Adding,
	bool Running,
	int Scanned,
	int Total,
	int Renamed,
	int SkippedCount,
	IReadOnlyList<TreeSeparatorSkipDto> Skipped,
	string StartedBy,
	DateTimeOffset StartedAt,
	DateTimeOffset? FinishedAt);

/// <summary>
/// What a change of tree separators would do, changing nothing. <paramref name="Removing"/> are the characters that
/// would stop separating trees; <paramref name="CodeUses"/> attributes on <paramref name="CodeObjects"/> objects still
/// name a stored tree with one of them, and <paramref name="Uses"/> are the first.
/// </summary>
public sealed record TreeSeparatorPreviewDto(
	string Separators,
	string Adding,
	int Objects,
	int Renames,
	int SkippedCount,
	IReadOnlyList<TreeSeparatorSkipDto> Skipped,
	string Removing,
	int CodeUses,
	int CodeObjects,
	IReadOnlyList<TreeSeparatorUseDto> Uses);

/// <summary>An attribute whose code names <paramref name="Names"/>, a tree typed with a separator going away.</summary>
public sealed record TreeSeparatorUseDto(string Object, string Attribute, string Names);

/// <summary>An attribute that keeps its name, and why.</summary>
public sealed record TreeSeparatorSkipDto(string Object, string Attribute, string Reason);

/// <summary>The separators to preview or put in force; empty for none.</summary>
public sealed record TreeSeparatorsRequest(string? Separators);
