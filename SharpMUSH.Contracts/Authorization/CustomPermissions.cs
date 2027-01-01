using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Authorization;

/// <summary>The rules for naming a <see cref="Models.CustomPermission"/>.</summary>
public static partial class CustomPermissions
{
	/// <summary>The longest name allowed.</summary>
	public const int MaxNameLength = 64;

	/// <summary>
	/// Namespaces the server owns: <c>game.</c> holds the flags and powers (and <c>@power/add</c> may add
	/// more), and <c>control.</c> and <c>protect.</c> decide who controls whom.
	/// </summary>
	public static readonly IReadOnlyList<string> ReservedPrefixes = ["game.", "control.", "protect."];

	private static bool IsReserved(string scope)
		=> ReservedPrefixes.Any(prefix => scope.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

	[GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+)+$")]
	private static partial Regex NamePattern();

	/// <summary>
	/// Whether <paramref name="scope"/> may name a custom permission: two or more dot-separated parts of
	/// lowercase letters, digits and <c>_</c>, starting with a letter; not a built-in permission and not
	/// in a reserved namespace.
	/// </summary>
	public static bool IsValidName(string scope)
		=> scope.Length <= MaxNameLength
			&& NamePattern().IsMatch(scope)
			&& !PortalPermission.IsKnown(scope)
			&& !IsReserved(scope);

	/// <summary>What a pattern ends with: everything before the <c>*</c> starts the name of each permission it covers.</summary>
	private const string PatternEnd = ".*";

	[GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+)*\\.\\*$")]
	private static partial Regex PatternPattern();

	/// <summary>
	/// Whether <paramref name="scope"/> is a pattern a role may set: the first part or parts of a custom permission's name and
	/// <c>.*</c>, such as <c>group.*</c>. It stands for every custom permission whose name starts that way, those defined
	/// later included. One that would reach a built-in permission or a reserved namespace is no pattern, so none gives a
	/// built-in permission.
	/// </summary>
	public static bool IsValidPattern(string scope)
		=> scope.Length <= MaxNameLength
			&& PatternPattern().IsMatch(scope)
			&& !IsReserved(scope)
			&& !PortalPermission.AllScopes.Any(known => Covers(scope, known));

	/// <summary>Whether <paramref name="pattern"/> is a pattern that <paramref name="scope"/>'s name falls under.</summary>
	public static bool Covers(string pattern, string scope)
	{
		var start = pattern.Length - 1;
		return pattern.EndsWith(PatternEnd, StringComparison.Ordinal)
			&& scope.Length > start
			&& string.Compare(pattern, 0, scope, 0, start, StringComparison.OrdinalIgnoreCase) == 0;
	}

	/// <summary>
	/// The pattern in <paramref name="permissions"/> that decides the custom permission <paramref name="scope"/> where it is
	/// not set by name: the longest that covers it and is not on Inherit, or null for none. A name in a reserved namespace is
	/// decided by no pattern.
	/// </summary>
	public static string? PatternDeciding(IReadOnlyDictionary<string, PermissionState> permissions, string scope)
	{
		string? longest = null;
		foreach (var (key, state) in permissions)
			if (state != PermissionState.Inherit && key.Length > (longest?.Length ?? 0) && Covers(key, scope)) longest = key;
		return longest is null || PortalPermission.IsKnown(scope) || IsReserved(scope) ? null : longest;
	}
}
