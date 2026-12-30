using SharpMUSH.Library.Services;

namespace SharpMUSH.Library.Models.Wiki;

/// <summary>The first pages directly below a page, in name order, and how many there are in all.</summary>
public sealed record WikiSubpageList(IReadOnlyList<WikiPage> Pages, int Total)
{
	public static WikiSubpageList None { get; } = new([], 0);

	/// <summary>The list for <paramref name="slug"/> out of <paramref name="below"/>, every page under it.</summary>
	public static WikiSubpageList From(string slug, int take, IEnumerable<WikiPage> below)
	{
		var pages = below.ToDictionary(page => page.Slug, StringComparer.Ordinal);
		var direct = WikiSubpages.DirectlyBelow(slug, pages.Keys).Order(StringComparer.Ordinal).ToList();
		return new([.. direct.Take(take).Select(name => pages[name])], direct.Count);
	}
}
