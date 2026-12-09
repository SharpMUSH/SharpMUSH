using System.Net.Http.Json;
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
/// rollback, and the admin's order stands.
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
	private static PackageManifest Host(string id, string version, bool withSlot = true, string attribute = "SLOT`CARD",
		string extra = "") => Parse($"""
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
		{(withSlot ? $"""
		slots:
		  - name: card
		    kind: pipeline
		    since: 1.0.0
		    object: logger
		    attribute: {attribute}
		    description: The card.
		""" : "")}
		{extra}
		""");

	private static PackageManifest Filler(string id, string slot, string needs = "", string version = "1.0.0",
		string attribute = "TRANSFORM`X") => Parse($"""
		format: "1.28"
		package: {id}
		title: Slot filler
		version: "{version}"
		{(needs.Length > 0 ? $"depends:\n  - package: {needs}" : "")}
		objects:
		  - ref: filters
		    type: thing
		    name: Slot Filler {id}
		    attributes:
		      {attribute}: |-
		        %0-{id}
		contributes:
		  - slot: {slot}
		    object: filters
		    attribute: {attribute}
		""");

	[Test]
	public async Task TheRecordKeepsTheSlotsAndContributions_AndTheHostBecomesADependency()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();

		var hostRecord = (await Registry.GetInstalledPackageAsync(host)).Expect<InstalledPackageRecord>();
		var fillerRecord = (await Registry.GetInstalledPackageAsync(filler)).Expect<InstalledPackageRecord>();
		await Assert.That(hostRecord.Slots!.Single().Attribute).IsEqualTo("SLOT`CARD");
		await Assert.That(fillerRecord.Contributions!.Single().Slot).IsEqualTo($"{host}/card");
		await Assert.That((await Registry.GetPackageDependenciesAsync(filler)).Select(d => d.DependsOnId)).Contains(host);
	}

	[Test]
	public async Task AFillerWithoutItsHostIsRefused()
	{
		var filler = NewId("fill");

		var refused = (await Installer.ApplyAsync(Filler(filler, $"{NewId("gone")}/card"), Request(filler))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains("not installed");
	}

	[Test]
	public async Task AFillerOfASlotTheHostLacksIsRefused_AndThePlanSaysWhy()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0", withSlot: false), Request(host))).Expect<PackageApplyResult>();

		var plan = await Installer.PlanAsync(Filler(filler, $"{host}/card"));
		var refused = (await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<Error<string>>();

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(plan.Slots!.Single().Detail).IsEqualTo($"{host} 1.0.0 has no slot named 'card'.");
		await Assert.That(refused.Value).Contains($"slot {host}/card: {host} 1.0.0 has no slot named 'card'.");
	}

	[Test]
	public async Task AHostUpdateThatDropsAFilledSlotIsRefused()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();

		var refused = (await Installer.ApplyAsync(Host(host, "2.0.0", withSlot: false), Request(host))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"This version drops the slot, and {filler} fills it.");
	}

	[Test]
	public async Task AHostWithAFillerCannotBeUninstalled()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();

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
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();

		var refused = (await Installer.RollbackAsync(host, 1)).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"This version drops the slot, and {filler} fills it.");
		await Assert.That((await Registry.GetInstalledPackageAsync(host)).Expect<InstalledPackageRecord>().Version).IsEqualTo("1.1.0");
	}

	[Test]
	public async Task ARollbackRestoresTheHostsItsRevisionFilled()
	{
		var first = NewId("host");
		var second = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(first, "1.0.0"), Request(first))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Host(second, "1.0.0"), Request(second))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{first}/card"), Request(filler))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{second}/card", version: "2.0.0"), Request(filler))).Expect<PackageApplyResult>();

		(await Installer.RollbackAsync(filler, 1)).Expect<PackageRollbackResult>();

		var dependsOn = (await Registry.GetPackageDependenciesAsync(filler)).Select(d => d.DependsOnId).ToList();
		await Assert.That(dependsOn).Contains(first);
		await Assert.That(dependsOn).DoesNotContain(second);
		await Assert.That((await Installer.UninstallAsync(first)).Expect<Error<string>>().Value).Contains(filler);
	}

	[Test]
	public async Task TwoSlotsKeptInOneAttributeOfOneObjectAreRefused()
	{
		var first = NewId("host");
		var second = NewId("host");
		var attribute = $"SLOT`{first.ToUpperInvariant()}";
		const string masterRoom = "{{$master_room}}";

		PackageManifest OnMasterRoom(string id) => Parse($"""
			format: "1.28"
			package: {id}
			title: Slot host
			version: "1.0.0"
			objects:
			  - ref: room
			    target: "{masterRoom}"
			    attributes:
			      MARK`{id.ToUpperInvariant()}: |-
			        x
			slots:
			  - name: card
			    kind: pipeline
			    since: 1.0.0
			    object: room
			    attribute: {attribute}
			    description: The card.
			""");

		(await Installer.ApplyAsync(OnMasterRoom(first), Request(first))).Expect<PackageApplyResult>();

		var refused = (await Installer.ApplyAsync(OnMasterRoom(second), Request(second))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"already keeps slot {first}/card");
		(await Installer.UninstallAsync(first)).Expect<Success>();
	}

	[Test]
	public async Task TheHostsSlotAttributeListsItsFillersInTheOrderTheyCame_AndChainRunsThem()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		var c = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		foreach (var id in new[] { c, a, b })
		{
			(await Installer.ApplyAsync(Filler(id, $"{host}/card"), Request(id))).Expect<PackageApplyResult>();
		}

		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{c}-{a}-{b}")
			.Because("a new filler goes last");
		await Assert.That(await Read($"words(get({store}/SLOT`CARD))")).IsEqualTo("3");

		(await Installer.UninstallAsync(a)).Expect<Success>();
		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{c}-{b}");

		(await Installer.UninstallAsync(b)).Expect<Success>();
		(await Installer.UninstallAsync(c)).Expect<Success>();
		await Assert.That(await Read($"hasattr({store},SLOT`CARD)")).IsEqualTo("0");
	}

	[Test]
	public async Task TheAdminsOrderStands_AndAFillerStaysAfterWhatItNeeds()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		var c = NewId("fill");
		var d = NewId("fill");
		var order = Services.GetRequiredService<IPackageSlotOrderService>();
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(a, $"{host}/card"), Request(a))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(b, $"{host}/card"), Request(b))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(c, $"{host}/card", needs: a), Request(c))).Expect<PackageApplyResult>();
		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		var done = (await order.OrderSlotAsync($"{host}/card", [c, b])).Expect<PackageSlotOrderResult>();

		await Assert.That(done.Order).IsEquivalentTo(new[] { a, c, b });
		await Assert.That(done.Notes).IsEquivalentTo(new[] { $"{c} runs after {a}, which it needs." });
		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{a}-{c}-{b}");

		(await Installer.ApplyAsync(Filler(b, $"{host}/card", version: "1.1.0"), Request(b))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(d, $"{host}/card"), Request(d))).Expect<PackageApplyResult>();
		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{a}-{c}-{b}-{d}")
			.Because("an update keeps the admin's order and a new filler goes last");

		await Assert.That((await order.OrderSlotAsync($"{host}/card", [NewId("nobody")])).Expect<Error<string>>().Value)
			.Contains("does not fill");
	}

	[Test]
	public async Task AnUpdateThatMovesAFillersAttributeKeepsItsPlace()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(a, $"{host}/card"), Request(a))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(b, $"{host}/card"), Request(b))).Expect<PackageApplyResult>();
		(await Services.GetRequiredService<IPackageSlotOrderService>().OrderSlotAsync($"{host}/card", [b, a]))
			.Expect<PackageSlotOrderResult>();
		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		(await Installer.ApplyAsync(Filler(b, $"{host}/card", version: "1.1.0", attribute: "TRANSFORM`Y"), Request(b)))
			.Expect<PackageApplyResult>();

		await Assert.That(await Read($"chain(get({store}/SLOT`CARD),start)")).IsEqualTo($"start-{b}-{a}")
			.Because("the old word in the list is still the updated package's, so it keeps the place the admin gave it");
	}

	[Test]
	public async Task ThePortalOrdersASlotThroughItsHostAndNameInThePath()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(a, $"{host}/card"), Request(a))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(b, $"{host}/card"), Request(b))).Expect<PackageApplyResult>();
		using var client = WebAppFactoryArg.CreateHttpClient();

		using var response = await client.PutAsJsonAsync($"api/packages/slots/{host}/card/order", new[] { b, a });

		await Assert.That(response.StatusCode).IsEqualTo(System.Net.HttpStatusCode.OK)
			.Because(await response.Content.ReadAsStringAsync());
		var done = await response.Content.ReadFromJsonAsync<PackageSlotOrderResult>();
		await Assert.That(done!.Order).IsEquivalentTo(new[] { b, a }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>A filler that puts its attribute on the host's own object, as most real ones do.</summary>
	private static PackageManifest Attaching(string id, string host, string attribute) => Parse($$"""
		format: "1.28"
		package: {{id}}
		title: Slot filler
		version: "1.0.0"
		depends:
		  - package: {{host}}
		objects:
		  - ref: on_host
		    target: "{{"{{" + host + "/logger}}"}}"
		    attributes:
		      {{attribute}}: |-
		        %0-{{id}}
		contributes:
		  - slot: {{host}}/card
		    object: on_host
		    attribute: {{attribute}}
		""");

	[Test]
	public async Task TheSlotListingShowsTheAdminsOrder_ForFillersOnTheHostsObject()
	{
		var host = NewId("host");
		var a = NewId("fill");
		var b = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Attaching(a, host, "TRANSFORM`CARD`A"), Request(a))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Attaching(b, host, "TRANSFORM`CARD`B"), Request(b))).Expect<PackageApplyResult>();
		var wanted = new[] { a, b }.Order(StringComparer.Ordinal).Reverse().ToArray();

		(await Services.GetRequiredService<IPackageSlotOrderService>().OrderSlotAsync($"{host}/card", wanted))
			.Expect<PackageSlotOrderResult>();

		var view = (await PackageSlotListing.ReadAsync(Registry, Services.GetRequiredService<Mediator.IMediator>()))
			.Single(slot => slot.Name == $"{host}/card");
		await Assert.That(view.Fillers.Select(f => f.Package)).IsEquivalentTo(wanted, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("the listing reads the order from the slot's attribute, not from the package ids");
	}

	[Test]
	public async Task ASlotWhoseStoreMovesClearsTheOldOne()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();
		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		(await Installer.ApplyAsync(Host(host, "1.1.0", attribute: "SLOT`FACE"), Request(host))).Expect<PackageApplyResult>();

		await Assert.That(await Read($"hasattr({store},SLOT`CARD)")).IsEqualTo("0");
		await Assert.That(await Read($"chain(get({store}/SLOT`FACE),start)")).IsEqualTo($"start-{filler}");
	}

	[Test]
	public async Task AnOldStoreTheHostNowFillsWithItsOwnAttributeKeepsIt()
	{
		var host = NewId("host");
		var filler = NewId("fill");
		(await Installer.ApplyAsync(Host(host, "1.0.0"), Request(host))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Filler(filler, $"{host}/card"), Request(filler))).Expect<PackageApplyResult>();
		var store = (await Registry.GetPackageObjectsAsync(host)).Single().Objid;

		var moved = Parse($"""
			format: "1.28"
			package: {host}
			title: Slot host
			version: "1.1.0"
			objects:
			  - ref: logger
			    type: thing
			    name: Slot Host {host}
			    attributes:
			      CARD: |-
			        %0
			      SLOT`CARD: |-
			        own code
			slots:
			  - name: card
			    kind: pipeline
			    since: 1.0.0
			    object: logger
			    attribute: SLOT`FACE
			    description: The card.
			""");
		// The old list is there with other text, so the review asks; the admin takes the package's code.
		var request = Request(host) with { ConflictDecisions = [new PackageConflictDecision("logger", "SLOT`CARD", PackageConflictResolution.TakeTheirs)] };
		(await Installer.ApplyAsync(moved, request)).Expect<PackageApplyResult>();

		await Assert.That(await Read($"get({store}/SLOT`CARD)")).IsEqualTo("own code");
		await Assert.That(await Read($"chain(get({store}/SLOT`FACE),start)")).IsEqualTo($"start-{filler}");
	}

	[Test]
	public async Task AContributionThatClosesADependencyLoopIsRefused()
	{
		var first = NewId("host");
		var second = NewId("host");
		(await Installer.ApplyAsync(Host(first, "1.0.0"), Request(first))).Expect<PackageApplyResult>();
		(await Installer.ApplyAsync(Host(second, "1.0.0", extra: $"""
			contributes:
			  - slot: {first}/card
			    object: logger
			    attribute: CARD
			"""), Request(second))).Expect<PackageApplyResult>();

		var refused = (await Installer.ApplyAsync(Host(first, "2.0.0", extra: $"""
			contributes:
			  - slot: {second}/card
			    object: logger
			    attribute: CARD
			"""), Request(first))).Expect<Error<string>>();

		await Assert.That(refused.Value).Contains($"its dependencies make a loop: {first} needs {second} and {second} needs {first}.");
		await Assert.That((await Registry.GetInstalledPackageAsync(first)).Expect<InstalledPackageRecord>().Version).IsEqualTo("1.0.0");
	}

	private async Task<string> Read(string expression)
		=> (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();
}
