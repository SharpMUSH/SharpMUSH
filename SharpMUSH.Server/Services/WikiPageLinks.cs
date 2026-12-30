using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>The links a page sent to the portal carries to the pages above it and to its subpages.</summary>
internal static class WikiPageLinks
{
	/// <summary>The most subpages sent with a page; past it, the page says how many more there are.</summary>
	private const int MaxSubpages = 200;

	/// <summary><paramref name="dto"/> with the pages above it and its subpages, only those <paramref name="visibility"/> admits.</summary>
	public static async Task<WikiPageDto> PlacedAsync(WikiPageDto dto, WikiPage page, string? lang, IWikiService wiki,
		IWikiLocalizationService localization, WikiVisibility visibility, bool includeDrafts)
	{
		if (WikiHelpers.ParseNamespace(page.Namespace) is not { } ns) return dto;
		var above = await wiki.GetPagesAboveAsync(ns, page.Slug, visibility);
		var below = await wiki.GetSubpagesAsync(ns, page.Slug, MaxSubpages, visibility);
		if (above.Count == 0 && below.Total == 0) return dto;

		var titles = (await localization.LocalizeAllAsync([.. above, .. below.Pages], lang, includeDrafts))
			.ToDictionary(row => row.Page.Id, row => row.Title, StringComparer.Ordinal);
		return dto with
		{
			Above = [.. above.Select((row, index) => Link(row, index == 0 ? null : above[index - 1].Slug))],
			Subpages = [.. below.Pages.Select(row => Link(row, page.Slug))],
			SubpageTotal = below.Total,
		};

		WikiPageLinkDto Link(WikiPage row, string? parent) =>
			new(WikiSubpages.Label(titles.GetValueOrDefault(row.Id, row.Title), row.Slug, parent), row.Slug, row.Namespace);
	}
}
