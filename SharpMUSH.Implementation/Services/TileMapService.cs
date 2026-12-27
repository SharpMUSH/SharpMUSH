using System.Collections.Concurrent;
using Mediator;
using SharpMUSH.Implementation.Handlers.Database;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The game's installed tile sets, kept in one record (expanded server data) with their pictures.</summary>
public sealed class TileMapsData
{
	public List<StoredTileMap> Sets { get; set; } = [];
}

/// <summary>One installed tile set as the game keeps it.</summary>
public sealed class StoredTileMap
{
	/// <summary>The package that installed it.</summary>
	public string Package { get; set; } = string.Empty;

	/// <summary>The set as the package describes it, its pictures' bytes included.</summary>
	public PackageTileMapSpec Set { get; set; } = new(string.Empty, string.Empty, []);

	public PackageCredits? Credits { get; set; }

	public string Key => $"{Package}/{Set.Id}";
}

/// <summary>
/// The tile sets tile map packages install (format 1.33): listed for the map settings, and changed only by the package
/// that installed each. A set is made ready to draw with once, and again when its package changes it.
/// </summary>
public class TileMapService(IMediator mediator, ITilePictureCodec codec, IWikiAssetService assets)
{
	/// <summary>The sides of a preview, in pixels.</summary>
	private const int PreviewWidth = 320, PreviewHeight = 192;

	/// <summary>The least a tile in a preview is drawn at when its set is larger.</summary>
	private const int PreviewTile = 24;

	// One record holds every set: two package operations at once must not each drop the other's change.
	private readonly SemaphoreSlim _writeLock = new(1, 1);
	private readonly ConcurrentDictionary<string, (StoredTileMap Stored, TileSet Set)> _ready = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, byte[]> _previews = new(StringComparer.Ordinal);

	/// <summary>Every installed set, for the map settings: those made for one of <paramref name="genres"/> first.</summary>
	public async ValueTask<TileMapsResponse> ListAsync(IReadOnlyCollection<string>? genres = null)
	{
		var sets = new List<TileMapSummaryDto>();
		foreach (var stored in (await LoadAsync()).Sets)
		{
			if (Ready(stored) is not TileSet set) continue;
			sets.Add(new(stored.Key, stored.Set.Name, stored.Package, $"/api/tile-maps/{stored.Key}/preview.webp?v={set.Version[..12]}",
				Grounds(stored.Set, set),
				[.. set.Palettes.Select(palette => new TilePaletteNameDto(palette.Id, palette.Name))], stored.Credits)
			{
				Sky = [.. stored.Set.Sky.Select(sky => new TilePaletteNameDto(sky.Id, sky.Name))],
				Rooms = stored.Set.Rooms is not null,
				Indoors = stored.Set.Rooms?.Indoors == true,
				Inside = set.InsideOf(stored.Key) is { } inside && stored.Set.Rooms?.Building.Count > 0 && (await LoadAsync()).Sets.FirstOrDefault(other => other.Key == inside) is { } within
					&& Ready(within) is TileSet drawn && set.Suits(drawn) ? inside : null,
				Scale = stored.Set.Scale,
				Smooth = set.Smooth,
				GroundPictures = $"/api/tile-maps/{stored.Key}/grounds.webp?v={set.Version[..12]}",
				Genres = stored.Set.Genres,
				SuitsGame = genres is not null && stored.Set.Genres.Intersect(genres, StringComparer.OrdinalIgnoreCase).Any(),
			});
		}

		return new([.. sets.OrderByDescending(set => set.SuitsGame)]);
	}

	/// <summary>What places may be drawn as, with the colours each brings.</summary>
	private static List<TileGroundDto> Grounds(PackageTileMapSpec spec, TileSet set)
	{
		var grounds = spec.Grounds.Select(ground => new TileGroundDto(ground.Id, ground.Types)
		{
			On = ground.On ?? (ground.IsLand ? null : spec.Grounds.FirstOrDefault(under => under.IsLand && !under.Liquid)?.Id),
			Category = TileCategories.Of(ground),
			Tags = TileCategories.TagsOf(ground, spec.Grounds.FirstOrDefault(under => under.Id == ground.On)),
			AroundRooms = spec.Rooms is { Indoors: true } rooms && rooms.Around.Any(ground.Types.Contains),
		})
			// A road and the bridge that carries it over water are one kind of way, listed by the first.
			.Concat(spec.Ways.DistinctBy(way => set.Code(string.Empty, way.Id)).Select(way => new TileGroundDto(way.Id, way.Types) { Category = TileCategories.Roads, Way = true }));
		var listed = new HashSet<int>();
		return [.. grounds.Select(ground => ground with { Colours = [.. set.ColoursOf(set.Code(string.Empty, ground.Id)).Where(listed.Add)] })];
	}

