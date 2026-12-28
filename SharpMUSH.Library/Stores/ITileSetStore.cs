using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library;

/// <summary>The tile sets that tile map packages installed, and their pictures.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface ITileSetStore
{
	/// <summary>Every installed set, in the order they were installed, without the pictures' bytes.</summary>
	ValueTask<IReadOnlyList<StoredTileSet>> GetTileSetsAsync(CancellationToken cancellationToken = default);

	/// <summary>The bytes of the pictures kept by <paramref name="hashes"/>, by hash; one that is not there is left out.</summary>
	ValueTask<IReadOnlyDictionary<string, byte[]>> GetTilePicturesAsync(IReadOnlyCollection<string> hashes, CancellationToken cancellationToken = default);

	/// <summary>
	/// Replaces the sets <paramref name="package"/> installed with <paramref name="sets"/>, all in one write. A set that was there
	/// before keeps its place in the order. Pictures no set names any more are removed.
	/// </summary>
	/// <param name="pictures">The bytes of the pictures the sets name, by hash.</param>
	ValueTask ReplaceTileSetsAsync(string package, IReadOnlyList<StoredTileSet> sets, IReadOnlyDictionary<string, byte[]> pictures,
		CancellationToken cancellationToken = default);
}
