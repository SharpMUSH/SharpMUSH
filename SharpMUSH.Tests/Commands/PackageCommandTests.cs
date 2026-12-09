using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// Tests for the @package command: the in-game face of the package authoring
/// service. Exercises the self-contained one-step export, the read-only scan
/// report, the not-self-contained hand-off to the web panel, and the
/// wizard-only command lock. The manifest is produced through the same
/// IPackageAuthoringService the /admin/packages/author panel uses.
/// </summary>
public class PackageCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private ISharpDatabase Database => WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	/// <summary>The wizard who runs @package, so what it is told reaches nobody else.</summary>
	private TestIsolationHelpers.TestPlayer _wizard = null!;

	[Before(Test)]
	public async Task CreateWizard()
	{
		_wizard = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "PkgWizard");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {_wizard.DbRef}=WIZARD"));
	}

	private ValueTask<CallState> AsWizard(string command) =>
		Parser.CommandParse(_wizard.Handle, ConnectionService, MarkupText.Plain(command));

	/// <summary>Command feedback is "spoken by" the executor, per orator semantics. The manifest / scan
	/// report is one pemit, so exactly one message must match.</summary>
	private async Task ExpectNotify(Func<string, bool> match)
		=> await Assert.That(WebAppFactoryArg.Notifications.DeliveriesFor(_wizard.DbRef)
				.Where(delivery => delivery.Sender == _wizard.DbRef
					&& delivery.Type == INotifyService.NotificationType.Announce
					&& match(delivery.Message)))
			.Count().IsEqualTo(1);

	/// <summary>Asserts a single notify whose message contains every fragment.</summary>
	private async Task ExpectNotifyAll(params string[] contains)
		=> await ExpectNotify(message => contains.All(c => message.Contains(c, StringComparison.Ordinal)));

	/// <summary>Creates a Thing owned by, and located in, the PM wizard (#7) — mirrors the authoring service tests.</summary>
	private async Task<DBRef> CreateThingAsync(string name)
	{
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		AnySharpContainer location = pm;
		return await Database.CreateThingAsync(name, location, pm, location);
	}

	private async Task SetAttrAsync(DBRef target, string attr, string value)
	{
		var pm = (await Database.GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await Database.SetAttributeAsync(target, [attr], MarkupText.Plain(value), pm);
	}

	[Test]
	public async ValueTask Package_SelfContainedSelection_PemitsManifest()
	{
		// Two things where the second references the first (and nothing else) — self-contained.
		var core = await CreateThingAsync("PkgSelfCore");
		var global = await CreateThingAsync("PkgSelfGlobal");
		await SetAttrAsync(core, "FN_FMT", "formatted output");
		await SetAttrAsync(global, "CMD_SELF", $"$+self:@pemit %#=[u(#{core.Number}/FN_FMT)]");

		await AsWizard($"@package #{core.Number} #{global.Number}=test-pkg,2.0.0,A self-contained test");

		// The whole manifest comes back in one pemit: header markers, metadata, and
		// the cross-reference rewritten to a symbolic {{ref}} (no raw dbref survives).
		// The version is quoted because it leads with a digit — plain, YAML would hand
		// back a number. PackageManifestWriter quotes with ' throughout.
		await ExpectNotifyAll(
			"----- BEGIN package.yaml -----", "package: test-pkg", "version: '2.0.0'", "{{pkgselfcore}}");
	}

	[Test]
	public async ValueTask PackageScan_ReportsRefsAndExternalDbrefs()
	{
		var thing = await CreateThingAsync("PkgScanThing");
		await SetAttrAsync(thing, "FN_GREET", $"Hello from here, near #0");

		await AsWizard($"@package/scan #{thing.Number}");

		await ExpectNotifyAll("PACKAGE SCAN: 1 object(s) selected", "pkgscanthing", "#0");
	}

	[Test]
	public async ValueTask Package_NotSelfContained_DirectsToWebPanel()
	{
		var thing = await CreateThingAsync("PkgExternalThing");
		await SetAttrAsync(thing, "FN_GREET", $"References the outside world: #0");

		await AsWizard($"@package #{thing.Number}=ext-pkg");

		// No manifest — the external dbref must be classified in the web panel.
		await ExpectNotifyAll("Unclassified", "/admin/packages/author");
	}

	[Test]
	public async ValueTask Package_VeiledAttribute_IsExcludedFromManifest()
	{
		var thing = await CreateThingAsync("PkgVeiledThing");
		// A public attribute (exported) and a VEILED one (@decompile hides it, so must we).
		await AsWizard($"&PUBLICATTR #{thing.Number}=public shown value");
		await AsWizard($"&SECRETATTR #{thing.Number}=veiled secret value");
		await AsWizard($"@set #{thing.Number}/SECRETATTR=VEILED");

		await AsWizard($"@package #{thing.Number}=veil-pkg");

		// The manifest is produced, includes the public attribute, and omits the
		// VEILED one entirely — matching what @decompile would show.
		await ExpectNotify(message =>
			message.Contains("----- BEGIN package.yaml -----", StringComparison.Ordinal) &&
			message.Contains("PUBLICATTR", StringComparison.Ordinal) &&
			!message.Contains("SECRETATTR", StringComparison.Ordinal) &&
			!message.Contains("veiled secret value", StringComparison.Ordinal));
	}

	[Test]
	public async ValueTask Package_InvalidPackageId_IsRejected()
	{
		var thing = await CreateThingAsync("PkgBadIdThing");
		await SetAttrAsync(thing, "FN_X", "self-contained value");

		await AsWizard($"@package #{thing.Number}=Not A Valid Id");

		await ExpectNotify(message => message.Contains("is not a valid package id", StringComparison.Ordinal));
	}

	[Test]
	public async ValueTask Package_NonWizard_IsBlockedByCommandLock()
	{
		var nonWizardDbRef = await TestIsolationHelpers.CreateTestPlayerAsync(
			WebAppFactoryArg.Services, Mediator, "NonWizPackage");
		var nonWizParser = Parser.Push(Parser.CurrentState with { Executor = nonWizardDbRef });

		var result = await nonWizParser.CommandParse(MarkupText.Plain("@package #1"));
		var resultText = result.Message.ToPlainText();

		await Assert.That(resultText).Contains("PERMISSION DENIED");
	}

	/// <summary>
	/// A bare <c>@package</c> or <c>@package/scan</c> names no objects at all. It answers with the arity
	/// error <c>@dig</c> gives rather than throwing on the missing first argument (#1754).
	/// </summary>
	[Test]
	[Arguments("@package")]
	[Arguments("@package/scan")]
	public async ValueTask Package_WithNoArguments_ReportsArityInsteadOfThrowing(string command)
	{
		await AsWizard(command);

		await Assert.That(WebAppFactoryArg.Notifications.For(_wizard.DbRef))
			.DoesNotContain(message => message.StartsWith("#-1 EXCEPTION: ", StringComparison.Ordinal));
		await ExpectNotify(message =>
			message == "@package: too few arguments (needs 1, got 0). Type: help @package");
	}

	/// <summary>Records an installed package with credits, under an id no other test uses.</summary>
	private async Task<string> InstallCreditedAsync(PackageCredits? credits)
	{
		var id = $"credits-{Guid.NewGuid():N}"[..20];
		await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().UpsertInstalledPackageAsync(
			new InstalledPackageRecord(id, "1.2.3", "https://example.com/packages.git", "themes/" + id, "abc123", null,
				new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), 1)
			{ Credits = credits });
		return id;
	}

	[Test]
	public async ValueTask PackageList_ShowsEachPackagesAuthorsAndLicense()
	{
		var id = await InstallCreditedAsync(new PackageCredits(["Balerion300"], "LicenseRef-ORC", null));

		await AsWizard("@package/list");

		await ExpectNotify(message => message.Contains("Installed packages", StringComparison.Ordinal)
			&& message.Split('\n').Any(line => line.Contains(id, StringComparison.Ordinal)
				&& line.Contains("1.2.3", StringComparison.Ordinal)
				&& line.Contains("Balerion300", StringComparison.Ordinal)
				&& line.Contains("ORC", StringComparison.Ordinal)
				&& !line.Contains("LicenseRef", StringComparison.Ordinal)));
	}

	[Test]
	public async ValueTask PackageInfo_ShowsAuthorsLicenseHomepageAndSource()
	{
		var id = await InstallCreditedAsync(new PackageCredits(["Ada", "Grace"], "MIT", "https://example.com/home"));

		await AsWizard($"@package/info {id}");

		await ExpectNotifyAll(id, "Ada, Grace", "MIT", "https://example.com/home", "https://example.com/packages.git (themes/" + id + ")", "2026-12-01");
	}

	[Test]
	public async ValueTask PackageInfo_SaysSoWhenThePackageNamesNoAuthor()
	{
		var id = await InstallCreditedAsync(null);

		await AsWizard($"@package/info {id}");

		await ExpectNotifyAll(id, "not named");
	}

	[Test]
	public async ValueTask PackageInfo_UnknownPackage_PointsAtTheList()
	{
		await AsWizard("@package/info no-such-package-here");

		await ExpectNotifyAll("No installed package named 'no-such-package-here'", "@package/list");
	}

	/// <summary>A host with the pipeline slot <c>card</c> and two packages that fill it, the second needing the first.</summary>
	private async Task<(string Host, string First, string Second)> InstallSlotPackagesAsync()
	{
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
		var tag = Guid.NewGuid().ToString("N")[..8];
		var (host, first, second) = ($"sh{tag}", $"sf{tag}", $"sg{tag}");
		await registry.UpsertInstalledPackageAsync(Record(host) with
		{
			Slots = [new PackageSlotSpec("card", PackageSlotKind.Pipeline, PackageSlotForm.Attribute, new PackageVersion(1, 0, 0),
				"%0 is the card.", "logger", "SLOT`CARD")]
		});
		await registry.UpsertInstalledPackageAsync(Record(first) with
		{
			Contributions = [new PackageContributionSpec($"{host}.card", PackageSlotForm.Attribute, "filters", "TRANSFORM`X")]
		});
		await registry.UpsertInstalledPackageAsync(Record(second) with
		{
			Contributions = [new PackageContributionSpec($"{host}.card", PackageSlotForm.Attribute, "filters", "TRANSFORM`Y")]
		});
		await registry.SetPackageDependenciesAsync(second, [new PackageDependencyRecord(second, first, "*")]);
		return (host, first, second);

		static InstalledPackageRecord Record(string id)
			=> new(id, "1.0.0", "https://example.com/packages.git", id, "abc123", null, DateTimeOffset.UnixEpoch, 1);
	}

	[Test]
	public async ValueTask PackageSlots_ListsEverySlotWithWhoFillsIt()
	{
		var (host, first, second) = await InstallSlotPackagesAsync();

		await AsWizard("@package/slots");

		await ExpectNotify(message => message.Contains("Slots", StringComparison.Ordinal)
			&& message.Split('\n').Any(line => line.Contains("engine.command", StringComparison.Ordinal) && line.Contains("classes", StringComparison.Ordinal))
			&& message.Split('\n').Any(line => line.Contains($"{host}.card", StringComparison.Ordinal)
				&& line.Contains("pipeline", StringComparison.Ordinal)
				&& line.Contains($"{first}, {second}", StringComparison.Ordinal)));
	}

	[Test]
	public async ValueTask PackageSlots_ForOnePackage_ShowsTheSlotsItFills()
	{
		var (host, first, _) = await InstallSlotPackagesAsync();

		await AsWizard($"@package/slots {first}");

		await ExpectNotify(message => message.Contains($"Slots of {first}", StringComparison.Ordinal)
			&& message.Contains($"{host}.card", StringComparison.Ordinal)
			&& !message.Contains("engine.command", StringComparison.Ordinal));
	}

	[Test]
	public async ValueTask PackageSlot_ShowsItsContributionsInTheOrderTheyRun()
	{
		var (host, first, second) = await InstallSlotPackagesAsync();

		await AsWizard($"@package/slot {host}.card");

		await ExpectNotify(message => message.Contains("%0 is the card.", StringComparison.Ordinal)
			&& message.Contains("/SLOT`CARD", StringComparison.Ordinal)
			&& message.IndexOf($" {first} ", StringComparison.Ordinal) < message.IndexOf($" {second} ", StringComparison.Ordinal)
			&& message.Contains($"needs {first}", StringComparison.Ordinal)
			&& message.Contains("filters/TRANSFORM`X", StringComparison.Ordinal));
	}

	[Test]
	public async ValueTask PackageSlot_UnknownSlot_PointsAtTheList()
	{
		await AsWizard("@package/slot nope.nothing");

		await ExpectNotifyAll("No slot named 'nope.nothing'", "@package/slots");
	}
}
