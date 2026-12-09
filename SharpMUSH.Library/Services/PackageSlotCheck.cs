using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The slots the engine declares for plugins (<c>engine.*</c>): its C# hooks, each filled by classes that implement
/// the hook's interface. Their <see cref="PackageSlotSpec.Since"/> is a plugin contract version.
/// </summary>
public static class EngineSlots
{
	public static IReadOnlyList<PackageSlotSpec> All { get; } =
	[
		new("command", PackageSlotKind.Pipeline, PackageSlotForm.Type, new PackageVersion(4, 0, 0),
			"Runs around every command: before (return false to stop it), override (return a result to answer it), after.",
			Interface: "SharpMUSH.Library.Plugins.ICommandInterceptor"),
		new("connection", PackageSlotKind.Listener, PackageSlotForm.Type, new PackageVersion(4, 0, 0),
			"Told when a connection opens, logs in to a player, and closes.",
			Interface: "SharpMUSH.Library.Plugins.IConnectionHook"),
		new("object", PackageSlotKind.Listener, PackageSlotForm.Type, new PackageVersion(4, 0, 0),
			"Told when an object is created, and before it is destroyed.",
			Interface: "SharpMUSH.Library.Plugins.IObjectLifecycleHook")
	];
}

/// <summary>
/// Checks what a package declares and fills against the packages around it, before anything is written: every
/// contribution's slot exists in the host as it will be and takes the contribution's form; an exclusive or feed slot
/// has one contributor; the <c>after</c>/<c>before</c> links of a slot's contributors make no loop; and no slot that
/// another package fills is dropped or changed under it.
/// </summary>
public static class PackageSlotCheck
{
	/// <summary>What the check reads of a package: its id, version, its slots and contributions.</summary>
	public sealed record Member(string Id, string Version,
		IReadOnlyList<PackageSlotSpec> Slots, IReadOnlyList<PackageContributionSpec> Contributions);

	public static Member Of(PackageManifest manifest)
		=> new(manifest.Name, manifest.Version.ToString(), manifest.DeclaredSlots, manifest.Contributions);

	public static Member Of(InstalledPackageRecord installed)
		=> new(installed.Id, installed.Version, installed.Slots ?? [], installed.Contributions ?? []);

	/// <summary>
	/// The packages whose slots <paramref name="manifest"/> fills, other than its own and the engine's: each is a
	/// dependency the manifest implies, whatever its <c>depends:</c> says.
	/// </summary>
	public static IReadOnlyList<string> ImpliedHosts(PackageManifest manifest)
		=> manifest.Contributions.Select(c => c.Host)
			.Where(host => host != manifest.Name && host != PackageSlotNames.Engine)
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();

	/// <summary>
	/// The dependencies to record for <paramref name="manifest"/>: what <c>depends:</c> names, and each implied host it
	/// does not name, at any version (the slot check holds the host to a version that has the slot).
	/// </summary>
	public static IReadOnlyList<PackageDependencySpec> EffectiveDependencies(PackageManifest manifest)
		=> manifest.Dependencies
			.Concat(ImpliedHosts(manifest)
				.Where(host => manifest.Dependencies.All(d => d.PackageId != host))
				.Select(host => new PackageDependencySpec(host, VersionConstraint.Any)))
			.ToList();

