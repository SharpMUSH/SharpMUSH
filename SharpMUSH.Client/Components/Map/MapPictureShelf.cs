using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>One picture a builder may put on a map, and where to find it to show it.</summary>
/// <param name="Name">What a place names it, <see cref="TilePictureName"/> without a variant.</param>
/// <param name="Label">What the list calls it.</param>
/// <param name="Sheet">The sheet it is on, or the file it is.</param>
/// <param name="Cut">Where on the sheet; null when it is a file of its own.</param>
public sealed record MapPictureChoice(string Name, string Label, string Sheet, TilePictureDto? Cut, int SheetWidth, int SheetHeight, bool Smooth)
{
	/// <summary>How many pictures it may turn out as, one of which a place may name.</summary>
	public int Variants => Cut?.Variants ?? 1;

	/// <summary>What kind of thing it is: one of <see cref="TileCategories.All"/>.</summary>
	public string Category { get; init; } = Cut?.Category ?? TileCategories.Other;

	public IReadOnlyList<string> Tags { get; init; } = Cut?.Tags ?? [];

	/// <summary>
	/// Whether each of <paramref name="words"/> is in its label, its set's name or its category's name, or starts one of its tags
	/// or a terrain type it is made for.
	/// </summary>
	public bool Matches(string setName, string categoryName, IReadOnlyList<string> words) => words.All(word =>
		Label.Contains(word, StringComparison.OrdinalIgnoreCase) || setName.Contains(word, StringComparison.OrdinalIgnoreCase)
		|| categoryName.Contains(word, StringComparison.CurrentCultureIgnoreCase)
		|| Tags.Concat(Cut?.Types ?? []).Any(name => name.StartsWith(word, StringComparison.OrdinalIgnoreCase)));
}

/// <summary>The pictures of one tile set, the map's own, or the grounds of the map's tile set.</summary>
/// <param name="Key"><c>package/set</c>, <see cref="TilePictureName.Own"/> or <see cref="MapPictureShelf.GroundsKey"/>.</param>
public sealed record MapPictureGroup(string Key, string Name, IReadOnlyList<MapPictureChoice> Pictures)
{
	/// <summary>The scale of the tile set; null when these are not the pictures of one.</summary>
	public string? Scale { get; init; }
}

/// <summary>Every picture of every tile set the game has, read once when a builder first looks for one.</summary>
public sealed class MapPictureShelf(WorldMapService api)
{
	/// <summary>The key of the group <see cref="Grounds"/> makes.</summary>
	public const string GroundsKey = "grounds";

	private Task<ApiResult<TileMapsResponse>>? _installed;
	private Task<IReadOnlyList<MapPictureGroup>>? _reading;

	/// <summary>The tile sets' pictures, those that suit the game's genre first; empty until they are read.</summary>
	public IReadOnlyList<MapPictureGroup> Groups { get; private set; } = [];

	public async Task<IReadOnlyList<MapPictureGroup>> LoadAsync()
	{
		Groups = await (_reading ??= ReadAsync());
		if (_installed is null) _reading = null;
		return Groups;
	}

	/// <summary>The installed tile set called <paramref name="key"/>; null when there is none.</summary>
	public async Task<TileMapSummaryDto?> SetAsync(string? key) =>
		(await InstalledAsync()).FirstOrDefault(set => string.Equals(set.Key, key, StringComparison.OrdinalIgnoreCase));

	/// <summary>The installed tile sets; empty when the server did not answer, and then the next call asks again.</summary>
	private async Task<IReadOnlyList<TileMapSummaryDto>> InstalledAsync()
	{
		if (await (_installed ??= api.TileSetsAsync()) is TileMapsResponse installed) return installed.Sets;
		_installed = null;
		return [];
	}

	private async Task<IReadOnlyList<MapPictureGroup>> ReadAsync()
	{
		var read = await Task.WhenAll((await InstalledAsync()).Select(async set => (Set: set, Pictures: await api.TilePicturesAsync(set.Key))));
		return [.. read.Where(entry => entry.Pictures is TilePicturesDto).Select(entry => Group(entry.Set, entry.Pictures))];
	}

	private static MapPictureGroup Group(TileMapSummaryDto set, ApiResult<TilePicturesDto> read) => new(set.Key, set.Name, read is TilePicturesDto pictures
		? [.. pictures.Pictures.Select(cut => new MapPictureChoice($"{set.Key}/{cut.Id}", MapNames.Words(cut.Id), pictures.Address, cut, pictures.Width, pictures.Height, pictures.Smooth))]
		: [])
	{ Scale = set.Scale };

	/// <summary>The pictures <paramref name="tiles"/> has the map bring itself, or have from the maps around it.</summary>
	public static MapPictureGroup Own(MapTilesDto tiles, string name) => new(TilePictureName.Own, name,
		[.. tiles.OwnPictures.Concat(tiles.InheritedPictures.Where(above => tiles.OwnPictures.All(own => own.Id != above.Id)))
			.Select(own => MapPictureSpec.Read(own.Text) is MapPictureSpec spec
				? new MapPictureChoice($"{TilePictureName.Own}/{own.Id}", spec.Name ?? MapNames.Words(own.Id), spec.Asset, null, 0, 0, true)
				{ Category = spec.Category ?? TileCategories.Other, Tags = spec.Tags } : null).OfType<MapPictureChoice>()]);

