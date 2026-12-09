using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;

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
}
