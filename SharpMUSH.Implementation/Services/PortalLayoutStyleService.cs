using System.Collections.Concurrent;
using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The staff-made and packaged layout styles, the default, the ones players may choose, and each account's own choice
/// (expanded server data). Built-in layout styles are not stored.
/// </summary>
public sealed class PortalLayoutStylesData
{
	public List<StoredLayoutStyle> Layouts { get; set; } = [];

	/// <summary>The layout style everybody sees until they choose. Null until staff pick one: <see cref="BuiltInLayoutStyles.Rail"/>.</summary>
	public string? DefaultLayoutId { get; set; }

	/// <summary>The layout styles players may choose from; empty for none.</summary>
	public List<string> Choosable { get; set; } = [];

	/// <summary>Each account's own layout style, by account id.</summary>
	public Dictionary<string, string> AccountChoices { get; set; } = [];
}

public sealed class StoredLayoutStyle
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string Shell { get; set; } = LayoutShells.Rail;
	public string Width { get; set; } = LayoutStyleChoices.Full;
	public string FrontPage { get; set; } = LayoutStyleChoices.Plain;
	public string SectionMenu { get; set; } = LayoutStyleChoices.Open;
	public bool Footer { get; set; }

	/// <summary>The layout style's own stylesheet, or null.</summary>
	public string? Stylesheet { get; set; }

	/// <summary>The layout style package that installed it, or null for one staff made.</summary>
	public string? Package { get; set; }

	public string? PackageVersion { get; set; }
	public List<string>? PackageAuthors { get; set; }
	public string? PackageLicense { get; set; }
	public string? PackageHomepage { get; set; }

	public PortalLayoutStyle ToLayout() => new(Id, Name, Shell, new PortalLayoutSettings(Width, FrontPage, SectionMenu, Footer),
		Stylesheet: string.IsNullOrWhiteSpace(Stylesheet) ? null : Stylesheet)
	{
		Package = Package,
		PackageVersion = PackageVersion,
		PackageCredits = Package is null || (PackageAuthors is null or [] && PackageLicense is null && PackageHomepage is null)
			? null
			: new PackageCredits(PackageAuthors ?? [], PackageLicense, PackageHomepage)
	};
}

/// <inheritdoc cref="IPortalLayoutStyleService"/>
public class PortalLayoutStyleService(IExpandedObjectDataService data) : IPortalLayoutStyleService
{
	public const int MaxNameLength = 40;

	// One record holds every layout style and choice: two saves at once must not each drop the other's change.
	private readonly SemaphoreSlim _writeLock = new(1, 1);

	// Which account last changed its own choice, and when, counted in this process: a failed package change puts back
	// only the choices nobody has touched since (a cleared choice leaves no entry to tell it apart from a removed one).
	private readonly ConcurrentDictionary<string, long> _choiceChangedAt = new(StringComparer.Ordinal);
	private long _choiceChanges;

	/// <inheritdoc />
	public async ValueTask<PortalLayoutStylesResponse> GetLayoutsAsync() => Response(await LoadAsync());

