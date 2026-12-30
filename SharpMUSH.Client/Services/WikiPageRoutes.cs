using System.Globalization;
using Microsoft.AspNetCore.Components;
using SharpMUSH.Client.Pages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The page a wiki address opens. A page's name may hold slashes, so <c>/wiki/{ns}/{*slug}</c> takes the whole tail, and
/// an address that ends by acting on a subpage (<c>/wiki/help/house/rules/edit</c>) is handed to the page for that action.
/// </summary>
public static class WikiPageRoutes
{
	public static RouteData Resolve(RouteData found)
	{
		if (found.PageType != typeof(WikiPage) || found.RouteValues.GetValueOrDefault("Slug") is not string tail) return found;
		var (slug, action) = WikiSubpages.SplitAction(tail);
		if (action is null) return found;

		var values = new Dictionary<string, object?>(found.RouteValues) { ["Slug"] = slug };
		var page = action.ToLowerInvariant() switch
		{
			"edit" => typeof(WikiPageEdit),
			"history" => typeof(WikiPageHistory),
			"diff" => typeof(WikiPageDiff),
			_ => typeof(WikiPageRevision),
		};
		if (page == typeof(WikiPageRevision))
			values["Rev"] = int.Parse(action["revision/".Length..], NumberStyles.None, CultureInfo.InvariantCulture);
		return new RouteData(page, values) { Template = found.Template };
	}
}
