using SharpMUSH.Library;
using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The softcode that installed packages fill a slot of the engine's or a plugin's with, <paramref name="slot"/> by its full name.</summary>
/// <param name="packageManager">The package manager's player, which keeps the administrator's order of a plugin's slot; null for the engine's slots.</param>
/// <remarks>The list is kept until the installed packages change, which their ids, revisions and dates tell, or their order does.</remarks>
public sealed class PackageSlotFillers(IPackageRegistryService registry, IMediator mediator, string slot, Func<DBRef>? packageManager = null)
{
	private sealed record Known(string Signature, string Order, IReadOnlyList<(string Package, DBRef Object, string Attribute)> Fillers);

	private volatile Known? _known;

	/// <summary>Tells <paramref name="packages"/> from the same ones at another revision or installed again.</summary>
	public static string Signature(IEnumerable<InstalledPackageRecord> packages) =>
		string.Join(';', packages.Select(package => $"{package.Id}@{package.CurrentRevision}@{package.InstalledAt.UtcTicks}"));

	/// <summary>The packages that fill the slot, in the order their softcode runs.</summary>
	public async ValueTask<IReadOnlyList<string>> PackagesAsync() => [.. (await CurrentAsync()).Select(filler => filler.Package)];

	/// <summary>The attributes that fill the slot, in the order they run; one whose object is gone is left out.</summary>
	public async ValueTask<IReadOnlyList<(string Package, AnySharpObject Holder, string Attribute)>> ListAsync(CancellationToken ct)
	{
		var found = new List<(string, AnySharpObject, string)>();
		foreach (var (package, at, attribute) in await CurrentAsync())
		{
			if (await mediator.Send(new GetObjectNodeQuery(at), ct) is AnySharpObject holder) found.Add((package, holder, attribute));
		}

		return found;
	}

	private async ValueTask<IReadOnlyList<(string Package, DBRef Object, string Attribute)>> CurrentAsync()
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var signature = Signature(installed.Where(package => package.Contributions is not null));
		var order = await OrderAsync(installed);
		if (_known is { } known && known.Signature == signature && known.Order == order) return known.Fillers;

		var fillers = installed.SelectMany(package => (package.Contributions ?? []).Where(contribution => contribution.Slot == slot)
			.Select(contribution => (package.Id, contribution))).ToList();
		var dependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		foreach (var package in fillers.Count > 1 ? installed : [])
			dependencies[package.Id] = [.. (await registry.GetPackageDependenciesAsync(package.Id)).Select(dependency => dependency.DependsOnId)];

		var placed = await PackageSlotListing.PlacedAsync(registry, installed, fillers);
		IReadOnlyList<(string, DBRef, string)> current =
			[.. PackageSlotCheck.Ordered(fillers, PackageSlotCheck.ListedPackages(order, placed), id => dependencies.GetValueOrDefault(id) ?? []).SelectMany(filler => placed.Where(at => at.Package == filler.Package))];
		// While a package is being applied its objects are not known yet: that is read again.
		if (placed.Count >= fillers.Count) _known = new(signature, order, current);
		return current;
	}

	/// <summary>
	/// The administrator's order: on the package manager for the slot of a plugin's own package, and on the slot's object when a
	/// softcode package declares the slot for a plugin that comes with the server.
	/// </summary>
	private async ValueTask<string> OrderAsync(IEnumerable<InstalledPackageRecord> installed)
	{
		if (packageManager is null) return "";
		var at = slot.IndexOf(PackageSlotNames.Separator);
		var (host, name) = (slot[..at], slot[(at + 1)..]);
		if (installed.FirstOrDefault(package => package.Id == host) is not { } declares || declares.Slots?.FirstOrDefault(spec => spec.Name == name) is not { } spec) return "";
		if (spec.KeptByServer) return await PackageSlotListing.ReadListAsync(mediator, packageManager(), PackageSlotNames.ListAttribute(host, name)) ?? "";
		return spec is { Ref: { } kept, Attribute: { } attribute }
			&& HelperFunctions.ParseDbRef((await PackageSlotListing.ObjidsByRefAsync(registry, declares)).GetValueOrDefault(kept) ?? "") is DBRef store
				? await PackageSlotListing.ReadListAsync(mediator, store, attribute) ?? ""
				: "";
	}
}