	/// <inheritdoc />
	public async ValueTask<Result<PortalLayoutStyle>> CreateAsync(PortalLayoutStyleRequest request)
	{
		Result<PortalLayoutStyle> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			if (Invalid(request, stored, exceptId: null) is { } problem)
			{
				result = new Error<string>(problem);
				return false;
			}

			var layout = Store(new StoredLayoutStyle { Id = NewId(request.Name, stored) }, request);
			stored.Layouts.Add(layout);
			result = layout.ToLayout();
			return true;
		});
		return result;
	}

	/// <inheritdoc />
	public async ValueTask<FoundResult<PortalLayoutStyle>> UpdateAsync(string id, PortalLayoutStyleRequest request)
	{
		FoundResult<PortalLayoutStyle> result = new NotFound();
		await ChangeAsync(stored =>
		{
			if (BuiltInLayoutStyles.IsBuiltIn(id))
			{
				result = new Error<string>("A built-in layout style cannot be changed. Duplicate it instead.");
				return false;
			}

			if (stored.Layouts.FirstOrDefault(l => l.Id == id) is not { } layout)
			{
				return false;
			}

			if (layout.Package is { } package)
			{
				result = new Error<string>($"{layout.Name} comes from the {package} package, which is the only thing that changes it. Duplicate it to make one of your own.");
				return false;
			}

			if (Invalid(request, stored, exceptId: id) is { } problem)
			{
				result = new Error<string>(problem);
				return false;
			}

			result = Store(layout, request).ToLayout();
			return true;
		});
		return result;
	}

	/// <inheritdoc />
	public async ValueTask<FoundResult<PortalLayoutStylesResponse>> DeleteAsync(string id)
	{
		FoundResult<PortalLayoutStylesResponse> result = new NotFound();
		await ChangeAsync(stored =>
		{
			if (BuiltInLayoutStyles.IsBuiltIn(id))
			{
				result = new Error<string>("A built-in layout style cannot be deleted.");
				return false;
			}

			if (stored.Layouts.FirstOrDefault(l => l.Id == id) is not { } layout)
			{
				return false;
			}

			if (layout.Package is { } package)
			{
				result = new Error<string>($"{layout.Name} comes from the {package} package. Uninstall the package to remove it.");
				return false;
			}

			if (IsDefault(stored, id))
			{
				result = new Error<string>($"{layout.Name} is the game default. Choose another layout style first.");
				return false;
			}

			stored.Layouts.Remove(layout);
			Forget(stored, [id]);
			result = Response(stored);
			return true;
		});
		return result;
	}

	/// <inheritdoc />
	public async ValueTask<FoundResult<PortalLayoutStylesResponse>> SetDefaultAsync(string id)
	{
		FoundResult<PortalLayoutStylesResponse> result = new NotFound();
		await ChangeAsync(stored =>
		{
			if (!All(stored).Any(l => l.Id == id))
			{
				return false;
			}

			stored.DefaultLayoutId = id;
			result = Response(stored);
			return true;
		});
		return result;
	}

	/// <inheritdoc />
	public async ValueTask<Result<PortalLayoutStylesResponse>> SetChoosableAsync(IReadOnlyList<string> ids)
	{
		Result<PortalLayoutStylesResponse> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			var known = All(stored).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
			if (ids.FirstOrDefault(id => !known.Contains(id)) is { } unknown)
			{
				result = new Error<string>($"There is no layout style '{unknown}'.");
				return false;
			}

			// Kept in the order the game lists its layout styles, so every chooser shows them alike.
			stored.Choosable = All(stored).Select(l => l.Id).Where(ids.Contains).ToList();
			result = Response(stored);
			return true;
		});
		return result;
	}

	/// <inheritdoc />
	public async ValueTask<AccountLayoutStyle> GetAccountChoiceAsync(string accountId)
	{
		var stored = await LoadAsync();
		return new AccountLayoutStyle(Chosen(stored, accountId));
	}

	/// <inheritdoc />
	public async ValueTask<Result<AccountLayoutStyle>> SetAccountChoiceAsync(string accountId, string? layoutId)
	{
		Result<AccountLayoutStyle> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			if (string.IsNullOrWhiteSpace(layoutId))
			{
				stored.AccountChoices.Remove(accountId);
				result = new AccountLayoutStyle(null);
				return true;
			}

			if (!Response(stored).Choosable.Contains(layoutId))
			{
				result = new Error<string>($"'{layoutId}' is not a layout style players may choose.");
				return false;
			}

			stored.AccountChoices[accountId] = layoutId;
			result = new AccountLayoutStyle(layoutId);
			return true;
		});
		if (result is AccountLayoutStyle)
		{
			_choiceChangedAt[accountId] = Interlocked.Increment(ref _choiceChanges);
		}

		return result;
	}

	/// <summary>
	/// Where the count of account choice changes stands. Take it before <see cref="GetStoredAsync"/> and hand it to
	/// <see cref="RestorePackageLayoutsAsync"/>, so a choice made or cleared after it is left as it is.
	/// </summary>
	public long AccountChoiceMark => Interlocked.Read(ref _choiceChanges);

	/// <summary>The layout styles, default and choices as stored, for planning a layout style package against.</summary>
	public ValueTask<PortalLayoutStylesData> GetStoredAsync() => LoadAsync();

	/// <summary>The layout styles <paramref name="packageId"/> installed, as stored.</summary>
	public async ValueTask<IReadOnlyList<StoredLayoutStyle>> GetPackageLayoutsAsync(string packageId)
		=> (await LoadAsync()).Layouts.Where(l => l.Package == packageId).ToList();

	/// <summary>
	/// Replaces the layout styles <paramref name="packageId"/> installed with <paramref name="layouts"/>, under the same
	/// lock as every other change, after planning them again against what is stored now
	/// (<see cref="PackageLayoutPlan"/>): an id or name another layout style took since the review, or a default the
	/// package would drop, refuses the whole change. With <paramref name="dropDefault"/> a dropped default goes back to
	/// <see cref="BuiltInLayoutStyles.Rail"/>. A dropped layout style leaves the players' choices and the choosable list.
	/// </summary>
	public async ValueTask<Result<Success>> ReplacePackageLayoutsAsync(string packageId, IReadOnlyList<StoredLayoutStyle> layouts,
		bool dropDefault = false)
	{
		Result<Success> result = new Error<string>("Not saved.");
		await ChangeAsync(stored =>
		{
			var plan = PackageLayoutPlan.Compute(stored, packageId, layouts.Select(l => (l.Id, l.Name)).ToList(), dropDefault);
			if (plan.FirstOrDefault(change => change.Action == PackageThemeAction.Blocked) is { } blocked)
			{
				result = new Error<string>($"Layout style {blocked.Id}: {blocked.Detail}");
				return false;
			}

			var kept = layouts.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
			var dropped = stored.Layouts.Where(l => l.Package == packageId && !kept.Contains(l.Id)).Select(l => l.Id).ToList();
			if (dropDefault && stored.DefaultLayoutId is { } current && dropped.Contains(current))
			{
				stored.DefaultLayoutId = null;
			}

			var index = stored.Layouts.FindIndex(l => l.Package == packageId);
			stored.Layouts.RemoveAll(l => l.Package == packageId);
			stored.Layouts.InsertRange(index < 0 ? stored.Layouts.Count : index, layouts);
			Forget(stored, dropped);
			result = new Success();
			return true;
		});
		return result;
	}

	/// <summary>
	/// Puts back what <paramref name="packageId"/> had in <paramref name="before"/>, after a package change that failed
	/// part way: its layout styles, and the default, choosable entries and account choices that named them, where
	/// nothing has taken their place since. A layout style the failed change added is forgotten again.
	/// </summary>
	public async ValueTask RestorePackageLayoutsAsync(string packageId, PortalLayoutStylesData before, long choiceMark)
	{
		await ChangeAsync(stored =>
		{
			// A layout style made since, outside the package, keeps its id and its name.
			var others = stored.Layouts.Where(l => l.Package != packageId).ToList();
			var otherIds = others.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
			var otherNames = others.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var restored = before.Layouts
				.Where(l => l.Package == packageId && !otherIds.Contains(l.Id) && !otherNames.Contains(l.Name))
				.ToList();
			var ids = restored.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
			var added = stored.Layouts.Where(l => l.Package == packageId && !ids.Contains(l.Id)).Select(l => l.Id).ToList();

			// Only a layout style the failed change took away lost its default, choosable entry and choices to it. One
			// still here was never touched, so whatever staff or players did to it since stands, a cleared choice too.
			var present = stored.Layouts.Where(l => l.Package == packageId).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
			var reinstated = ids.Where(id => !present.Contains(id)).ToHashSet(StringComparer.Ordinal);

			var index = stored.Layouts.FindIndex(l => l.Package == packageId);
			stored.Layouts.RemoveAll(l => l.Package == packageId);
			stored.Layouts.InsertRange(index < 0 ? stored.Layouts.Count : index, restored);
			Forget(stored, added);

			if (before.DefaultLayoutId is { } wasDefault && reinstated.Contains(wasDefault) && stored.DefaultLayoutId is null)
			{
				stored.DefaultLayoutId = wasDefault;
			}

			stored.Choosable.AddRange(before.Choosable.Where(id => reinstated.Contains(id) && !stored.Choosable.Contains(id)));
			foreach (var (account, id) in before.AccountChoices.Where(choice => reinstated.Contains(choice.Value)
				&& !(_choiceChangedAt.TryGetValue(choice.Key, out var changed) && changed > choiceMark)))
			{
				stored.AccountChoices.TryAdd(account, id);
			}

			return true;
		});
	}

	internal static bool IsDefault(PortalLayoutStylesData stored, string id)
		=> (stored.DefaultLayoutId ?? BuiltInLayoutStyles.RailId) == id;

	internal static IEnumerable<PortalLayoutStyle> All(PortalLayoutStylesData stored)
		=> BuiltInLayoutStyles.All.Concat(stored.Layouts.Select(l => l.ToLayout()));

	/// <summary>A layout style that is gone leaves the choosable list and every account that chose it.</summary>
	private static void Forget(PortalLayoutStylesData stored, IReadOnlyCollection<string> ids)
	{
		stored.Choosable.RemoveAll(ids.Contains);
		foreach (var account in stored.AccountChoices.Where(choice => ids.Contains(choice.Value)).Select(choice => choice.Key).ToList())
		{
			stored.AccountChoices.Remove(account);
		}
	}

	/// <summary>The account's choice while players may still choose it; otherwise null, and the default applies.</summary>
	// Kept while the style exists, even unticked: the portal then places the account in the default and says why, and
	// ticking the style again brings the account back to it.
	private static string? Chosen(PortalLayoutStylesData stored, string accountId)
		=> stored.AccountChoices.TryGetValue(accountId, out var id) && All(stored).Any(l => l.Id == id) ? id : null;

	private static PortalLayoutStylesResponse Response(PortalLayoutStylesData stored)
	{
		var layouts = All(stored).ToList();
		var known = layouts.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
		var defaultId = stored.DefaultLayoutId is { } id && known.Contains(id) ? id : BuiltInLayoutStyles.RailId;
		return new PortalLayoutStylesResponse(layouts, defaultId, stored.Choosable.Where(known.Contains).ToList());
	}

	private static string? Invalid(PortalLayoutStyleRequest request, PortalLayoutStylesData stored, string? exceptId)
	{
		var name = request.Name?.Trim() ?? string.Empty;
		if (name.Length is 0 or > MaxNameLength)
		{
			return $"A layout style's name is 1 to {MaxNameLength} characters.";
		}

		if (All(stored).Any(l => l.Id != exceptId && string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)))
		{
			return $"There is already a layout style named '{name}'.";
		}

		if (!LayoutShells.All.Contains(request.Shell))
		{
			return $"A layout style's shell is one of {string.Join(", ", LayoutShells.All)}, not '{request.Shell}'.";
		}

		return (request.Settings ?? new PortalLayoutSettings()).Problems() is [var first, ..] ? first
			: ThemeStylesheet.Validate(request.Stylesheet) is [var sheet, ..] ? sheet
			: null;
	}

	private static StoredLayoutStyle Store(StoredLayoutStyle layout, PortalLayoutStyleRequest request)
	{
		var settings = request.Settings ?? new PortalLayoutSettings();
		layout.Name = request.Name.Trim();
		layout.Shell = request.Shell;
		layout.Width = settings.Width;
		layout.FrontPage = settings.FrontPage;
		layout.SectionMenu = settings.SectionMenu;
		layout.Footer = settings.Footer;
		layout.Stylesheet = string.IsNullOrWhiteSpace(request.Stylesheet) ? null : request.Stylesheet;
		return layout;
	}

	/// <summary>A lower-case slug of the name, numbered when taken.</summary>
	private static string NewId(string name, PortalLayoutStylesData stored)
	{
		var slug = new StringBuilder();
		foreach (var c in name.Trim().ToLowerInvariant())
		{
			if (char.IsAsciiLetterOrDigit(c)) slug.Append(c);
			else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
		}

		// "default", "choosable" and "mine" are routes.
		var root = slug.ToString().Trim('-') is { Length: > 0 } s and not ("default" or "choosable" or "mine") ? s : "layout";
		var id = root;
		for (var n = 2; All(stored).Any(l => l.Id == id); n++)
		{
			id = $"{root}-{n}";
		}

		return id;
	}

	private async ValueTask<PortalLayoutStylesData> LoadAsync()
		=> await data.GetExpandedServerDataAsync<PortalLayoutStylesData>() ?? new PortalLayoutStylesData();

	/// <summary>Runs <paramref name="change"/> on the stored layout styles under the lock, and writes them when it returns true.</summary>
	private async ValueTask ChangeAsync(Func<PortalLayoutStylesData, bool> change)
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

