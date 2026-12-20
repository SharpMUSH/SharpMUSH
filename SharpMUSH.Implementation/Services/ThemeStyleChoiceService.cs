using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The game's installed theme style choices, kept in one record (expanded server data).</summary>
public sealed class ThemeStyleChoicesData
{
	public List<StoredStyleChoice> Choices { get; set; } = [];
}

/// <summary>One installed theme style choice as the game keeps it.</summary>
public sealed class StoredStyleChoice
{
	public string Setting { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string Label { get; set; } = string.Empty;
	public string? Description { get; set; }

	/// <summary>Its stylesheet, pictures pointed at where the game serves them.</summary>
	public string Css { get; set; } = string.Empty;

	/// <summary>The package that installed it.</summary>
	public string Package { get; set; } = string.Empty;

	/// <summary>The package's title, as staff know it.</summary>
	public string? PackageTitle { get; set; }

	public string? PackageVersion { get; set; }

	/// <summary>The stored pictures' asset ids, so removing the choice deletes them.</summary>
	public List<string> Assets { get; set; } = [];

	public ThemeStyleChoice ToChoice() => new(Setting, Name, Label, Package) { Description = Description, Css = Css, PackageTitle = PackageTitle };
}

/// <summary>
/// The theme style choices theme style packages install (format 1.32): listed with the game's themes to every portal
/// visitor, since every page is drawn in a theme, and changed only by the package that installed each.
/// </summary>
public class ThemeStyleChoiceService(IExpandedObjectDataService data)
{
	// One record holds every choice: two package operations at once must not each drop the other's change.
	private readonly SemaphoreSlim _writeLock = new(1, 1);

	/// <summary>Every installed choice, in install order.</summary>
	public async ValueTask<IReadOnlyList<ThemeStyleChoice>> GetChoicesAsync()
		=> (await LoadAsync()).Choices.Select(choice => choice.ToChoice()).ToList();

	/// <summary>The choices every theme on this game may use.</summary>
	public async ValueTask<ThemeStyleCatalog> GetCatalogAsync()
		=> await GetChoicesAsync() is { Count: > 0 } added ? new ThemeStyleCatalog(added) : ThemeStyleCatalog.BuiltIn;

	/// <summary>The choices as stored, for a plan.</summary>
	public ValueTask<ThemeStyleChoicesData> GetStoredAsync() => LoadAsync();

	/// <summary>The choices <paramref name="packageId"/> installed.</summary>
	public async ValueTask<IReadOnlyList<StoredStyleChoice>> GetPackageChoicesAsync(string packageId)
		=> (await LoadAsync()).Choices.Where(choice => choice.Package == packageId).ToList();

