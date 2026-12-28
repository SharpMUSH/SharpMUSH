using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// One installed tile set as the world keeps it: its entry in the package's manifest, whole, so that a newer server can read
/// settings that the server which installed it did not know.
/// </summary>
/// <param name="Package">The package that installed it.</param>
/// <param name="Id">The set's id in that package.</param>
/// <param name="Name">The name the map settings list it by.</param>
/// <param name="Format">The format of the manifest it came from, such as <c>1.34</c>.</param>
/// <param name="Source">Its entry under <c>tile_maps:</c>, as JSON.</param>
/// <param name="Pictures">The pictures it names.</param>
/// <param name="Credits">Who made it and under what licence; null when the package says nothing.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record StoredTileSet(string Package, string Id, string Name, string Format, string Source,
	IReadOnlyList<StoredTilePicture> Pictures, PackageCredits? Credits = null)
{
	/// <summary>What a map names it by: <c>package/set</c>.</summary>
	public string Key => $"{Package}/{Id}";
}

/// <summary>A picture of an installed tile set. Sets that carry the same picture share one copy.</summary>
/// <param name="File">Its path in the package.</param>
/// <param name="Hash">The SHA-256 of its bytes in lower-case hex, which it is kept under.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record StoredTilePicture(string File, string Hash);