	/// <summary>
	/// What applying <paramref name="next"/> does to slots, given what it was (<paramref name="previous"/>, null for a
	/// first install) and the other packages as they will be after the apply (<paramref name="others"/>).
	/// </summary>
	public static IReadOnlyList<PackageSlotChange> Plan(Member next, Member? previous, IReadOnlyList<Member> others)
	{
		var changes = new List<PackageSlotChange>();
		var fillers = others.SelectMany(o => o.Contributions.Select(c => (Package: o.Id, Contribution: c))).ToList();

		foreach (var slot in next.Slots)
		{
			var name = $"{next.Id}.{slot.Name}";
			var was = previous?.Slots.FirstOrDefault(s => s.Name == slot.Name);
			var filledBy = FilledBy(name);
			changes.Add(was switch
			{
				null => new(name, false, PackageSlotAction.Add),
				_ when Reshaped(was, slot) && filledBy.Count > 0 => new(name, false, PackageSlotAction.Blocked,
					$"It changes what the slot is or takes, and {Join(filledBy)} fill{(filledBy.Count == 1 ? "s" : "")} it."),
				_ when was == slot => new(name, false, PackageSlotAction.Keep),
				_ => new(name, false, PackageSlotAction.Change)
			});
		}

		foreach (var dropped in previous?.Slots.Where(s => next.Slots.All(n => n.Name != s.Name)) ?? [])
		{
			var name = $"{next.Id}.{dropped.Name}";
			var filledBy = FilledBy(name);
			changes.Add(filledBy.Count > 0
				? new(name, false, PackageSlotAction.Blocked,
					$"This version drops the slot, and {Join(filledBy)} fill{(filledBy.Count == 1 ? "s" : "")} it.")
				: new(name, false, PackageSlotAction.Remove));
		}

		foreach (var contribution in next.Contributions)
		{
			var was = previous?.Contributions.FirstOrDefault(c => c.Slot == contribution.Slot);
			var refused = Refusal(contribution);
			changes.Add(refused is not null ? new(contribution.Slot, true, PackageSlotAction.Blocked, refused)
				: was is null ? new(contribution.Slot, true, PackageSlotAction.Add)
				: Same(was, contribution) ? new(contribution.Slot, true, PackageSlotAction.Keep)
				: new(contribution.Slot, true, PackageSlotAction.Change));
		}

		changes.AddRange((previous?.Contributions ?? [])
			.Where(was => next.Contributions.All(c => c.Slot != was.Slot))
			.Select(was => new PackageSlotChange(was.Slot, true, PackageSlotAction.Remove)));
		return changes;

		List<string> FilledBy(string slot) => fillers.Where(f => f.Contribution.Slot == slot).Select(f => f.Package).ToList();

		string? Refusal(PackageContributionSpec contribution)
		{
			var host = contribution.Host;
			var slotName = contribution.Slot[(host.Length + 1)..];
			var hostSlots = host == PackageSlotNames.Engine ? EngineSlots.All
				: host == next.Id ? next.Slots
				: others.FirstOrDefault(o => o.Id == host)?.Slots;
			if (hostSlots is null)
			{
				return $"It needs the {host} package.";
			}

			if (hostSlots.FirstOrDefault(s => s.Name == slotName) is not { } slot)
			{
				return host == PackageSlotNames.Engine
					? $"This server has no slot {contribution.Slot}."
					: $"{host} {others.FirstOrDefault(o => o.Id == host)?.Version ?? next.Version} has no slot {slotName}.";
			}

			if (slot.Accepts != contribution.Form)
			{
				return slot.Accepts == PackageSlotForm.Type
					? $"{contribution.Slot} takes a plugin's classes."
					: $"{contribution.Slot} takes attributes on a softcode package's objects.";
			}

			// replaces: retires nothing at apply, so the package it names still fills the slot until it is uninstalled.
			var rivals = fillers.Where(f => f.Contribution.Slot == contribution.Slot)
				.Select(f => f.Package).ToList();
			if (slot.Kind is PackageSlotKind.Exclusive or PackageSlotKind.Feed && rivals.Count > 0)
			{
				return $"{contribution.Slot} has one owner, and {Join(rivals)} fill{(rivals.Count == 1 ? "s" : "")} it.";
			}

			return OrderingLoop(next.Id, contribution,
				fillers.Where(f => f.Contribution.Slot == contribution.Slot).ToList()) is { } loop
				? $"Its order makes a loop: {LoopText(loop)}."
				: null;
		}
	}

