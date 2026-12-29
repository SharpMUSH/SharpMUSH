using System.Collections.Concurrent;
using System.Security.Cryptography;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Handlers.Database;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The sets a package had, with their pictures, to put back when an operation on it fails.</summary>
public sealed record TileSetsBefore(IReadOnlyList<StoredTileSet> Sets, IReadOnlyDictionary<string, byte[]> Pictures);

/// <summary>
/// The tile sets tile map packages install (format 1.33): listed for the map settings, and changed only by the package
/// that installed each. A set is read and made ready to draw with once, and again when its package changes it.
/// </summary>
public class TileMapService(IMediator mediator, ITilePictureCodec codec, IWikiAssetService assets, ILogger<TileMapService> logger)
{
	/// <summary>The sides of a preview, in pixels.</summary>
	private const int PreviewWidth = 320, PreviewHeight = 192;

	/// <summary>The least a tile in a preview is drawn at when its set is larger.</summary>
	private const int PreviewTile = 24;

	// Two packages must not both take a name that was free when each looked.
	private readonly SemaphoreSlim _writeLock = new(1, 1);
	private readonly ConcurrentDictionary<string, (StoredTileSet Stored, Result<TileSet> Set)> _ready = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, byte[]> _previews = new(StringComparer.Ordinal);

	/// <summary>How many answers of <see cref="Review"/> are kept; each is a small picture or a message.</summary>
	private const int KeptReviews = 256;

	private readonly ConcurrentDictionary<string, Result<byte[]>> _reviews = new(StringComparer.Ordinal);

