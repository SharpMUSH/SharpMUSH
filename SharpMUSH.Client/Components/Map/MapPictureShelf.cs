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

	/// <summary>Whether <paramref name="words"/> are all in its label, its set's name or the terrain it is made for.</summary>
	public bool Matches(string setName, IReadOnlyList<string> words) => words.All(word =>
		Label.Contains(word, StringComparison.OrdinalIgnoreCase) || setName.Contains(word, StringComparison.OrdinalIgnoreCase)
		|| (Cut?.Types.Any(type => type.StartsWith(word, StringComparison.OrdinalIgnoreCase)) ?? false));
}

/// <summary>The pictures of one tile set, or the map's own.</summary>
/// <param name="Key"><c>package/set</c>, or <see cref="TilePictureName.Own"/>.</param>
public sealed record MapPictureGroup(string Key, string Name, IReadOnlyList<MapPictureChoice> Pictures);

/// <summary>Every picture of every tile set the game has, read once when a builder first looks for one.</summary>
public sealed class MapPictureShelf(WorldMapService api)
{
	private Task<IReadOnlyList<MapPictureGroup>>? _reading;

	/// <summary>The tile sets' pictures, those that suit the game's genre first; empty until they are read.</summary>
	public IReadOnlyList<MapPictureGroup> Groups { get; private set; } = [];

	public async Task<IReadOnlyList<MapPictureGroup>> LoadAsync() => Groups = await (_reading ??= ReadAsync());

	private async Task<IReadOnlyList<MapPictureGroup>> ReadAsync()
	{
		if (await api.TileSetsAsync() is not TileMapsResponse installed) return [];
		var read = await Task.WhenAll(installed.Sets.Select(async set => (Set: set, Pictures: await api.TilePicturesAsync(set.Key))));
		return [.. read.Where(entry => entry.Pictures is TilePicturesDto).Select(entry => Group(entry.Set, entry.Pictures))];
	}

	private static MapPictureGroup Group(TileMapSummaryDto set, ApiResult<TilePicturesDto> read) => new(set.Key, set.Name, read is TilePicturesDto pictures
		? [.. pictures.Pictures.Select(cut => new MapPictureChoice($"{set.Key}/{cut.Id}", MapNames.Words(cut.Id), pictures.Address, cut, pictures.Width, pictures.Height, pictures.Smooth))]
		: []);

	/// <summary>The pictures <paramref name="tiles"/> has the map bring itself, or have from the maps around it.</summary>
	public static MapPictureGroup Own(MapTilesDto tiles, string name) => new(TilePictureName.Own, name,
		[.. tiles.OwnPictures.Concat(tiles.InheritedPictures.Where(above => tiles.OwnPictures.All(own => own.Id != above.Id)))
			.Select(own => MapPictureSpec.Read(own.Text) is MapPictureSpec spec
				? new MapPictureChoice($"{TilePictureName.Own}/{own.Id}", spec.Name ?? MapNames.Words(own.Id), spec.Asset, null, 0, 0, true) : null).OfType<MapPictureChoice>()]);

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
