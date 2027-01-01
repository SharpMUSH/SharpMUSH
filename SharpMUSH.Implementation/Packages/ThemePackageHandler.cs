using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Theme packages (<c>kind: theme</c>, format 1.22): their themes become themes of the game's
/// (<see cref="PortalThemeService"/>), marked with the package, and the pictures their stylesheets show are stored with
/// the game's media and served from there.
/// </summary>
public sealed class ThemePackageHandler(PortalThemeService themes, PackageMediaStore media) : IPackageKindHandler
{
	/// <inheritdoc />
	public PackageKind Kind => PackageKind.Theme;

	/// <inheritdoc />
	public PackageKindWording Wording { get; } = new("themes", "theme package", "The package's theme files have not been read.",
		"a theme package's revisions do not keep its stylesheets and pictures", "Theme files");

	/// <inheritdoc />
	public IReadOnlyList<string> FileProblems(PackageManifest manifest)
		=> manifest.PortalThemes
			.Where(theme => theme.Stylesheet is not null)
			.SelectMany(theme => PackageThemeFiles.CheckStylesheet(theme.Stylesheet!, theme).Select(problem => $"{theme.Id}: {problem}"))
			.ToList();

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
	{
		var catalog = await themes.GetStyleCatalogAsync();
		var stored = await themes.GetStoredAsync();
		return changeset with
		{
			Themes = Describe(manifest, PackageThemePlan.Compute(stored, manifest.Name, Identities(manifest)), catalog)
		};
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var plan = PackageThemePlan.Compute(await themes.GetStoredAsync(), manifest.Name, Identities(manifest));
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"theme {b.Id}: {b.Detail}"))}");
		}

		var catalog = await themes.GetStyleCatalogAsync();
		if (manifest.PortalThemes.Select(theme => MissingChoices(theme, catalog) is { } missing ? $"{theme.Id}: {missing}" : null)
			.OfType<string>().ToList() is [_, ..] missing)
		{
			return new Error<string>($"Plan is blocked: {string.Join(" ", missing)}");
		}

		var previous = await themes.GetPackageThemesAsync(manifest.Name);
		var saved = new List<string>();
		var built = new List<StoredPortalTheme>();
		foreach (var theme in manifest.PortalThemes)
		{
			switch (await StoreAsync(manifest, theme, catalog, saved, cancellationToken))
			{
				case StoredPortalTheme stored:
					built.Add(stored);
					break;
				case Error<string> error:
					await media.DeleteAsync(saved);
					return error;
			}
		}

		switch (await themes.ReplacePackageThemesAsync(manifest.Name, built))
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
				throw new InvalidOperationException("Unknown theme write result.");
		}
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force)
	{
		var stored = await themes.GetStoredAsync();
		if (!force && stored.Themes.FirstOrDefault(t => t.Package == packageId && PortalThemeService.IsDefault(stored, t.Id)) is { } inUse)
		{
			return new Error<string>($"its theme {inUse.Name} is the game's default for browsers that prefer "
				+ $"{(inUse.Dark ? "dark" : "light")}. Make another theme the default first, or force-remove it and "
				+ $"{(inUse.Dark ? BuiltInThemes.Phosphor.Name : BuiltInThemes.Daylight.Name)} takes its place.");
		}

		var previous = stored.Themes.Where(t => t.Package == packageId).ToList();
		return await themes.ReplacePackageThemesAsync(packageId, [], dropDefaults: force) switch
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
	private async Task PutBackAsync(string packageId, IReadOnlyList<StoredPortalTheme> previous, IReadOnlyList<string> saved)
	{
		if (await themes.ReplacePackageThemesAsync(packageId, previous, dropDefaults: true) is Error<string> error)
		{
			throw new InvalidOperationException($"The previous themes could not be put back: {error.Value}");
		}

		await media.DeleteAsync(saved);
	}

	/// <summary>
	/// <paramref name="theme"/> as the game stores it: its pictures saved with the game's media, and its stylesheet
	/// pointed at where they are served and checked once more as it will be stored.
	/// </summary>
	private async Task<Result<StoredPortalTheme>> StoreAsync(PackageManifest manifest, PackageThemeSpec theme, ThemeStyleCatalog catalog,
		List<string> saved, CancellationToken cancellationToken)
	{
		var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
		var ids = new List<string>();
		foreach (var image in theme.Images)
		{
			switch (await media.SaveAsync(image.File, image.ContentType, image.Content!, saved, cancellationToken))
			{
				case WikiAsset asset:
					ids.Add(asset.Id);
					addresses[image.File] = PackageWikiImages.Address(asset.Id, asset.FileName);
					break;
				case Error<string> error:
					return new Error<string>($"Theme {theme.Id}: {image.File} could not be stored: {error.Value}");
			}
		}

		var stylesheet = theme.Stylesheet is { } css && !string.IsNullOrWhiteSpace(css)
			? PackageThemeFiles.PointAt(css, theme, image => addresses[image.File])
			: null;
		if (stylesheet is not null && ThemeStylesheet.Validate(stylesheet) is [_, ..] problems)
		{
			return new Error<string>($"Theme files cannot be used: {theme.Id}: {string.Join(" ", problems)}");
		}

		var credits = PackageCredits.Of(manifest);
		return new StoredPortalTheme
		{
			Id = theme.Id,
			Name = theme.Name,
			Dark = theme.Dark,
			Published = true,
			Tokens = PortalThemeService.CompleteTokens(theme.Tokens, catalog),
			Stylesheet = stylesheet,
			Package = manifest.Name,
			PackageVersion = manifest.Version.ToString(),
			PackageAuthors = credits is { Authors.Count: > 0 } ? [.. credits.Authors] : null,
			PackageLicense = credits?.License,
			PackageHomepage = credits?.Homepage,
			Assets = ids
		};
	}

	private static string Note(PackageThemeChange change) => change.Action switch
	{
		PackageThemeAction.Add => $"Added theme {change.Name}. Players can choose it now.",
		PackageThemeAction.Update => $"Updated theme {change.Name}.",
		_ => $"Removed theme {change.Name}. {change.Detail}"
	};

	private static IReadOnlyList<(string Id, string Name, bool Dark)> Identities(PackageManifest manifest)
		=> manifest.PortalThemes.Select(theme => (theme.Id, theme.Name, theme.Dark)).ToList();

	/// <summary>
	/// Why <paramref name="theme"/> cannot be installed yet, when it names a theme style package choice the game does not
	/// have (the manifest reader takes any well-formed name, and only the game knows which packages are installed); null
	/// when it names none.
	/// </summary>
	private static string? MissingChoices(PackageThemeSpec theme, ThemeStyleCatalog catalog)
		=> MissingStyles(theme, catalog)
			.Select(missing => $"the {missing.Key} choice '{missing.Value}'")
			.ToList() switch
		{
			[] => null,
			[var one] => $"No installed style pack adds {one}. Install the package that adds it first, and name it under depends.",
			var several => $"No installed style pack adds {string.Join(" or ", several)}. Install the packages that add them first, "
				+ "and name them under depends."
		};

	/// <summary>The style pack choices <paramref name="theme"/> names that <paramref name="catalog"/> lacks, by setting.</summary>
	private static IReadOnlyDictionary<string, string> MissingStyles(PackageThemeSpec theme, ThemeStyleCatalog catalog)
		=> ThemeStyles.Extensible
			.Where(setting => theme.Tokens.TryGetValue(setting, out var value) && !catalog.IsValid(setting, value))
			.ToDictionary(setting => setting, setting => theme.Tokens[setting], StringComparer.Ordinal);

	/// <summary>The plan's lines with what the review screen shows of each new theme: its colours, pictures and stylesheet.</summary>
	private static IReadOnlyList<PackageThemeChange> Describe(PackageManifest manifest, IReadOnlyList<PackageThemeChange> plan,
		ThemeStyleCatalog catalog)
		=> plan.Select(change => manifest.PortalThemes.FirstOrDefault(theme => theme.Id == change.Id) is { } theme
			? change with
			{
				Action = MissingChoices(theme, catalog) is null ? change.Action : PackageThemeAction.Blocked,
				Detail = MissingChoices(theme, catalog) ?? change.Detail,
				Tokens = PortalThemeService.CompleteTokens(theme.Tokens, catalog),
				Images = theme.Images.Count,
				StylesheetLength = theme.Stylesheet?.Length ?? 0,
				ActionOnceStyled = AwaitsStyles(theme, change, catalog) ? change.Action : null,
				MissingStyles = AwaitsStyles(theme, change, catalog) ? MissingStyles(theme, catalog) : null
			}
			: change).ToList();

	/// <summary>Whether missing style pack choices are all that keeps <paramref name="theme"/> from <paramref name="change"/>.</summary>
	private static bool AwaitsStyles(PackageThemeSpec theme, PackageThemeChange change, ThemeStyleCatalog catalog)
		=> change.Action != PackageThemeAction.Blocked && MissingStyles(theme, catalog).Count > 0;
}
