using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Utilities;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The slots a package declares and fills (<c>slots:</c>, <c>contributes:</c>): checked against the other installed
/// packages before an apply or rollback writes anything, and recorded with the package.
/// </summary>
public partial class PackageInstallService
{
	/// <summary>What an apply of <paramref name="manifest"/> does to slots, checked against every other installed package.</summary>
	private async Task<IReadOnlyList<PackageSlotChange>> PlanSlotsAsync(PackageManifest manifest, InstalledPackageRecord? installed)
		=> PackageSlotCheck.Plan(PackageSlotCheck.Of(manifest), installed is null ? null : PackageSlotCheck.Of(installed),
			await OtherSlotMembersAsync(manifest.Name));

	/// <summary>The refusal for an apply whose slots cannot be applied, or null when they can.</summary>
	private async Task<Error<string>?> RefuseSlotsAsync(PackageManifest manifest, InstalledPackageRecord? installed)
		=> Refusal(await PlanSlotsAsync(manifest, installed));

	/// <summary>
	/// The refusal for a rollback that would restore <paramref name="snapshot"/>'s slots and contributions, or null when
	/// the other installed packages allow them.
	/// </summary>
	private async Task<Error<string>?> RefuseRollbackSlotsAsync(InstalledPackageRecord installed, PackageRevisionSnapshot snapshot)
	{
		var restored = new PackageSlotCheck.Member(installed.Id, snapshot.Version,
			snapshot.Slots ?? [], snapshot.Contributions ?? []);
		return Refusal(PackageSlotCheck.Plan(restored, PackageSlotCheck.Of(installed), await OtherSlotMembersAsync(installed.Id)));
	}

	/// <summary>
	/// The refusal for slots that would keep their lists in the same attribute on the same object as another slot,
	/// of this package or any other installed one, or null when every list has a place of its own. Refs are compared
	/// by the object they resolve to, since two attach refs can name one object; a ref not in
	/// <paramref name="objidByRef"/> is an object the apply creates, which no other slot can share.
	/// </summary>
	private async Task<Error<string>?> RefuseSlotDestinationsAsync(string packageId, IReadOnlyList<PackageSlotSpec> slots,
		IReadOnlyDictionary<string, string> objidByRef)
	{
		// Keyed by the parsed reference, so two spellings of one object are one place.
		var taken = new Dictionary<(DBRef Store, string Attribute), string>();
		foreach (var other in (await registry.GetInstalledPackagesAsync()).Where(p => p.Id != packageId))
		{
			var byRef = await ObjidsByRefAsync(other);
			foreach (var slot in (other.Slots ?? []).Where(s => s is { Ref: not null, Attribute: not null }))
			{
				if (HelperFunctions.ParseDbRef(byRef.GetValueOrDefault(slot.Ref!) ?? "") is DBRef store)
				{
					taken.TryAdd((store, slot.Attribute!.ToUpperInvariant()), PackageSlotNames.Full(other.Id, slot.Name));
				}
			}
		}

		var clashes = new List<string>();
		foreach (var slot in slots.Where(s => s is { Ref: not null, Attribute: not null }))
		{
			if (objidByRef.GetValueOrDefault(slot.Ref!) is not { } objid || HelperFunctions.ParseDbRef(objid) is not DBRef store)
			{
				continue;
			}

			var name = PackageSlotNames.Full(packageId, slot.Name);
			var key = (store, slot.Attribute!.ToUpperInvariant());
			if (!taken.TryAdd(key, name))
			{
				clashes.Add($"slot {name}: {objid}/{slot.Attribute} already keeps slot {taken[key]}");
			}
		}

		return clashes.Count > 0 ? new Error<string>($"Plan is blocked: {string.Join("; ", clashes)}") : null;
	}

	/// <summary>
	/// The refusal for dependencies that would close a loop through <paramref name="packageId"/> with the installed
	/// packages' own, declared or implied by a contribution, or null when they make none. A package in a loop could
	/// never be uninstalled, since each would wait on the other.
	/// </summary>
	private async Task<Error<string>?> RefuseDependencyLoopAsync(string packageId, IReadOnlyList<PackageDependencyRecord> proposed)
	{
		var edges = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
		{
			[packageId] = proposed.Select(d => d.DependsOnId).ToList()
		};
		foreach (var other in (await registry.GetInstalledPackagesAsync()).Where(p => p.Id != packageId))
		{
			edges[other.Id] = (await registry.GetPackageDependenciesAsync(other.Id)).Select(d => d.DependsOnId).ToList();
		}

		// Breadth first from the package: the first path that comes back to it is the loop to name.
		var cameFrom = new Dictionary<string, string>(StringComparer.Ordinal);
		var queue = new Queue<string>([packageId]);
		while (queue.TryDequeue(out var at))
		{
			foreach (var next in edges.GetValueOrDefault(at) ?? [])
			{
				if (next == packageId)
				{
					var loop = new List<string> { packageId };
					for (var step = at; step != packageId; step = cameFrom[step])
					{
						loop.Insert(1, step);
					}

					loop.Add(packageId);
					return new Error<string>($"Plan is blocked: its dependencies make a loop: {PackageSlotCheck.LoopText(loop, "needs", "needs")}.");
				}

				if (cameFrom.TryAdd(next, at))
				{
					queue.Enqueue(next);
				}
			}
		}

		return null;
	}

