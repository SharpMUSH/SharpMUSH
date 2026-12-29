using System.Text.Json;
using SharpMUSH.Configuration.Options;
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
/// keeps the reach to <c>@force</c> them. The Package Manager moves the same way, since it writes the locks of the
/// objects it owns and must control the ones at the top staff level.
/// </summary>
public partial class PackageInstallService : IPackagePrivilegeService
{
	public Task<IReadOnlyList<string>> ReconcilePrivilegesAsync(CancellationToken cancellationToken = default)
		=> gate.RunAsync(() => ReconcilePrivilegesExclusiveAsync(cancellationToken), cancellationToken);

	private async Task<IReadOnlyList<string>> ReconcilePrivilegesExclusiveAsync(CancellationToken cancellationToken)
	{
		var notes = new List<string>();
		await ReconcileManagerAsync(notes, cancellationToken);
		await ReconcileLevelGrantsAsync(notes, cancellationToken);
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
		var changed = await ReconcileAdminObjectsAsync(writes, "Handler", handlers, set, known, notes, cancellationToken);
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

	/// <summary>
	/// Moves the Package Manager to the top staff role of the game's set when it holds the other set's. It has a
	/// transaction of its own, so the ones after it write with the new role.
	/// </summary>
	private async Task ReconcileManagerAsync(List<string> notes, CancellationToken cancellationToken)
	{
		var number = DatabaseOptions.PackageManagerOrSeeded(configuration.CurrentValue.Database.PackageManager);
		var manager = await AdminObjectsAsync([number], cancellationToken);
		if (manager.Count == 0)
		{
			return;
		}

		var set = await StaffLevels.CurrentSetAsync(mediator, Roles, cancellationToken);
		var want = PackagePrivileges.RoleFor(PackagePrivilege.Admin, set);
		if (manager[0].Roles.Contains(want, StringComparer.OrdinalIgnoreCase))
		{
			return;
		}

		var known = (await Roles.GetRolesAsync(cancellationToken)).Select(role => role.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
		await using var writes = await OpenWritesAsync(cancellationToken);
		if (await ReconcileAdminObjectsAsync(writes, "Package Manager", manager, set, known, notes, cancellationToken))
		{
			writes.Commit();
		}
	}

	/// <summary>
	/// Gives RhostMUSH's staff levels what installed packages granted the system roles behind them
	/// (<see cref="BuiltInRoles.StaffRoleBehind"/>), for a level the game made after the package was installed. A grant
	/// the package already made on a level, and the game has since cleared, stays cleared. A grant on a level the game no
	/// longer has is forgotten, so the level gets it again when it is made again.
	/// </summary>
	private async Task ReconcileLevelGrantsAsync(List<string> notes, CancellationToken cancellationToken)
	{
		var live = (await Roles.GetRolesAsync(cancellationToken)).Select(role => role.Slug).ToHashSet(StringComparer.Ordinal);
		var levels = live.Where(slug => BuiltInRoles.StaffRoleBehind(slug) is not null).ToList();
		foreach (var package in await registry.GetInstalledPackagesAsync())
		{
			if (package.Owned is not { } owned) continue;

			var kept = owned.RoleGrants
				.Where(grant => live.Contains(grant.Role) || BuiltInRoles.StaffRoleBehind(grant.Role) is null)
				.ToList();
			var missing = levels.Any(slug => kept.Any(grant => grant.Role == BuiltInRoles.StaffRoleBehind(slug)
				&& !kept.Contains(grant with { Role = slug })));
			if (!missing && kept.Count == owned.RoleGrants.Count) continue;

			await using var writes = await OpenWritesAsync(cancellationToken);
			if (missing)
			{
				// Only the grants, so nothing else the package declared is planned again.
				var grants = PackageDeclarations.None with { Grants = kept };
				if (await declarations.ApplyAsync(writes, package.Id, grants, grants, notes, cancellationToken) is not PackageDeclarations now)
				{
					continue;
				}

				kept = [.. now.RoleGrants];
			}

			if (kept.SequenceEqual(owned.RoleGrants)) continue;
			await writes.UpsertInstalledPackageAsync(package with { Owned = owned with { Grants = kept } });
			writes.Commit();
		}
	}

	/// <summary>The configured handlers holding the top staff role of either set, with the roles they hold.</summary>
	private Task<List<(AnySharpObject Node, List<string> Roles)>> AdminHandlersAsync(CancellationToken cancellationToken)
	{
		var database = configuration.CurrentValue.Database;
		return AdminObjectsAsync(new[] { database.HttpHandler, database.EventHandler }.OfType<uint>().Where(number => number != 0).Distinct(),
			cancellationToken);
	}

	/// <summary>Those of the objects holding the top staff role of either set, with the roles they hold.</summary>
	private async Task<List<(AnySharpObject Node, List<string> Roles)>> AdminObjectsAsync(IEnumerable<uint> numbers,
		CancellationToken cancellationToken)
	{
		var admin = PackagePrivileges.RolesOf(PackagePrivilege.Admin);
		var found = new List<(AnySharpObject, List<string>)>();
		foreach (var number in numbers)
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
				found.Add((node, roles));
			}
		}

		return found;
	}

	private async Task<bool> ReconcileAdminObjectsAsync(PackageWriteTransaction writes, string label,
		List<(AnySharpObject Node, List<string> Roles)> objects, string set, HashSet<string> known, List<string> notes,
		CancellationToken cancellationToken)
	{
		var changed = false;
		var want = PackagePrivileges.RoleFor(PackagePrivilege.Admin, set);
		foreach (var (node, roles) in objects)
		{
			var target = $"#{node.Object().Key}";
			var drop = roles.Where(role => PackagePrivileges.RolesOf(PackagePrivilege.Admin).Contains(role, StringComparer.OrdinalIgnoreCase)
				&& !string.Equals(role, want, StringComparison.OrdinalIgnoreCase)).ToList();
			if (drop.Count == 0 || (RoleFlags.ForRole(want) is null && !known.Contains(want)))
			{
				continue;
			}

			await ApplyRoleChangeAsync(writes, node, AdminRoleChange(target, want, PackageStructureAction.Add), true, notes, cancellationToken);
			foreach (var role in drop)
			{
				await ApplyRoleChangeAsync(writes, node, AdminRoleChange(target, role, PackageStructureAction.Remove), false, notes, cancellationToken);
			}

			notes.Add($"{label} {target}: admin is now the {want} role.");
			changed = true;
		}

		return changed;
	}

	private static PackageStructureChange AdminRoleChange(string target, string role, PackageStructureAction action)
		=> new(target, target, PackageStructureKind.ObjectRole, role, action) { Privilege = PackagePrivilege.Admin };

	private static PackageStructureChange RoleChange(ManagedStructureRecord record, string role, PackagePrivilege privilege,
		PackageStructureAction action)
		=> new(record.Objid, record.Objid, PackageStructureKind.ObjectRole, role, action) { Privilege = privilege };
}
