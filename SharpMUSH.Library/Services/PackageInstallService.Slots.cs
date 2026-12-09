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
		var restored = new PackageSlotCheck.Member(installed.Id, snapshot.Version, null,
			snapshot.Slots ?? [], snapshot.Contributions ?? []);
		return Refusal(PackageSlotCheck.Plan(restored, PackageSlotCheck.Of(installed), await OtherSlotMembersAsync(installed.Id)));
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
	/// apply, uninstall or rollback after the registry holds the new state, so the writes revert with it. An attribute
	/// whose list is unchanged is left alone; an empty list clears it.
	/// </summary>
	private async Task WriteSlotListsAsync(PackageWriteTransaction writes, List<string> notes, CancellationToken cancellationToken)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var objids = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);

		foreach (var host in installed)
		{
			foreach (var slot in (host.Slots ?? []).Where(s => s is { Accepts: PackageSlotForm.Attribute, Ref: not null, Attribute: not null }))
			{
				var name = $"{host.Id}.{slot.Name}";
				if (HelperFunctions.ParseDbRef(await ObjidAsync(host.Id, slot.Ref!) ?? "") is not DBRef store)
				{
					continue;
				}

				var fillers = installed
					.SelectMany(p => (p.Contributions ?? [])
						.Where(c => c is { Form: PackageSlotForm.Attribute, Ref: not null, Attribute: not null } && c.Slot == name)
						.Select(c => (Package: p.Id, Contribution: c)))
					.ToList();

				var ordered = PackageSlotCheck.Ordered(fillers);
				var entries = new List<string>();
				foreach (var (package, contribution) in ordered)
				{
					if (await ObjidAsync(package, contribution.Ref!) is string objid)
					{
						entries.Add($"{objid}/{contribution.Attribute!.ToUpperInvariant()}");
					}
				}

				var path = slot.Attribute!.Split('`');
				var wanted = string.Join(' ', entries);
				var current = (await writes.ReadAttributeAsync(store, path, cancellationToken))?.ToPlainText() ?? "";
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

	/// <summary>Where each of a package's object refs is, owned or attached, from its current revision.</summary>
	private async Task<IReadOnlyDictionary<string, string>> ObjidsByRefAsync(InstalledPackageRecord package)
		=> await registry.GetPackageRevisionAsync(package.Id, package.CurrentRevision) is PackageRevisionRecord revision
			&& JsonSerializer.Deserialize<PackageRevisionSnapshot>(revision.ManifestSnapshotJson, SnapshotJson) is { } snapshot
				? snapshot.Objects.ToDictionary(o => o.Ref, o => o.Objid, StringComparer.Ordinal)
				: new Dictionary<string, string>();
}
