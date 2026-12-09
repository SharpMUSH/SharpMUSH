using Microsoft.Extensions.DependencyInjection;
using MarkupString;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Slots through the install service on a real world (format 1.28): the record keeps what a package declares and fills,
/// a contribution needs its host with the slot, the host cannot drop or lose a filled slot by update, uninstall or
/// rollback, and an ordering loop is refused.
/// </summary>
public class PackageSlotInstallTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private IPackageRegistryService Registry => Services.GetRequiredService<IPackageRegistryService>();

	private static string NewId(string prefix)
		=> prefix + "-" + new string([.. TestIsolationHelpers.GenerateUniqueName("s").Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant();

	private static PackageApplyRequest Request(string id) => new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{id}/", "commit-1", "main"),
		new Dictionary<string, string>(), []);

	private static PackageManifest Parse(string yaml) => new PackageManifestService().ParseManifest(yaml) switch
	{
		ParsedPackageManifest parsed => parsed.Manifest,
		PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
	};

	/// <summary>A host with the slot <c>card</c>, or none when <paramref name="withSlot"/> is false.</summary>
	private static PackageManifest Host(string id, string version, bool withSlot = true) => Parse($"""
		format: "1.28"
		package: {id}
		title: Slot host
		version: "{version}"
		objects:
		  - ref: logger
		    type: thing
		    name: Slot Host {id}
		    attributes:
		      CARD: |-
		        %0
		{(withSlot ? """
		slots:
		  - name: card
		    kind: pipeline
		    since: 1.0.0
		    object: logger
		    attribute: SLOT`CARD
		    description: The card.
		""" : "")}
		""");

	private static PackageManifest Filler(string id, string slot, string after = "", string before = "") => Parse($"""
		format: "1.28"
		package: {id}
		title: Slot filler
		version: "1.0.0"
		objects:
		  - ref: filters
		    type: thing
		    name: Slot Filler {id}
		    attributes:
		      TRANSFORM`X: |-
		        %0-{id}
		contributes:
		  - slot: {slot}
		    object: filters
		    attribute: TRANSFORM`X
		{(after.Length > 0 ? $"    after: [{after}]" : "")}
		{(before.Length > 0 ? $"    before: [{before}]" : "")}
		""");

	[Test]
	public async Task TheRecordKeepsTheSlotsAndContributions_AndTheHostBecomesADependency()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}.card"), Request(filler))).Expect<PackageApplyResult>();

		var hostRecord = (await Registry.GetInstalledPackageAsync(host)).Expect<InstalledPackageRecord>();
		var fillerRecord = (await Registry.GetInstalledPackageAsync(filler)).Expect<InstalledPackageRecord>();
		await Assert.That(hostRecord.Slots!.Single().Attribute).IsEqualTo("SLOT`CARD");
		await Assert.That(fillerRecord.Contributions!.Single().Slot).IsEqualTo($"{host}.card");
		await Assert.That((await Registry.GetPackageDependenciesAsync(filler)).Select(d => d.DependsOnId)).Contains(host);
	}

	[Test]
	public async Task AFillerWithoutItsHostIsRefused()
	{
		var filler = NewId("fill");

		var refused = (await Installer.ApplyAsync(Filler(filler, $"{NewId("gone")}.card"), Request(filler))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains("not installed");
	}

	[Test]
	public async Task AFillerOfASlotTheHostLacksIsRefused_AndThePlanSaysWhy()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0", withSlot: false), Request(host))).Expect<PackageApplyResult>();

		var plan = await Installer.PlanAsync(Filler(filler, $"{host}.card"));
		var refused = (await Installer.ApplyAsync(Filler(filler, $"{host}.card"), Request(filler))).Expect<Error<string>>();

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(plan.Slots!.Single().Detail).IsEqualTo($"{host} 1.0.0 has no slot card.");
		await Assert.That(refused.Value).Contains($"slot {host}.card: {host} 1.0.0 has no slot card.");
	}

	[Test]
	public async Task AHostUpdateThatDropsAFilledSlotIsRefused()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}.card"), Request(filler))).Expect<PackageApplyResult>();

		var refused = (await Installer.ApplyAsync(Host(host, "2.0.0", withSlot: false), Request(host))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"This version drops the slot, and {filler} fills it.");
	}

	[Test]
	public async Task AHostWithAFillerCannotBeUninstalled()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}.card"), Request(filler))).Expect<PackageApplyResult>();

		var refused = (await Installer.UninstallAsync(host)).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains(filler);
	}

	[Test]
	public async Task ARollbackToARevisionWithoutAFilledSlotIsRefused()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0", withSlot: false), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Host(host, "1.1.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}.card"), Request(filler))).Expect<PackageApplyResult>();

		var refused = (await Installer.RollbackAsync(host, 1)).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"This version drops the slot, and {filler} fills it.");
		await Assert.That((await Registry.GetInstalledPackageAsync(host)).Expect<InstalledPackageRecord>().Version).IsEqualTo("1.1.0");
	}

	[Test]
	public async Task FillersOrderedAgainstEachOtherInALoopAreRefused()
	{
		var host = NewId("host");
		var first = NewId("fill");
		var second = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(first, $"{host}.card", after: second), Request(first))).Expect<PackageApplyResult>();

		var refused = (await Installer.ApplyAsync(Filler(second, $"{host}.card", after: first), Request(second))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains("Its order makes a loop:");
	}

	[Test]
	public async Task TheHostsSlotAttributeListsItsFillersInOrder_AndChainRunsThem()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		var c = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(a, $"{host}.card"), Request(a))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(b, $"{host}.card", before: a), Request(b))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(c, $"{host}.card", after: a), Request(c))).Expect<PackageApplyResult>();
		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{b}-{a}-{c}");
		await Assert.That(await Read($"words(get({store}/SLOT`CARD))")).IsEqualTo("3");

		(await Installer.UninstallAsync(a)).Expect<Success>();
		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{b}-{c}");

		(await Installer.UninstallAsync(b)).Expect<Success>();
		(await Installer.UninstallAsync(c)).Expect<Success>();
		await Assert.That(await Read($"hasattr({store},SLOT`CARD)")).IsEqualTo("0");
	}

	private async Task<string> Read(string expression)
		=> (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();
}
