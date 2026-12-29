using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[GeneratedRegex("^[a-z][a-z0-9-]*$")]
	private static partial Regex PackageIdRegex();

	[GeneratedRegex(@"#(?<number>\d+)(?::\d+)?")]
	private static partial Regex PackageDbrefRegex();

	private const string VeiledAttributeFlag = "VEILED";

	/// <summary>
	/// @PACKAGE — the in-game face of the softcode package authoring service
	/// (the same engine behind /admin/packages/author). Wraps scan + export so a
	/// wizard can turn a cluster of live objects into a package.yaml manifest
	/// without leaving the game.
	///
	/// <para>
	/// Visibility matches @decompile: an object must pass <c>CanExamine</c>, and only
	/// the attributes the executor can see (per <c>GetVisibleAttributesAsync</c>, with
	/// VEILED attributes skipped) are ever scanned or exported.
	/// </para>
	/// <para>
	/// <c>@package/scan obj1 obj2 ...</c> — read-only report: shows the suggested
	/// ref for each object and any dbrefs referenced outside the selection.
	/// </para>
	/// <para>
	/// <c>@package obj1 obj2 ...=&lt;id&gt;[,&lt;version&gt;[,&lt;description&gt;]]</c> — exports the
	/// selection as a manifest, pemitted back to you. In-selection dbrefs become
	/// <c>{{ref}}</c> tokens automatically. This single-step path only succeeds when
	/// the selection is self-contained (every dbref in the visible attributes points
	/// at another selected object); anything referencing the outside world needs the
	/// well-known / configure classification step in the web authoring panel.
	/// </para>
	/// <para>
	/// <c>@package/list</c> — every installed package, with its version, authors and license.
	/// <c>@package/info &lt;id&gt;</c> — one installed package: who made it, its license and homepage, and where it came from.
	/// <c>@package/slots [&lt;id&gt;]</c> — the slots there are, or one package's, and who fills each.
	/// <c>@package/slot &lt;id&gt;.&lt;slot&gt;</c> — one slot and its contributions in the order they run.
	/// <c>@package/slot/order &lt;id&gt;.&lt;slot&gt;=&lt;package&gt; ...</c> — sets the order the slot's fillers run in.
	/// </para>
	/// </summary>
	[SharpCommand(Name = "@PACKAGE", Switches = ["SCAN", "LIST", "INFO", "SLOTS", "SLOT", "ORDER"],
		Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged,
		CommandLock = "PERM^packages.admin", MinArgs = 0, MaxArgs = 5,
		ParameterNames = ["objects", "package", "version", "description", "title"])]
	public async ValueTask<Option<CallState>> Package(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (switches.Contains("LIST") || switches.Contains("INFO") || switches.Contains("SLOTS") || switches.Contains("SLOT"))
		{
			var registry = parser.ServiceProvider.GetRequiredService<IPackageRegistryService>();
			var named = args.TryGetValue("0", out var idArg) ? idArg.Message.ToPlainText().Trim() : string.Empty;
			var shown = switches.Contains("INFO") ? await PackageInfoAsync(parser, registry, named)
				: switches.Contains("SLOTS") ? await PackageSlotsAsync(parser, registry, Mediator, PackageManagerRef, named)
				: switches.Contains("SLOT") && switches.Contains("ORDER") ? await PackageSlotOrderAsync(parser, registry, Mediator,
					parser.ServiceProvider.GetRequiredService<IPackageSlotOrderService>(), named,
					args.TryGetValue("1", out var orderArg) ? orderArg.Message.ToPlainText() : string.Empty)
				: switches.Contains("SLOT") ? await PackageSlotAsync(parser, registry, Mediator, PackageManagerRef, named)
				: await PackageListAsync(parser, registry);
			await NotifyService.Notify(executor, shown, executor);
			return new CallState(string.Empty);
		}

		// Exporting and scanning name the objects: at least one argument, whatever the attribute allows for /list.
		if (await RejectIfTooFewArguments(parser, new SharpCommandAttribute { Name = _2.Name, MinArgs = 1 }) is { } tooFewArguments)
		{
			return tooFewArguments;
		}

		var objectList = args["0"].Message.ToPlainText();
		var tokens = objectList.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (tokens.Length == 0)
		{
			await NotifyService.Notify(executor, "PACKAGE: You must name at least one object to package.", executor);
			return new CallState(string.Empty);
		}

		// Resolve every named object to a stable objid the authoring service understands.
		// Object visibility matches @decompile: each must pass CanExamine.
		var objids = new List<string>();
		var knownByObjid = new Dictionary<string, AnySharpObject>(StringComparer.Ordinal);
		foreach (var token in tokens)
		{
			var locate = await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, token, LocateFlags.All);
			if (locate is not AnySharpObject known)
			{
				return new None();
			}

			if (!await PermissionService.CanExamine(executor, known))
			{
				await NotifyService.Notify(executor, $"PACKAGE: You can't examine {known.Object().Name}.", executor);
				return new CallState(string.Empty);
			}

			var objid = known.Object().DBRef.ToString();
			objids.Add(objid);
			knownByObjid[objid] = known;
		}

		var authoring = parser.ServiceProvider.GetRequiredService<IPackageAuthoringService>();

		return await authoring.ScanAsync(objids.Distinct().ToList()) switch
		{
			PackageAuthoringScan scanResult =>
				await ReportOrExportScanAsync(args, switches, executor, objectList, knownByObjid, authoring, scanResult),
			Error<string> scanError => await PackageReplyAsync(executor, $"PACKAGE: {scanError.Value}"),
		};
	}

	/// <summary>
	/// The rest of <c>@package</c> once the selection has scanned: the <c>/scan</c> report, or the exported
	/// manifest.
	/// </summary>
	private async ValueTask<Option<CallState>> ReportOrExportScanAsync(
		ArgumentList args,
		IEnumerable<string> switches,
		AnySharpObject executor,
		string objectList,
		Dictionary<string, AnySharpObject> knownByObjid,
		IPackageAuthoringService authoring,
		PackageAuthoringScan scanResult)
	{
		// Attribute visibility matches @decompile: keep only the attributes the
		// executor may see (GetVisibleAttributesAsync), minus VEILED. Everything else
		// is excluded from the export and ignored when judging self-containment.
		var visibleByObjid = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
		foreach (var obj in scanResult.Objects)
		{
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (knownByObjid.TryGetValue(obj.Objid, out var known))
			{
				var visible = await AttributeService.GetAttributePatternAsync(executor, known, "**", false,
					IAttributeService.AttributePatternMode.Wildcard);
				if (visible is SharpAttribute[] visibleAttributes)
				{
					var unveiled = visibleAttributes
						.Where(attr => !attr.Flags.Any(f => f.Name.Equals(VeiledAttributeFlag, StringComparison.OrdinalIgnoreCase)));
					foreach (var attr in unveiled)
					{
						names.Add(attr.LongName);
					}
				}
			}

			visibleByObjid[obj.Objid] = names;
		}

		var selectedNumbers = knownByObjid.Values.Select(k => k.Object().DBRef.Number).ToHashSet();

		// /SCAN: read-only report only — never produces a manifest. External dbrefs are
		// computed over the visible attributes so the report agrees with what export does.
		if (switches.Contains("SCAN"))
		{
			var external = ExternalDbrefsOverVisible(scanResult, visibleByObjid, selectedNumbers);

			var report = new StringBuilder();
			report.AppendLine($"PACKAGE SCAN: {scanResult.Objects.Count} object(s) selected.");
			foreach (var obj in scanResult.Objects)
			{
				var visibleCount = visibleByObjid[obj.Objid].Count;
				var hidden = obj.Attributes.Count - visibleCount;
				var hiddenNote = hidden > 0 ? $", {hidden} hidden" : string.Empty;
				report.AppendLine(
					$"  {obj.Name} ({obj.Type}, {obj.Objid}) -> ref '{obj.SuggestedRef}'; {visibleCount} visible attr(s){hiddenNote}, {obj.Flags.Count} flag(s).");
			}

			if (external.Count == 0)
			{
				report.AppendLine("Self-contained: no external dbrefs. Ready to package with:");
				report.Append($"  @package {objectList}=<package-id>");
			}
			else
			{
				report.AppendLine(
					$"External references ({external.Count}) must be classified in the web authoring panel:");
				foreach (var (dbref, count, example) in external)
				{
					report.AppendLine($"  {dbref}  ({count} occurrence(s), e.g. {example})");
				}

				report.Append("Finish at: /admin/packages/author");
			}

			await NotifyService.Notify(executor, report.ToString(), executor);
			return new CallState(string.Empty);
		}

		if (!args.TryGetValue("1", out var idArg) || string.IsNullOrWhiteSpace(idArg.Message.ToPlainText()))
		{
			await NotifyService.Notify(executor,
				"PACKAGE: Usage: @package <objects>=<package-id>[,<version>[,<description>[,<title>]]]  (or @package/scan <objects>)",
				executor);
			return new CallState(string.Empty);
		}

		var packageId = idArg.Message.ToPlainText().Trim();
		if (!PackageIdRegex().IsMatch(packageId))
		{
			await NotifyService.Notify(executor,
				$"PACKAGE: '{packageId}' is not a valid package id (lowercase letters, digits and hyphens; must start with a letter).",
				executor);
			return new CallState(string.Empty);
		}

		var version = args.TryGetValue("2", out var versionArg)
			? versionArg.Message.ToPlainText().Trim() ?? string.Empty
			: string.Empty;
		if (string.IsNullOrEmpty(version))
		{
			version = "1.0.0";
		}

		var description = args.TryGetValue("3", out var descriptionArg)
			? descriptionArg.Message.ToPlainText().Trim() ?? string.Empty
			: string.Empty;
		if (string.IsNullOrEmpty(description))
		{
			description = $"Exported from {executor.Object().Name} via @package.";
		}

		var title = args.TryGetValue("4", out var titleArg)
			? titleArg.Message.ToPlainText().Trim()
			: string.Empty;
		if (string.IsNullOrEmpty(title))
		{
			title = scanResult.Objects[0].Name;
		}

		// Give every object a unique manifest ref derived from its suggested slug, and
		// exclude every attribute the executor cannot see (parity with @decompile). The
		// authoring exporter only inspects included attributes when resolving dbrefs, so
		// self-containment is judged over exactly the visible set.
		var usedRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var selections = new List<AuthoringObjectSelection>();
		foreach (var obj in scanResult.Objects)
		{
			var refName = obj.SuggestedRef;
			if (!usedRefs.Add(refName))
			{
				var n = 2;
				string candidate;
				do
				{
					candidate = $"{refName}_{n}";
					n++;
				} while (!usedRefs.Add(candidate));

				refName = candidate;
			}

			var visible = visibleByObjid[obj.Objid];
			var excluded = obj.Attributes.Keys.Where(k => !visible.Contains(k)).ToList();
			selections.Add(new AuthoringObjectSelection(obj.Objid, refName, excluded));
		}

		var reply = await authoring.ExportAsync(new PackageAuthoringRequest(
			packageId, title, version, description, null, [executor.Object().Name],
			selections,
			new Dictionary<string, string>(),
			new Dictionary<string, AuthoringConfigureClassification>())) switch
		{
			string manifest => ManifestListing(manifest),
			Error<string> exportError => ExportRefusal(exportError.Value),
		};
		return await PackageReplyAsync(executor, reply);

		string ManifestListing(string manifest)
		{
			var output = new StringBuilder();
			output.AppendLine($"PACKAGE: Generated manifest for '{packageId}' v{version} ({selections.Count} object(s)).");
			output.AppendLine("Copy everything between the markers into a package.yaml:");
			output.AppendLine("----- BEGIN package.yaml -----");
			output.AppendLine(manifest.TrimEnd());
			output.Append("----- END package.yaml -----");
			return output.ToString();
		}

		static string ExportRefusal(string error)
		{
			// Unclassified dbrefs mean the selection isn't self-contained — point the
			// user at the web panel where they can classify them.
			var hint = error.StartsWith("Unclassified", StringComparison.Ordinal)
				? "\nThese objects reference the outside world — finish this package at: /admin/packages/author"
				: string.Empty;
			return $"PACKAGE: {error}{hint}";
		}
	}

	/// <summary><c>@package/list</c>: every installed package, by id, with its version, authors and license.</summary>
	private static async ValueTask<MString> PackageListAsync(IMUSHCodeParser parser, IPackageRegistryService registry)
	{
		var installed = (await registry.GetInstalledPackagesAsync())
			.OrderBy(package => package.Id, StringComparer.Ordinal)
			.ToList();
		if (installed.Count == 0)
		{
			return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Installed packages"),
				new TextBlock(MarkupText.Plain("None. Install packages from the portal's Packages page."))), 78, parser.HouseLook());
		}

		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Package")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Version")) { Wrap = false, Priority = 3 },
				new TableColumn(MarkupText.Plain("By")) { Min = 10 },
				new TableColumn(MarkupText.Plain("License")) { Wrap = false, Priority = 2 },
			],
			installed.Select(package => ImmutableArray.Create<Block>(
				new TextBlock(ServerLayout.CommandLink(package.Id, $"@package/info {package.Id}")),
				new TextBlock(MarkupText.Plain(package.Version)),
				new TextBlock(MarkupText.Plain(package.Credits is { Authors.Count: > 0 } credits ? credits.AuthorList : "-")),
				new TextBlock(MarkupText.Plain(package.Credits?.LicenseName ?? "-")))));
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Installed packages"), table), 78, parser.HouseLook());
	}

	/// <summary><c>@package/info &lt;id&gt;</c>: who made one installed package, on what terms, and where it came from.</summary>
	private static async ValueTask<MString> PackageInfoAsync(IMUSHCodeParser parser, IPackageRegistryService registry, string packageId)
	{
		if (packageId.Length == 0)
		{
			return MarkupText.Plain("PACKAGE: Usage: @package/info <package-id>. See @package/list for the installed ones.");
		}

		if (await registry.GetInstalledPackageAsync(packageId.ToLowerInvariant()) is not InstalledPackageRecord package)
		{
			return MarkupText.Plain($"PACKAGE: No installed package named '{packageId}'. See @package/list.");
		}

		var credits = package.Credits;
		(string, MString)[] fields =
		[
			("Version", MarkupText.Plain(package.Version)),
			("By", MarkupText.Plain(credits is { Authors.Count: > 0 } ? credits.AuthorList : "not named")),
			("License", MarkupText.Plain(credits?.LicenseName ?? "not named")),
			.. credits?.Homepage is { } homepage ? new[] { ("Homepage", MarkupText.Plain(homepage)) } : [],
			("Source", MarkupText.Plain(BundledPackageSource.IsCatalogueSource(package.SourceRepo)
				? "bundled with SharpMUSH"
				: string.IsNullOrEmpty(package.SourcePath) ? package.SourceRepo : $"{package.SourceRepo} ({package.SourcePath})")),
			("Installed", MarkupText.Plain(package.InstalledAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))),
		];
		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain(package.Id), ServerLayout.KeyValues(fields)), 78, parser.HouseLook());
	}

	/// <summary>Says <paramref name="message"/> to the executor; <c>@package</c> always returns empty.</summary>
	private async ValueTask<Option<CallState>> PackageReplyAsync(AnySharpObject executor, string message)
	{
		await NotifyService.Notify(executor, message, executor);
		return new CallState(string.Empty);
	}

	/// <summary>
	/// Finds dbrefs referenced in the <em>visible</em> attribute values that are not
	/// themselves in the selection. Mirrors the authoring service's scan, but scoped to
	/// the attributes the executor may see so the scan report matches the export.
	/// </summary>
	private List<(string Dbref, int Count, string Example)> ExternalDbrefsOverVisible(
		PackageAuthoringScan scanResult,
		IReadOnlyDictionary<string, HashSet<string>> visibleByObjid,
		IReadOnlySet<int> selectedNumbers)
	{
		var external = new Dictionary<int, (int Count, string Example)>();
		foreach (var obj in scanResult.Objects)
		{
			var visible = visibleByObjid[obj.Objid];
			foreach (var (attrName, value) in obj.Attributes.Where(attribute => visible.Contains(attribute.Key)))
			{
				foreach (Match match in PackageDbrefRegex().Matches(value))
				{
					var number = int.Parse(match.Groups["number"].Value);
					if (selectedNumbers.Contains(number))
					{
						continue;
					}

					external[number] = external.TryGetValue(number, out var existing)
						? (existing.Count + 1, existing.Example)
						: (1, $"{obj.Objid}/{attrName}");
				}
			}
		}

		return external
			.OrderByDescending(kv => kv.Value.Count)
			.Select(kv => ($"#{kv.Key}", kv.Value.Count, kv.Value.Example))
			.ToList();
	}
}
