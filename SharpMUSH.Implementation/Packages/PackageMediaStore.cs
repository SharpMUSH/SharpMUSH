using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Stores the pictures and sounds packages ship with the game's media (<see cref="IWikiAssetService"/>), private and
/// owned by the Package Manager.
/// </summary>
public sealed class PackageMediaStore(
	IWikiAssetService assets,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	ILogger<PackageMediaStore>? logger = null)
{
	/// <summary>The Package Manager, who owns every file a package stores.</summary>
	public string Owner => $"#{DatabaseOptions.PackageManagerOrSeeded(configuration.CurrentValue.Database.PackageManager)}";

	/// <summary>Stores <paramref name="bytes"/> under the name of <paramref name="file"/>, and adds the new id to <paramref name="saved"/>.</summary>
	public async Task<Result<WikiAsset>> SaveAsync(string file, string contentType, byte[] bytes, ICollection<string> saved,
		CancellationToken cancellationToken)
	{
		await using var content = new MemoryStream(bytes, writable: false);
		var result = await assets.SaveAsync(Path.GetFileName(file), contentType, content, Owner, isPrivate: true, cancellationToken);
		if (result is WikiAsset asset)
		{
			saved.Add(asset.Id);
		}

		return result;
	}

	/// <summary>
	/// Deletes the files named by <paramref name="ids"/>. A file that cannot be deleted stays on disk, private and unused,
	/// rather than failing a write that has already happened.
	/// </summary>
	public async Task DeleteAsync(IEnumerable<string> ids)
	{
		foreach (var id in ids)
		{
			try
			{
				await assets.DeleteAsync(id);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger?.LogWarning(exception, "A package's file {AssetId} could not be deleted.", id);
			}
		}
	}

	/// <summary>Where the game serves <paramref name="asset"/>.</summary>
	public static string Address(WikiAsset asset) => $"/api/wiki-assets/{asset.Id}/{asset.FileName}";
}
