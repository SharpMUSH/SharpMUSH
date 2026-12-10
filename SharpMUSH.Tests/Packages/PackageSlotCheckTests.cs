using TUnit.Assertions.Enums;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// The check every install, update and rollback passes for slots (format 1.28): contributions land in slots that exist
/// and take them, one owner for an exclusive slot, no ordering loop, and no filled slot dropped or reshaped.
/// </summary>
public class PackageSlotCheckTests
{
	private static PackageSlotSpec Slot(string name, PackageSlotKind kind = PackageSlotKind.Pipeline,
		PackageSlotForm accepts = PackageSlotForm.Attribute)
		=> accepts == PackageSlotForm.Attribute
			? new(name, kind, accepts, new PackageVersion(1, 0, 0), "x", "logger", $"SLOT`{name.ToUpperInvariant()}")
			: new(name, kind, accepts, new PackageVersion(1, 0, 0), "x", Interface: "A.IB");

	private static PackageContributionSpec Fills(string slot, string attribute = "TRANSFORM`X")
		=> new(slot, PackageSlotForm.Attribute, "obj", attribute);

	private static PackageContributionSpec FillsWithType(string slot)
		=> new(slot, PackageSlotForm.Type, TypeName: "A.B");

	private static PackageSlotCheck.Member Package(string id, PackageSlotSpec[]? slots = null,
		PackageContributionSpec[]? contributions = null, string version = "1.0.0")
		=> new(id, version, slots ?? [], contributions ?? []);

	private static readonly PackageSlotCheck.Member Scene = Package("scene", [Slot("card")]);

	private static PackageSlotChange Only(IReadOnlyList<PackageSlotChange> changes) => changes.Single();

	[Test]
	public async Task AContributionToAnInstalledHostsSlotIsAdded()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene/card")]), null, [Scene]));

