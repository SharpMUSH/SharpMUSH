using Mediator;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Maps;

/// <summary>
/// What packages and plugins bring for the effects over a map's tile pictures: kinds of effect (<c>map_effects:</c> and the
/// slot <c>engine/map-effect-kind</c>), and softcode that puts effects on maps (the slot <c>engine/map-effect</c>).
/// </summary>
public sealed class MapEffectCatalog(IPackageRegistryService registry, IMediator mediator, PluginMapEffectCatalog effects)
{
	/// <summary>The slot a softcode package's attribute fills to put effects on maps.</summary>
	public static readonly string EffectSlot = PackageSlotNames.Full(PackageSlotNames.Engine, "map-effect");

	private readonly PackageSlotFillers _fillers = new(registry, mediator, EffectSlot);

	private sealed record Brought(string Signature, IReadOnlyList<MapEffectKind> Kinds);

	private volatile Brought? _brought;

	/// <summary>The kinds that packages and plugins bring, as a browser is told of them.</summary>
	public async ValueTask<IReadOnlyList<MapEffectKind>> ExtraAsync() => [.. (await CurrentAsync()).Concat(effects.Offered).Select(kind => kind.Bare())];

	/// <summary>Every kind an effect may be.</summary>
	public async ValueTask<MapEffectKinds> KindsAsync() => await CurrentAsync() is { Count: 0 } && effects.Offered.Count == 0
		? MapEffectKinds.BuiltIn : MapEffectKinds.BuiltIn.With((await CurrentAsync()).Concat(effects.Offered));

	/// <summary>The packages whose softcode puts effects on maps, in the order it runs.</summary>
	public ValueTask<IReadOnlyList<string>> PackagesAsync() => _fillers.PackagesAsync();

	/// <summary>The softcode that puts effects on maps, in the order it runs; one whose object is gone is left out.</summary>
	public ValueTask<IReadOnlyList<(string Package, AnySharpObject Holder, string Attribute)>> FillersAsync(CancellationToken ct) => _fillers.ListAsync(ct);

	private async ValueTask<IReadOnlyList<MapEffectKind>> CurrentAsync()
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var signature = PackageSlotFillers.Signature(installed.Where(package => package.MapEffects is not null));
		if (_brought is { } known && known.Signature == signature) return known.Kinds;

		_brought = new(signature, [.. installed.SelectMany(package => PackageMapEffectsJson.FromJson(package.MapEffects)
			.Select(kind => kind with { Id = $"{package.Id}/{kind.Id}", Name = kind.Name ?? kind.Id }))]);
		return _brought.Kinds;
	}
}
