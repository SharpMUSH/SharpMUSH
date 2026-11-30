using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The roles a package's object structure holds. A WIZARD or ROYALTY flag is a role (<see cref="RoleFlags"/>), so the
/// installer tracks it with the object's other roles rather than with its flags: a package that moves from
/// <c>flags: [WIZARD]</c> to <c>privilege: admin</c> then reads as the same role, not as a flag removed and a role added.
/// </summary>
internal static class PackageStructureRoles
{
	/// <summary><paramref name="flags"/> without the role-backed ones, and the roles those stand for.</summary>
	public static (IReadOnlyList<string> Flags, IReadOnlyList<string> Roles) Split(IEnumerable<string> flags)
	{
		var plain = new List<string>();
		var roles = new List<string>();
		foreach (var flag in flags)
		{
			if (RoleFlags.Find(flag) is { } roleFlag) roles.Add(roleFlag.Role);
			else plain.Add(flag);
		}

		return (plain, roles);
	}

	/// <summary>The roles the manifest gives <paramref name="spec"/> on a game using the staff roles <paramref name="set"/>.</summary>
	public static IReadOnlyList<string> Declared(PackageObjectSpec spec, string set)
		=> Union(Split(spec.Flags).Roles, spec.Privilege is { } privilege ? [PackagePrivileges.RoleFor(privilege, set)] : []);

	/// <summary><paramref name="baseline"/> with its role-backed flags moved to <see cref="PackageStructureBaseline.Roles"/>.</summary>
	public static PackageStructureBaseline Fold(PackageStructureBaseline baseline)
	{
		var (flags, roles) = Split(baseline.Flags);
		return baseline with { Flags = flags, Roles = Union(baseline.Roles, roles) };
	}

	/// <summary><paramref name="snapshot"/> with its role-backed flags moved to its roles.</summary>
	public static PackageRevisionSnapshotStructure Fold(PackageRevisionSnapshotStructure snapshot)
	{
		var (flags, roles) = Split(snapshot.Flags);
		return snapshot with { Flags = flags, Roles = Union(snapshot.Roles, roles) };
	}

	private static IReadOnlyList<string> Union(IEnumerable<string> first, IEnumerable<string> second)
		=> [.. first.Concat(second).Select(role => role.ToLowerInvariant()).Distinct(StringComparer.Ordinal)];
}