	private async Task<IReadOnlyList<PackageSlotCheck.Member>> OtherSlotMembersAsync(string packageId)
		=> (await registry.GetInstalledPackagesAsync()).Where(p => p.Id != packageId).Select(PackageSlotCheck.Of).ToList();

	private static Error<string>? Refusal(IReadOnlyList<PackageSlotChange> changes)
		=> changes.Where(c => c.Action == PackageSlotAction.Blocked).ToArray() is { Length: > 0 } blocked
			? new Error<string>($"Plan is blocked: {string.Join("; ", blocked.Select(c => $"slot {c.Slot}: {c.Detail}"))}")
			: null;

	/// <summary>The dependencies to record: <c>depends:</c>, and each package whose slots the manifest fills.</summary>
	private static List<PackageDependencyRecord> DependencyRecords(PackageManifest manifest)
		=> PackageSlotCheck.EffectiveDependencies(manifest)
			.Select(d => new PackageDependencyRecord(manifest.Name, d.PackageId, d.Constraint.ToString()))
			.ToList();

	private static IReadOnlyList<T>? NullIfEmpty<T>(IReadOnlyList<T> items) => items.Count == 0 ? null : items;

	/// <summary>
	/// Writes each attribute slot's contributions, in the order they run, into the attribute its host keeps them in:
	/// <c>objid/ATTR</c> words, space-separated, for <c>chain()</c>, <c>map()</c> or <c>iter()</c>. Runs inside an
	/// apply or rollback after the installed record holds the new state and before the revision is recorded, with
	/// <paramref name="pending"/> giving the changed package's objects (its new revision is not readable yet); an
	/// uninstall runs it before the package leaves the registry, with <paramref name="leaving"/> naming it. Either way
	/// the last write stays the one that cannot be undone, so a failure here leaves the registry whole. An attribute
	/// whose list is unchanged is left alone; an empty list clears it. Each of <paramref name="retired"/>, where the
	/// changed package kept a list before, is cleared when no slot keeps its list there now and the changed package
	/// writes no attribute of its own there.
	/// </summary>
	private async Task WriteSlotListsAsync(PackageWriteTransaction writes, List<string> notes, CancellationToken cancellationToken,
		IReadOnlyList<(DBRef Store, string Attribute)> retired, string? leaving = null,
		(string Package, IReadOnlyDictionary<string, string> ObjidByRef, IEnumerable<(string Objid, string Attribute)> Written)? pending = null,
		IReadOnlyList<(string Package, string Slot, DBRef Object, string Attribute)>? before = null)
	{
		var installed = (await registry.GetInstalledPackagesAsync()).Where(p => p.Id != leaving).ToList();
		var objids = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
		var kept = new HashSet<(DBRef Store, string Attribute)>();
		var dependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		foreach (var package in installed)
		{
			dependencies[package.Id] = (await registry.GetPackageDependenciesAsync(package.Id)).Select(d => d.DependsOnId).ToList();
		}

		if (pending is { } changed)
		{
			objids[changed.Package] = changed.ObjidByRef;
			// A place the changed package now fills with an attribute of its own is its code, not an old list.
			foreach (var (objid, attribute) in changed.Written)
			{
				if (HelperFunctions.ParseDbRef(objid) is DBRef writtenStore)
				{
					kept.Add((writtenStore, attribute.ToUpperInvariant()));
				}
			}
		}

		foreach (var host in installed)
		{
			foreach (var slot in (host.Slots ?? []).Where(s => s is { Accepts: PackageSlotForm.Attribute, Ref: not null, Attribute: not null }))
			{
				var name = PackageSlotNames.Full(host.Id, slot.Name);
				if (HelperFunctions.ParseDbRef(await ObjidAsync(host.Id, slot.Ref!) ?? "") is not DBRef store)
				{
					continue;
				}

				var fillers = installed
					.SelectMany(p => (p.Contributions ?? [])
						.Where(c => c is { Form: PackageSlotForm.Attribute, Ref: not null, Attribute: not null } && c.Slot == name)
						.Select(c => (Package: p.Id, Contribution: c)))
					.ToList();

				var placed = new List<(string Package, DBRef Object, string Attribute)>();
				foreach (var (package, contribution) in fillers)
				{
					if (HelperFunctions.ParseDbRef(await ObjidAsync(package, contribution.Ref!) ?? "") is DBRef objid)
					{
						placed.Add((package, objid, contribution.Attribute!.ToUpperInvariant()));
					}
				}

				kept.Add((store, slot.Attribute!.ToUpperInvariant()));
				var path = slot.Attribute!.Split('`');
				var current = (await writes.ReadAttributeAsync(store, path, cancellationToken))?.ToPlainText() ?? "";
				// The list as it stands is the admin's order; the fillers keep it, each after what it needs.
				// A word may still name where the changed package filled the slot before this change, so it keeps its place.
				var known = placed.Concat((before ?? []).Where(b => b.Slot == name).Select(b => (b.Package, b.Object, b.Attribute)))
					.ToList();
				var ordered = PackageSlotCheck.Ordered(fillers.Where(f => placed.Any(p => p.Package == f.Package)).ToList(),
					PackageSlotCheck.ListedPackages(current, known), DependenciesOf);
				var wanted = string.Join(' ', ordered.Select(f => placed.First(p => p.Package == f.Package))
					.Select(p => PackageSlotCheck.Entry(p.Object, p.Attribute)));
				if (wanted == current)
				{
					continue;
				}

				if (wanted.Length == 0)
				{
					await writes.ClearAttributeAsync(store, path, cancellationToken);
					notes.Add($"Slot {name} has no contributions; cleared {slot.Attribute}.");
				}
				else
				{
					await writes.SetAttributeAsync(store, path, MarkupText.Plain(wanted), writes.PackageManager, cancellationToken);
					notes.Add($"Slot {name}: {string.Join(", ", ordered.Select(f => f.Package))} "
						+ $"in that order, in {slot.Attribute}.");
				}
			}
		}

		foreach (var (store, attribute) in retired.Where(r => !kept.Contains((r.Store, r.Attribute.ToUpperInvariant()))))
		{
			var path = attribute.Split('`');
			if (await writes.ReadAttributeAsync(store, path, cancellationToken) is not null)
			{
				await writes.ClearAttributeAsync(store, path, cancellationToken);
				notes.Add($"No slot keeps its list in {store}/{attribute} any more; cleared it.");
			}
		}

		IEnumerable<string> DependenciesOf(string packageId) => dependencies.GetValueOrDefault(packageId) ?? [];

		async Task<string?> ObjidAsync(string packageId, string reference)
		{
			if (!objids.TryGetValue(packageId, out var byRef))
			{
				byRef = await ObjidsByRefAsync(installed.First(p => p.Id == packageId));
				objids[packageId] = byRef;
			}

			return byRef.GetValueOrDefault(reference);
		}
	}

