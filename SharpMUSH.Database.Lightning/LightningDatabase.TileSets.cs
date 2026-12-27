using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="ITileSetStore"/>: one <see cref="Tables.TileSet"/> row per installed set, and one <see cref="Tables.TilePicture"/>
/// row per different picture, keyed by its hash.
/// </summary>
public partial class LightningDatabase : ITileSetStore
{
	/// <summary>
	/// Development builds kept every tile set in one server document. It goes; the packages put their sets back when they are
	/// next installed or upgraded.
	/// </summary>
	internal const string TileSetMigrationId = "0018_tile_sets";

	private static void RemoveTileSetDocument(ITx tx) => tx.Delete(Tables.ExpandedSrv, Keys.Str("TileMapsData"));

	public ValueTask<IReadOnlyList<StoredTileSet>> GetTileSetsAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ReadValueTask<IReadOnlyList<StoredTileSet>>(tx =>
			[.. tx.RecordEntries(Tables.TileSet, []).OrderBy(entry => entry.Record.Order).Select(entry => ToStoredTileSet(entry.Key, entry.Record))]);
	}

	public ValueTask<IReadOnlyDictionary<string, byte[]>> GetTilePicturesAsync(IReadOnlyCollection<string> hashes, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ReadValueTask<IReadOnlyDictionary<string, byte[]>>(tx =>
		{
			var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
			foreach (var hash in hashes)
				if (tx.TryGet(Tables.TilePicture, Keys.Str(hash), out var bytes)) pictures[hash] = bytes;
			return pictures;
		});
	}

	public async ValueTask ReplaceTileSetsAsync(string package, IReadOnlyList<StoredTileSet> sets, IReadOnlyDictionary<string, byte[]> pictures,
		CancellationToken cancellationToken = default)
	{
		await Store.WriteAsync(tx =>
		{
			var stored = tx.RecordEntries(Tables.TileSet, []).ToList();
			var next = stored.Select(entry => entry.Record.Order + 1).DefaultIfEmpty(0).Max();
			var own = Keys.Composite(package, "");
			var before = stored.Where(entry => entry.Key.AsSpan().StartsWith(own)).ToList();
			var written = new HashSet<string>(StringComparer.Ordinal);
			foreach (var set in sets)
			{
				var key = Keys.Composite(package, set.Id);
				var order = before.Where(entry => entry.Key.AsSpan().SequenceEqual(key)).Select(entry => (int?)entry.Record.Order).FirstOrDefault() ?? next++;
				tx.PutRecord(Tables.TileSet, key, ToTileSetRecord(set, order));
				foreach (var hash in set.Pictures.Select(picture => picture.Hash).Where(written.Add))
				{
					var at = Keys.Str(hash);
					if (tx.TryGet(Tables.TilePicture, at, out _)) continue;
					if (!pictures.TryGetValue(hash, out var bytes)) throw new ArgumentException($"The bytes of the picture {hash} are missing.", nameof(pictures));
					tx.Put(Tables.TilePicture, at, bytes);
				}
			}

			foreach (var (key, _) in before.Where(entry => sets.All(set => !entry.Key.AsSpan().SequenceEqual(Keys.Composite(package, set.Id))))) tx.Delete(Tables.TileSet, key);

			// A picture goes with the last set that names it.
			var used = stored.Except(before).SelectMany(entry => entry.Record.Pictures.Values).ToHashSet(StringComparer.Ordinal);
			foreach (var hash in before.SelectMany(entry => entry.Record.Pictures.Values).Distinct().Where(hash => !used.Contains(hash) && !written.Contains(hash)))
				tx.Delete(Tables.TilePicture, Keys.Str(hash));
		}, cancellationToken);
	}

	private static TileSetRecord ToTileSetRecord(StoredTileSet set, int order) => new()
	{
		Order = order,
		Name = set.Name,
		Format = set.Format,
		Source = set.Source,
		Pictures = set.Pictures.ToDictionary(picture => picture.File, picture => picture.Hash, StringComparer.Ordinal),
		Authors = set.Credits is { } credits ? [.. credits.Authors] : null,
		License = set.Credits?.License,
		Homepage = set.Credits?.Homepage,
	};

	private static StoredTileSet ToStoredTileSet(byte[] key, TileSetRecord record)
	{
		var (package, id) = Keys.ReadStr(key).Split('\0') is [var first, var second] ? (first, second) : throw new InvalidDataException("A tile set's key is not a package and an id.");
		return new(package, id, record.Name, record.Format, record.Source, [.. record.Pictures.Select(picture => new StoredTilePicture(picture.Key, picture.Value))],
			record.Authors is { } authors ? new PackageCredits(authors, record.License, record.Homepage) : null);
	}
}
