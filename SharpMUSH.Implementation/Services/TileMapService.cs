using System.Collections.Concurrent;
using Mediator;
using SharpMUSH.Implementation.Handlers.Database;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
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
public class TileMapService(IMediator mediator, ITilePictureCodec codec)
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
				SuitsGame = genres is not null && stored.Set.Genres.Intersect(genres, StringComparer.OrdinalIgnoreCase).Any(),
			});
		}

		return new([.. sets.OrderByDescending(set => set.SuitsGame)]);
	}

	/// <summary>What places may be drawn as, with the colours each brings.</summary>
	private static List<TileGroundDto> Grounds(PackageTileMapSpec spec, TileSet set)
	{
		var grounds = spec.Grounds.Select(ground => new TileGroundDto(ground.Id, ground.Types))
			// A road and the bridge that carries it over water are one kind of way, listed by the first.
			.Concat(spec.Ways.DistinctBy(way => set.Code(string.Empty, way.Id)).Select(way => new TileGroundDto(way.Id, way.Types)));
		var listed = new HashSet<int>();
		return [.. grounds.Select(ground => ground with { Colours = [.. set.ColoursOf(set.Code(string.Empty, ground.Id)).Where(listed.Add)] })];
	}

	/// <summary>The set <paramref name="key"/> names (<c>package/set</c>), ready to draw with.</summary>
	public async ValueTask<Found<TileSet>> FindAsync(string key) =>
		(await LoadAsync()).Sets.FirstOrDefault(set => string.Equals(set.Key, key, StringComparison.OrdinalIgnoreCase)) is { } stored
			&& Ready(stored) is TileSet set
			? set
			: new NotFound();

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

	/// <inheritdoc cref="ITilePictureCodec.Write"/>
	public byte[] Write(TilePicture picture, bool painted) => codec.Write(picture, painted);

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
