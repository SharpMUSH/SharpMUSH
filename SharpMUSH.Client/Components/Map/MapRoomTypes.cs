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
/// <param name="Type">What the room's <c>ENVIRONMENT</c>, or its <c>MAP`LANDMARK</c>, is set to.</param>
/// <param name="Entry">Its entry in the map's legend; null when it has none.</param>
/// <param name="Picture">What the map's tile set draws it as; null when the set does not draw it.</param>
public sealed record MapRoomTypeChoice(string Type, MapRoomTypeSource Source, MapLegendDto? Entry, MapPictureChoice? Picture)
{
	/// <summary>The other words for a standard type, or the other types the tile set draws with the same picture.</summary>
	public IReadOnlyList<string> Alike { get; init; } = [];

	/// <summary>What a standard type is for; null for any other type.</summary>
	public StandardTypeGroup? Group { get; init; }

	/// <summary>The other standard type a room of this type is drawn as, since the tile set has no picture for this one; null when it has.</summary>
	public string? DrawnAs { get; init; }

	/// <summary>Whether the tile set has no picture for this type, nor one near it.</summary>
	public bool Plain { get; init; }
}

/// <summary>The types a map knows for its rooms.</summary>
/// <param name="set">The map's tile set; null when it has none.</param>
/// <param name="pictures">Where to find the pictures the legend names.</param>
/// <param name="landmarks">Whether to offer the landmarks, such as an inn, rather than the terrains.</param>
/// <param name="drawsRooms">Whether the set draws the map's rooms by their types. It does not on a painted map.</param>
/// <param name="inside">The set that draws the rooms inside the buildings of <paramref name="set"/>; null when it has none.</param>
public sealed class MapRoomTypes(IReadOnlyList<MapLegendDto> legend, IEnumerable<string?> onMap, TileMapSummaryDto? set, IEnumerable<MapPictureGroup> pictures, bool landmarks, bool drawsRooms, TileMapSummaryDto? inside = null)
{
	private readonly MapPictureGroup? _grounds = set is null ? null : MapPictureShelf.Grounds(set, set.Name), _within = inside is null || !drawsRooms ? null : MapPictureShelf.Grounds(inside, inside.Name);

	/// <summary>The types of the legend and of the map's rooms, each once.</summary>
	private readonly IReadOnlyList<(string Type, MapRoomTypeSource Source)> _known =
		[.. legend.Select(entry => (entry.Type, Source: MapRoomTypeSource.Legend))
			.Concat(onMap.OfType<string>().Where(type => type.Length > 0).Order(StringComparer.Ordinal).Select(type => (Type: type, Source: MapRoomTypeSource.Map)))
			.DistinctBy(type => type.Type, StringComparer.OrdinalIgnoreCase)
			.Where(type => IsLandmark(type.Type, set) is not { } landmark || landmark == landmarks)];

	/// <summary>
	/// The types to offer for what the builder has typed. With nothing typed: the legend's, those of the map's rooms, the standard
	/// types, then the types of the tile set's own, one for each ground. Otherwise every type or legend name with that text in it, and first the text
	/// itself: Enter chooses the first, so it never swaps what was typed for a longer type.
	/// </summary>
	public IReadOnlyList<MapRoomTypeChoice> Matching(string? typed)
	{
		var text = (typed ?? "").Trim();
		if (text.Length == 0) return [.. _known.Select(known => Choice(known.Type, known.Source)), .. Standard(), .. Grounds()];
		var found = _known.Concat(Unknown(Listed.SelectMany(type => type.Words)).Select(type => (Type: type, Source: MapRoomTypeSource.Standard)))
			.Concat(OfSet().Select(type => (Type: type, Source: MapRoomTypeSource.Set)))
			.Select(type => Choice(type.Type, type.Source))
			.Where(choice => Has(choice.Type) || choice.Entry is { } entry && Has(entry.Label)).ToList();
		var exact = found.FirstOrDefault(choice => Same(choice.Type, text)) ?? Choice(text, MapRoomTypeSource.Typed);
		return [exact, .. found.Where(choice => choice != exact).OrderByDescending(choice => choice.Type.StartsWith(text, StringComparison.OrdinalIgnoreCase))];

		bool Has(string name) => name.Contains(text, StringComparison.OrdinalIgnoreCase);
	}

