using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

public static partial class PackageDeclarationPlanner
{
	/// <summary>
	/// Plans the <c>grants:</c> block (format 1.15): each grant allows the permission on a role that leaves it unset. A
	/// role that already allows or denies it is left alone and the grant is not the package's; one the package allowed
	/// and the game has since cleared stays cleared. A grant the package drops is cleared where the role still allows it.
	/// The edited roles join <paramref name="roleWrites"/>, so a permission the package drops in the same apply is judged
	/// against the roles as they will stand.
	/// <para>A grant may be a pattern (format 1.37), such as <c>group.*</c>. One that would reach a permission another
	/// package declares is blocked when it is first made.</para>
	/// <para>On a game with RhostMUSH's staff levels, a grant on a system role goes to the level that has that role's
	/// permissions too (<see cref="BuiltInRoles.StaffRoleBehind"/>), as long as the system role allows it: what a package
	/// gives wizards, immortals have.</para>
	/// </summary>
	/// <returns>The grants the package owns afterwards.</returns>
	private static List<PackageGrantSpec> PlanGrants(PackageDeclarations declared, PackageDeclarations owned,
		PackageDeclarationLiveState live, IReadOnlySet<string> usable, List<SharpRole> roleWrites,
		List<PackageDeclarationChange> changes, long now)
	{
		var edited = new Dictionary<string, SharpRole>(StringComparer.Ordinal);
		SharpRole Edit(SharpRole role)
		{
			if (!edited.TryGetValue(role.Slug, out var copy))
			{
				copy = edited[role.Slug] = Copy(role, now);
			}

			return copy;
		}

		var ownedGrants = new List<PackageGrantSpec>();
		void PlanGrant(PackageGrantSpec grant)
		{
			var name = $"{grant.Role}: {grant.Permission}";
			var baseline = owned.RoleGrants.Contains(grant);
			if (live.Roles.FirstOrDefault(r => r.Slug == grant.Role) is not { } role)
			{
				changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.Blocked,
					$"There is no role named {grant.Role}. Create it first with @role/create."));
				return;
			}

			var pattern = CustomPermissions.IsValidPattern(grant.Permission);
			if (pattern && !baseline && declared.RoleGrants.Contains(grant) && OwnerUnder(grant.Permission, live) is (var taken, var owner))
			{
				changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.Blocked,
					$"It would also allow {taken}, which belongs to the {owner} package."));
				return;
			}

			if (!pattern && !usable.Contains(grant.Permission))
			{
				changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.Blocked,
					$"No permission named {grant.Permission}."));
				return;
			}

			switch (role.Permissions.GetValueOrDefault(grant.Permission, PermissionState.Inherit), baseline)
			{
				case (PermissionState.Inherit, false):
					Edit(role).Permissions[grant.Permission] = PermissionState.Allow;
					ownedGrants.Add(grant);
					changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.Create, pattern
						? $"The {role.Name} role allows every custom permission whose name starts with {grant.Permission[..^1]}, those defined later too."
						: $"The {role.Name} role allows it."));
					break;
				case (PermissionState.Inherit, true):
					ownedGrants.Add(grant);
					changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.NoChange,
						"The game cleared it, so it stays cleared."));
					break;
				case (PermissionState.Allow, true):
					ownedGrants.Add(grant);
					changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.NoChange));
					break;
				case (var state, _):
					changes.Add(new(PackageDeclarationKind.Grant, name, PackageDeclarationAction.Existing,
						$"The {role.Name} role already {(state == PermissionState.Allow ? "allows" : "denies")} it; it is left as it is."));
					break;
			}
		}

		foreach (var grant in declared.RoleGrants) PlanGrant(grant);

		var levels = LevelGrants(declared, owned, live, usable, role => edited.GetValueOrDefault(role.Slug, role));
		foreach (var grant in levels) PlanGrant(grant);

		foreach (var grant in owned.RoleGrants.Where(g => !declared.RoleGrants.Contains(g) && !levels.Contains(g)))
		{
			if (live.Roles.FirstOrDefault(r => r.Slug == grant.Role) is { } role
				&& role.Permissions.GetValueOrDefault(grant.Permission, PermissionState.Inherit) == PermissionState.Allow)
			{
				Edit(role).Permissions.Remove(grant.Permission);
				changes.Add(new(PackageDeclarationKind.Grant, $"{grant.Role}: {grant.Permission}", PackageDeclarationAction.Remove,
					$"The {role.Name} role no longer allows it."));
			}
		}

		roleWrites.AddRange(edited.Values);
		return ownedGrants;
	}

	/// <summary>A permission another package declares that <paramref name="pattern"/> covers, and that package, or null.</summary>
	private static (string Permission, string Package)? OwnerUnder(string pattern, PackageDeclarationLiveState live)
	{
		foreach (var ((kind, name), package) in live.OtherOwners)
			if (kind == PackageDeclarationKind.Permission && CustomPermissions.Covers(pattern, name)) return (name, package);
		return null;
	}

	/// <summary>
	/// The declared grants as they fall on the RhostMUSH levels the game has. One the package already made stays its own
	/// even where the system role no longer allows it, so that change is the game's to make on each role.
	/// </summary>
	private static List<PackageGrantSpec> LevelGrants(PackageDeclarations declared, PackageDeclarations owned,
		PackageDeclarationLiveState live, IReadOnlySet<string> usable, Func<SharpRole, SharpRole> planned)
		=> [.. from level in live.Roles
			let behind = live.Roles.FirstOrDefault(role => role.Slug == BuiltInRoles.StaffRoleBehind(level.Slug))
			where behind is not null
			from grant in declared.RoleGrants
			where grant.Role == behind.Slug && (usable.Contains(grant.Permission) || CustomPermissions.IsValidPattern(grant.Permission))
			let onLevel = new PackageGrantSpec(level.Slug, grant.Permission)
			where !declared.RoleGrants.Contains(onLevel)
				&& (owned.RoleGrants.Contains(onLevel)
					|| planned(behind).Permissions.GetValueOrDefault(grant.Permission, PermissionState.Inherit) == PermissionState.Allow)
			select onLevel];

	/// <summary>A copy of <paramref name="role"/> with its own permissions to edit.</summary>
	private static SharpRole Copy(SharpRole role, long now) => new()
	{
		Id = role.Id,
		Slug = role.Slug,
		Name = role.Name,
		Category = role.Category,
		Color = role.Color,
		Priority = role.Priority,
		IsSystem = role.IsSystem,
		Permissions = new Dictionary<string, PermissionState>(role.Permissions, StringComparer.Ordinal),
		Limits = role.Limits,
		CreatedAt = role.CreatedAt,
		UpdatedAt = now
	};
}
