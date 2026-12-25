using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Where the list of room types has a type from.</summary>
public enum MapRoomTypeSource
{
	/// <summary>The map's legend.</summary>
	Legend,

	/// <summary>A room on the map that has it.</summary>
	Map,

	/// <summary>The types every tile set can draw (<see cref="StandardTypes"/>).</summary>
	Standard,

	/// <summary>The map's tile set.</summary>
	Set,

	/// <summary>The builder, who typed it.</summary>
	Typed,
}

/// <summary>A type the builder may give a room.</summary>
/// <param name="Type">What the room's <c>ENVIRONMENT</c> is set to.</param>
/// <param name="Entry">Its entry in the map's legend; null when it has none.</param>
/// <param name="Picture">What the map's tile set draws it as; null when the set does not draw it.</param>
public sealed record MapRoomTypeChoice(string Type, MapRoomTypeSource Source, MapLegendDto? Entry, MapPictureChoice? Picture)
{
	/// <summary>The other words for a standard type, or the other types the tile set draws with the same picture.</summary>
	public IReadOnlyList<string> Alike { get; init; } = [];

	/// <summary>What a standard type is for; null for any other type.</summary>
	public StandardTypeGroup? Group { get; init; }
}

/// <summary>The types a map knows for its rooms.</summary>
/// <param name="set">The map's tile set; null when it has none.</param>
/// <param name="pictures">Where to find the pictures the legend names.</param>
public sealed class MapRoomTypes(IReadOnlyList<MapLegendDto> legend, IEnumerable<string?> onMap, TileMapSummaryDto? set, IEnumerable<MapPictureGroup> pictures)
{
	private readonly MapPictureGroup? _grounds = set is null ? null : MapPictureShelf.Grounds(set, set.Name);

	/// <summary>The types of the legend and of the map's rooms, each once.</summary>
	private readonly IReadOnlyList<(string Type, MapRoomTypeSource Source)> _known =
		[.. legend.Select(entry => (entry.Type, Source: MapRoomTypeSource.Legend))
			.Concat(onMap.OfType<string>().Where(type => type.Length > 0).Order(StringComparer.Ordinal).Select(type => (Type: type, Source: MapRoomTypeSource.Map)))
			.DistinctBy(type => type.Type, StringComparer.OrdinalIgnoreCase)];

	/// <summary>
	/// The types to offer for what the builder has typed. With nothing typed: the legend's, those of the map's rooms, the standard
	/// types, then the types of the tile set's own, one for each ground. Otherwise every type or legend name with that text in it, and first the text
	/// itself: Enter chooses the first, so it never swaps what was typed for a longer type.
	/// </summary>
	public IReadOnlyList<MapRoomTypeChoice> Matching(string? typed)
	{
		var text = (typed ?? "").Trim();
		if (text.Length == 0) return [.. _known.Select(known => Choice(known.Type, known.Source)), .. Standard(), .. Grounds()];
		var found = _known.Concat(Unknown(StandardTypes.All.SelectMany(type => type.Words)).Select(type => (Type: type, Source: MapRoomTypeSource.Standard)))
			.Concat(OfSet().Select(type => (Type: type, Source: MapRoomTypeSource.Set)))
			.Select(type => Choice(type.Type, type.Source))
			.Where(choice => Has(choice.Type) || choice.Entry is { } entry && Has(entry.Label)).ToList();
		var exact = found.FirstOrDefault(choice => Same(choice.Type, text)) ?? Choice(text, MapRoomTypeSource.Typed);
		return [exact, .. found.Where(choice => choice != exact).OrderByDescending(choice => choice.Type.StartsWith(text, StringComparison.OrdinalIgnoreCase))];

		bool Has(string name) => name.Contains(text, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>The types the tile set draws that neither the legend nor a room of the map has, and that are not standard ones.</summary>
	private IEnumerable<string> OfSet() => (set?.Grounds ?? []).SelectMany(Others).Where(type => StandardTypes.Of(type) is null).Distinct(StringComparer.OrdinalIgnoreCase);

	private IEnumerable<MapRoomTypeChoice> Standard()
	{
		foreach (var type in StandardTypes.All)
			if (Unknown([type.Name]).Any()) yield return Choice(type.Name, MapRoomTypeSource.Standard) with { Alike = [.. Unknown(type.Others)] };
	}

	private IEnumerable<MapRoomTypeChoice> Grounds()
	{
		var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var ground in set?.Grounds ?? [])
			if (Others(ground).Where(type => StandardTypes.Of(type) is null).Where(listed.Add).ToList() is [var first, .. var alike]) yield return Choice(first, MapRoomTypeSource.Set) with { Alike = alike };
	}

	private IEnumerable<string> Others(TileGroundDto ground) => Unknown(ground.Types);

	private IEnumerable<string> Unknown(IEnumerable<string> types) => types.Where(type => !_known.Any(known => Same(known.Type, type)));

	private MapRoomTypeChoice Choice(string type, MapRoomTypeSource source)
	{
		var entry = legend.FirstOrDefault(entry => Same(entry.Type, type));
		return new(type, source, entry, _grounds is null ? null : MapPictureShelf.Drawn(_grounds, type, entry?.Tile, pictures))
		{ Group = source == MapRoomTypeSource.Standard ? StandardTypes.Of(type)?.Group : null };
	}

	private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
