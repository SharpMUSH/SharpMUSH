using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>One slot as the listings show it: the package that declares it (<c>engine</c> for the server's own) and its spec.</summary>
	private sealed record ShownSlot(string Host, PackageSlotSpec Spec)
	{
		public string Name => $"{Host}.{Spec.Name}";
	}

	/// <summary>The server's slots and every installed package's, by full name.</summary>
	private static List<ShownSlot> AllSlots(IReadOnlyList<InstalledPackageRecord> installed)
		=> EngineSlots.All.Select(spec => new ShownSlot(PackageSlotNames.Engine, spec))
			.Concat(installed.SelectMany(package => (package.Slots ?? []).Select(spec => new ShownSlot(package.Id, spec))))
			.OrderBy(slot => slot.Name, StringComparer.Ordinal)
			.ToList();

	/// <summary>The installed packages that fill <paramref name="slot"/>, in the order they run.</summary>
	private static IReadOnlyList<(string Package, PackageContributionSpec Contribution)> SlotFillers(
		IReadOnlyList<InstalledPackageRecord> installed, string slot)
		=> PackageSlotCheck.Ordered(installed
			.SelectMany(package => (package.Contributions ?? [])
				.Where(contribution => contribution.Slot == slot)
				.Select(contribution => (package.Id, contribution)))
			.ToList());

	/// <summary>
	/// <c>@package/slots [&lt;package&gt;]</c>: every slot, or the slots one package declares and the ones it fills, with
	/// who fills each.
	/// </summary>
	private static async ValueTask<MString> PackageSlotsAsync(IMUSHCodeParser parser, IPackageRegistryService registry, string packageId)
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var slots = AllSlots(installed);
		var title = "Slots";

		if (packageId.Length > 0)
		{
			var id = packageId.ToLowerInvariant();
			if (id != PackageSlotNames.Engine && installed.All(package => package.Id != id))
			{
				return MarkupText.Plain($"PACKAGE: No installed package named '{packageId}'. See @package/list.");
			}

			var fills = installed.FirstOrDefault(package => package.Id == id)?.Contributions?
				.Select(contribution => contribution.Slot).ToHashSet(StringComparer.Ordinal) ?? [];
			slots = slots.Where(slot => slot.Host == id || fills.Contains(slot.Name)).ToList();
			title = $"Slots of {id}";
		}

		if (slots.Count == 0)
		{
			return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain(title),
				new TextBlock(MarkupText.Plain("None. A package declares slots under slots: and fills them under contributes:."))),
				78, parser.HouseLook());
		}

		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Slot")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Kind")) { Wrap = false, Priority = 3 },
				new TableColumn(MarkupText.Plain("Takes")) { Wrap = false, Priority = 2 },
				new TableColumn(MarkupText.Plain("Filled by")) { Min = 10 },
			],
			slots.Select(slot => new[]
			{
				slot.Name,
				KindName(slot.Spec.Kind),
				slot.Spec.Accepts == PackageSlotForm.Type ? "classes" : "attributes",
				SlotFillers(installed, slot.Name) is { Count: > 0 } fillers
					? string.Join(", ", fillers.Select(filler => filler.Package))
					: "-"
			}));
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain(title), table), 78, parser.HouseLook());
	}

	/// <summary>
	/// <c>@package/slot &lt;package&gt;.&lt;slot&gt;</c>: one slot, what a contribution receives, where the server keeps
	/// the list, and its contributions in the order they run.
	/// </summary>
	private static async ValueTask<MString> PackageSlotAsync(IMUSHCodeParser parser, IPackageRegistryService registry, string name)
	{
		if (name.Length == 0)
		{
			return MarkupText.Plain("PACKAGE: Usage: @package/slot <package>.<slot>. See @package/slots for the slots there are.");
		}

		var installed = await registry.GetInstalledPackagesAsync();
		if (AllSlots(installed).FirstOrDefault(slot => slot.Name == name.ToLowerInvariant()) is not { } shown)
		{
			return MarkupText.Plain($"PACKAGE: No slot named '{name}'. See @package/slots.");
		}

		var spec = shown.Spec;
		var keptIn = spec.Accepts == PackageSlotForm.Type
			? $"classes implementing {spec.Interface}"
			: $"{await SlotStoreAsync(registry, shown.Host, spec)}/{spec.Attribute}";
		(string, MString)[] fields =
		[
			("Kind", MarkupText.Plain(KindName(spec.Kind) + (spec.Limit is int limit ? $", at most {limit}" : ""))),
			(spec.Accepts == PackageSlotForm.Type ? "Takes" : "Kept in", MarkupText.Plain(keptIn)),
			("Since", MarkupText.Plain(shown.Host == PackageSlotNames.Engine
				? $"plugin contract {spec.Since}"
				: $"{shown.Host} {spec.Since}")),
			("About", MarkupText.Plain(spec.Description)),
		];

		var fillers = SlotFillers(installed, shown.Name);
		Block runs = fillers.Count == 0
			? new TextBlock(MarkupText.Plain("No package fills it."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("#")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Package")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Runs")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Order")) { Priority = 2 },
				],
				fillers.Select((filler, index) => new[]
				{
					(index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
					filler.Package,
					filler.Contribution.Form == PackageSlotForm.Type
						? filler.Contribution.TypeName!
						: $"{filler.Contribution.Ref}/{filler.Contribution.Attribute}",
					OrderText(filler.Contribution)
				}));

		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain(shown.Name), ServerLayout.KeyValues(fields), runs),
			78, parser.HouseLook());

		static string OrderText(PackageContributionSpec contribution)
			=> string.Join("; ", new[]
			{
				contribution.After.Count > 0 ? $"after {string.Join(", ", contribution.After)}" : null,
				contribution.Before.Count > 0 ? $"before {string.Join(", ", contribution.Before)}" : null
			}.OfType<string>()) is { Length: > 0 } text ? text : "-";
	}

	/// <summary>The objid of the object that keeps an attribute slot's list, or its ref when the package does not own it.</summary>
	private static async ValueTask<string> SlotStoreAsync(IPackageRegistryService registry, string host, PackageSlotSpec spec)
		=> (await registry.GetPackageObjectsAsync(host)).FirstOrDefault(o => o.Ref == spec.Ref)?.Objid ?? spec.Ref ?? "?";

	private static string KindName(PackageSlotKind kind) => kind.ToString().ToLowerInvariant();
}