/// <summary>What applying a layout style package's layout styles does to each one (mirrors <see cref="PackageThemePlan"/>).</summary>
public static class PackageLayoutPlan
{
	public static IReadOnlyList<PackageLayoutChange> Compute(PortalLayoutStylesData stored, string packageId,
		IReadOnlyList<(string Id, string Name)> layouts, bool dropDefault = false)
	{
		var changes = new List<PackageLayoutChange>();
		var others = PortalLayoutStyleService.All(stored).Where(l => l.Package != packageId).ToList();
		var previous = stored.Layouts.Where(l => l.Package == packageId).ToList();
		foreach (var (id, name) in layouts)
		{
			if (others.FirstOrDefault(l => l.Id == id) is { } taken)
			{
				changes.Add(new PackageLayoutChange(id, name, PackageThemeAction.Blocked,
					taken.BuiltIn ? $"'{id}' is a built-in layout style's id." : $"The game already has a layout style '{id}' ({taken.Name})."));
				continue;
			}

			if (others.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) is { } named)
			{
				changes.Add(new PackageLayoutChange(id, name, PackageThemeAction.Blocked, $"The game already has a layout style named '{named.Name}'."));
				continue;
			}

			changes.Add(new PackageLayoutChange(id, name, previous.Any(l => l.Id == id) ? PackageThemeAction.Update : PackageThemeAction.Add));
		}

		foreach (var gone in previous.Where(l => layouts.All(n => n.Id != l.Id)))
		{
			changes.Add(PortalLayoutStyleService.IsDefault(stored, gone.Id) && !dropDefault
				? new PackageLayoutChange(gone.Id, gone.Name, PackageThemeAction.Blocked,
					$"{gone.Name} is the game default and this version drops it. Choose another layout style first.")
				: new PackageLayoutChange(gone.Id, gone.Name, PackageThemeAction.Remove,
					"Players who chose it see the game default."));
		}

		return changes;
	}
}