	/// <summary>
	/// A loop in the <c>after</c>/<c>before</c> links among a slot's contributors, or null for none. A link to a package
	/// that does not fill the slot orders nothing.
	/// </summary>
	public static IReadOnlyList<string>? OrderingLoop(string package, PackageContributionSpec contribution,
		IReadOnlyList<(string Package, PackageContributionSpec Contribution)> others)
		=> OrderOf(others.Where(o => o.Package != package).Append((Package: package, Contribution: contribution)).ToList())
			.Cycles.FirstOrDefault(cycle => cycle.Contains(package, StringComparer.Ordinal)) is { } cycle
			? StartingAt(cycle, package)
			: null;

	/// <summary>The same loop read from <paramref name="package"/>, the one being installed, round to it again.</summary>
	private static IReadOnlyList<string> StartingAt(IReadOnlyList<string> cycle, string package)
	{
		var ring = cycle[0] == cycle[^1] ? cycle.Take(cycle.Count - 1).ToList() : cycle.ToList();
		var start = ring.IndexOf(package);
		return [.. ring.Skip(start), .. ring.Take(start), package];
	}

	/// <summary>
	/// A slot's contributors in the order they run: each after the packages its <c>after</c> names and before those its
	/// <c>before</c> names, ties by package id. The install checks keep the links free of loops.
	/// </summary>
	public static IReadOnlyList<(string Package, PackageContributionSpec Contribution)> Ordered(
		IReadOnlyList<(string Package, PackageContributionSpec Contribution)> fillers)
	{
		var byPackage = fillers.ToDictionary(f => f.Package, StringComparer.Ordinal);
		return OrderOf(fillers).Ordered.Select(id => byPackage[id]).ToList();
	}

	private static PackageDependencyOrder OrderOf(IReadOnlyList<(string Package, PackageContributionSpec Contribution)> all)
	{
		var first = all.ToDictionary(c => c.Package, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
		foreach (var (id, filled) in all)
		{
			foreach (var earlier in filled.After.Where(first.ContainsKey))
			{
				first[id].Add(earlier);
			}

			foreach (var later in filled.Before.Where(first.ContainsKey))
			{
				first[later].Add(id);
			}
		}

		return PackageDependencyOrder.For(first.Keys.Order(StringComparer.Ordinal), id => first[id].Order(StringComparer.Ordinal));
	}

	/// <summary>Reads an ordering loop out link by link: "a runs after b, b after c and c after a".</summary>
	private static string LoopText(IReadOnlyList<string> loop) => LoopText(loop, "runs after", "after");

	/// <summary>
	/// Reads a loop (its first id repeated at the end) out link by link, the first link with <paramref name="firstVerb"/>
	/// and the rest with <paramref name="verb"/>: "a needs b, b needs c and c needs a".
	/// </summary>
	public static string LoopText(IReadOnlyList<string> loop, string firstVerb, string verb)
		=> Join(loop.Zip(loop.Skip(1), (from, to) => (from, to))
			.Select((link, at) => $"{link.from} {(at == 0 ? firstVerb : verb)} {link.to}").ToList());

	private static bool Reshaped(PackageSlotSpec was, PackageSlotSpec now)
		=> was.Kind != now.Kind || was.Accepts != now.Accepts || was.Interface != now.Interface;

	private static bool Same(PackageContributionSpec was, PackageContributionSpec now)
		=> was.Slot == now.Slot && was.Form == now.Form && was.Ref == now.Ref && was.Attribute == now.Attribute
			&& was.TypeName == now.TypeName && was.After.SequenceEqual(now.After) && was.Before.SequenceEqual(now.Before);

	private static string Join(IReadOnlyList<string> ids) => ids.Count switch
	{
		1 => ids[0],
		2 => $"{ids[0]} and {ids[1]}",
		_ => $"{string.Join(", ", ids.Take(ids.Count - 1))} and {ids[^1]}"
	};
}
