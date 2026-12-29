using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The slots the engine declares (<c>engine/*</c>): its C# hooks, each filled by a plugin's classes that implement the hook's
/// interface, and those an attribute of a softcode package fills. Their <see cref="PackageSlotSpec.Since"/> is a plugin contract version.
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
			Interface: "SharpMUSH.Library.Plugins.IObjectLifecycleHook"),
		new("map-view", PackageSlotKind.List, PackageSlotForm.Type, new PackageVersion(4, 2, 0),
			"Ways of drawing the World map, each offered beside the flat map at /map.",
			Interface: "SharpMUSH.Library.Plugins.IMapViewSource"),
		new("map-overlay", PackageSlotKind.List, PackageSlotForm.Type, new PackageVersion(4, 4, 0),
			"Things drawn on the flat World map at /map, over its rooms and places. A reader can hide each.",
			Interface: "SharpMUSH.Library.Plugins.IMapOverlaySource"),
		new("map-effect-kind", PackageSlotKind.List, PackageSlotForm.Type, new PackageVersion(4, 3, 0),
			"Kinds of map effect that a script of the plugin draws, over every view of a map with tile pictures.",
			Interface: "SharpMUSH.Library.Plugins.IMapEffectKindSource"),
		new("map-effect", PackageSlotKind.List, PackageSlotForm.Attribute, new PackageVersion(4, 3, 0),
			"Effects for maps with tile pictures, run for each viewer: %0 is the level and %1 the map. Give one effect as JSON, a list of them, or nothing."),
		new("time-of-day", PackageSlotKind.Exclusive, PackageSlotForm.Attribute, new PackageVersion(4, 3, 0),
			"The time of day in the game, in place of the real one: what timeofday() returns in a room without an ICTIME. %0 is the room and %1 the moment, in seconds. Give HH:MM, or nothing for the real time."),
		new("map-mark", PackageSlotKind.List, PackageSlotForm.Attribute, new PackageVersion(4, 3, 0),
			"Signs on the rooms of World maps, run for each viewer: %0 is the map. Give a JSON list of objects with room and label, and icon, tone and link if wanted, or nothing.")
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
			var name = PackageSlotNames.Full(next.Id, slot.Name);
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

		var droppedSlots = previous?.Slots
			.Where(s => next.Slots.All(n => n.Name != s.Name))
			.Select(s => PackageSlotNames.Full(next.Id, s.Name)) ?? [];
		foreach (var name in droppedSlots)
		{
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
					? $"This server has no slot named '{contribution.Slot}'."
					: $"{host} {others.FirstOrDefault(o => o.Id == host)?.Version ?? next.Version} has no slot named '{slotName}'.";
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

			return null;
		}
	}

	/// <summary>
	/// A slot's fillers in the order they run. Each runs after every other filler it needs, through its dependencies
	/// or theirs; that much is fixed. The rest is the admin's: fillers keep their places in <paramref name="preferred"/>
	/// (the order the slot's list holds now, or the order the admin asked for), and one not in it goes last, ties by
	/// package id. A filler moves earlier than its place only to run after what it needs. The install checks keep the
	/// dependencies free of loops.
	/// </summary>
	public static IReadOnlyList<(string Package, PackageContributionSpec Contribution)> Ordered(
		IReadOnlyList<(string Package, PackageContributionSpec Contribution)> fillers, IReadOnlyList<string> preferred,
		Func<string, IEnumerable<string>> dependencies)
	{
		var byPackage = fillers.ToDictionary(f => f.Package, StringComparer.Ordinal);
		var needs = Needs([.. byPackage.Keys], dependencies);
		var start = preferred.Where(byPackage.ContainsKey).Distinct(StringComparer.Ordinal)
			.Concat(byPackage.Keys.Where(id => !preferred.Contains(id, StringComparer.Ordinal)).Order(StringComparer.Ordinal))
			.ToList();
		var rank = start.Select((id, at) => (id, at)).ToDictionary(p => p.id, p => p.at, StringComparer.Ordinal);
		return PackageDependencyOrder.For(start, id => needs[id].OrderBy(need => rank[need])).Ordered
			.Select(id => byPackage[id]).ToList();
	}

	/// <summary>One word of an attribute slot's list: <c>#12:1700000000/TRANSFORM`CARD</c>.</summary>
	public static string Entry(DBRef obj, string attribute) => $"{obj}/{attribute.ToUpperInvariant()}";

	/// <summary>
	/// The packages <paramref name="list"/>, an attribute slot's list as it stands, names, in its order: each word
	/// matched to the filler whose object and attribute it is. A word that is no filler's is skipped.
	/// </summary>
	public static IReadOnlyList<string> ListedPackages(string? list,
		IReadOnlyList<(string Package, DBRef Object, string Attribute)> fillers)
		=> (list ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(word => word.Split('/', 2))
			.Select(parts => parts.Length == 2 && HelperFunctions.ParseDbRef(parts[0]) is DBRef obj
				? fillers.FirstOrDefault(f => f.Object.Number == obj.Number
					&& string.Equals(f.Attribute, parts[1], StringComparison.OrdinalIgnoreCase)).Package
				: null)
			.OfType<string>()
			.Distinct(StringComparer.Ordinal)
			.ToList();

	/// <summary>
	/// For each of <paramref name="fillers"/>, the other fillers it needs: those it reaches through
	/// <paramref name="dependencies"/>, directly or through packages that fill nothing.
	/// </summary>
	public static IReadOnlyDictionary<string, IReadOnlyList<string>> Needs(IReadOnlyList<string> fillers,
		Func<string, IEnumerable<string>> dependencies)
	{
		var among = fillers.ToHashSet(StringComparer.Ordinal);
		return fillers.ToDictionary(id => id, IReadOnlyList<string> (id) =>
		{
			var seen = new HashSet<string>(StringComparer.Ordinal) { id };
			var queue = new Queue<string>([id]);
			var found = new List<string>();
			while (queue.TryDequeue(out var at))
			{
				foreach (var next in dependencies(at).Where(seen.Add))
				{
					if (among.Contains(next))
					{
						found.Add(next);
					}

					queue.Enqueue(next);
				}
			}

			return found;
		}, StringComparer.Ordinal);
	}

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
			&& was.TypeName == now.TypeName;

	private static string Join(IReadOnlyList<string> ids) => ids.Count switch
	{
		1 => ids[0],
		2 => $"{ids[0]} and {ids[1]}",
		_ => $"{string.Join(", ", ids.Take(ids.Count - 1))} and {ids[^1]}"
	};
}
