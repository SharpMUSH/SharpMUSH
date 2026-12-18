using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The game's installed sound packs, kept in one record (expanded server data).</summary>
public sealed class SoundPacksData
{
	public List<StoredSoundPack> Packs { get; set; } = [];
}

/// <summary>One installed sound pack as the game keeps it.</summary>
public sealed class StoredSoundPack
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;

	/// <summary>The package that installed it.</summary>
	public string Package { get; set; } = string.Empty;

	public string? PackageVersion { get; set; }
	public List<string>? PackageAuthors { get; set; }
	public string? PackageLicense { get; set; }
	public string? PackageHomepage { get; set; }
	public List<StoredSound> Sounds { get; set; } = [];

	/// <summary>The stored audio files' asset ids, so removing the pack deletes them.</summary>
	public List<string> Assets { get; set; } = [];

	public SoundPack ToPack() => new(Id, Name, Package,
		Sounds.Select(sound => new PackSound(sound.Id, sound.Name, sound.Address, sound.Emoji, sound.Tags is null or [] ? null : sound.Tags)).ToList(),
		PackageAuthors is null or [] && PackageLicense is null && PackageHomepage is null
			? null
			: new PackageCredits(PackageAuthors ?? [], PackageLicense, PackageHomepage));
}

/// <summary>One sound of a stored pack.</summary>
public sealed class StoredSound
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;

	/// <summary>Where the game serves the audio file.</summary>
	public string Address { get; set; } = string.Empty;

	/// <summary>The emoji its tile shows; null when the pack gives none.</summary>
	public string? Emoji { get; set; }

	/// <summary>Its search words.</summary>
	public List<string>? Tags { get; set; }
}

/// <summary>
/// The sound packs sound pack packages install (format 1.30): listed to every portal visitor, since a guest's Play
/// plays sounds too, and changed only by the package that installed each.
/// </summary>
public class SoundPackService(IExpandedObjectDataService data)
{
	// One record holds every pack: two package operations at once must not each drop the other's change.
	private readonly SemaphoreSlim _writeLock = new(1, 1);

	/// <summary>Every installed pack.</summary>
	public async ValueTask<SoundPacksResponse> GetPacksAsync()
		=> new((await LoadAsync()).Packs.Select(pack => pack.ToPack()).ToList());

	/// <summary>The packs as stored, for a plan.</summary>
	public ValueTask<SoundPacksData> GetStoredAsync() => LoadAsync();

	/// <summary>The packs <paramref name="packageId"/> installed.</summary>
	public async ValueTask<IReadOnlyList<StoredSoundPack>> GetPackagePacksAsync(string packageId)
		=> (await LoadAsync()).Packs.Where(pack => pack.Package == packageId).ToList();

	/// <summary>
	/// Replaces the packs <paramref name="packageId"/> installed with <paramref name="packs"/>, which keep their place
	/// in the list when they were there before. Answers the asset ids the packs it drops or replaces no longer use, for
	/// the caller to delete once the change is recorded; refused when another package's pack has one of their ids or names.
	/// </summary>
	public async ValueTask<Result<IReadOnlyList<string>>> ReplacePackagePacksAsync(string packageId, IReadOnlyList<StoredSoundPack> packs)
	{
		Result<IReadOnlyList<string>> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			if (SoundPackPlan.Compute(stored, packageId, packs.Select(pack => (pack.Id, pack.Name)).ToList())
				.FirstOrDefault(change => change.Action == PackageThemeAction.Blocked) is { } blocked)
			{
				result = new Error<string>($"sound pack {blocked.Id}: {blocked.Detail}");
				return false;
			}

			var before = stored.Packs.Where(pack => pack.Package == packageId).ToList();
			var kept = packs.SelectMany(pack => pack.Assets).ToHashSet(StringComparer.Ordinal);
			var merged = new List<StoredSoundPack>();
			foreach (var pack in stored.Packs)
			{
				if (pack.Package != packageId)
				{
					merged.Add(pack);
				}
				else if (packs.FirstOrDefault(p => p.Id == pack.Id) is { } replacement)
				{
					merged.Add(replacement);
				}
			}

			merged.AddRange(packs.Where(pack => before.All(b => b.Id != pack.Id)));
			stored.Packs = merged;
			result = before.SelectMany(pack => pack.Assets).Where(asset => !kept.Contains(asset)).Distinct().ToList();
			return true;
		});
		return result;
	}

	private async ValueTask<SoundPacksData> LoadAsync()
		=> await data.GetExpandedServerDataAsync<SoundPacksData>() ?? new SoundPacksData();

	/// <summary>Runs <paramref name="change"/> on the stored packs under the lock, and writes them when it returns true.</summary>
	private async ValueTask ChangeAsync(Func<SoundPacksData, bool> change)
	{
		await _writeLock.WaitAsync();
		try
		{
			var stored = await LoadAsync();
			if (change(stored))
			{
				await data.SetExpandedServerDataAsync(stored);
			}
		}
		finally
		{
			_writeLock.Release();
		}
	}
}

/// <summary>
/// What installing a sound pack package's packs does to the game's: each one added, replaced or blocked, and each pack an
/// earlier version installed that this one drops. Pure, so the plan and the write compute it the same way.
/// </summary>
public static class SoundPackPlan
{
	/// <summary>
	/// The changes that installing <paramref name="packs"/> as <paramref name="packageId"/>'s would make to
	/// <paramref name="stored"/>. A pack is blocked when another package's pack has its id or its name.
	/// </summary>
	public static IReadOnlyList<PackageSoundPackChange> Compute(SoundPacksData stored, string packageId,
		IReadOnlyList<(string Id, string Name)> packs)
	{
		var others = stored.Packs.Where(pack => pack.Package != packageId).ToList();
		var owned = stored.Packs.Where(pack => pack.Package == packageId).ToList();
		var changes = new List<PackageSoundPackChange>();
		foreach (var (id, name) in packs)
		{
			var blocked = others.FirstOrDefault(pack => pack.Id == id) is { } sameId
				? $"The {sameId.Package} package's sound pack {sameId.Name} has the id '{id}'."
				: others.FirstOrDefault(pack => string.Equals(pack.Name, name, StringComparison.OrdinalIgnoreCase)) is { } sameName
					? $"The {sameName.Package} package's sound pack is already named '{sameName.Name}'."
					: null;
			changes.Add(new PackageSoundPackChange(id, name,
				blocked is not null ? PackageThemeAction.Blocked
				: owned.Any(pack => pack.Id == id) ? PackageThemeAction.Update
				: PackageThemeAction.Add,
				Detail: blocked));
		}

		changes.AddRange(owned.Where(pack => packs.All(p => p.Id != pack.Id)).Select(dropped =>
			new PackageSoundPackChange(dropped.Id, dropped.Name, PackageThemeAction.Remove,
				Detail: "Players who chose its sounds hear the portal's own instead.")));
		return changes;
	}
}