	/// <summary>
	/// Where <paramref name="package"/>'s attribute slots keep their lists at its current revision, so a change that
	/// moves or drops one can clear the old place; with <paramref name="attachedOnly"/>, only those on objects it attaches
	/// to, which outlive an uninstall.
	/// </summary>
	private async Task<IReadOnlyList<(DBRef Store, string Attribute)>> SlotStoresAsync(InstalledPackageRecord? package,
		bool attachedOnly = false)
	{
		if (package?.Slots is not { Count: > 0 } slots
			|| await registry.GetPackageRevisionAsync(package.Id, package.CurrentRevision) is not PackageRevisionRecord revision
			|| JsonSerializer.Deserialize<PackageRevisionSnapshot>(revision.ManifestSnapshotJson, SnapshotJson) is not { } snapshot)
		{
			return [];
		}

		var objects = snapshot.Objects
			.Where(o => !attachedOnly || o.Relation == PackageObjectRelation.Attached)
			.ToDictionary(o => o.Ref, o => o.Objid, StringComparer.Ordinal);
		var stores = new List<(DBRef Store, string Attribute)>();
		foreach (var slot in slots.Where(s => s is { Accepts: PackageSlotForm.Attribute, Ref: not null, Attribute: not null }))
		{
			if (HelperFunctions.ParseDbRef(objects.GetValueOrDefault(slot.Ref!) ?? "") is DBRef store)
			{
				stores.Add((store, slot.Attribute!));
			}
		}

		return stores;
	}

	/// <summary>
	/// Where <paramref name="package"/> filled each attribute slot at its current revision, so that its words in a slot's
	/// list are still read as its own after a change that moves a contribution to another object or attribute.
	/// </summary>
	private async Task<IReadOnlyList<(string Package, string Slot, DBRef Object, string Attribute)>> ContributionEndpointsAsync(
		InstalledPackageRecord? package)
	{
		if (package?.Contributions is not { Count: > 0 } contributions)
		{
			return [];
		}

		var objects = await ObjidsByRefAsync(package);
		var endpoints = new List<(string Package, string Slot, DBRef Object, string Attribute)>();
		foreach (var contribution in contributions.Where(c => c is { Form: PackageSlotForm.Attribute, Ref: not null, Attribute: not null }))
		{
			if (HelperFunctions.ParseDbRef(objects.GetValueOrDefault(contribution.Ref!) ?? "") is DBRef objid)
			{
				endpoints.Add((package.Id, contribution.Slot, objid, contribution.Attribute!.ToUpperInvariant()));
			}
		}

		return endpoints;
	}

	/// <summary>Where each of a package's object refs is, owned or attached, from its current revision.</summary>
	private Task<IReadOnlyDictionary<string, string>> ObjidsByRefAsync(InstalledPackageRecord package)
		=> PackageSlotListing.ObjidsByRefAsync(registry, package);
}