	/// <summary>Every installed set, for the map settings: those made for one of <paramref name="genres"/> first.</summary>
	public async ValueTask<TileMapsResponse> ListAsync(IReadOnlyCollection<string>? genres = null)
	{
		var sets = new List<TileMapSummaryDto>();
		var installed = await LoadAsync();
		foreach (var stored in installed)
		{
			if (await ReadyAsync(stored) is not TileSet set) continue;
			var spec = set.Spec;
			sets.Add(new(stored.Key, stored.Name, stored.Package, $"/api/tile-maps/{stored.Key}/preview.webp?v={set.Version[..12]}",
				Grounds(spec, set),
				[.. set.Palettes.Select(palette => new TilePaletteNameDto(palette.Id, palette.Name))], stored.Credits)
			{
				Sky = [.. spec.Sky.Select(sky => new TilePaletteNameDto(sky.Id, sky.Name))],
				Rooms = spec.Rooms is not null,
				Layout = spec.Rooms?.Layout,
				Inside = set.InsideOf(stored.Key) is { } inside && spec.Rooms?.Building.Count > 0 && installed.FirstOrDefault(other => other.Key == inside) is { } within
					&& await ReadyAsync(within) is TileSet drawn && set.Suits(drawn) ? inside : null,
				Scale = spec.Scale,
				Style = spec.Style,
				GroundPictures = $"/api/tile-maps/{stored.Key}/grounds.webp?v={set.Version[..12]}",
				Genres = spec.Genres,
				SuitsGame = genres is not null && spec.Genres.Intersect(genres, StringComparer.OrdinalIgnoreCase).Any(),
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
		(await LoadAsync()).FirstOrDefault(set => string.Equals(set.Key, key, StringComparison.OrdinalIgnoreCase)) is { } stored
			&& await ReadyAsync(stored) is TileSet set
			? set
			: new NotFound();

	/// <summary>The set <paramref name="key"/> names, for a map of another to take pictures from, and the page their numbers are on there; null for none.</summary>
	internal async ValueTask<(TileSet Source, int Page)?> LenderAsync(string key)
	{
		var sets = await LoadAsync();
		var at = sets.Index().Where(set => string.Equals(set.Item.Key, key, StringComparison.OrdinalIgnoreCase)).Select(set => set.Index).DefaultIfEmpty(-1).First();
		return at is >= 0 and < TileSet.PageSize - 1 && await ReadyAsync(sets[at]) is TileSet set ? (set, at + 1) : null;
	}

	/// <summary>
	/// The picture a map brings as number <paramref name="at"/> of its own, made ready as if it were a set of its own; null when
	/// the media library has no such file or it is not a picture. Its page comes after those of the installed sets.
	/// </summary>
	internal async ValueTask<(TileSet Source, int Page)?> OwnAsync(string id, MapPictureSpec spec, int at, CancellationToken ct)
	{
		var page = (await LoadAsync()).Count + 1 + at;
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

	/// <summary>
	/// The small picture a package review shows of the set <paramref name="spec"/> describes, or every mistake in its
	/// pictures. A review of several packages asks this again for each of them at every change, so the answer for the
	/// same set and pictures is kept.
	/// </summary>
	public Result<byte[]> Review(PackageTileMapSpec spec)
	{
		var version = TileSet.VersionOf(spec);
		if (_reviews.TryGetValue(version, out var known)) return known;
		Result<byte[]> review = Compile(spec) switch
		{
			TileSet set => Preview(set),
			Error<string> error => error
		};
		if (_reviews.Count >= KeptReviews) _reviews.Clear();
		return _reviews[version] = review;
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
	public ValueTask<IReadOnlyList<StoredTileSet>> GetStoredAsync() => LoadAsync();

	/// <summary>The sets <paramref name="packageId"/> has now, with their pictures, for <see cref="PutBackAsync"/>.</summary>
	public async ValueTask<TileSetsBefore> BeforeAsync(string packageId)
	{
		var sets = (await LoadAsync()).Where(set => set.Package == packageId).ToList();
		return new(sets, sets.Count == 0 ? new Dictionary<string, byte[]>() : await PicturesOfAsync(sets));
	}

	/// <summary>Replaces the sets of <paramref name="packageId"/> with the ones it had before.</summary>
	public ValueTask<Result<Success>> PutBackAsync(string packageId, TileSetsBefore before) => ReplaceAsync(packageId, before.Sets, before.Pictures);

	/// <summary>
	/// Replaces the sets <paramref name="packageId"/> installed with <paramref name="sets"/>, whose pictures have been read. They
	/// keep their place in the list when they were there before. Refused when another package's set has the name of one.
	/// </summary>
	/// <param name="format">The format of the package's manifest.</param>
	public ValueTask<Result<Success>> ReplacePackageSetsAsync(string packageId, IReadOnlyList<PackageTileMapSpec> sets, PackageCredits? credits = null,
		PackageFormatVersion? format = null)
	{
		var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
		var stored = new List<StoredTileSet>();
		foreach (var set in sets)
		{
			var named = new List<StoredTilePicture>();
			foreach (var file in set.Files)
			{
				if (file.Content is not { } content) continue;
				var hash = Convert.ToHexStringLower(SHA256.HashData(content));
				pictures[hash] = content;
				named.Add(new(file.File, hash));
			}

			stored.Add(new(packageId, set.Id, set.Name, (format ?? PackageFormatVersion.Supported).ToString(), set.Source, named, credits));
		}

		return ReplaceAsync(packageId, stored, pictures);
	}

	private async ValueTask<Result<Success>> ReplaceAsync(string packageId, IReadOnlyList<StoredTileSet> sets, IReadOnlyDictionary<string, byte[]> pictures)
	{
		await _writeLock.WaitAsync();
		try
		{
			if (TileMapPlan.Compute(await LoadAsync(), packageId, [.. sets.Select(set => (set.Id, set.Name))])
				.FirstOrDefault(change => change.Action == PackageThemeAction.Blocked) is { } blocked)
				return new Error<string>($"tile set {blocked.Id}: {blocked.Detail}");

			await mediator.Send(new ReplaceTileSetsCommand(packageId, sets, pictures));
			return new Success();
		}
		finally
		{
			_writeLock.Release();
		}
	}

	/// <summary>The stored set ready to draw with; an error when this server cannot read a set that another version stored.</summary>
	private async ValueTask<Result<TileSet>> ReadyAsync(StoredTileSet stored)
	{
		if (_ready.TryGetValue(stored.Key, out var ready) && ReferenceEquals(ready.Stored, stored)) return ready.Set;
		var set = await ReadAsync(stored);
		if (set is Error<string> error) logger.LogWarning("The tile set {TileSet} cannot be used, so maps that name it are drawn plain. Update its package. {Problem}", stored.Key, error.Value);
		_ready[stored.Key] = (stored, set);
		return set;
	}

	private async ValueTask<Result<TileSet>> ReadAsync(StoredTileSet stored)
	{
		switch (PackageManifestService.ReadTileMap(stored.Source))
		{
			case PackageTileMapSpec spec:
				var pictures = await PicturesOfAsync([stored]);
				var hashes = stored.Pictures.ToDictionary(picture => picture.File, picture => picture.Hash, StringComparer.Ordinal);
				return Compile(spec with { Files = [.. spec.Files.Select(file => hashes.TryGetValue(file.File, out var hash) ? file with { Content = pictures.GetValueOrDefault(hash) } : file)] });
			case Error<string> error:
				return error;
		}

		return new Error<string>("It cannot be read.");
	}

	private ValueTask<IReadOnlyDictionary<string, byte[]>> PicturesOfAsync(IReadOnlyList<StoredTileSet> sets) =>
		mediator.Send(new GetTilePicturesQuery(sets.SelectMany(set => set.Pictures).Select(picture => picture.Hash).ToHashSet(StringComparer.Ordinal)));

	private ValueTask<IReadOnlyList<StoredTileSet>> LoadAsync() => mediator.Send(new GetTileSetsQuery());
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
	public static IReadOnlyList<PackageTileMapChange> Compute(IReadOnlyList<StoredTileSet> stored, string packageId, IReadOnlyList<(string Id, string Name)> sets)
	{
		var others = stored.Where(set => set.Package != packageId).ToList();
		var owned = stored.Where(set => set.Package == packageId).ToList();
		var changes = new List<PackageTileMapChange>();
		foreach (var (id, name) in sets)
		{
			var taken = others.FirstOrDefault(set => string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase));
			changes.Add(new(id, name,
				taken is not null ? PackageThemeAction.Blocked
				: owned.Any(set => set.Id == id) ? PackageThemeAction.Update
				: PackageThemeAction.Add,
				Detail: taken is null ? null : $"The {taken.Package} package's tile set is already named '{taken.Name}'."));
		}

		changes.AddRange(owned.Where(set => sets.All(other => other.Id != set.Id)).Select(set =>
			new PackageTileMapChange(set.Id, set.Name, PackageThemeAction.Remove, Detail: "Maps that use it go back to plain drawing.")));
		return changes;
	}
}
