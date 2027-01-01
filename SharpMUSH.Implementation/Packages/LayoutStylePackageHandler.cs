using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// Layout style packages (<c>kind: layout_style</c>, format 1.29): their layout styles become layout styles of the game's
/// (<see cref="PortalLayoutStyleService"/>), marked with the package.
/// </summary>
public sealed class LayoutStylePackageHandler(PortalLayoutStyleService layouts) : IPackageKindHandler
{
	/// <inheritdoc />
	public PackageKind Kind => PackageKind.LayoutStyle;

	/// <inheritdoc />
	public PackageKindWording Wording { get; } = new("layout_styles", "layout style package", "The package's layout files have not been read.",
		"a layout style package's revisions do not keep its stylesheets", "Layout files");

	/// <inheritdoc />
	public IReadOnlyList<string> FileProblems(PackageManifest manifest)
		=> manifest.PortalLayouts
			.Where(layout => layout.Stylesheet is not null)
			.SelectMany(layout => ThemeStylesheet.Validate(layout.Stylesheet).Select(problem => $"{layout.Id}: {problem}"))
			.ToList();

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
		=> changeset with
		{
			Layouts = PackageLayoutPlan.Compute(await layouts.GetStoredAsync(), manifest.Name, Identities(manifest))
				.Select(change => manifest.PortalLayouts.FirstOrDefault(layout => layout.Id == change.Id) is { } layout
					? change with { Shell = layout.Shell }
					: change)
				.ToList()
		};

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var plan = PackageLayoutPlan.Compute(await layouts.GetStoredAsync(), manifest.Name, Identities(manifest));
		if (plan.Where(change => change.Action == PackageThemeAction.Blocked).ToArray() is { Length: > 0 } blocked)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(b => $"layout style {b.Id}: {b.Detail}"))}");
		}

		var credits = PackageCredits.Of(manifest);
		var built = manifest.PortalLayouts.Select(layout => new StoredLayoutStyle
		{
			Id = layout.Id,
			Name = layout.Name,
			Shell = layout.Shell,
			Width = layout.Settings.Width,
			FrontPage = layout.Settings.FrontPage,
			SectionMenu = layout.Settings.SectionMenu,
			Footer = layout.Settings.Footer,
			Stylesheet = string.IsNullOrWhiteSpace(layout.Stylesheet) ? null : layout.Stylesheet,
			Package = manifest.Name,
			PackageVersion = manifest.Version.ToString(),
			PackageAuthors = credits is { Authors.Count: > 0 } ? [.. credits.Authors] : null,
			PackageLicense = credits?.License,
			PackageHomepage = credits?.Homepage,
		}).ToList();

		var choiceMark = layouts.AccountChoiceMark;
		var before = await layouts.GetStoredAsync();
		return await layouts.ReplacePackageLayoutsAsync(manifest.Name, built) switch
		{
			Success => new PackageKindChange(plan.Select(Note).ToList(),
				() => layouts.RestorePackageLayoutsAsync(manifest.Name, before, choiceMark).AsTask()),
			Error<string> error => new Error<string>($"Plan is blocked: {error.Value}"),
		};
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force)
	{
		var choiceMark = layouts.AccountChoiceMark;
		var stored = await layouts.GetStoredAsync();
		if (!force && stored.Layouts.FirstOrDefault(l => l.Package == packageId && PortalLayoutStyleService.IsDefault(stored, l.Id)) is { } inUse)
		{
			return new Error<string>($"{inUse.Name} is the game default. Choose another layout style first, "
				+ $"or force-remove it and {BuiltInLayoutStyles.Rail.Name} takes its place.");
		}

		return await layouts.ReplacePackageLayoutsAsync(packageId, [], dropDefault: force) switch
		{
			Success => new PackageKindChange([], () => layouts.RestorePackageLayoutsAsync(packageId, stored, choiceMark).AsTask()),
			Error<string> error => error,
		};
	}

	private static string Note(PackageLayoutChange change) => change.Action switch
	{
		PackageThemeAction.Add => $"Added layout style {change.Name}. Try it in Admin › Portal › Layout styles.",
		PackageThemeAction.Update => $"Updated layout style {change.Name}.",
		_ => $"Removed layout style {change.Name}. {change.Detail}"
	};

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PortalLayouts.Select(layout => (layout.Id, layout.Name)).ToList();
}
