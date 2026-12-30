using System.Globalization;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The rules of subpages. A <c>/</c> in a page's name makes it a subpage: <c>help:house/rules</c> is a subpage of
/// <c>help:house</c>, in every namespace. Nothing is stored about it: a page's name is its place.
/// </summary>
public static class WikiSubpages
{
	/// <summary>The last part of the portal addresses that act on a page, <c>/wiki/{ns}/{slug}/edit</c> and so on.</summary>
	private static readonly string[] PageActions = ["edit", "history", "diff"];

	/// <summary>The names above <paramref name="slug"/>, outermost first: <c>a</c> and <c>a/b</c> for <c>a/b/c</c>.</summary>
	public static IReadOnlyList<string> NamesAbove(string slug)
	{
		var parts = slug.Split('/');
		return [.. Enumerable.Range(1, parts.Length - 1).Select(count => string.Join('/', parts[..count]))];
	}

	/// <summary>
	/// The names in <paramref name="below"/>, all under <paramref name="slug"/>, that have none of the others between them
	/// and it. A subpage whose middle level has no page is therefore directly below the nearest page above it.
	/// </summary>
	public static IReadOnlyList<string> DirectlyBelow(string slug, IReadOnlyCollection<string> below)
	{
		var names = below.ToHashSet(StringComparer.Ordinal);
		return [.. below.Where(name => !NamesAbove(name).Any(above => above.Length > slug.Length && names.Contains(above)))];
	}

	/// <summary>
	/// What a subpage is called beside the page above it: the title <c>House/Rules</c> is <c>Rules</c> under
	/// <c>house</c>. A title with a different number of parts than the page's name is shown whole.
	/// </summary>
	public static string Label(string title, string slug, string? parentSlug)
	{
		if (parentSlug is null) return title;
		var titleParts = title.Split('/');
		return titleParts.Length == slug.Split('/').Length
			? string.Join('/', titleParts[parentSlug.Split('/').Length..]).Trim()
			: title;
	}

	/// <summary>
	/// Why no page may be created as <paramref name="slug"/>, or null when it may. Every part between the slashes needs a
	/// name, and the last part may not be one the portal uses to act on the page above it.
	/// </summary>
	public static string? NameProblem(string slug)
	{
		var parts = slug.Split('/');
		if (parts.Length == 1) return null;
		if (parts.Any(string.IsNullOrWhiteSpace))
			return "A page name needs a name on both sides of each '/', as in House/Rules.";
		if (parts.Any(part => part.StartsWith('_') || part.EndsWith('_')))
			return "Write a subpage with no spaces around the '/', as in House/Rules.";
		if (parts.Any(part => part is "." or ".."))
			return "A part of a page name cannot be '.' or '..'.";
		if (ActionOf(parts) is { } action)
			return $"A subpage cannot be named '{action}': the website uses that address for the page above it.";
		return null;
	}

	/// <summary>
	/// The page and the action a portal path below <c>/wiki/{ns}/</c> names: <c>house/rules/edit</c> is the page
	/// <c>house/rules</c> and <c>edit</c>. The action is null when the whole tail is a page.
	/// </summary>
	public static (string Slug, string? Action) SplitAction(string tail)
	{
		var parts = tail.Split('/');
		return ActionOf(parts) is { } action
			? (string.Join('/', parts[..^action.Split('/').Length]), action)
			: (tail, null);
	}

	private static string? ActionOf(string[] parts) => parts switch
	{
		[_, .., "revision", var number] when int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out _)
			=> $"revision/{number}",
		[_, .., var last] when PageActions.Contains(last, StringComparer.OrdinalIgnoreCase) => last,
		_ => null,
	};
}
