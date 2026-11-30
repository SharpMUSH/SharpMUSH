using System.Text.Json;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Re-resolves each package object's <c>privilege:</c> when the game's staff roles change, and the HTTP and event
/// handlers with them: a handler at the top staff level is an admin object as the packages built on it are, so it
/// keeps the reach to <c>@force</c> them.
/// </summary>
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

		var handlers = await AdminHandlersAsync(cancellationToken);
		if (stale.Count == 0 && handlers.Count == 0)
		{
			return notes;
		}

		var set = await StaffLevels.CurrentSetAsync(mediator, Roles, cancellationToken);
		var known = (await Roles.GetRolesAsync(cancellationToken)).Select(role => role.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
		await using var writes = await BeginWritesAsync(cancellationToken);
		var changed = await ReconcileHandlersAsync(writes, handlers, set, known, notes, cancellationToken);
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

			// Without the role to move to, the object keeps the one it has until the game makes it.
			if (RoleFlags.ForRole(want) is null && !known.Contains(want))
			{
				notes.Add($"{record.PackageId} {record.Objid}: role '{want}' skipped (the game has no such role).");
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

	/// <summary>The configured handlers holding the top staff role of either set, with the roles they hold.</summary>
	private async Task<List<(AnySharpObject Node, List<string> Roles)>> AdminHandlersAsync(CancellationToken cancellationToken)
	{
		var database = configuration.CurrentValue.Database;
		var admin = PackagePrivileges.RolesOf(PackagePrivilege.Admin);
		var handlers = new List<(AnySharpObject, List<string>)>();
		foreach (var number in new[] { database.HttpHandler, database.EventHandler }.OfType<uint>().Where(number => number != 0).Distinct())
		{
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef((int)number)), cancellationToken) is not AnySharpObject node)
			{
				continue;
			}

			var roles = (await node.Object().Grants.WithCancellation(cancellationToken)).Roles
				.Where(held => held.Source == RoleSource.Object)
				.Select(held => held.Role.Slug)
				.ToList();
			if (roles.Any(role => admin.Contains(role, StringComparer.OrdinalIgnoreCase)))
			{
				handlers.Add((node, roles));
			}
		}

		return handlers;
	}

	private async Task<bool> ReconcileHandlersAsync(PackageWriteTransaction writes,
		List<(AnySharpObject Node, List<string> Roles)> handlers, string set, HashSet<string> known, List<string> notes,
		CancellationToken cancellationToken)
	{
		var changed = false;
		var want = PackagePrivileges.RoleFor(PackagePrivilege.Admin, set);
		foreach (var (node, roles) in handlers)
		{
			var target = $"#{node.Object().Key}";
			var drop = roles.Where(role => PackagePrivileges.RolesOf(PackagePrivilege.Admin).Contains(role, StringComparer.OrdinalIgnoreCase)
				&& !string.Equals(role, want, StringComparison.OrdinalIgnoreCase)).ToList();
			if (drop.Count == 0 || (RoleFlags.ForRole(want) is null && !known.Contains(want)))
			{
				continue;
			}

			await ApplyRoleChangeAsync(writes, node, HandlerRoleChange(target, want, PackageStructureAction.Add), true, notes, cancellationToken);
			foreach (var role in drop)
			{
				await ApplyRoleChangeAsync(writes, node, HandlerRoleChange(target, role, PackageStructureAction.Remove), false, notes, cancellationToken);
			}

			notes.Add($"Handler {target}: admin is now the {want} role.");
			changed = true;
		}

		return changed;
	}

	private static PackageStructureChange HandlerRoleChange(string target, string role, PackageStructureAction action)
		=> new(target, target, PackageStructureKind.ObjectRole, role, action) { Privilege = PackagePrivilege.Admin };

	private static PackageStructureChange RoleChange(ManagedStructureRecord record, string role, PackagePrivilege privilege,
		PackageStructureAction action)
		=> new(record.Objid, record.Objid, PackageStructureKind.ObjectRole, role, action) { Privilege = privilege };
}
