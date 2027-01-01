using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Sound pack packages (<c>kind: sound_pack</c>, format 1.30): their packs become the game's (<see cref="SoundPackService"/>),
/// marked with the package, and their audio files are stored with the game's media and served from there.
/// </summary>
public sealed class SoundPackPackageHandler(SoundPackService packs, PackageMediaStore media) : IPackageKindHandler
{
	/// <inheritdoc />
	public PackageKind Kind => PackageKind.SoundPack;

	/// <inheritdoc />
	public PackageKindWording Wording { get; } = new("sound_packs", "sound pack package", "The package's sounds have not been read.",
		"a sound pack package's revisions do not keep its sounds");

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
		=> changeset with
		{
			SoundPacks = SoundPackPlan.Compute(await packs.GetStoredAsync(), manifest.Name, Identities(manifest))
				.Select(change => manifest.PackedSounds.FirstOrDefault(pack => pack.Id == change.Id) is { } pack
					? change with { Sounds = pack.Sounds.Count }
					: change)
				.ToList()
		};

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var plan = SoundPackPlan.Compute(await packs.GetStoredAsync(), manifest.Name, Identities(manifest));
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"sound pack {b.Id}: {b.Detail}"))}");
		}

		var previous = await packs.GetPackagePacksAsync(manifest.Name);
		var saved = new List<string>();
		var built = new List<StoredSoundPack>();
		foreach (var pack in manifest.PackedSounds)
		{
			switch (await StoreAsync(manifest, pack, saved, cancellationToken))
			{
				case StoredSoundPack stored:
					built.Add(stored);
					break;
				case Error<string> error:
					await media.DeleteAsync(saved);
					return error;
			}
		}

		switch (await packs.ReplacePackagePacksAsync(manifest.Name, built))
		{
			case IReadOnlyList<string> released:
				return new PackageKindChange(plan.Select(Note).ToList(), () => PutBackAsync(manifest.Name, previous, saved))
				{
					FinishAsync = () => media.DeleteAsync(released)
				};
			case Error<string> error:
				await media.DeleteAsync(saved);
				return new Error<string>($"Plan is blocked: {error.Value}");
			default:
				throw new InvalidOperationException("Unknown sound pack write result.");
		}
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force)
	{
		var previous = await packs.GetPackagePacksAsync(packageId);
		return await packs.ReplacePackagePacksAsync(packageId, []) switch
		{
			IReadOnlyList<string> released => new PackageKindChange([], () => PutBackAsync(packageId, previous, []))
			{
				FinishAsync = () => media.DeleteAsync(released)
			},
			Error<string> error => error,
		};
	}

	/// <summary>
	/// Stores <paramref name="previous"/> again, then deletes <paramref name="saved"/>, the sounds of the version it
	/// replaces, which are in use until then.
	/// </summary>
	private async Task PutBackAsync(string packageId, IReadOnlyList<StoredSoundPack> previous, IReadOnlyList<string> saved)
	{
		if (await packs.ReplacePackagePacksAsync(packageId, previous) is Error<string> error)
		{
			throw new InvalidOperationException($"The previous sound packs could not be put back: {error.Value}");
		}

		await media.DeleteAsync(saved);
	}

	/// <summary><paramref name="pack"/> as the game stores it, with its sounds saved with the game's media.</summary>
	private async Task<Result<StoredSoundPack>> StoreAsync(PackageManifest manifest, PackageSoundPackSpec pack, List<string> saved,
		CancellationToken cancellationToken)
	{
		var sounds = new List<StoredSound>();
		var ids = new List<string>();
		foreach (var sound in pack.Sounds)
		{
			if (sound.Content is not { } bytes)
			{
				return new Error<string>($"Sound pack {pack.Id}: {sound.File} has not been read.");
			}

			switch (await media.SaveAsync(sound.File, sound.ContentType, bytes, saved, cancellationToken))
			{
				case WikiAsset asset:
					ids.Add(asset.Id);
					sounds.Add(new StoredSound
					{
						Id = sound.Id,
						Name = sound.Name,
						Address = PackageWikiImages.Address(asset.Id, asset.FileName),
						Emoji = sound.Emoji,
						Tags = sound.Tags is [] ? null : [.. sound.Tags]
					});
					break;
				case Error<string> error:
					return new Error<string>($"Sound pack {pack.Id}: {sound.File} could not be stored: {error.Value}");
			}
		}

		var credits = PackageCredits.Of(manifest);
		return new StoredSoundPack
		{
			Id = pack.Id,
			Name = pack.Name,
			Package = manifest.Name,
			PackageVersion = manifest.Version.ToString(),
			PackageAuthors = credits is { Authors.Count: > 0 } ? [.. credits.Authors] : null,
			PackageLicense = credits?.License,
			PackageHomepage = credits?.Homepage,
			Sounds = sounds,
			Assets = ids
		};
	}

	private static string Note(PackageSoundPackChange change) => change.Action switch
	{
		PackageThemeAction.Add => $"Added sound pack {change.Name}. Players can choose its sounds now.",
		PackageThemeAction.Update => $"Updated sound pack {change.Name}.",
		_ => $"Removed sound pack {change.Name}. {change.Detail}"
	};

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PackedSounds.Select(pack => (pack.Id, pack.Name)).ToList();
}
