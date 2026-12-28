using Mediator;
using MarkupString;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Plugins;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A plugin's slot that softcode packages fill (package format 1.35): the server keeps the list, the administrator orders it, and the
/// plugin runs it through <see cref="ISoftcodeSlots"/>.
/// </summary>
public class SoftcodeSlotTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private ISoftcodeSlots Slots => Services.GetRequiredService<ISoftcodeSlots>();

	private static string NewId(string prefix)
		=> prefix + "-" + new string([.. TestIsolationHelpers.GenerateUniqueName("s").Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant();

	private static PackageManifest Parse(string yaml)
	{
		var parsed = new PackageManifestService().ParseManifest(yaml);
		return parsed.Expect<ParsedPackageManifest>(parsed is PackageManifestFailure failure ? string.Join("; ", failure.Errors.Select(issue => issue.ToString())) : "").Manifest;
	}

	private static PackageApplyRequest Request(string id) => new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{id}/", "commit-1", "main"),
		new Dictionary<string, string>(), [], AllowPluginCode: true);

	private async Task<string> HostAsync()
	{
		var host = NewId("table");
		var manifest = Parse("format: \"1.35\"\n" + PluginPackageFixture.Yaml(host, relations: """
			title: Table of slots
			slots:
			  - name: check
			    kind: list
			    accepts: attribute
			    since: 1.0.0
			    description: "%0 is asked."
			"""));
		(await Installer.ApplyAsync(manifest, Request(host), CancellationToken.None, new PluginPackageFixture.BinarySource(host))).Expect<PackageApplyResult>();
		return host;
	}

	private async Task<string> FillAsync(string host, string code)
	{
		var id = NewId("fill");
		var manifest = Parse($"""
			format: "1.28"
			package: {id}
			title: Slot filler
			version: "1.0.0"
			objects:
			  - ref: rules
			    type: thing
			    name: Slot Filler {id}
			    attributes:
			      CHECK: |-
			        {code}
			contributes:
			  - slot: {host}/check
			    object: rules
			    attribute: CHECK
			""");
		(await Installer.ApplyAsync(manifest, Request(id))).Expect<PackageApplyResult>();
		return id;
	}

	[Test]
	public async Task ASoftcodeSlotMayNotKeepItsListWhereTheServerKeepsAnother()
	{
		var host = await HostAsync();
		var id = NewId("thief");
		const string packageManager = "{{$package_manager}}";
		var refused = (await Installer.ApplyAsync(Parse($"""
			format: "1.28"
			package: {id}
			title: Slot host
			version: "1.0.0"
			objects:
			  - ref: keeper
			    target: "{packageManager}"
			    attributes:
			      MARK`{id.ToUpperInvariant()}: |-
			        x
			slots:
			  - name: card
			    kind: pipeline
			    since: 1.0.0
			    object: keeper
			    attribute: SLOT`{host.ToUpperInvariant()}`CHECK
			    description: The card.
			"""), Request(id))).Expect<Error<string>>();
		await Assert.That(refused.Value).Contains($"already keeps slot {host}/check");
	}

	[Test]
	public async Task ACallThatWasCancelledRunsAndQueuesNothing()
	{
		var host = await HostAsync();
		await FillAsync(host, "asked");
		var stopped = new CancellationToken(true);
		await Assert.That(async () => await Slots.QueueAsync($"{host}/check", await GodAsync(), [], stopped)).Throws<OperationCanceledException>();
		await Assert.That(async () =>
		{
			await foreach (var _ in Slots.RunAsync($"{host}/check", await GodAsync(), [], cancellationToken: stopped)) { }
		}).Throws<OperationCanceledException>();
	}

	private async Task<AnySharpObject> GodAsync() =>
		(await Services.GetRequiredService<IMediator>().Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();

	private async Task<IReadOnlyList<SoftcodeSlotAnswer>> AnswersAsync(string host, string? package = null)
	{
		var answers = new List<SoftcodeSlotAnswer>();
		await foreach (var answer in Slots.RunAsync($"{host}/check", await GodAsync(), [new("act", "move"), new("land", "deep")], package)) answers.Add(answer);
		return answers;
	}

	private async Task<string> Read(string expression) => (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	[Test]
	public async Task WhatFillsAPluginsSlotRunsInTheAdministratorsOrder()
	{
		var host = await HostAsync();
		await Assert.That(await AnswersAsync(host)).IsEmpty();
		var first = await FillAsync(host, "%0 %1 for %#");
		var second = await FillAsync(host, "add(1,1)");
		await Assert.That((await Slots.PackagesAsync($"{host}/check")).Order()).IsEquivalentTo(new[] { first, second }.Order());

		(await Services.GetRequiredService<IPackageSlotOrderService>().OrderSlotAsync($"{host}/check", [second, first])).Expect<PackageSlotOrderResult>();

		var answers = await AnswersAsync(host);
		await Assert.That(answers.Select(answer => answer.Package)).IsEquivalentTo([second, first], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(answers[0].Answer.Expect<string>()).IsEqualTo("2");
		await Assert.That(answers[1].Answer.Expect<string>()).StartsWith("move deep for #1");
		await Assert.That((await AnswersAsync(host, first)).Single().Package).IsEqualTo(first);

		var view = (await PackageSlotListing.ReadAsync(Services.GetRequiredService<IPackageRegistryService>(), Services.GetRequiredService<IMediator>(), new DBRef(7)))
			.Single(slot => slot.Name == $"{host}/check");
		await Assert.That(view.Fillers.Select(filler => filler.Package)).IsEquivalentTo([second, first], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(view.Attribute).IsEqualTo($"SLOT`{host.ToUpperInvariant()}`CHECK");
	}

	[Test]
	public async Task RemovingTheFillerAndThePluginLeavesNoListBehind()
	{
		var host = await HostAsync();
		var filler = await FillAsync(host, "x");
		await Assert.That(await Read($"hasattr(#7,SLOT`{host}`CHECK)")).IsEqualTo("1");

		(await Installer.UninstallAsync(filler)).Expect<Success>();

		await Assert.That(await Read($"hasattr(#7,SLOT`{host}`CHECK)")).IsEqualTo("0");
		await Assert.That(await AnswersAsync(host)).IsEmpty();
		(await Installer.UninstallAsync(host)).Expect<Success>();
	}

	[Test]
	public async Task AnAnswerThatIsAnErrorIsAFailure()
	{
		var host = await HostAsync();
		await FillAsync(host, "#-1 NO SUCH TERRAIN");

		await Assert.That((await AnswersAsync(host)).Single().Answer.Expect<Error<string>>().Value).EndsWith(": #-1 NO SUCH TERRAIN");
	}

	[Test]
	public async Task AnObjectsOwnAttributeAnswersOrIsNotThere()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("RuleStone");
		var stone = await Read($"create({name})");
		await Read($"attrib_set({stone}/RULE`MOVE,lit(%0 stops %n))");
		var holder = (await Services.GetRequiredService<IMediator>().Send(new GetObjectNodeQuery(HelperFunctions.ParseDbRef(stone).Expect<DBRef>()))).Expect<AnySharpObject>();
		var god = await GodAsync();

		await Assert.That((await Slots.RunAttributeAsync(holder, "RULE`MOVE", god, [new("land", "Mud")])).Expect<string>()).StartsWith("Mud stops ");
		await Assert.That(await Slots.RunAttributeAsync(holder, "RULE`JUMP", god, []) is NotFound).IsTrue();
	}
}
