using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// What format 1.26 asks of a plan and an apply: one <c>kind: wiki</c> package per game, and the members of private
/// package pages, whose refs resolve to characters and whose roles must exist.
/// </summary>
public partial class PackageInstallService
{
	/// <summary>
	/// The issues that stop <paramref name="manifest"/> from applying: another installed wiki package, when this is
	/// one, and a <c>role:</c> member naming a role the game does not have and the package does not declare.
	/// </summary>
	private async Task<IReadOnlyList<PackageManifestIssue>> CheckWikiKindAsync(PackageManifest manifest, CancellationToken cancellationToken)
	{
		var issues = new List<PackageManifestIssue>();
		if (manifest.Kind == PackageKind.Wiki
			&& (await registry.GetInstalledPackagesAsync()).FirstOrDefault(p => p.Kind == PackageKind.Wiki && p.Id != manifest.Name)
				is { } other)
		{
			issues.Add(PackageManifestIssue.Error("kind",
				$"The {other.Id} package is already this game's wiki, and a game has one. Uninstall {other.Id} first to switch."));
		}

		var declared = manifest.Declared.Roles.Select(role => role.Slug).ToHashSet(StringComparer.Ordinal);
		foreach (var page in manifest.WikiPages.Where(page => page.Private is not null))
		{
			foreach (var (principal, _) in page.Members.Select(PackageWikiMembers.Split).Where(entry => PackageWikiMembers.IsRole(entry.Principal)))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var slug = principal["role:".Length..];
				if (!declared.Contains(slug) && await Roles.GetRoleAsync(slug) is not SharpRole)
				{
					issues.Add(PackageManifestIssue.Error($"wiki {page.Label}",
						$"Member role:{slug} is not a role the game has, and the package does not declare it."));
				}
			}
		}

		return issues;
	}

	/// <summary>
	/// <paramref name="manifest"/> with each private page's member refs resolved to the characters they name through
	/// <paramref name="resolve"/>. A ref that resolves to nothing stays as it is: the plan shows it, and the apply
	/// refuses it.
	/// </summary>
	private static PackageManifest ResolveWikiMembers(PackageManifest manifest, Func<PackageRef, string?> resolve)
	{
		if (!manifest.WikiPages.Any(page => page.Private is not null))
		{
			return manifest;
		}

		string Resolve(string entry)
		{
			var (principal, level) = PackageWikiMembers.Split(entry);
			return !PackageWikiMembers.IsRole(principal) && PackageRefScanner.ParseSingle(principal) is { } reference
				&& resolve(reference) is { Length: > 0 } objid
					? $"{objid}/{level}"
					: entry;
		}

		return manifest with
		{
			Wiki = manifest.WikiPages
				.Select(page => page.Private is { } isPrivate ? page with { ResolvedMembers = isPrivate.Entries.Select(Resolve).ToList() } : page)
				.ToList()
		};
	}

	/// <summary>A ref as the plan can resolve it, before the apply has created this package's objects.</summary>
	private static string? PlanResolve(PackagePlanInputs inputs, PackageChangeset changeset, PackageRef reference) => reference switch
	{
		{ Kind: PackageRefKind.Internal, Package: not null } =>
			inputs.CrossPackageObjids.GetValueOrDefault($"{reference.Package}/{reference.Name}"),
		{ Kind: PackageRefKind.Internal } => changeset.Objects.FirstOrDefault(o => o.Ref == reference.Name)?.Objid,
		{ Kind: PackageRefKind.WellKnown } => inputs.WellKnownObjids.GetValueOrDefault(reference.Name),
		_ => null
	};
}
