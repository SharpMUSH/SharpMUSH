using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>Every slot there is, the server's and the installed packages', with who fills each in the order they run.</summary>
public static class PackageSlotListing
{
	public static async Task<IReadOnlyList<PackageSlotView>> ReadAsync(IPackageRegistryService registry)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var views = new List<PackageSlotView>();
		foreach (var (host, spec) in EngineSlots.All.Select(spec => (PackageSlotNames.Engine, spec))
			.Concat(installed.SelectMany(package => (package.Slots ?? []).Select(spec => (package.Id, spec)))))
		{
			var name = $"{host}.{spec.Name}";
			var store = spec.Accepts == PackageSlotForm.Attribute
				? (await registry.GetPackageObjectsAsync(host)).FirstOrDefault(o => o.Ref == spec.Ref)?.Objid ?? spec.Ref
				: null;
			var fillers = PackageSlotCheck.Ordered(installed
					.SelectMany(package => (package.Contributions ?? [])
						.Where(contribution => contribution.Slot == name)
						.Select(contribution => (package.Id, contribution)))
					.ToList())
				.Select(filler => new PackageSlotFiller(filler.Package, filler.Contribution.Form, filler.Contribution.Ref,
					filler.Contribution.Attribute, filler.Contribution.TypeName, filler.Contribution.After, filler.Contribution.Before))
				.ToList();
			views.Add(new PackageSlotView(name, host, spec.Kind, spec.Accepts, spec.Since.ToString(), spec.Description,
				store, spec.Attribute, spec.Interface, spec.Limit, fillers));
		}

		return views.OrderBy(view => view.Name, StringComparer.Ordinal).ToList();
	}
}