	/// <summary>The grounds and ways of <paramref name="set"/>, each named by its id alone.</summary>
	public static MapPictureGroup Grounds(TileMapSummaryDto set, string name) => new(GroundsKey, name, [.. set.Grounds.Select((ground, index) =>
		new MapPictureChoice(ground.Id, MapNames.Words(ground.Id), set.GroundPictures,
			new(ground.Id, index * TileGroundDto.PictureSide, 0, TileGroundDto.PictureSide, TileGroundDto.PictureSide, 1, 1, ground.Types) { Category = ground.Category, Tags = ground.Tags, Way = ground.Way },
			set.Grounds.Count * TileGroundDto.PictureSide, TileGroundDto.PictureSide, set.Smooth))]);

	/// <summary>
	/// The terrain types a map can be painted with, each named by its type and shown as the map draws it: first those of the map's
	/// <paramref name="legend"/>, then one for each other ground of its set.
	/// </summary>
	/// <param name="pictures">Where to find the pictures the legend names.</param>
	public static IReadOnlyList<MapPictureGroup> Terrains(TileMapSummaryDto set, IReadOnlyList<MapLegendDto> legend, IEnumerable<MapPictureGroup> pictures, string legendName, string setName)
	{
		var grounds = Grounds(set, setName);
		var known = legend.Select(entry => (Entry: entry, Picture: Drawn(grounds, entry.Type, entry.Tile, pictures)))
			.Where(found => found.Picture is not null)
			.Select(found => found.Picture! with { Name = found.Entry.Type, Label = found.Entry.Label == found.Entry.Type ? MapNames.Words(found.Entry.Type) : found.Entry.Label }).ToList();
		var taken = legend.Select(entry => entry.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var others = grounds.Pictures.Select(ground => (Ground: ground, Type: ground.Cut!.Types.FirstOrDefault(type => !taken.Contains(type))))
			.Where(found => found.Type is not null).Select(found => found.Ground with { Name = found.Type!, Label = MapNames.Words(found.Type!) });
		return [.. new[] { new MapPictureGroup("legend", legendName, known), grounds with { Pictures = [.. others] } }.Where(group => group.Pictures.Count > 0)];
	}

	/// <summary>What <paramref name="type"/> is drawn as: what the legend names for it, else the ground made for it, or for the nearest standard type. Null when there is no such picture.</summary>
	/// <param name="grounds">The grounds of the map's tile set, from <see cref="Grounds"/>.</param>
	/// <param name="tile">The ground or picture the legend's entry for the type names; null when it names none.</param>
	public static MapPictureChoice? Drawn(MapPictureGroup grounds, string type, string? tile, IEnumerable<MapPictureGroup> pictures) => tile is not null
		? grounds.Pictures.FirstOrDefault(ground => string.Equals(ground.Name, tile, StringComparison.OrdinalIgnoreCase)) ?? Find(pictures, tile)?.Picture
		: DrawnAs(grounds, type) is { } word ? OfType(grounds, word) : null;

	/// <summary>The type whose ground <paramref name="type"/> is drawn with: itself when the set has it, else the nearest. Null when the set has none.</summary>
	public static string? DrawnAs(MapPictureGroup grounds, string type) => OfType(grounds, type) is not null ? type
		: StandardTypes.DrawnAs(type, word => OfType(grounds, word) is { Cut.Way: false }, word => OfType(grounds, word) is not null);

	private static MapPictureChoice? OfType(MapPictureGroup grounds, string type) =>
		grounds.Pictures.FirstOrDefault(ground => ground.Cut!.Types.Contains(type, StringComparer.OrdinalIgnoreCase));

	/// <summary>The picture a place names, and which of its variants, 0 for any; null when there is none of that name.</summary>
	public static (MapPictureChoice Picture, int Variant)? Find(IEnumerable<MapPictureGroup> groups, string? tile) =>
		TilePictureName.Read(tile) is { } name && groups.FirstOrDefault(group => group.Key == name.Set)?.Pictures
			.FirstOrDefault(picture => picture.Name == $"{name.Set}/{name.Picture}") is { } found ? (found, name.Variant) : null;
}

/// <summary>What a builder is about to put on the map: the next place they choose gets it.</summary>
public sealed class MapItemTool
{
	/// <summary>The picture to put down; null when none is.</summary>
	public string? Tile { get; private set; }

	/// <summary>The place whose item goes to the next one chosen; null when none is being moved.</summary>
	public MapCellDto? From { get; private set; }

	public double Size { get; set; } = 1;

	/// <summary>Goes on putting the picture down until it is stopped.</summary>
	public bool Keep { get; set; }

	/// <summary>Why the last place chosen would not take it.</summary>
	public string? Problem { get; set; }

	public bool Placing => Tile is not null || From is not null;

	public void Take(string tile) => (Tile, From, Problem) = (tile, null, null);

	public void Move(MapCellDto from) => (Tile, From, Keep, Problem) = (null, from, false, null);

	public void Stop() => (Tile, From, Size, Keep, Problem) = (null, null, 1, false, null);
}