	/// <summary>The set <paramref name="key"/> names (<c>package/set</c>), ready to draw with.</summary>
	public async ValueTask<Found<TileSet>> FindAsync(string key) =>
		(await LoadAsync()).Sets.FirstOrDefault(set => string.Equals(set.Key, key, StringComparison.OrdinalIgnoreCase)) is { } stored
			&& Ready(stored) is TileSet set
			? set
			: new NotFound();

	/// <summary>The set <paramref name="key"/> names, for a map of another to take pictures from, and the page their numbers are on there; null for none.</summary>
	internal async ValueTask<(TileSet Source, int Page)?> LenderAsync(string key)
	{
		var sets = (await LoadAsync()).Sets;
		var at = sets.FindIndex(set => string.Equals(set.Key, key, StringComparison.OrdinalIgnoreCase));
		return at is >= 0 and < TileSet.PageSize - 1 && Ready(sets[at]) is TileSet set ? (set, at + 1) : null;
	}

	/// <summary>
	/// The picture a map brings as number <paramref name="at"/> of its own, made ready as if it were a set of its own; null when
	/// the media library has no such file or it is not a picture. Its page comes after those of the installed sets.
	/// </summary>
	internal async ValueTask<(TileSet Source, int Page)?> OwnAsync(string id, MapPictureSpec spec, int at, CancellationToken ct)
	{
		var page = (await LoadAsync()).Sets.Count + 1 + at;
		if (page >= TileSet.PageSize) return null;
		if (_own.TryGetValue((id, spec), out var known)) return known is null ? null : (known, page);
		var set = await LibraryAsync(spec.AssetId, ct) is { } picture
			? TileSet.Of(id, picture, spec, spec.DepthAssetId is { } depth ? await LibraryAsync(depth, ct) : null)
			: null;
		// Few maps bring many; past this the oldest are as likely to be asked for again as any.
		if (_own.Count >= MaxOwn) _own.Clear();
		_own[(id, spec)] = set;
		return set is null ? null : (set, page);
	}

	/// <summary>The largest file a map's own picture may be.</summary>
	private const int MaxOwnBytes = 4 * 1024 * 1024;

	private const int MaxOwn = 256;

	private readonly ConcurrentDictionary<(string Id, MapPictureSpec Spec), TileSet?> _own = [];

	/// <summary>A picture in the media library; null when there is no such file, it is too large, or it is not a picture.</summary>
	private async ValueTask<TilePicture?> LibraryAsync(string asset, CancellationToken ct)
	{
		if (await assets.OpenAsync(asset, ct) is not OpenedWikiAsset opened) return null;
		await using var content = opened.Content;
		if (opened.Asset.SizeBytes > MaxOwnBytes) return null;
		using var bytes = new MemoryStream();
		await content.CopyToAsync(bytes, ct);
		return codec.Read(bytes.ToArray()) is TilePicture picture ? picture : null;
	}

	/// <summary>Every picture of the set that may stand on a place of any map.</summary>
	public async ValueTask<Found<TilePicturesDto>> PicturesAsync(string key)
	{
		if (await FindAsync(key) is not TileSet set) return new NotFound();
		var (sheet, pictures) = Pictures(set);
		return new TilePicturesDto($"/api/tile-maps/{key}/pictures.webp?v={set.Version[..12]}", sheet.Width, sheet.Height, pictures) { Smooth = set.Smooth };
	}

	/// <summary>The sheet they are on, as WebP.</summary>
	public async ValueTask<Found<byte[]>> PicturesSheetAsync(string key) =>
		await FindAsync(key) is TileSet set ? _sheets.GetOrAdd(set.Version, _ => codec.Write(Pictures(set).Sheet, set.Smooth)) : new NotFound();

	private readonly ConcurrentDictionary<string, byte[]> _sheets = new(StringComparer.Ordinal);

