using System.Text.Json;
using Mediator;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>Every slot there is, the server's and the installed packages', with who fills each in the order they run.</summary>
public static class PackageSlotListing
{
	private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

	public static Task<IReadOnlyList<PackageSlotView>> ReadAsync(IPackageRegistryService registry, IMediator mediator,
		CancellationToken cancellationToken = default)
		=> ReadAsync(registry, mediator, null, cancellationToken);

	/// <param name="packageManager">The package manager's player, which keeps the order of what fills plugins' slots; null to leave that order out.</param>
	public static async Task<IReadOnlyList<PackageSlotView>> ReadAsync(IPackageRegistryService registry, IMediator mediator,
		DBRef? packageManager, CancellationToken cancellationToken = default)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var dependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		foreach (var package in installed)
		{
			dependencies[package.Id] = (await registry.GetPackageDependenciesAsync(package.Id)).Select(d => d.DependsOnId).ToList();
		}

		IEnumerable<string> DependenciesOf(string id) => dependencies.GetValueOrDefault(id) ?? [];

		var views = new List<PackageSlotView>();
		foreach (var (host, spec) in EngineSlots.All.Select(spec => (PackageSlotNames.Engine, spec))
			.Concat(installed.SelectMany(package => (package.Slots ?? []).Select(spec => (package.Id, spec)))))
		{
			var name = PackageSlotNames.Full(host, spec.Name);
			var kept = host != PackageSlotNames.Engine && spec.KeptByServer;
			var attribute = kept ? PackageSlotNames.ListAttribute(host, spec.Name) : spec.Attribute;
			var store = kept ? packageManager?.ToString() : spec.Accepts == PackageSlotForm.Attribute
				? (installed.FirstOrDefault(p => p.Id == host) is { } hostRecord
					? (await ObjidsByRefAsync(registry, hostRecord)).GetValueOrDefault(spec.Ref ?? "")
					: null) ?? spec.Ref
				: null;
			var contributions = installed
				.SelectMany(package => (package.Contributions ?? [])
					.Where(contribution => contribution.Slot == name)
					.Select(contribution => (package.Id, contribution)))
				.ToList();
			var listed = spec.Accepts == PackageSlotForm.Attribute && attribute is not null
				&& HelperFunctions.ParseDbRef(store ?? "") is DBRef storeRef
				? PackageSlotCheck.ListedPackages(await ReadListAsync(mediator, storeRef, attribute, cancellationToken),
					await PlacedAsync(registry, installed, contributions))
				: [];
			var needs = PackageSlotCheck.Needs([.. contributions.Select(c => c.Id)], DependenciesOf);
			var fillers = PackageSlotCheck.Ordered(contributions, listed, DependenciesOf)
				.Select(filler => new PackageSlotFiller(filler.Package, filler.Contribution.Form, filler.Contribution.Ref,
					filler.Contribution.Attribute, filler.Contribution.TypeName,
					[.. needs[filler.Package].Order(StringComparer.Ordinal)]))
				.ToList();
			views.Add(new PackageSlotView(name, host, spec.Kind, spec.Accepts, spec.Since.ToString(), spec.Description,
				store, attribute, spec.Interface, spec.Limit, fillers));
		}

		return views.OrderBy(view => view.Name, StringComparer.Ordinal).ToList();
	}

	/// <summary>Each attribute filler's object and attribute, to read a slot's list back into packages.</summary>
	public static async Task<IReadOnlyList<(string Package, DBRef Object, string Attribute)>> PlacedAsync(
		IPackageRegistryService registry, IReadOnlyList<InstalledPackageRecord> installed,
		IReadOnlyList<(string Id, PackageContributionSpec Contribution)> contributions)
	{
		var placed = new List<(string Package, DBRef Object, string Attribute)>();
		foreach (var (id, contribution) in contributions.Where(c => c.Contribution is { Ref: not null, Attribute: not null }))
		{
			if (installed.FirstOrDefault(p => p.Id == id) is { } package
				&& HelperFunctions.ParseDbRef((await ObjidsByRefAsync(registry, package)).GetValueOrDefault(contribution.Ref!) ?? "")
					is DBRef obj)
			{
				placed.Add((id, obj, contribution.Attribute!.ToUpperInvariant()));
			}
		}

		return placed;
	}

	/// <summary>
	/// Where each of a package's object refs is, from its current revision: the objects it owns and the ones it
	/// attaches to another package's object (a contribution to a host's object is usually the second).
	/// </summary>
	public static async Task<IReadOnlyDictionary<string, string>> ObjidsByRefAsync(IPackageRegistryService registry,
		InstalledPackageRecord package)
		=> await registry.GetPackageRevisionAsync(package.Id, package.CurrentRevision) is PackageRevisionRecord revision
			&& JsonSerializer.Deserialize<PackageRevisionSnapshot>(revision.ManifestSnapshotJson, SnapshotJson) is { } snapshot
				? snapshot.Objects.ToDictionary(o => o.Ref, o => o.Objid, StringComparer.Ordinal)
				: new Dictionary<string, string>(StringComparer.Ordinal);

	/// <summary>An attribute slot's list as it stands on its object, or null when it is not set.</summary>
	public static async Task<string?> ReadListAsync(IMediator mediator, DBRef store, string attribute,
		CancellationToken cancellationToken = default)
	{
		var path = attribute.Split('`');
		var chain = await mediator.CreateStream(new GetAttributeQuery(store, path), cancellationToken).ToArrayAsync(cancellationToken);
		return chain.Length == path.Length ? chain[^1].Value.ToPlainText() : null;
	}
}
