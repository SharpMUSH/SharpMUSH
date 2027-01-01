using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Theme style packages (<c>kind: theme_style</c>, format 1.32): their choices become the game's
/// (<see cref="ThemeStyleChoiceService"/>), marked with the package, and the pictures their stylesheets show are stored
/// with the game's media and served from there.
/// </summary>
public sealed class ThemeStylePackageHandler(ThemeStyleChoiceService choices, PortalThemeService themes, PackageMediaStore media)
	: IPackageKindHandler
{
	/// <inheritdoc />
	public PackageKind Kind => PackageKind.ThemeStyle;

	/// <inheritdoc />
	public PackageKindWording Wording { get; } = new("theme_styles", "style pack", "The package's theme style files have not been read.",
		"a style pack's revisions do not keep its stylesheets and pictures");

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
		=> changeset with
		{
			StyleChoices = (await ComputeAsync(manifest))
				.Select(change => change with
				{
					Description = manifest.PackagedStyleChoices.FirstOrDefault(c => c.Setting == change.Setting && c.Name == change.Name)?.Description
				})
				.ToList()
		};

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var plan = await ComputeAsync(manifest);
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"{b.Setting} choice {b.Name}: {b.Detail}"))}");
		}

		var previous = await choices.GetPackageChoicesAsync(manifest.Name);
		var saved = new List<string>();
		var built = new List<StoredStyleChoice>();
		foreach (var choice in manifest.PackagedStyleChoices)
		{
			switch (await StoreAsync(manifest, choice, saved, cancellationToken))
			{
				case StoredStyleChoice stored:
					built.Add(stored);
					break;
				case Error<string> error:
					await media.DeleteAsync(saved);
					return error;
			}
		}

		switch (await choices.ReplacePackageChoicesAsync(manifest.Name, built))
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
				throw new InvalidOperationException("Unknown theme style write result.");
		}
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force)
	{
		var previous = await choices.GetPackageChoicesAsync(packageId);
		return await choices.ReplacePackageChoicesAsync(packageId, []) switch
		{
			IReadOnlyList<string> released => new PackageKindChange([], () => PutBackAsync(packageId, previous, []))
			{
				FinishAsync = () => media.DeleteAsync(released)
			},
			Error<string> error => error,
		};
	}

	/// <summary>
	/// Stores <paramref name="previous"/> again, then deletes <paramref name="saved"/>, the pictures of the version it
	/// replaces, which are in use until then.
	/// </summary>
	private async Task PutBackAsync(string packageId, IReadOnlyList<StoredStyleChoice> previous, IReadOnlyList<string> saved)
	{
		if (await choices.ReplacePackageChoicesAsync(packageId, previous) is Error<string> error)
		{
			throw new InvalidOperationException($"The previous style choices could not be put back: {error.Value}");
		}

		await media.DeleteAsync(saved);
	}

	/// <summary>
	/// <paramref name="choice"/> as the game stores it: its pictures saved with the game's media, and its stylesheet
	/// pointed at where they are served and checked once more as it will be stored.
	/// </summary>
	private async Task<Result<StoredStyleChoice>> StoreAsync(PackageManifest manifest, PackageThemeStyleSpec choice, List<string> saved,
		CancellationToken cancellationToken)
	{
		if (choice.Stylesheet is not { } css)
		{
			return new Error<string>($"{choice.Key}: {choice.StylesheetFile} has not been read.");
		}

		var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
		var ids = new List<string>();
		foreach (var image in choice.Images)
		{
			if (image.Content is not { } bytes)
			{
				return new Error<string>($"{choice.Key}: {image.File} has not been read.");
			}

			switch (await media.SaveAsync(image.File, image.ContentType, bytes, saved, cancellationToken))
			{
				case WikiAsset asset:
					ids.Add(asset.Id);
					addresses[image.File] = PackageWikiImages.Address(asset.Id, asset.FileName);
					break;
				case Error<string> error:
					return new Error<string>($"{choice.Key}: {image.File} could not be stored: {error.Value}");
			}
		}

		var stylesheet = ThemeStyleChoiceCss.OwnKeyframes(PackageThemeFiles.PointAt(css, choice.Images, image => addresses[image.File]),
			ThemeStyleChoiceCss.PrefixFor(choice.Setting, manifest.Name, choice.Name));
		if (ThemeStylesheet.Validate(stylesheet).Concat(ThemeStyleChoiceCss.Problems(stylesheet)).ToList() is [_, ..] problems)
		{
			return new Error<string>($"Theme style files cannot be used: {choice.Key}: {string.Join(" ", problems)}");
		}

		return new StoredStyleChoice
		{
			Setting = choice.Setting,
			Name = choice.Name,
			Label = choice.Label,
			Description = choice.Description,
			Css = stylesheet,
			Package = manifest.Name,
			PackageTitle = manifest.Title,
			PackageVersion = manifest.Version.ToString(),
			Assets = ids
		};
	}

	/// <summary>What installing <paramref name="manifest"/> changes, with every theme on the game, published or not, that a removed choice alters.</summary>
	private async Task<IReadOnlyList<PackageThemeStyleChange>> ComputeAsync(PackageManifest manifest)
		=> ThemeStyleChoicePlan.Compute(await choices.GetStoredAsync(), manifest.Name,
			manifest.PackagedStyleChoices.Select(choice => (choice.Setting, choice.Name, choice.Label)).ToList(),
			(await themes.GetThemesAsync(includeUnpublished: true)).Themes);

	private static string Note(PackageThemeStyleChange change) => change.Action switch
	{
		PackageThemeAction.Add => $"Added the {change.Setting} choice {change.Label}. The theme editor offers it now.",
		PackageThemeAction.Update => $"Updated the {change.Setting} choice {change.Label}.",
		_ => $"Removed the {change.Setting} choice {change.Label}. {change.Detail}"
	};
}
