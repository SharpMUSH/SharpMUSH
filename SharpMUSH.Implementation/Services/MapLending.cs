using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The pictures the places of one map have from other sets, taken over as its places are read: what single places name in
/// their own data, and what its legend gives a terrain type.
/// </summary>
/// <param name="set">The map's set, at the size it is drawn.</param>
/// <param name="regions">The maps inside it on the level drawn.</param>
internal sealed class MapLending(TiledMap map, TileSet set, IReadOnlyList<MapRegionSpot> regions, TileMapService tiles, CancellationToken ct)
{
	private readonly Dictionary<(int X, int Y), MapRegionSpot> _regions = regions.DistinctBy(region => (region.X, region.Y)).ToDictionary(region => (region.X, region.Y));
	private readonly Dictionary<(string Name, double Size, bool Item), int> _known = [];
	private readonly List<TileLoan> _loans = [];
	private readonly SortedDictionary<int, TileSet> _pages = [];
	private TileSet? _composed;

	/// <summary>The map's set with everything taken over so far.</summary>
	public TileSet Set => _loans.Count == 0 ? set : _composed ??= set.With(_loans);

	/// <summary>The sets things were taken from, by the page their colours are on; none for a smooth map, whose pictures hold colours.</summary>
	public IEnumerable<KeyValuePair<int, TileSet>> Pages => set.Smooth ? [] : _pages;

	/// <summary>What a place of terrain <paramref name="type"/> is drawn as (<see cref="TileSet.Code"/>).</summary>
	public async ValueTask<int> CodeAsync(string type)
	{
		var named = map.Legend.GetValueOrDefault(type);
		return TilePictureName.Read(named) is { } picture && await LoanAsync(picture, 1, item: false) is >= 0 and var loan ? set.FirstLoan + loan : set.Code(type, named);
	}

	/// <summary>A place with what a builder is trying on it, and with the picture of a map that stands there.</summary>
	public MapCellDto With(MapCellDto place)
	{
		if (map.TriedItems.TryGetValue((place.X, place.Y), out var tried)) place = place with { Tile = tried.Tile, TileSize = tried.Size, Ground = tried.Under ?? place.Ground };
		if (!_regions.TryGetValue((place.X, place.Y), out var region) || region.Yields && Stands(place)) return place;
		return place with { Tile = region.Tile, TileSize = region.Size };
	}

	/// <summary>The map inside this one that stands on a place; null for none.</summary>
	public MapRegionSpot? RegionAt(int x, int y) => _regions.GetValueOrDefault((x, y));

	/// <summary>What stands on a place by itself, once <see cref="ItemAsync"/> has given its number.</summary>
	public TileSet.Cover Item(int number) => _loans[number].Covers[0];

	/// <summary>Whether a place already shows a town or a building.</summary>
	private bool Stands(MapCellDto place) => place.Tile is not null
		|| StandardTypes.Of(place.Type)?.Group == StandardTypeGroup.Town && set.Landmark(map.Legend.GetValueOrDefault(place.Type) ?? place.Type) is not null;

	/// <summary>The ground named to lie under what is on a place, as the set numbers it; -1 when it names none, or one the set does not have.</summary>
	public int Under(MapCellDto place)
	{
		var ground = place.Ground;
		return string.IsNullOrEmpty(ground) ? -1 : set.Code(ground, map.Legend.GetValueOrDefault(ground) ?? ground) is var code && !set.IsWay(code) ? code : -1;
	}

	/// <summary>How high the ground of a place is: what the place itself says, else what its terrain type has.</summary>
	public int Height(MapCellDto place)
	{
		var own = map.TriedItems.GetValueOrDefault((place.X, place.Y))?.Height is { } tried ? tried.Length > 0 ? MapSight.Height(tried) : (int?)null : place.Height;
		return own ?? map.Heights.GetValueOrDefault(place.Type);
	}

	/// <summary>The number of the loan that stands on a place by itself; -1 when it has none, or names a picture there is not.</summary>
	public async ValueTask<int> ItemAsync(MapCellDto place)
	{
		return TilePictureName.Read(place.Tile) is { } picture ? await LoanAsync(picture, place.TileSize ?? 1, item: true) : -1;
	}

	/// <summary>What may stand on a place, whichever of the two it is.</summary>
	public async ValueTask<IReadOnlyList<TileSet.Cover>> StandingAsync(MapCellDto place) =>
		await ItemAsync(place) is >= 0 and var item ? _loans[item].Covers : await CodeAsync(place.Type) is >= 0 and var code ? Set.Standing(code) : [];

	private async ValueTask<int> LoanAsync(TilePictureName name, double size, bool item)
	{
		var key = (name.ToString(), size, item);
		if (_known.TryGetValue(key, out var known)) return known;
		var loan = -1;
		if (await SourceAsync(name) is var (source, page) && source.Lend(name, set, page, size, item) is TileLoan found)
		{
			(loan, _composed) = (_loans.Count, null);
			_loans.Add(found);
			_pages[page] = source;
		}

		return _known[key] = loan;
	}

	private async ValueTask<(TileSet Source, int Page)?> SourceAsync(TilePictureName name)
	{
		if (name.Set != TilePictureName.Own) return await tiles.LenderAsync(name.Set);
		for (var at = 0; at < map.Pictures.Count; at++)
			if (map.Pictures[at].Id == name.Picture) return await tiles.OwnAsync(name.Picture, map.Pictures[at].Spec, at, ct);
		return null;
	}
}