		await Assert.That(change).IsEqualTo(new PackageSlotChange("scene/card", true, PackageSlotAction.Add));
	}

	[Test]
	public async Task AContributionWithoutItsHostIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene/card")]), null, []));

		await Assert.That(change.Action).IsEqualTo(PackageSlotAction.Blocked);
		await Assert.That(change.Detail).IsEqualTo("It needs the scene package.");
	}

	[Test]
	public async Task AContributionToASlotTheHostsVersionLacksIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene/pose")]), null, [Scene]));

		await Assert.That(change.Detail).IsEqualTo("scene 1.0.0 has no slot named 'pose'.");
	}

	[Test]
	public async Task AContributionOfTheWrongFormIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("audit", contributions: [FillsWithType("scene/card")]), null, [Scene]));

		await Assert.That(change.Detail).IsEqualTo("scene/card takes attributes on a softcode package's objects.");
	}

	[Test]
	public async Task AnExclusiveSlotTakesOneOwner()
	{
		var host = Package("sheet", [Slot("renderer", PackageSlotKind.Exclusive)]);
		var fate = Package("sheet-fate", contributions: [Fills("sheet/renderer")]);

		var second = Only(PackageSlotCheck.Plan(Package("sheet-d20", contributions: [Fills("sheet/renderer")]), null, [host, fate]));

		await Assert.That(second.Detail).IsEqualTo("sheet/renderer has one owner, and sheet-fate fills it.");
	}

	private static IReadOnlyList<string> Order(string[] fillers, string[] preferred, params (string Package, string Needs)[] edges)
		=> PackageSlotCheck.Ordered([.. fillers.Select(id => (id, Fills("scene/card")))], preferred,
			id => edges.Where(e => e.Package == id).Select(e => e.Needs)).Select(f => f.Package).ToList();

	[Test]
	public async Task FillersKeepTheAdminsOrder_AndANewOneGoesLast()
	{
		await Assert.That(Order(["a", "b", "c", "new"], ["c", "a", "b"])).IsEquivalentTo(new[] { "c", "a", "b", "new" }, CollectionOrdering.Matching)
			.Because("the admin's order stands, and a filler not in it yet comes after");
	}

	[Test]
	public async Task NewFillersWithNoPlaceYetGoByPackageId()
	{
		await Assert.That(Order(["zeta", "alpha", "mid"], [])).IsEquivalentTo(new[] { "alpha", "mid", "zeta" }, CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFillerRunsAfterAFillerItNeeds_WhateverTheAdminsOrder()
	{
		await Assert.That(Order(["seal", "casefiles", "other"], ["seal", "other", "casefiles"], ("seal", "casefiles")))
			.IsEquivalentTo(new[] { "casefiles", "seal", "other" }, CollectionOrdering.Matching)
			.Because("seal moves only as far as it must: just after casefiles, which it needs");
	}

	[Test]
	public async Task ANeedThroughAPackageThatFillsNothingStillCounts()
	{
		await Assert.That(Order(["seal", "casefiles"], ["seal", "casefiles"], ("seal", "middle"), ("middle", "casefiles")))
			.IsEquivalentTo(new[] { "casefiles", "seal" }, CollectionOrdering.Matching);
	}

	[Test]
	public async Task PrerequisitesAFillerNeedsKeepTheAdminsOrderBetweenThem()
	{
		await Assert.That(Order(["seal", "pins", "casefiles"], ["seal", "pins", "casefiles"],
				("seal", "casefiles"), ("seal", "pins")))
			.IsEquivalentTo(new[] { "pins", "casefiles", "seal" }, CollectionOrdering.Matching)
			.Because("nothing puts casefiles before pins, so the admin's order between them stands");
	}

	[Test]
	public async Task ASlotsListIsReadBackIntoPackages()
	{
		var listed = PackageSlotCheck.ListedPackages("#20:1/TRANSFORM`CARD junk #12:5/transform`card`seal #99/X",
			[("seal", new DBRef(12, 5), "TRANSFORM`CARD`SEAL"), ("pins", new DBRef(20, 1), "TRANSFORM`CARD")]);

		await Assert.That(listed).IsEquivalentTo(new[] { "pins", "seal" });
	}

	[Test]
	public async Task AnUpdateThatDropsAFilledSlotIsBlocked_AndAnEmptyOneIsRemoved()
	{
		var safety = Package("scene-safety", contributions: [Fills("scene/card")]);
		var previous = Package("scene", [Slot("card"), Slot("unused")]);

		var changes = PackageSlotCheck.Plan(Package("scene", version: "2.0.0"), previous, [safety]);

		await Assert.That(changes).IsEquivalentTo(new[]
		{
			new PackageSlotChange("scene/card", false, PackageSlotAction.Blocked, "This version drops the slot, and scene-safety fills it."),
			new PackageSlotChange("scene/unused", false, PackageSlotAction.Remove)
		});
	}

	[Test]
	public async Task AnUpdateThatReshapesAFilledSlotIsBlocked_AndAnyOtherChangeIsAllowed()
	{
		var safety = Package("scene-safety", contributions: [Fills("scene/card")]);
		var previous = Package("scene", [Slot("card"), Slot("unused")]);

		var changes = PackageSlotCheck.Plan(
			Package("scene", [Slot("card", PackageSlotKind.List), Slot("unused", PackageSlotKind.List)]), previous, [safety]);

		await Assert.That(changes.Select(c => (c.Slot, c.Action))).IsEquivalentTo(new[]
		{
			("scene/card", PackageSlotAction.Blocked),
			("scene/unused", PackageSlotAction.Change)
		});
	}

	[Test]
	public async Task ContributionsAreKeptChangedAndRemovedAgainstThePreviousVersion()
	{
		var host = Package("scene", [Slot("card"), Slot("summary"), Slot("old")]);
		var previous = Package("safety", contributions: [Fills("scene/card"), Fills("scene/summary"), Fills("scene/old")]);

		var changes = PackageSlotCheck.Plan(
			Package("safety", contributions: [Fills("scene/card"), Fills("scene/summary", "TRANSFORM`Y")]), previous, [host]);

		await Assert.That(changes.Select(c => (c.Slot, c.Action))).IsEquivalentTo(new[]
		{
			("scene/card", PackageSlotAction.Keep),
			("scene/summary", PackageSlotAction.Change),
			("scene/old", PackageSlotAction.Remove)
		});
	}

	[Test]
	public async Task APackageFillsItsOwnSlotAndTheEngines()
	{
		var changes = PackageSlotCheck.Plan(
			Package("audit", [Slot("log", accepts: PackageSlotForm.Type)],
				[FillsWithType("audit/log"), FillsWithType("engine/command"), FillsWithType("engine/nowhere")]), null, []);

		await Assert.That(changes.Where(c => c.Contribution).Select(c => (c.Slot, c.Action, c.Detail))).IsEquivalentTo(new (string, PackageSlotAction, string?)[]
		{
			("audit/log", PackageSlotAction.Add, null),
			("engine/command", PackageSlotAction.Add, null),
			("engine/nowhere", PackageSlotAction.Blocked, "This server has no slot named 'engine/nowhere'.")
		});
	}

	[Test]
	public async Task EachHostFilledIsAnImpliedDependencyUnlessDependsNamesIt()
	{
		var constraint = VersionConstraint.TryParse(">=1.30", out var parsed) ? parsed : VersionConstraint.Any;
		var manifest = new PackageManifest(new(1, 28), "safety", new(1, 0, 0), [], "safety", null, null, [], null, null, null,
			[], [], new Dictionary<string, PackageConfigureSpec>(), [])
		{
			Dependencies = [new PackageDependencySpec("scene", constraint)],
			Contributes = [Fills("scene/card"), Fills("finger/card"), Fills("safety/own"), FillsWithType("engine/command")]
		};

		var dependencies = PackageSlotCheck.EffectiveDependencies(manifest);

		await Assert.That(dependencies.Select(d => (d.PackageId, d.Constraint.ToString()))).IsEquivalentTo(new[]
		{
			("scene", constraint.ToString()),
			("finger", VersionConstraint.Any.ToString())
		});
	}

	[Test]
	public async Task SlotsAndContributionsSurviveTheirStoredForm()
	{
		PackageSlotSpec[] slots = [Slot("card"), Slot("service", PackageSlotKind.List, PackageSlotForm.Type) with { Limit = 3 }];
		PackageContributionSpec[] contributions = [Fills("scene/card"), FillsWithType("engine/command")];

		var readSlots = PackageSlotsJson.Slots(PackageSlotsJson.ToJson(slots));
		var readContributions = PackageSlotsJson.Contributions(PackageSlotsJson.ToJson(contributions));

		await Assert.That(readSlots).IsEquivalentTo(slots);
		await Assert.That(readContributions).IsEquivalentTo(contributions);
	}
}
