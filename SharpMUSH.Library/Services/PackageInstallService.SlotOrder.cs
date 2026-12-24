using MarkupString;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>The admin's order for a slot's fillers (<c>@package/slot/order</c>, the Slots tab).</summary>
public partial class PackageInstallService
{
	public Task<Result<PackageSlotOrderResult>> OrderSlotAsync(string slot, IReadOnlyList<string> packages,
		CancellationToken cancellationToken = default)
		=> gate.RunAsync(() => OrderSlotExclusiveAsync(slot.Trim().ToLowerInvariant(),
			[.. packages.Select(p => p.Trim().ToLowerInvariant())], cancellationToken), cancellationToken);

	private async Task<Result<PackageSlotOrderResult>> OrderSlotExclusiveAsync(string slot, IReadOnlyList<string> packages,
		CancellationToken cancellationToken)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var dot = slot.IndexOf(PackageSlotNames.Separator);
		if ((dot > 0 ? installed.FirstOrDefault(p => p.Id == slot[..dot]) : null) is not { } host
			|| host.Slots?.FirstOrDefault(s => s.Name == slot[(dot + 1)..]) is not { } spec)
		{
			return dot > 0 && slot[..dot] == PackageSlotNames.Engine
				? EngineSlots.All.Any(own => own.Accepts == PackageSlotForm.Attribute && own.Name == slot[(dot + 1)..])
					? new Error<string>($"{slot} runs its packages in the order their dependencies give, then by name; there is nothing to order.")
					: new Error<string>($"{slot} takes plugin classes, which run in the order their dependencies give; there is nothing to order.")
				: new Error<string>($"There is no slot named '{slot}'. See @package/slots.");
		}

		if (spec is not { Accepts: PackageSlotForm.Attribute, Ref: not null, Attribute: not null })
		{
			return new Error<string>($"{slot} takes plugin classes, which run in the order their dependencies give; there is nothing to order.");
		}

		var fillers = installed
			.SelectMany(p => (p.Contributions ?? []).Where(c => c.Slot == slot).Select(c => (Package: p.Id, Contribution: c)))
			.ToList();
		if (packages.FirstOrDefault(p => fillers.All(f => f.Package != p)) is { } stranger)
		{
			return new Error<string>(fillers.Count == 0
				? $"{stranger} does not fill {slot}; nothing fills it."
				: $"{stranger} does not fill {slot}. Its fillers are {string.Join(", ", fillers.Select(f => f.Package).Order(StringComparer.Ordinal))}.");
		}

		if (packages.GroupBy(p => p).FirstOrDefault(g => g.Count() > 1) is { } twice)
		{
			return new Error<string>($"{twice.Key} is named twice.");
		}

		var byRef = await ObjidsByRefAsync(host);
		if (HelperFunctions.ParseDbRef(byRef.GetValueOrDefault(spec.Ref) ?? "") is not DBRef store)
		{
			return new Error<string>($"{host.Id} has no object '{spec.Ref}' to keep {slot}'s list on.");
		}

		var placed = new List<(string Package, DBRef Object, string Attribute)>();
		foreach (var (package, contribution) in fillers)
		{
			if (HelperFunctions.ParseDbRef((await ObjidsByRefAsync(installed.First(p => p.Id == package)))
				.GetValueOrDefault(contribution.Ref!) ?? "") is DBRef obj)
			{
				placed.Add((package, obj, contribution.Attribute!.ToUpperInvariant()));
			}
		}

		var dependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		foreach (var package in installed)
		{
			dependencies[package.Id] = (await registry.GetPackageDependenciesAsync(package.Id)).Select(d => d.DependsOnId).ToList();
		}

		IEnumerable<string> DependenciesOf(string id) => dependencies.GetValueOrDefault(id) ?? [];

		await using var writes = await BeginWritesAsync(cancellationToken);
		var path = await StoredPathAsync(store, spec.Attribute, cancellationToken);
		var current = (await writes.ReadAttributeAsync(store, path, cancellationToken))?.ToPlainText() ?? "";
		var preferred = packages.Concat(PackageSlotCheck.ListedPackages(current, placed)).Distinct(StringComparer.Ordinal).ToList();
		var listed = fillers.Where(f => placed.Any(p => p.Package == f.Package)).ToList();
		var ordered = PackageSlotCheck.Ordered(listed, preferred, DependenciesOf).Select(f => f.Package).ToList();

		var needs = PackageSlotCheck.Needs([.. listed.Select(f => f.Package)], DependenciesOf);
		// Named before something it needs, or with what it needs left unnamed: it runs after that instead.
		var asked = packages.ToList();
		var notes = asked
			.SelectMany(package => needs[package]
				.Where(needed => asked.IndexOf(needed) is var at && (at < 0 || at > asked.IndexOf(package)))
				.Order(StringComparer.Ordinal)
				.Select(needed => $"{package} runs after {needed}, which it needs."))
			.ToList();

		var wanted = string.Join(' ', ordered.Select(id => placed.First(p => p.Package == id))
			.Select(p => PackageSlotCheck.Entry(p.Object, p.Attribute)));
		if (wanted != current)
		{
			await writes.SetAttributeAsync(store, path, MarkupText.Plain(wanted), writes.PackageManager, cancellationToken);
		}

		writes.Commit();
		return new PackageSlotOrderResult(slot, ordered, notes);
	}
}