	/// <summary>
	/// Replaces the choices <paramref name="packageId"/> installed with <paramref name="choices"/>, which keep their place
	/// in the list when they were there before. Answers the asset ids the choices it drops or replaces no longer use, for
	/// the caller to delete once the change is recorded; refused when another package's choice of the same setting has
	/// one of their names or labels.
	/// </summary>
	public async ValueTask<Result<IReadOnlyList<string>>> ReplacePackageChoicesAsync(string packageId, IReadOnlyList<StoredStyleChoice> choices)
	{
		Result<IReadOnlyList<string>> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			if (ThemeStyleChoicePlan.Compute(stored, packageId, choices.Select(Identity).ToList(), [])
				.FirstOrDefault(change => change.Action == PackageThemeAction.Blocked) is { } blocked)
			{
				result = new Error<string>($"{blocked.Setting} choice {blocked.Name}: {blocked.Detail}");
				return false;
			}

			var before = stored.Choices.Where(choice => choice.Package == packageId).ToList();
			var kept = choices.SelectMany(choice => choice.Assets).ToHashSet(StringComparer.Ordinal);
			var merged = new List<StoredStyleChoice>();
			foreach (var choice in stored.Choices)
			{
				if (choice.Package != packageId)
				{
					merged.Add(choice);
				}
				else if (choices.FirstOrDefault(c => c.Setting == choice.Setting && c.Name == choice.Name) is { } replacement)
				{
					merged.Add(replacement);
				}
			}

			merged.AddRange(choices.Where(choice => before.All(b => b.Setting != choice.Setting || b.Name != choice.Name)));
			stored.Choices = merged;
			result = before.SelectMany(choice => choice.Assets).Where(asset => !kept.Contains(asset)).Distinct().ToList();
			return true;
		});
		return result;
	}

	private static (string Setting, string Name, string Label) Identity(StoredStyleChoice choice) => (choice.Setting, choice.Name, choice.Label);

	private async ValueTask<ThemeStyleChoicesData> LoadAsync()
		=> await data.GetExpandedServerDataAsync<ThemeStyleChoicesData>() ?? new ThemeStyleChoicesData();

	/// <summary>Runs <paramref name="change"/> on the stored choices under the lock, and writes them when it returns true.</summary>
	private async ValueTask ChangeAsync(Func<ThemeStyleChoicesData, bool> change)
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
/// What installing a theme style package's choices does to the game's: each one added, replaced or blocked, and each
/// choice an earlier version installed that this one drops. Pure, so the plan and the write compute it the same way.
/// </summary>
public static class ThemeStyleChoicePlan
{
	/// <summary>
	/// The changes that installing <paramref name="choices"/> as <paramref name="packageId"/>'s would make to
	/// <paramref name="stored"/>. A choice is blocked when another package's choice of the same setting has its name or
	/// its label. A removal names the themes in <paramref name="themes"/> that use the choice, which then show the
	/// setting's first choice.
	/// </summary>
	public static IReadOnlyList<PackageThemeStyleChange> Compute(ThemeStyleChoicesData stored, string packageId,
		IReadOnlyList<(string Setting, string Name, string Label)> choices, IEnumerable<PortalTheme> themes)
	{
		var others = stored.Choices.Where(choice => choice.Package != packageId).ToList();
		var owned = stored.Choices.Where(choice => choice.Package == packageId).ToList();
		var changes = new List<PackageThemeStyleChange>();
		foreach (var (setting, name, label) in choices)
		{
			var blocked = others.FirstOrDefault(choice => choice.Setting == setting && choice.Name == name) is { } sameName
				? $"The {sameName.Package} package already adds the {setting} choice '{name}'."
				: others.FirstOrDefault(choice => choice.Setting == setting && string.Equals(choice.Label, label, StringComparison.OrdinalIgnoreCase)) is { } sameLabel
					? $"The {sameLabel.Package} package's {setting} choice is already labelled '{sameLabel.Label}'."
					: null;
			changes.Add(new PackageThemeStyleChange(setting, name, label,
				blocked is not null ? PackageThemeAction.Blocked
				: owned.Any(choice => choice.Setting == setting && choice.Name == name) ? PackageThemeAction.Update
				: PackageThemeAction.Add,
				blocked));
		}

		var themeList = themes.ToList();
		changes.AddRange(owned.Where(choice => choices.All(c => c.Setting != choice.Setting || c.Name != choice.Name)).Select(dropped =>
			new PackageThemeStyleChange(dropped.Setting, dropped.Name, dropped.Label, PackageThemeAction.Remove,
				RemovalDetail(dropped, themeList))));
		return changes;
	}

	/// <summary>What removing <paramref name="choice"/> does to <paramref name="themes"/>.</summary>
	public static string RemovalDetail(StoredStyleChoice choice, IReadOnlyList<PortalTheme> themes)
	{
		var fallback = ThemeStyles.Defaults[choice.Setting];
		var users = themes.Where(theme => theme.Tokens.GetValueOrDefault(choice.Setting) == choice.Name).Select(theme => theme.Name).ToList();
		return users.Count == 0
			? "No theme uses it."
			: $"{string.Join(", ", users)} {(users.Count == 1 ? "uses" : "use")} it and will show the {choice.Setting} choice '{fallback}' instead.";
	}
}
