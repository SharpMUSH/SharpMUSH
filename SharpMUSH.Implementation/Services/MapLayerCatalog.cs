using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// What packages and plugins bring for the layers over a map's tile pictures: kinds of layer (<c>map_layers:</c> and the
/// slot <c>engine/map-effect</c>), and softcode that puts layers on maps (the slot <c>engine/map-layer</c>).
/// </summary>
/// <remarks>What the packages bring is kept until the installed ones change, which their ids, revisions and dates tell.</remarks>
public sealed class MapLayerCatalog(IPackageRegistryService registry, IMediator mediator, MapEffectCatalog effects)
{
	/// <summary>The slot a softcode package's attribute fills to put layers on maps.</summary>
	public static readonly string LayerSlot = PackageSlotNames.Full(PackageSlotNames.Engine, "map-layer");

	private sealed record Brought(string Signature, IReadOnlyList<MapLayerKind> Kinds, IReadOnlyList<(string Package, DBRef Object, string Attribute)> Fillers);

	private volatile Brought? _brought;

	/// <summary>The kinds that packages and plugins bring, as a browser is told of them.</summary>
	public async ValueTask<IReadOnlyList<MapLayerKind>> ExtraAsync() => [.. (await CurrentAsync()).Kinds.Concat(effects.Offered).Select(kind => kind.Bare())];

	/// <summary>Every kind a layer may be.</summary>
	public async ValueTask<MapLayerKinds> KindsAsync() => (await CurrentAsync()).Kinds is { Count: 0 } && effects.Offered.Count == 0
		? MapLayerKinds.BuiltIn : MapLayerKinds.BuiltIn.With((await CurrentAsync()).Kinds.Concat(effects.Offered));

	/// <summary>The packages whose softcode puts layers on maps, in the order it runs.</summary>
	public async ValueTask<IReadOnlyList<string>> PackagesAsync() => [.. (await CurrentAsync()).Fillers.Select(filler => filler.Package)];

	/// <summary>The softcode that puts layers on maps, in the order it runs; one whose object is gone is left out.</summary>
	public async ValueTask<IReadOnlyList<(string Package, AnySharpObject Holder, string Attribute)>> FillersAsync(CancellationToken ct)
	{
		var found = new List<(string, AnySharpObject, string)>();
		foreach (var (package, at, attribute) in (await CurrentAsync()).Fillers)
		{
			if (await mediator.Send(new GetObjectNodeQuery(at), ct) is AnySharpObject holder) found.Add((package, holder, attribute));
		}

		return found;
	}

	private async ValueTask<Brought> CurrentAsync()
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var signature = string.Join(';', installed.Where(package => package.MapLayers is not null || package.Contributions is not null)
			.Select(package => $"{package.Id}@{package.CurrentRevision}@{package.InstalledAt.UtcTicks}"));
		if (_brought is { } known && known.Signature == signature) return known;

		var kinds = installed.SelectMany(package => PackageMapLayersJson.FromJson(package.MapLayers)
			.Select(kind => kind with { Id = $"{package.Id}/{kind.Id}", Name = kind.Name ?? kind.Id })).ToList();
		var fillers = installed.SelectMany(package => (package.Contributions ?? []).Where(contribution => contribution.Slot == LayerSlot)
			.Select(contribution => (package.Id, contribution))).ToList();
		var dependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		foreach (var package in fillers.Count > 1 ? installed : [])
			dependencies[package.Id] = [.. (await registry.GetPackageDependenciesAsync(package.Id)).Select(dependency => dependency.DependsOnId)];

		var placed = await PackageSlotListing.PlacedAsync(registry, installed, fillers);
		var brought = new Brought(signature, kinds,
			[.. PackageSlotCheck.Ordered(fillers, [], id => dependencies.GetValueOrDefault(id) ?? []).SelectMany(filler => placed.Where(at => at.Package == filler.Package))]);
		// While a package is being applied its objects are not known yet: that is read again.
		return placed.Count < fillers.Count ? brought : _brought = brought;
	}
}
