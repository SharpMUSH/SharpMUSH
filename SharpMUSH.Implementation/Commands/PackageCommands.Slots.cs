using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	private DBRef PackageManagerRef => new((int)DatabaseOptions.PackageManagerOrSeeded(Configuration.CurrentValue.Database.PackageManager));

	/// <summary>
	/// <c>@package/slots [&lt;package&gt;]</c>: every slot, or the slots one package declares and the ones it fills, with
	/// who fills each.
	/// </summary>
	private static async ValueTask<MString> PackageSlotsAsync(IMUSHCodeParser parser, IPackageRegistryService registry, IMediator mediator,
		DBRef packageManager, string packageId)
	{
		var slots = await PackageSlotListing.ReadAsync(registry, mediator, packageManager);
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
	private static async ValueTask<MString> PackageSlotAsync(IMUSHCodeParser parser, IPackageRegistryService registry, IMediator mediator,
		DBRef packageManager, string name)
	{
		if (name.Length == 0)
		{
			return MarkupText.Plain("PACKAGE: Usage: @package/slot <package>/<slot>. See @package/slots for the slots there are.");
		}

		if ((await PackageSlotListing.ReadAsync(registry, mediator, packageManager)).FirstOrDefault(slot => slot.Name == name.ToLowerInvariant()) is not { } slot)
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
					// The package and the fillers it needs, which wrap at spaces; the attribute path beside them is one
					// word, and broken across lines it could no longer be copied.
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
			=> filler.Needs.Count > 0 ? $"(needs {string.Join(", ", filler.Needs)})" : null;
	}

	/// <summary>
	/// <c>@package/slot/order &lt;package&gt;.&lt;slot&gt;=&lt;package&gt; [&lt;package&gt; ...]</c>: puts the named
	/// fillers first, in that order, each still after the fillers it needs; the rest keep their order after them.
	/// </summary>
	private static async ValueTask<MString> PackageSlotOrderAsync(IMUSHCodeParser parser, IPackageRegistryService registry,
		IMediator mediator, IPackageSlotOrderService order, string name, string packages)
	{
		var named = packages.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (name.Length == 0 || named.Length == 0)
		{
			return MarkupText.Plain("PACKAGE: Usage: @package/slot/order <package>/<slot>=<package> [<package> ...]");
		}

		return await order.OrderSlotAsync(name, named) switch
		{
			PackageSlotOrderResult done => MarkupText.Plain(string.Join("\n", done.Notes.Select(note => $"PACKAGE: {note}")
				.Prepend($"PACKAGE: {done.Slot} runs {string.Join(", then ", done.Order)}."))),
			Error<string> error => MarkupText.Plain($"PACKAGE: {error.Value}")
		};
	}

	private static string KindName(PackageSlotKind kind) => kind.ToString().ToLowerInvariant();
}
