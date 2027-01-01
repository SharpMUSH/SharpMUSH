using SharpMUSH.Implementation.Packages;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Maps.Tiles;

namespace SharpMUSH.Maps;

/// <summary>
/// Tile map packages (<c>kind: tile_map</c>, format 1.33): their sets become the game's (<see cref="TileMapService"/>),
/// stored with their pictures in one write.
/// </summary>
public sealed class TileMapPackageHandler(TileMapService tiles) : IPackageKindHandler
{
	/// <inheritdoc />
	public PackageKind Kind => PackageKind.TileMap;

	/// <inheritdoc />
	public PackageKindWording Wording { get; } = new("tile_maps", "tile map package", "The package's pictures have not been read.",
		"a tile map package's revisions do not keep its pictures");

	/// <inheritdoc />
	public async Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
	{
		var issues = new List<PackageManifestIssue>();
		var changes = TileMapPlan.Compute(await tiles.GetStoredAsync(), manifest.Name, Identities(manifest))
			.Select(change => change with { Scale = manifest.PackagedTileMaps.FirstOrDefault(set => set.Id == change.Id)?.Scale }).ToList();
		foreach (var set in manifest.PackagedTileMaps.Where(set => set.Loaded))
		{
			switch (tiles.Review(set))
			{
				case byte[] picture:
					var preview = $"data:image/webp;base64,{Convert.ToBase64String(picture)}";
					changes = [.. changes.Select(change => change.Id == set.Id ? change with { Preview = preview } : change)];
					break;
				case Error<string> error:
					issues.Add(PackageManifestIssue.Error(Wording.Block, $"{set.Id}: {error.Value}"));
					break;
			}
		}

		return changeset with
		{
			ManifestIssues = [.. changeset.ManifestIssues, .. issues],
			TileMaps = changes,
			MapEffects = PackageMapEffectChange.Compute(PackageMapEffectsJson.FromJson(installed?.MapEffects), manifest.PackagedMapEffects) is { Count: > 0 } effects ? effects : null
		};
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var plan = TileMapPlan.Compute(await tiles.GetStoredAsync(), manifest.Name, Identities(manifest));
		var problems = plan.Where(change => change.Action == PackageThemeAction.Blocked).Select(change => $"tile set {change.Id}: {change.Detail}")
			.Concat(manifest.PackagedTileMaps.Select(set => tiles.Compile(set) is Error<string> error ? $"tile set {set.Id}: {error.Value}" : null).OfType<string>())
			.ToList();
		if (problems.Count > 0)
		{
			return new Error<string>($"Plan is blocked: {string.Join("; ", problems)}");
		}

		var previous = await tiles.BeforeAsync(manifest.Name);
		if (await tiles.ReplacePackageSetsAsync(manifest.Name, manifest.PackagedTileMaps, PackageCredits.Of(manifest), manifest.Format) is Error<string> refused)
		{
			return new Error<string>($"Plan is blocked: {refused.Value}");
		}

		return new PackageKindChange(plan.Select(Note).ToList(), () => PutBackAsync(manifest.Name, previous));
	}

	/// <inheritdoc />
	public async Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force)
	{
		var previous = await tiles.BeforeAsync(packageId);
		return await tiles.ReplacePackageSetsAsync(packageId, []) is Error<string> error
			? error
			: new PackageKindChange([], () => PutBackAsync(packageId, previous));
	}

	/// <inheritdoc />
	public InstalledPackageRecord Record(InstalledPackageRecord record, PackageManifest manifest)
		=> record with { MapEffects = PackageMapEffectsJson.ToJson(manifest.MapEffects) };

	private async Task PutBackAsync(string packageId, TileSetsBefore previous)
	{
		if (await tiles.PutBackAsync(packageId, previous) is Error<string> error)
		{
			throw new InvalidOperationException($"The previous tile sets could not be put back: {error.Value}");
		}
	}

	private static string Note(PackageTileMapChange change) => change.Action switch
	{
		PackageThemeAction.Add => $"Added tile set {change.Name}. A map's settings offer it now.",
		PackageThemeAction.Update => $"Updated tile set {change.Name}.",
		_ => $"Removed tile set {change.Name}. {change.Detail}"
	};

	private static IReadOnlyList<(string Id, string Name)> Identities(PackageManifest manifest)
		=> manifest.PackagedTileMaps.Select(set => (set.Id, set.Name)).ToList();
}
