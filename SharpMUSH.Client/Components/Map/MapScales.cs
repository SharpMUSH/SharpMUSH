using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The scales of the tile sets, in words, for the lists that are narrowed down by them.</summary>
public static class MapScales
{
	/// <summary>The scales some of <paramref name="scales"/> are, from the largest to the smallest.</summary>
	public static IReadOnlyList<string> Among(IEnumerable<string?> scales)
	{
		var there = scales.ToHashSet();
		return [.. TileScales.All.Where(there.Contains)];
	}

	public static string Name(string scale, IStringLocalizer<SharedResource> loc) => loc[$"NavMapScale{scale}"];

	/// <summary>The scale of <paramref name="set"/>, and whether it draws rooms indoors; null for a set without a scale.</summary>
	public static string? Of(TileMapSummaryDto set, IStringLocalizer<SharedResource> loc) =>
		!TileScales.All.Contains(set.Scale) ? null
		: set.Indoors ? loc["NavMapScaleIndoors", Name(set.Scale, loc)]
		: Name(set.Scale, loc);
}
