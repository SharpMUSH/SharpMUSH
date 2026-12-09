using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>
	/// <c>@package/slots [&lt;package&gt;]</c>: every slot, or the slots one package declares and the ones it fills, with
	/// who fills each.
	/// </summary>
	private static async ValueTask<MString> PackageSlotsAsync(IMUSHCodeParser parser, IPackageRegistryService registry, string packageId)
	{
		var slots = await PackageSlotListing.ReadAsync(registry);
		var title = "Slots";

		if (packageId.Length > 0)
		{
			var id = packageId.ToLowerInvariant();
			if (id != PackageSlotNames.Engine && await registry.GetInstalledPackageAsync(id) is not InstalledPackageRecord)
			{
				return MarkupText.Plain($"PACKAGE: No installed package named '{packageId}'. See @package/list.");
			}

			slots = slots.Where(slot => slot.Host == id || slot.Fillers.Any(filler => filler.Package == id)).ToList();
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
				KindName(slot.Kind),
				slot.Accepts == PackageSlotForm.Type ? "classes" : "attributes",
				slot.Fillers.Count > 0 ? string.Join(", ", slot.Fillers.Select(filler => filler.Package)) : "-"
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

		if ((await PackageSlotListing.ReadAsync(registry)).FirstOrDefault(slot => slot.Name == name.ToLowerInvariant()) is not { } slot)
		{
			return MarkupText.Plain($"PACKAGE: No slot named '{name}'. See @package/slots.");
		}

		(string, MString)[] fields =
		[
			("Kind", MarkupText.Plain(KindName(slot.Kind) + (slot.Limit is int limit ? $", shows {limit} before More" : ""))),
			slot.Accepts == PackageSlotForm.Type
				? ("Takes", MarkupText.Plain($"classes implementing {slot.Interface}"))
				: ("Kept in", MarkupText.Plain($"{slot.Store}/{slot.Attribute}")),
			("Since", MarkupText.Plain(slot.Host == PackageSlotNames.Engine ? $"plugin contract {slot.Since}" : $"{slot.Host} {slot.Since}")),
			("About", MarkupText.Plain(slot.Description)),
		];

		Block runs = slot.Fillers.Count == 0
			? new TextBlock(MarkupText.Plain("No package fills it."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("#")) { Wrap = false },
					// The package and what it is ordered after or before, which wrap at spaces; the attribute path
					// beside them is one word, and broken across lines it could no longer be copied.
					new TableColumn(MarkupText.Plain("Package")) { Min = 15 },
					new TableColumn(MarkupText.Plain("Runs")) { Wrap = false },
				],
				slot.Fillers.Select((filler, index) => new[]
				{
					(index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
					OrderText(filler) is { } order ? $"{filler.Package} {order}" : filler.Package,
					filler.Form == PackageSlotForm.Type ? filler.TypeName! : $"{filler.Ref}/{filler.Attribute}"
				}));

		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain(slot.Name), ServerLayout.KeyValues(fields), runs),
			78, parser.HouseLook());

		static string? OrderText(PackageSlotFiller filler)
			=> string.Join("; ", new[]
			{
				filler.After.Count > 0 ? $"after {string.Join(", ", filler.After)}" : null,
				filler.Before.Count > 0 ? $"before {string.Join(", ", filler.Before)}" : null
			}.OfType<string>()) is { Length: > 0 } text ? $"({text})" : null;
	}

	private static string KindName(PackageSlotKind kind) => kind.ToString().ToLowerInvariant();
}
