using System.Text.Json;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>Re-resolves each package object's <c>privilege:</c> when the game's staff roles change.</summary>
public partial class PackageInstallService : IPackagePrivilegeService
{
	public Task<IReadOnlyList<string>> ReconcilePrivilegesAsync(CancellationToken cancellationToken = default)
		=> gate.RunAsync(() => ReconcilePrivilegesExclusiveAsync(cancellationToken), cancellationToken);

	private async Task<IReadOnlyList<string>> ReconcilePrivilegesExclusiveAsync(CancellationToken cancellationToken)
	{
		var notes = new List<string>();
		var stale = new List<(ManagedStructureRecord Record, PackageStructureBaseline Baseline, PackagePrivilege Privilege)>();
		foreach (var package in await registry.GetInstalledPackagesAsync())
		{
			foreach (var record in await registry.GetManagedStructuresAsync(package.Id))
			{
				if (JsonSerializer.Deserialize<PackageStructureBaseline>(record.StructureJson, SnapshotJson) is { Privilege: { } privilege } baseline)
				{
					stale.Add((record, PackageStructureRoles.Fold(baseline), privilege));
				}
			}
		}

		if (stale.Count == 0)
		{
			return notes;
		}

		var set = await StaffLevels.CurrentSetAsync(mediator, Roles, cancellationToken);
		await using var writes = await BeginWritesAsync(cancellationToken);
		var changed = false;
		foreach (var (record, baseline, privilege) in stale)
		{
			var want = PackagePrivileges.RoleFor(privilege, set);
			var drop = baseline.Roles
				.Where(role => PackagePrivileges.RolesOf(privilege).Contains(role, StringComparer.OrdinalIgnoreCase)
					&& !string.Equals(role, want, StringComparison.OrdinalIgnoreCase))
				.ToList();
			if (drop.Count == 0 && baseline.Roles.Contains(want, StringComparer.OrdinalIgnoreCase))
			{
				continue;
			}

			if (await GetKnownAsync(record.Objid, cancellationToken) is not { } node)
			{
				notes.Add($"{record.PackageId} {record.Objid}: skipped, the object no longer exists.");
				continue;
			}

			foreach (var role in drop)
			{
				await ApplyRoleChangeAsync(writes, node, RoleChange(record, role, privilege, PackageStructureAction.Remove), false, notes, cancellationToken);
			}

			await ApplyRoleChangeAsync(writes, node, RoleChange(record, want, privilege, PackageStructureAction.Add), true, notes, cancellationToken);
			notes.Add($"{record.PackageId} {record.Objid}: {PackagePrivileges.Name(privilege)} is now the {want} role.");

			var resolved = baseline with { Roles = [.. baseline.Roles.Except(drop, StringComparer.OrdinalIgnoreCase).Append(want).Distinct(StringComparer.OrdinalIgnoreCase)] };
			await writes.UpsertManagedStructureAsync(record with { StructureJson = JsonSerializer.Serialize(resolved, SnapshotJson) });
			changed = true;
		}

		if (changed)
		{
			writes.Commit();
		}

		return notes;
	}

	private static PackageStructureChange RoleChange(ManagedStructureRecord record, string role, PackagePrivilege privilege,
		PackageStructureAction action)
		=> new(record.Objid, record.Objid, PackageStructureKind.ObjectRole, role, action) { Privilege = privilege };
}