	private IEnumerable<StandardType> Listed => StandardTypes.All.Where(type => type.Landmark == landmarks);

	/// <summary>Whether <paramref name="type"/> is a landmark, as the standard types or the category of its ground say; null when neither knows it, and then it may be either.</summary>
	private static bool? IsLandmark(string type, TileMapSummaryDto? set) => StandardTypes.Of(type)?.Landmark
		?? (set?.Grounds.FirstOrDefault(ground => ground.Types.Contains(type, StringComparer.OrdinalIgnoreCase)) is { } drawn ? !TileCategories.IsTerrain(drawn.Category) : null);

	/// <summary>The types the tile set draws that neither the legend nor a room of the map has, and that are not standard ones.</summary>
	private IEnumerable<string> OfSet() => OwnGrounds.SelectMany(Others).Where(type => StandardTypes.Of(type) is null).Distinct(StringComparer.OrdinalIgnoreCase);

	private IEnumerable<MapRoomTypeChoice> Standard()
	{
		foreach (var type in Listed)
			if (Unknown([type.Name]).Any()) yield return Choice(type.Name, MapRoomTypeSource.Standard) with { Alike = [.. Unknown(type.Others)] };
	}

	private IEnumerable<MapRoomTypeChoice> Grounds()
	{
		var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var ground in OwnGrounds)
			if (Others(ground).Where(type => StandardTypes.Of(type) is null).Where(listed.Add).ToList() is [var first, .. var alike]) yield return Choice(first, MapRoomTypeSource.Set) with { Alike = alike };
	}

	private IEnumerable<TileGroundDto> OwnGrounds => (set?.Grounds ?? []).Where(ground => TileCategories.IsTerrain(ground.Category) != landmarks);

	private IEnumerable<string> Others(TileGroundDto ground) => Unknown(ground.Types);

	private IEnumerable<string> Unknown(IEnumerable<string> types) => types.Where(type => !_known.Any(known => Same(known.Type, type)));

	private MapRoomTypeChoice Choice(string type, MapRoomTypeSource source)
	{
		var entry = legend.FirstOrDefault(entry => Same(entry.Type, type));
		// A room indoors is in a building, which has a set of its own.
		var (grounds, of) = _within is not null && entry?.Tile is null && StandardTypes.Of(type)?.Group == StandardTypeGroup.Indoors ? (_within, inside) : (_grounds, set);
		var choice = new MapRoomTypeChoice(type, source, entry, grounds is null ? null : MapPictureShelf.Drawn(grounds, type, entry?.Tile, pictures))
		{ Group = source == MapRoomTypeSource.Standard ? StandardTypes.Of(type)?.Group : null };
		return !drawsRooms || grounds is null || entry?.Tile is not null ? choice : AsRoom(choice, grounds, of);
	}

	/// <summary><paramref name="choice"/> with what a room of that type is drawn as, when the set has no picture for the type itself.</summary>
	private MapRoomTypeChoice AsRoom(MapRoomTypeChoice choice, MapPictureGroup grounds, TileMapSummaryDto? of)
	{
		if (MapPictureShelf.DrawnAs(grounds, choice.Type) is not { } word) return choice with { Plain = true };
		var ground = of?.Grounds.FirstOrDefault(ground => ground.Id == choice.Picture?.Name);
		var near = StandardTypes.Of(word);
		// Only the room's terrain is drawn for a landmark that the set has no landmark near. Indoors its floor may be the landmark, such as a kitchen's.
		var indoors = of?.Grounds.Any(around => around.AroundRooms) is true;
		var noLandmark = near?.Landmark is false || !indoors && ground?.Category != TileCategories.Other;
		if (landmarks && noLandmark && ground is not null && TileCategories.IsTerrain(ground.Category)) return choice with { Picture = null, Plain = true };
		if (Same(word, choice.Type) || near is null || near == StandardTypes.Of(choice.Type)) return choice;
		return ground is { AroundRooms: true } ? choice with { Picture = null, Plain = true } : choice with { DrawnAs = near.Name };
	}

	private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
