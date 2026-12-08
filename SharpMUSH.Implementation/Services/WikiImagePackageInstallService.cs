using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Stores the pictures a package lists under <c>images:</c> (format 1.26) with the game's media
/// (<see cref="IWikiAssetService"/>), private and owned by the Package Manager, and hands <paramref name="inner"/> the
/// manifest with its pages and settings pointed at where the game serves them. A picture the installed version
/// already stored with the same bytes keeps its address, so an upgrade that leaves it alone changes no page. After an
/// upgrade or an uninstall, a picture the package stored that no page, translation or option shows any longer is
/// deleted; one a page staff kept, or an option, still shows stays.
/// </summary>
public sealed class WikiImagePackageInstallService(
	IPackageInstallService inner,
	IPackageRegistryService registry,
	IWikiAssetService assets,
	IWikiService wiki,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	IConfigOptionWriter options,
	ILogger<WikiImagePackageInstallService>? logger = null) : IPackageInstallService
{
	/// <summary>How many pages or translations one read of the wiki takes, when looking for pictures still shown.</summary>
	private const int ScanBatch = 200;

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageManifest manifest, IReadOnlyDictionary<string, string>? configureAnswers = null,
		CancellationToken cancellationToken = default)
	{
		var previous = await StoredAsync(manifest.Name);
		if (manifest.WikiImages.Count == 0 && previous.Count == 0)
		{
			return await inner.PlanAsync(manifest, configureAnswers, cancellationToken);
		}

		var issues = new List<PackageManifestIssue>();
		if (PackageThemeFiles.NeedsFiles(manifest))
		{
			issues.Add(PackageManifestIssue.Error("images", "The package's pictures have not been read."));
		}

		var lines = Match(manifest, previous);
		var addresses = lines.Where(line => line.Action != PackageImageAction.Remove)
			.ToDictionary(line => line.File, line => line.Address ?? PackageWikiImages.PendingAddress + line.File, StringComparer.Ordinal);
		var plan = await inner.PlanAsync(PackageWikiImages.PointAt(manifest, image => addresses[image.File]), configureAnswers, cancellationToken);
		issues.AddRange(PackageWikiImages.Unlisted(manifest).Select(unlisted => PackageManifestIssue.Warning("images",
			$"Wiki page {unlisted.Page} shows {unlisted.Path}, which the package does not list under 'images'; it shows as a broken picture.")));
		// The review shows a picture the game has yet to store by its path in the package.
		return plan with
		{
			ManifestIssues = [.. plan.ManifestIssues, .. issues],
			Images = lines,
			Settings = plan.Settings?.Select(setting => setting with { Value = PackageWikiImages.Unpointed(setting.Value) }).ToList(),
			Wiki = plan.Wiki?.Select(page => page with
			{
				NewMarkdown = PackageWikiImages.Unpointed(page.NewMarkdown),
				MergedMarkdown = PackageWikiImages.Unpointed(page.MergedMarkdown)
			}).ToList()
		};
	}

	/// <inheritdoc />
	public async Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, PackageApplyRequest request,
		CancellationToken cancellationToken = default, IPackageFileSource? fileSource = null)
	{
		var previous = await StoredAsync(manifest.Name);
		if (manifest.WikiImages.Count == 0 && previous.Count == 0)
		{
			return await inner.ApplyAsync(manifest, request, cancellationToken, fileSource);
		}

		switch (await PackageThemeFiles.LoadAsync(manifest, fileSource, cancellationToken))
		{
			case PackageManifest loaded:
				manifest = loaded;
				break;
			case Error<string> error:
				return error;
		}

		var lines = Match(manifest, previous);
		var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
		var saved = new List<string>();
		foreach (var image in manifest.WikiImages)
		{
			if (lines.First(line => line.File == image.File) is { Action: PackageImageAction.Unchanged, Address: { } kept })
			{
				addresses[image.File] = kept;
				continue;
			}

			await using var content = new MemoryStream(image.Content!, writable: false);
			switch (await assets.SaveAsync(Path.GetFileName(image.File), image.ContentType, content, Owner, isPrivate: true, cancellationToken))
			{
				case WikiAsset asset:
					saved.Add(asset.Id);
					addresses[image.File] = PackageWikiImages.Address(asset.Id, asset.FileName);
					break;
				case Error<string> error:
					await DeleteAsync(saved);
					return new Error<string>($"{image.File} could not be stored: {error.Value}");
			}
		}

		Result<PackageApplyResult> result;
		try
		{
			// A page an admin merged by hand names the new pictures as the review showed them: by their path.
			var pointed = request with
			{
				ConflictDecisions = request.ConflictDecisions.Select(decision =>
					decision is { CustomValue: { } custom } && decision.TargetRef.StartsWith(PackageWikiChange.TargetRefPrefix, StringComparison.Ordinal)
						? decision with { CustomValue = PackageWikiImages.PointAt(manifest, custom, image => addresses[image.File]) }
						: decision).ToList()
			};
			result = await inner.ApplyAsync(PackageWikiImages.PointAt(manifest, image => addresses[image.File]), pointed,
				cancellationToken, fileSource);
		}
		catch
		{
			// An apply can throw after it committed, so a picture a committed page or option shows stays.
			await DeleteUnusedAsync(saved);
			throw;
		}

		switch (result)
		{
			case PackageApplyResult applied:
				var kept = addresses.Values.SelectMany(PackageWikiImages.AssetIds).ToHashSet(StringComparer.Ordinal);
				var deleted = await DeleteUnusedAsync(previous.Where(asset => !kept.Contains(asset.Id)).Select(asset => asset.Id));
				// A listed picture no page or option shows is not kept either.
				await DeleteUnusedAsync(saved);
				return applied with { Notes = [.. applied.Notes, .. Notes(lines, deleted)] };
			default:
				// A step the failed apply could not restore may still show a new picture.
				await DeleteUnusedAsync(saved);
				return result;
		}
	}

	/// <inheritdoc />
	public async Task<Result<Success>> UninstallAsync(string packageId, bool force = false, CancellationToken cancellationToken = default)
	{
		var previous = await StoredAsync(packageId);
		var result = await inner.UninstallAsync(packageId, force, cancellationToken);
		if (result is Success && previous.Count > 0)
		{
			await DeleteUnusedAsync(previous.Select(asset => asset.Id));
		}

		return result;
	}

	/// <inheritdoc />
	public async Task<Result<PackageRollbackResult>> RollbackAsync(string packageId, int revision, CancellationToken cancellationToken = default)
	{
		var target = await registry.GetPackageRevisionAsync(packageId, revision) is PackageRevisionRecord found ? found : null;
		if ((await StoredAsync(packageId)).Count > 0
			|| target is not null && await ShowsStoredPicturesAsync(target.ManifestSnapshotJson + target.PreApplyValuesJson))
		{
			return new Error<string>($"Cannot roll back '{packageId}': its pages show pictures the package stored, and a revision "
				+ "does not keep them. Install the version you want instead.");
		}

		return await inner.RollbackAsync(packageId, revision, cancellationToken);
	}

	/// <inheritdoc />
	public Task<Found<string>> GetReadmeAsync(string packageId) => inner.GetReadmeAsync(packageId);

	/// <summary>The Package Manager, who owns every picture a package stores.</summary>
	private string Owner => $"#{DatabaseOptions.PackageManagerOrSeeded(configuration.CurrentValue.Database.PackageManager)}";

	/// <summary>
	/// The pictures the installed version of <paramref name="packageId"/> stored: those its pages and settings, as it
	/// last wrote them, show, held privately by the Package Manager.
	/// </summary>
	private async Task<IReadOnlyList<WikiAsset>> StoredAsync(string packageId)
	{
		if (await registry.GetInstalledPackageAsync(packageId) is not InstalledPackageRecord installed)
		{
			return [];
		}

		var ids = (await registry.GetPackageWikiPagesAsync(packageId)).SelectMany(page => PackageWikiImages.AssetIds(page.Markdown))
			.Concat((installed.Settings ?? []).SelectMany(setting => PackageWikiImages.AssetIds(setting.Value)))
			.Distinct(StringComparer.Ordinal);
		var stored = new List<WikiAsset>();
		foreach (var id in ids)
		{
			if (await assets.FindAsync(id) is WikiAsset asset && IsPackageOwned(asset))
			{
				stored.Add(asset);
			}
		}

		return stored;
	}

	private bool IsPackageOwned(WikiAsset asset) => asset.Private && string.Equals(asset.UploaderDbref, Owner, StringComparison.Ordinal);

	/// <summary>Whether <paramref name="text"/> shows a picture a package stored, or one the game no longer holds.</summary>
	private async Task<bool> ShowsStoredPicturesAsync(string text)
	{
		foreach (var id in PackageWikiImages.AssetIds(text).Distinct(StringComparer.Ordinal))
		{
			switch (await assets.FindAsync(id))
			{
				case WikiAsset asset when IsPackageOwned(asset):
				case NotFound:
					return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Each picture <paramref name="manifest"/> lists, matched against <paramref name="previous"/>: unchanged when the
	/// installed version stored the same file with the same bytes, updated when it stored one of that name, else added;
	/// then each stored picture the new version no longer shows, as removed.
	/// </summary>
	private static IReadOnlyList<PackageImageChange> Match(PackageManifest manifest, IReadOnlyList<WikiAsset> previous)
	{
		var lines = new List<PackageImageChange>();
		var reused = new HashSet<string>(StringComparer.Ordinal);
		foreach (var image in manifest.WikiImages)
		{
			var name = Path.GetFileName(image.File);
			var bytes = image.Content?.LongLength ?? 0;
			var sha = image.Content is { } content ? Convert.ToHexStringLower(SHA256.HashData(content)) : null;
			if (previous.FirstOrDefault(asset => asset.FileName == name && !reused.Contains(asset.Id)
					&& string.Equals(asset.Sha256, sha, StringComparison.OrdinalIgnoreCase)) is { } same)
			{
				reused.Add(same.Id);
				lines.Add(new PackageImageChange(image.File, PackageImageAction.Unchanged, bytes, PackageWikiImages.Address(same.Id, same.FileName)));
			}
			else
			{
				lines.Add(new PackageImageChange(image.File,
					previous.Any(asset => asset.FileName == name) ? PackageImageAction.Update : PackageImageAction.Add, bytes));
			}
		}

		lines.AddRange(previous.Where(asset => !reused.Contains(asset.Id))
			.Select(asset => new PackageImageChange(asset.FileName, PackageImageAction.Remove, asset.SizeBytes,
				PackageWikiImages.Address(asset.Id, asset.FileName))));
		return lines;
	}

	private static IEnumerable<string> Notes(IReadOnlyList<PackageImageChange> lines, int deleted)
	{
		var stored = lines.Count(line => line.Action is PackageImageAction.Add or PackageImageAction.Update);
		if (stored > 0)
		{
			yield return stored == 1 ? "Stored 1 picture with the game's media." : $"Stored {stored} pictures with the game's media.";
		}

		var removed = lines.Count(line => line.Action == PackageImageAction.Remove);
		if (removed > deleted)
		{
			yield return $"Kept {removed - deleted} of the previous version's pictures that a page still shows.";
		}
	}

	/// <summary>
	/// Deletes each of <paramref name="candidates"/> that no wiki page, translation or option shows, and answers how
	/// many it deleted.
	/// </summary>
	private async Task<int> DeleteUnusedAsync(IEnumerable<string> candidates)
	{
		var pending = candidates.ToHashSet(StringComparer.Ordinal);
		if (pending.Count == 0)
		{
			return 0;
		}

		pending.ExceptWith(PackageWikiImages.AssetIds(JsonSerializer.Serialize(await options.CurrentAsync())));
		for (var skip = 0; pending.Count > 0; skip += ScanBatch)
		{
			var pages = await wiki.GetAllPagesAsync(skip, ScanBatch, visibility: WikiVisibility.All);
			pending.ExceptWith(pages.SelectMany(page => PackageWikiImages.AssetIds(page.MarkdownSource)));
			if (pages.Count < ScanBatch)
			{
				break;
			}
		}

		for (var skip = 0; pending.Count > 0; skip += ScanBatch)
		{
			var translations = await wiki.GetAllTranslationsAsync(skip, ScanBatch);
			pending.ExceptWith(translations.SelectMany(translation => PackageWikiImages.AssetIds(translation.MarkdownSource)));
			if (translations.Count < ScanBatch)
			{
				break;
			}
		}

		await DeleteAsync(pending);
		return pending.Count;
	}

	private async Task DeleteAsync(IEnumerable<string> ids)
	{
		// Best effort: a picture that cannot be deleted stays on disk, private and unused, rather than failing a write
		// that has already happened.
		foreach (var id in ids)
		{
			try
			{
				await assets.DeleteAsync(id);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger?.LogWarning(exception, "A package's picture {AssetId} could not be deleted.", id);
			}
		}
	}
}
