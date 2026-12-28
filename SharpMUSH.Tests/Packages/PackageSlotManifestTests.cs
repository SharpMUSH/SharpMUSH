using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>The <c>slots:</c> and <c>contributes:</c> blocks (format 1.28): places a package opens, and what fills them.</summary>
public class PackageSlotManifestTests
{
	private readonly PackageManifestService _service = new();

	private const string Objects = """
		objects:
		  - ref: logger
		    type: thing
		    name: Logger
		    attributes:
		      TRANSFORM`SAFETY: |-
		        %0
		      CMD`SHEET: |-
		        $+sheet:think sheet
		""";

	private const string PluginKind = """
		kind: plugin
		binaries:
		  min_server_version: ">=1.0"
		  files:
		    - file: plugin.dll
		      sha256: 0000000000000000000000000000000000000000000000000000000000000000

		""";

	private PackageManifest Plugin(string block, string package = "scene")
		=> Parse(block, package: package, kind: PluginKind, objects: "").Expect<ParsedPackageManifest>().Manifest;

	private IReadOnlyList<string> PluginRefusedPaths(string block, string package = "scene")
		=> Parse(block, package: package, kind: PluginKind, objects: "").Expect<PackageManifestFailure>().Issues
			.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => i.Path).ToList();

	private PackageManifestResult<ParsedPackageManifest> Parse(string block, string format = "1.28",
		string package = "scene-safety", string version = "1.30.0", string kind = "", string objects = Objects)
		=> _service.ParseManifest(
			$"format: \"{format}\"\npackage: {package}\ntitle: Test\nversion: {version}\n{kind}{objects}\n{block}\n");

	private PackageManifest Manifest(string block, string package = "scene-safety")
		=> Parse(block, package: package).Expect<ParsedPackageManifest>().Manifest;

	private IReadOnlyList<string> RefusedPaths(string block, string package = "scene-safety")
		=> Parse(block, package: package).Expect<PackageManifestFailure>().Issues
			.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => i.Path).ToList();

	[Test]
	public async Task ASlotIsReadWithItsKindSinceObjectAttributeAndDescription()
	{
		var manifest = Manifest("""
			slots:
			  - name: card
			    kind: pipeline
			    since: 1.30.0
			    object: logger
			    attribute: slot`card
			    description: "%0 is the card, %1 the scene."
			  - name: scene.pose
			    kind: list
			    since: "1.2"
			    object: logger
			    attribute: SLOT`POSE
			    description: A button beside each pose.
			    limit: 3
			""", package: "scene");

		await Assert.That(manifest.DeclaredSlots).IsEquivalentTo(new[]
		{
			new PackageSlotSpec("card", PackageSlotKind.Pipeline, PackageSlotForm.Attribute, new PackageVersion(1, 30, 0),
				"%0 is the card, %1 the scene.", "logger", "SLOT`CARD"),
			new PackageSlotSpec("scene.pose", PackageSlotKind.List, PackageSlotForm.Attribute, new PackageVersion(1, 2, 0),
				"A button beside each pose.", "logger", "SLOT`POSE", Limit: 3)
		});
	}

	[Test]
	[Arguments("exclusive", PackageSlotKind.Exclusive)]
	[Arguments("list", PackageSlotKind.List)]
	[Arguments("pipeline", PackageSlotKind.Pipeline)]
	[Arguments("listener", PackageSlotKind.Listener)]
	[Arguments("feed", PackageSlotKind.Feed)]
	public async Task EveryKindIsRead(string text, PackageSlotKind kind)
	{
		var manifest = Manifest($"""
			slots:
			  - name: card
			    kind: {text}
			    since: 1.0.0
			    object: logger
			    attribute: SLOT`CARD
			    description: The card.
			""");

		await Assert.That(manifest.DeclaredSlots.Single().Kind).IsEqualTo(kind);
	}

	[Test]
	[Arguments("name: Card\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].name")]
	[Arguments("name: card.\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].name")]
	[Arguments("kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].name")]
	[Arguments("name: card\n    kind: stack\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].kind")]
	[Arguments("name: card\n    kind: list\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].since")]
	[Arguments("name: card\n    kind: list\n    since: soon\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].since")]
	[Arguments("name: card\n    kind: list\n    since: 1.31.0\n    object: logger\n    attribute: SLOT`A\n    description: x", "slots[0].since")]
	[Arguments("name: card\n    kind: list\n    since: 1.0.0\n    object: nowhere\n    attribute: SLOT`A\n    description: x", "slots[0].object")]
	[Arguments("name: card\n    kind: list\n    since: 1.0.0\n    object: logger\n    description: x", "slots[0].attribute")]
	[Arguments("name: card\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: TRANSFORM`SAFETY\n    description: x", "slots[0].attribute")]
	[Arguments("name: card\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A", "slots[0].description")]
	[Arguments("name: card\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x\n    limit: 0", "slots[0].limit")]
	[Arguments("name: card\n    kind: pipeline\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    description: x\n    limit: 3", "slots[0].limit")]
	public async Task ASlotThatCannotBeKeptIsRefused(string entry, string path)
	{
		await Assert.That(RefusedPaths($"slots:\n  - {entry}")).Contains(path);
	}

	[Test]
	public async Task TwoSlotsWithOneNameOrOneAttributeAreRefused()
	{
		const string slot = "kind: list\n    since: 1.0.0\n    object: logger\n    description: x";

		await Assert.That(RefusedPaths($"slots:\n  - name: a\n    attribute: SLOT`A\n    {slot}\n  - name: a\n    attribute: SLOT`B\n    {slot}"))
			.Contains("slots[1].name");
		await Assert.That(RefusedPaths($"slots:\n  - name: a\n    attribute: SLOT`A\n    {slot}\n  - name: b\n    attribute: slot`a\n    {slot}"))
			.Contains("slots[1].attribute");
	}

	[Test]
	public async Task AGameContributionIsReadWithItsAttribute()
	{
		var manifest = Manifest("""
			contributes:
			  - slot: scene/card
			    object: logger
			    attribute: transform`safety
			""");

		var contribution = manifest.Contributions.Single();
		await Assert.That(contribution.Slot).IsEqualTo("scene/card");
		await Assert.That(contribution.Host).IsEqualTo("scene");
		await Assert.That(contribution.Ref).IsEqualTo("logger");
		await Assert.That(contribution.Attribute).IsEqualTo("TRANSFORM`SAFETY");
		await Assert.That(contribution.Form).IsEqualTo(PackageSlotForm.Attribute);
	}

	[Test]
	[Arguments("slot: card\n    object: logger\n    attribute: TRANSFORM`SAFETY", "contributes[0].slot")]
	[Arguments("slot: Scene/card\n    object: logger\n    attribute: TRANSFORM`SAFETY", "contributes[0].slot")]
	[Arguments("slot: scene/card\n    attribute: TRANSFORM`SAFETY", "contributes[0].object")]
	[Arguments("slot: scene/card\n    object: logger", "contributes[0].attribute")]
	[Arguments("slot: scene/card\n    object: logger\n    attribute: TRANSFORM`MISSING", "contributes[0].attribute")]
	[Arguments("slot: scene-safety/card\n    object: logger\n    attribute: TRANSFORM`SAFETY", "contributes[0].slot")]
	[Arguments("slot: scene/card\n    object: logger\n    attribute: TRANSFORM`SAFETY\n    type: A.B", "contributes[0].type")]
	[Arguments("slot: engine/command\n    object: logger\n    attribute: TRANSFORM`SAFETY", "contributes[0].slot")]
	public async Task AContributionThatCannotBePlacedIsRefused(string entry, string path)
	{
		await Assert.That(RefusedPaths($"contributes:\n  - {entry}")).Contains(path);
	}

	[Test]
	public async Task APackageFillsASlotItDeclaresItself()
	{
		var manifest = Manifest("""
			slots:
			  - name: card
			    kind: pipeline
			    since: 1.0.0
			    object: logger
			    attribute: SLOT`CARD
			    description: The card.
			contributes:
			  - slot: scene-safety/card
			    object: logger
			    attribute: TRANSFORM`SAFETY
			""");

		await Assert.That(manifest.Contributions.Single().Slot).IsEqualTo("scene-safety/card");
	}

	[Test]
	public async Task TwoContributionsToOneSlotAreRefused()
	{
		await Assert.That(RefusedPaths("""
			contributes:
			  - slot: scene/card
			    object: logger
			    attribute: TRANSFORM`SAFETY
			  - slot: scene/card
			    object: logger
			    attribute: CMD`SHEET
			""")).Contains("contributes[1].slot");
	}

	[Test]
	public async Task BelowFormat128_BothBlocksAreIgnoredWithAWarning()
	{
		var parsed = Parse("""
			slots:
			  - name: card
			    kind: list
			    since: 1.0.0
			    object: logger
			    attribute: SLOT`CARD
			    description: x
			contributes:
			  - slot: scene/card
			    object: logger
			    attribute: TRANSFORM`SAFETY
			""", format: "1.27").Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Manifest.DeclaredSlots).IsEmpty();
		await Assert.That(parsed.Manifest.Contributions).IsEmpty();
		await Assert.That(parsed.Warnings.Select(i => i.Path)).Contains("slots");
		await Assert.That(parsed.Warnings.Select(i => i.Path)).Contains("contributes");
	}

	[Test]
	public async Task APluginsSlotAcceptsTypesAndNamesItsInterface()
	{
		var slot = Plugin("""
			slots:
			  - name: service
			    kind: pipeline
			    since: 1.30.0
			    interface: SharpMUSH.Plugins.Scene.ISceneServiceBehavior
			    description: Wraps the scene service; call the inner service to continue.
			""").DeclaredSlots.Single();

		await Assert.That(slot).IsEqualTo(new PackageSlotSpec("service", PackageSlotKind.Pipeline, PackageSlotForm.Type,
			new PackageVersion(1, 30, 0), "Wraps the scene service; call the inner service to continue.",
			Interface: "SharpMUSH.Plugins.Scene.ISceneServiceBehavior"));
	}

	[Test]
	[Arguments("name: service\n    kind: pipeline\n    since: 1.0.0\n    description: x", "slots[0].interface")]
	[Arguments("name: service\n    kind: pipeline\n    since: 1.0.0\n    interface: I Scene\n    description: x", "slots[0].interface")]
	[Arguments("name: service\n    kind: pipeline\n    since: 1.0.0\n    interface: A.IB\n    object: x\n    description: x", "slots[0].object")]
	[Arguments("name: service\n    kind: pipeline\n    accepts: attribute\n    since: 1.0.0\n    description: x", "slots[0].accepts")]
	[Arguments("name: service\n    kind: pipeline\n    accepts: classes\n    since: 1.0.0\n    interface: A.IB\n    description: x", "slots[0].accepts")]
	public async Task APluginsSlotWithoutAnInterfaceIsRefused(string entry, string path)
	{
		await Assert.That(PluginRefusedPaths($"slots:\n  - {entry}")).Contains(path);
	}

	private PackageManifestResult<ParsedPackageManifest> PluginOf135(string slot) =>
		Parse($"slots:\n  - {slot}", format: "1.35", package: "scene", kind: PluginKind, objects: "");

	[Test]
	public async Task APluginsSlotMayAcceptAttributes_WhichTheServerKeeps()
	{
		var manifest = PluginOf135("name: check\n    kind: list\n    accepts: attribute\n    since: 1.0.0\n    description: x")
			.Expect<ParsedPackageManifest>().Manifest;

		var slot = manifest.DeclaredSlots.Single();
		await Assert.That(slot).IsEqualTo(new PackageSlotSpec("check", PackageSlotKind.List, PackageSlotForm.Attribute, new PackageVersion(1, 0, 0), "x"));
		await Assert.That(slot.KeptByServer).IsTrue();
		await Assert.That(PackageSlotNames.ListAttribute("scene", slot.Name)).IsEqualTo("SLOT`SCENE`CHECK");
		await Assert.That(_service.ParseManifest(PackageManifestWriter.Write(manifest)).Expect<ParsedPackageManifest>().Manifest.DeclaredSlots.Single()).IsEqualTo(slot);
	}

	[Test]
	[Arguments("object: x")]
	[Arguments("attribute: SLOT`X")]
	[Arguments("interface: A.IB")]
	public async Task APluginsSlotForAttributesNamesNoPlaceOrInterface(string extra) =>
		await Assert.That(PluginOf135($"name: check\n    kind: list\n    accepts: attribute\n    since: 1.0.0\n    description: x\n    {extra}")
			.Expect<PackageManifestFailure>().Issues.Select(issue => issue.Path)).Contains($"slots[0].{extra.Split(':')[0]}");

	[Test]
	public async Task ASoftcodeSlotNamesNoInterface()
	{
		await Assert.That(RefusedPaths(
				"slots:\n  - name: card\n    kind: list\n    since: 1.0.0\n    object: logger\n    attribute: SLOT`A\n    interface: A.IB\n    description: x"))
			.Contains("slots[0].interface");
	}

	[Test]
	public async Task ASlotsOwnNameMayHoldDots_TheSlashAloneSeparatesItsHost()
	{
		var manifest = Plugin("""
			contributes:
			  - slot: scene/pose.button
			    type: SceneBehavior.PoseButton
			""", package: "scene-untitled");

		var contribution = manifest.Contributions.Single();
		await Assert.That(contribution.Slot).IsEqualTo("scene/pose.button");
		await Assert.That(contribution.Host).IsEqualTo("scene");
	}

	[Test]
	public async Task APluginContributesATypeToAnotherPluginsSlotOrTheEngines()
	{
		var manifest = Plugin("""
			contributes:
			  - slot: scene/service
			    type: SceneBehavior.UntitledSceneBehavior
			  - slot: engine/command
			    type: SceneBehavior.Outer+Interceptor
			""", package: "scene-untitled");

		await Assert.That(manifest.Contributions).IsEquivalentTo(new[]
		{
			new PackageContributionSpec("scene/service", PackageSlotForm.Type, TypeName: "SceneBehavior.UntitledSceneBehavior"),
			new PackageContributionSpec("engine/command", PackageSlotForm.Type, TypeName: "SceneBehavior.Outer+Interceptor")
		});
	}

	[Test]
	[Arguments("slot: scene/service", "contributes[0].type")]
	[Arguments("slot: scene/service\n    type: not a type", "contributes[0].type")]
	[Arguments("slot: scene/service\n    type: A.B\n    attribute: X", "contributes[0].attribute")]
	public async Task APluginContributionWithoutAClassIsRefused(string entry, string path)
	{
		await Assert.That(PluginRefusedPaths($"contributes:\n  - {entry}", package: "scene-untitled")).Contains(path);
	}

	[Test]
	public async Task OnlySoftcodePackagesAndPluginsHaveSlots()
	{
		var issues = Parse("slots:\n  - name: card\n    kind: list\n    since: 1.0.0\n    description: x\ncontributes:\n  - slot: scene/card",
				package: "scene-theme", kind: "kind: theme\n", objects: "")
			.Expect<PackageManifestFailure>().Issues.Select(i => i.Path).ToList();

		await Assert.That(issues).Contains("slots");
		await Assert.That(issues).Contains("contributes");
	}

	[Test]
	public async Task TheEnginesSlotPrefixIsNotAPackageId()
	{
		await Assert.That(RefusedPaths("", package: "engine")).Contains("package");
	}
}
