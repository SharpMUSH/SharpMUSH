namespace SharpMUSH.Library.Models.Wiki;

/// <summary>
/// One thing a wiki area requires of whoever acts on it: a permission's name (<c>lore.edit</c>), which the reader must
/// hold, or a lock key as <c>@lock</c> takes it (<c>role^storyteller|flag^royalty</c>), which the reader must pass.
/// </summary>
public static class WikiRequirementEntry
{
	private const string PermissionLock = "perm^";

	/// <summary>
	/// Whether <paramref name="entry"/> is a lock key. A permission's name has only letters, digits, <c>_</c>, <c>.</c>
	/// and <c>-</c>, and every lock key but a bare object name has one of these characters.
	/// </summary>
	public static bool IsLock(string entry) => entry.AsSpan().IndexOfAny("^&|!=@/#$+:()") >= 0;

	/// <summary>
	/// <paramref name="entry"/> as it is stored: a permission in lower case, a lock as written. A lock that only names
	/// permissions, all of them needed (<c>perm^a&amp;perm^b</c>), is those permissions.
	/// </summary>
	public static IReadOnlyList<string> Normalize(string entry)
	{
		var text = entry.Trim();
		if (text.Length == 0) return [];
		if (!IsLock(text)) return [text.ToLowerInvariant()];

		var parts = text.Split('&', StringSplitOptions.TrimEntries);
		return parts.All(part => part.Length > PermissionLock.Length
				&& part.StartsWith(PermissionLock, StringComparison.OrdinalIgnoreCase) && !IsLock(part[PermissionLock.Length..]))
			? [.. parts.Select(part => part[PermissionLock.Length..].ToLowerInvariant())]
			: [text];
	}

	/// <summary>
	/// One lock key asking for every one of <paramref name="entries"/>, a permission as <c>perm^&lt;name&gt;</c>; empty for none.
	/// </summary>
	public static string ToLock(IReadOnlyList<string> entries)
		=> string.Join('&', entries.Select(entry => !IsLock(entry) ? PermissionLock + entry
			: entries.Count > 1 && entry.Contains('|') ? $"({entry})" : entry));

	/// <summary>Every entry as it is stored, once each, in ordinal order.</summary>
	public static IReadOnlyList<string> NormalizeAll(IEnumerable<string> entries)
		=> [.. entries.SelectMany(Normalize).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
