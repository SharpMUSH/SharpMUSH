using SharpMUSH.Library.Models;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Library.Services;

/// <summary>
/// What format 1.26 asks of a plan and an apply: one <c>kind: wiki</c> package per game, and the members of private
/// package pages, whose refs resolve to characters and whose roles must exist.
/// </summary>
public partial class PackageInstallService
{
	/// <summary>
	/// The issues that stop <paramref name="manifest"/> from applying: another installed wiki package, when this is
	/// one, and a <c>role:</c> member naming a role the game does not have, or that dropping it from this version
	/// removes, and the package does not declare.
	/// </summary>
	private async Task<IReadOnlyList<PackageManifestIssue>> CheckWikiKindAsync(PackageManifest manifest,
		IReadOnlyList<PackageDeclarationChange> declarations, CancellationToken cancellationToken)
	{
		// A role the previous version declared and this one drops is removed before the pages are written.
		var removed = declarations
			.Where(change => change is { Kind: PackageDeclarationKind.Role, Action: PackageDeclarationAction.Remove })
			.Select(change => change.Name)
			.ToHashSet(StringComparer.Ordinal);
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
				if (!declared.Contains(slug) && (removed.Contains(slug) || await Roles.GetRoleAsync(slug) is not SharpRole))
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

	/// <summary>
	/// Why the apply cannot write <paramref name="pages"/>' members, or null: every member that is not a role must have
	/// resolved to a character, and a private page's lead must be one, so a page declared private is never written
	/// without its members.
	/// </summary>
	private async Task<Error<string>?> CheckResolvedMembersAsync(IReadOnlyList<PackageWikiPageSpec> pages, CancellationToken cancellationToken)
	{
		foreach (var page in pages.Where(page => page.Private is not null))
		{
			var entries = page.ResolvedMembers ?? page.Private!.Entries;
			for (var index = 0; index < entries.Count; index++)
			{
				var (principal, _) = PackageWikiMembers.Split(entries[index]);
				if (PackageWikiMembers.IsRole(principal)) continue;
				var written = index == 0 ? page.Private!.Lead : PackageWikiMembers.Split(page.Private!.Members[index - 1]).Principal;
				if (ObjidPattern().Match(principal) is not { Success: true, Index: 0 } match || match.Length != principal.Length
					|| !await IsCharacterAsync(principal, cancellationToken))
				{
					return new Error<string>(index == 0
						? $"Wiki page {page.Label}: its lead {written} does not name a character."
						: $"Wiki page {page.Label}: member {written} does not name a character.");
				}
			}
		}

		return null;
	}

	private async Task<bool> IsCharacterAsync(string objid, CancellationToken cancellationToken)
	{
		var dbref = DBRef.Parse(objid);
		return await mediator.Send(new GetObjectNodeQuery(dbref), cancellationToken) is AnySharpObject node
			&& node.IsPlayer && node.Object().DBRef == dbref;
	}

	/// <summary>A ref as the plan can resolve it, before the apply has created this package's objects.</summary>
	private static string? PlanResolve(PackageManifest manifest, PackagePlanInputs inputs, PackageChangeset changeset, PackageRef reference)
		=> reference switch
		{
			{ Kind: PackageRefKind.Configure } => ResolveConfigure(manifest, inputs.ConfigureAnswers, reference.Name),
			{ Kind: PackageRefKind.Internal, Package: not null } =>
				inputs.CrossPackageObjids.GetValueOrDefault($"{reference.Package}/{reference.Name}"),
			{ Kind: PackageRefKind.Internal } => changeset.Objects.FirstOrDefault(o => o.Ref == reference.Name)?.Objid,
			{ Kind: PackageRefKind.WellKnown } => inputs.WellKnownObjids.GetValueOrDefault(reference.Name),
			_ => null
		};

	/// <summary>
	/// <paramref name="changes"/> with each character a member line names by objid shown as its name and dbref, so the
	/// review screen reads <c>Package Manager(#7)/lead</c> rather than an objid.
	/// </summary>
	private async Task<IReadOnlyList<PackageWikiChange>> NameMembersAsync(IReadOnlyList<PackageWikiChange> changes,
		CancellationToken cancellationToken)
	{
		var names = new Dictionary<string, string>(StringComparer.Ordinal);
		var named = new List<PackageWikiChange>(changes.Count);
		foreach (var change in changes)
		{
			if (change.Changes is not { } lines || !lines.Any(IsMemberLine))
			{
				named.Add(change);
				continue;
			}

			var shown = new List<string>(lines.Count);
			foreach (var line in lines)
			{
				shown.Add(IsMemberLine(line) ? await NameObjidsAsync(line, names, cancellationToken) : line);
			}

			named.Add(change with { Changes = shown });
		}

		return named;

		static bool IsMemberLine(string line) => line.StartsWith("private: ", StringComparison.Ordinal)
			|| line.StartsWith("members: ", StringComparison.Ordinal);
	}

	private async Task<string> NameObjidsAsync(string line, Dictionary<string, string> names, CancellationToken cancellationToken)
	{
		foreach (var objid in ObjidPattern().Matches(line).Select(match => match.Value).Distinct(StringComparer.Ordinal).ToList())
		{
			if (!names.TryGetValue(objid, out var name))
			{
				var number = int.Parse(objid[1..objid.IndexOf(':')], System.Globalization.CultureInfo.InvariantCulture);
				name = await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), cancellationToken) is AnySharpObject node
					? $"{node.Object().Name}(#{number})"
					: objid;
				names[objid] = name;
			}

			line = line.Replace(objid, name, StringComparison.Ordinal);
		}

		return line;
	}

	[System.Text.RegularExpressions.GeneratedRegex(@"#\d+:\d+")]
	private static partial System.Text.RegularExpressions.Regex ObjidPattern();
}