	/// <summary>The first frame of everything that stands on the set's grounds, in its own colours.</summary>
	private static (TilePicture Sheet, List<TilePictureDto> Pictures) Pictures(TileSet set)
	{
		const int widest = 1024;
		var pictures = new List<TilePictureDto>();
		var placed = new List<(TileSet.Cover Cover, int Left, int Top)>();
		var (left, top, row, across) = (0, 0, 0, 0);
		// The pieces of a wall are not pictures to put on a place one by one.
		foreach (var alike in set.Spec.Grounds.Zip(set.Grounds).Where(ground => ground.First.Wall is null).SelectMany(ground => ground.Second.Cover.Select(cover => (Cover: cover, Ground: ground.First)))
			.GroupBy(entry => TileSet.PictureOf(entry.Cover)))
		{
			var cover = alike.First().Cover;
			var (tiles, uses) = (Math.Round((double)cover.Width / set.Side, 2), alike.Select(entry => (entry.Cover.Spec, entry.Ground)).ToList());
			if (left > 0 && left + cover.Picture.Width > widest) (left, top, row) = (0, top + row + 1, 0);
			placed.Add((cover, left, top));
			pictures.Add(new(alike.Key, left, top, cover.Width, cover.Height, cover.Spec.Variants, tiles,
				[.. alike.SelectMany(entry => entry.Ground.Types).Distinct(StringComparer.Ordinal)])
			{ Category = TileCategories.Of(uses), Tags = TileCategories.TagsOf(uses, tiles) });
			(left, row, across) = (left + cover.Picture.Width + 1, Math.Max(row, cover.Height), Math.Max(across, left + cover.Picture.Width));
		}

		var sheet = new TilePicture(Math.Max(1, across), Math.Max(1, top + row), new byte[Math.Max(1, across) * Math.Max(1, top + row) * 4]);
		foreach (var (cover, atX, atY) in placed)
		{
			for (var y = 0; y < cover.Height; y++)
			{
				for (var x = 0; x < cover.Picture.Width; x++)
				{
					if (cover.Picture.At(x, y) is not (not 0 and var pixel)) continue;
					var (colour, at) = (set.Smooth ? pixel : 0xff << 24 | set.Palettes[0].Colours[pixel], ((atY + y) * sheet.Width + atX + x) * 4);
					(sheet.Pixels[at], sheet.Pixels[at + 1], sheet.Pixels[at + 2], sheet.Pixels[at + 3]) = ((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour, (byte)(colour >>> 24));
				}
			}
		}

		return (sheet, pictures);
	}

	/// <summary>The pictures of the set's grounds, side by side in the order <see cref="ListAsync"/> gives them, as WebP.</summary>
	public async ValueTask<Found<byte[]>> GroundsSheetAsync(string key) =>
		await FindAsync(key) is TileSet set ? _groundSheets.GetOrAdd(set.Version, _ => GroundsSheet(set)) : new NotFound();

	private readonly ConcurrentDictionary<string, byte[]> _groundSheets = new(StringComparer.Ordinal);

	private byte[] GroundsSheet(TileSet set)
	{
		const int side = TileGroundDto.PictureSide;
		var small = set.At(PreviewTile);
		var codes = Grounds(set.Spec, set).Select(ground => set.Code(string.Empty, ground.Id)).ToList();
		var sheet = new TilePicture(codes.Count * side, side, new byte[codes.Count * side * side * 4]);
		foreach (var (at, code) in codes.Index())
		{
			var (grid, left, top, wide) = TileSample.Ground(small, code, side);
			var drawn = TileDrawing.Colour(TileDrawing.Draw(small, TileLattice.Square(small.Side), grid, 0, left, top, wide, wide), wide, wide, small, small.Palettes[0]);
			var each = wide / side;
			for (var y = 0; y < side; y++)
				for (var x = 0; x < side; x++)
					for (var part = 0; part < 4; part++)
						sheet.Pixels[(y * sheet.Width + at * side + x) * 4 + part] = Mean(drawn, x * each, y * each, each, part);
		}

		return codec.Write(sheet, set.Smooth);

		static byte Mean(TilePicture picture, int left, int top, int each, int part)
		{
			var sum = 0;
			for (var y = top; y < top + each; y++)
				for (var x = left; x < left + each; x++) sum += picture.Pixels[(y * picture.Width + x) * 4 + part];
			return (byte)(sum / (each * each));
		}
	}

	/// <summary>A small picture of made-up land drawn with the set, as WebP.</summary>
	public async ValueTask<Found<byte[]>> PreviewAsync(string key) =>
		await FindAsync(key) is TileSet set ? _previews.GetOrAdd(set.Version, _ => Preview(set)) : new NotFound();

	/// <summary>A small picture of made-up land drawn with <paramref name="set"/>, as WebP.</summary>
	public byte[] Preview(TileSet set)
	{
		set = set.At(PreviewTile);
		var (grid, left, top, width, height) = set.Spec.Sample.Count > 0
			? TileSample.Own(set)
			: (TileSample.Land(set, PreviewWidth, PreviewHeight), 0, -PreviewHeight, PreviewWidth, PreviewHeight);
		var drawn = TileDrawing.Draw(set, TileLattice.Square(set.Side), grid, 0, left, top, width, height);
		return codec.Write(TileDrawing.Colour(drawn, width, height, set, set.Palettes[0]), set.Smooth);
	}

	/// <summary>The set <paramref name="spec"/> describes, ready to draw with, or every mistake in its pictures.</summary>
	public Result<TileSet> Compile(PackageTileMapSpec spec) => TileSet.Compile(spec, codec);

	/// <inheritdoc cref="ITilePictureCodec.Read"/>
	public Result<TilePicture> Read(byte[] file) => codec.Read(file);

	/// <inheritdoc cref="ITilePictureCodec.Write(TilePicture, bool)"/>
	public byte[] Write(TilePicture picture, bool painted) => codec.Write(picture, painted);

	/// <inheritdoc cref="ITilePictureCodec.Write(IReadOnlyList{TilePicture}, TimeSpan, bool)"/>
	public byte[] Write(IReadOnlyList<TilePicture> frames, TimeSpan each, bool painted) => codec.Write(frames, each, painted);

	/// <summary>The sets as stored, for a plan.</summary>
	public ValueTask<TileMapsData> GetStoredAsync() => LoadAsync();

	/// <summary>
	/// Replaces the sets <paramref name="packageId"/> installed with <paramref name="sets"/>, which keep their place in the
	/// list when they were there before. Refused when another package's set has the name of one.
	/// </summary>
	public async ValueTask<Result<Success>> ReplacePackageSetsAsync(string packageId, IReadOnlyList<StoredTileMap> sets)
	{
		await _writeLock.WaitAsync();
		try
		{
			var stored = await LoadAsync();
			if (TileMapPlan.Compute(stored, packageId, [.. sets.Select(set => (set.Set.Id, set.Set.Name))])
				.FirstOrDefault(change => change.Action == PackageThemeAction.Blocked) is { } blocked)
				return new Error<string>($"tile set {blocked.Id}: {blocked.Detail}");

			var before = stored.Sets.Where(set => set.Package == packageId).Select(set => set.Set.Id).ToHashSet(StringComparer.Ordinal);
			await mediator.Send(new SetTileMapsCommand(new TileMapsData
			{
				Sets =
				[
					.. stored.Sets.Select(set => set.Package != packageId ? set : sets.FirstOrDefault(other => other.Set.Id == set.Set.Id))
						.OfType<StoredTileMap>(),
					.. sets.Where(set => !before.Contains(set.Set.Id)),
				],
			}));
			return new Success();
		}
		finally
		{
			_writeLock.Release();
		}
	}

	/// <summary>The stored set ready to draw with; an error when a set stored by another version cannot be read by this one.</summary>
	private Result<TileSet> Ready(StoredTileMap stored)
	{
		if (_ready.TryGetValue(stored.Key, out var ready) && ReferenceEquals(ready.Stored, stored)) return ready.Set;
		if (Compile(stored.Set) is not TileSet set) return new Error<string>("The set cannot be drawn with.");
		_ready[stored.Key] = (stored, set);
		return set;
	}

	private ValueTask<TileMapsData> LoadAsync() => mediator.Send(new GetTileMapsQuery());
}

/// <summary>
/// What installing a tile map package's sets does to the game's: each one added, replaced or blocked, and each an earlier
/// version installed that this one drops. Pure, so the plan and the write compute it the same way.
/// </summary>
public static class TileMapPlan
{
	/// <summary>
	/// The changes that installing <paramref name="sets"/> as <paramref name="packageId"/>'s would make to
	/// <paramref name="stored"/>. A set is blocked when another package's set has its name, which the map settings list it by.
	/// </summary>
	public static IReadOnlyList<PackageTileMapChange> Compute(TileMapsData stored, string packageId, IReadOnlyList<(string Id, string Name)> sets)
	{
		var others = stored.Sets.Where(set => set.Package != packageId).ToList();
		var owned = stored.Sets.Where(set => set.Package == packageId).ToList();
		var changes = new List<PackageTileMapChange>();
		foreach (var (id, name) in sets)
		{
			var taken = others.FirstOrDefault(set => string.Equals(set.Set.Name, name, StringComparison.OrdinalIgnoreCase));
			changes.Add(new(id, name,
				taken is not null ? PackageThemeAction.Blocked
				: owned.Any(set => set.Set.Id == id) ? PackageThemeAction.Update
				: PackageThemeAction.Add,
				Detail: taken is null ? null : $"The {taken.Package} package's tile set is already named '{taken.Set.Name}'."));
		}

		changes.AddRange(owned.Where(set => sets.All(other => other.Id != set.Set.Id)).Select(set =>
			new PackageTileMapChange(set.Set.Id, set.Set.Name, PackageThemeAction.Remove, Detail: "Maps that use it go back to plain drawing.")));
		return changes;
	}
}
