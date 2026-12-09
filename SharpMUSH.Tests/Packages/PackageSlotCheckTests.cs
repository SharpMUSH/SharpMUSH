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

	private static PackageContributionSpec Fills(string slot, string[]? after = null, string[]? before = null)
		=> new(slot, PackageSlotForm.Attribute, after ?? [], before ?? [], "obj", "TRANSFORM`X");

	private static PackageContributionSpec FillsWithType(string slot)
		=> new(slot, PackageSlotForm.Type, [], [], TypeName: "A.B");

	private static PackageSlotCheck.Member Package(string id, PackageSlotSpec[]? slots = null,
		PackageContributionSpec[]? contributions = null, string? replaces = null, string version = "1.0.0")
		=> new(id, version, replaces, slots ?? [], contributions ?? []);

	private static readonly PackageSlotCheck.Member Scene = Package("scene", [Slot("card")]);

	private static PackageSlotChange Only(IReadOnlyList<PackageSlotChange> changes) => changes.Single();

	[Test]
	public async Task AContributionToAnInstalledHostsSlotIsAdded()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene.card")]), null, [Scene]));

		await Assert.That(change).IsEqualTo(new PackageSlotChange("scene.card", true, PackageSlotAction.Add));
	}

	[Test]
	public async Task AContributionWithoutItsHostIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene.card")]), null, []));

		await Assert.That(change.Action).IsEqualTo(PackageSlotAction.Blocked);
		await Assert.That(change.Detail).IsEqualTo("It needs the scene package.");
	}

	[Test]
	public async Task AContributionToASlotTheHostsVersionLacksIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("safety", contributions: [Fills("scene.pose")]), null, [Scene]));

		await Assert.That(change.Detail).IsEqualTo("scene 1.0.0 has no slot pose.");
	}

	[Test]
	public async Task AContributionOfTheWrongFormIsBlocked()
	{
		var change = Only(PackageSlotCheck.Plan(Package("audit", contributions: [FillsWithType("scene.card")]), null, [Scene]));

		await Assert.That(change.Detail).IsEqualTo("scene.card takes attributes on a softcode package's objects.");
	}

	[Test]
	public async Task AnExclusiveSlotTakesOneOwnerUnlessTheNewOneReplacesIt()
	{
		var host = Package("sheet", [Slot("renderer", PackageSlotKind.Exclusive)]);
		var fate = Package("sheet-fate", contributions: [Fills("sheet.renderer")]);

		var second = Only(PackageSlotCheck.Plan(Package("sheet-d20", contributions: [Fills("sheet.renderer")]), null, [host, fate]));
		var replacing = Only(PackageSlotCheck.Plan(
			Package("sheet-fate2", contributions: [Fills("sheet.renderer")], replaces: "sheet-fate"), null, [host, fate]));

		await Assert.That(second.Detail).IsEqualTo("sheet.renderer has one owner, and sheet-fate fills it.");
		await Assert.That(replacing.Action).IsEqualTo(PackageSlotAction.Add);
	}

	[Test]
	public async Task OrderingLinksThatMakeALoopAreBlocked()
	{
		var availability = Package("scene-availability", contributions: [Fills("scene.card", after: ["scene-safety"])]);

		var change = Only(PackageSlotCheck.Plan(
			Package("scene-safety", contributions: [Fills("scene.card", after: ["scene-availability"])]), null, [Scene, availability]));

		await Assert.That(change.Action).IsEqualTo(PackageSlotAction.Blocked);
		await Assert.That(change.Detail).Contains("Its order makes a loop:");
		await Assert.That(change.Detail).Contains("scene-safety");
		await Assert.That(change.Detail).Contains("scene-availability");
	}

	[Test]
	public async Task ABeforeLinkCountsAsTheOtherPackagesAfterLink()
	{
		var availability = Package("scene-availability", contributions: [Fills("scene.card", before: ["scene-safety"])]);

		var change = Only(PackageSlotCheck.Plan(
			Package("scene-safety", contributions: [Fills("scene.card", before: ["scene-availability"])]), null, [Scene, availability]));

		await Assert.That(change.Action).IsEqualTo(PackageSlotAction.Blocked);
	}

	[Test]
	public async Task ALinkToAPackageThatDoesNotFillTheSlotOrdersNothing()
	{
		var change = Only(PackageSlotCheck.Plan(
			Package("scene-safety", contributions: [Fills("scene.card", after: ["scene-availability"])]), null, [Scene]));

		await Assert.That(change.Action).IsEqualTo(PackageSlotAction.Add);
	}

	[Test]
	public async Task AnUpdateThatDropsAFilledSlotIsBlocked_AndAnEmptyOneIsRemoved()
	{
		var safety = Package("scene-safety", contributions: [Fills("scene.card")]);
		var previous = Package("scene", [Slot("card"), Slot("unused")]);

		var changes = PackageSlotCheck.Plan(Package("scene", version: "2.0.0"), previous, [safety]);

		await Assert.That(changes).IsEquivalentTo(new[]
		{
			new PackageSlotChange("scene.card", false, PackageSlotAction.Blocked, "This version drops the slot, and scene-safety fills it."),
			new PackageSlotChange("scene.unused", false, PackageSlotAction.Remove)
		});
	}

	[Test]
	public async Task AnUpdateThatReshapesAFilledSlotIsBlocked_AndAnyOtherChangeIsAllowed()
	{
		var safety = Package("scene-safety", contributions: [Fills("scene.card")]);
		var previous = Package("scene", [Slot("card"), Slot("unused")]);

		var changes = PackageSlotCheck.Plan(
			Package("scene", [Slot("card", PackageSlotKind.List), Slot("unused", PackageSlotKind.List)]), previous, [safety]);

		await Assert.That(changes.Select(c => (c.Slot, c.Action))).IsEquivalentTo(new[]
		{
			("scene.card", PackageSlotAction.Blocked),
			("scene.unused", PackageSlotAction.Change)
		});
	}

	[Test]
	public async Task ContributionsAreKeptChangedAndRemovedAgainstThePreviousVersion()
	{
		var host = Package("scene", [Slot("card"), Slot("summary"), Slot("old")]);
		var previous = Package("safety", contributions: [Fills("scene.card"), Fills("scene.summary"), Fills("scene.old")]);

		var changes = PackageSlotCheck.Plan(
			Package("safety", contributions: [Fills("scene.card"), Fills("scene.summary", after: ["x"])]), previous, [host]);

		await Assert.That(changes.Select(c => (c.Slot, c.Action))).IsEquivalentTo(new[]
		{
			("scene.card", PackageSlotAction.Keep),
			("scene.summary", PackageSlotAction.Change),
			("scene.old", PackageSlotAction.Remove)
		});
	}

	[Test]
	public async Task APackageFillsItsOwnSlotAndTheEngines()
	{
		var changes = PackageSlotCheck.Plan(
			Package("audit", [Slot("log", accepts: PackageSlotForm.Type)],
				[FillsWithType("audit.log"), FillsWithType("engine.command"), FillsWithType("engine.nowhere")]), null, []);

		await Assert.That(changes.Where(c => c.Contribution).Select(c => (c.Slot, c.Action, c.Detail))).IsEquivalentTo(new (string, PackageSlotAction, string?)[]
		{
			("audit.log", PackageSlotAction.Add, null),
			("engine.command", PackageSlotAction.Add, null),
			("engine.nowhere", PackageSlotAction.Blocked, "This server has no slot engine.nowhere.")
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
			Contributes = [Fills("scene.card"), Fills("finger.card"), Fills("safety.own"), FillsWithType("engine.command")]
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
		PackageContributionSpec[] contributions = [Fills("scene.card", ["a"], ["b"]), FillsWithType("engine.command")];

		var readSlots = PackageSlotsJson.Slots(PackageSlotsJson.ToJson(slots));
		var readContributions = PackageSlotsJson.Contributions(PackageSlotsJson.ToJson(contributions));

		await Assert.That(readSlots).IsEquivalentTo(slots);
		await Assert.That(readContributions.Select(c => (c.Slot, c.Form, c.Ref, c.Attribute, c.TypeName, string.Join(",", c.After), string.Join(",", c.Before))))
			.IsEquivalentTo(contributions.Select(c => (c.Slot, c.Form, c.Ref, c.Attribute, c.TypeName, string.Join(",", c.After), string.Join(",", c.Before))));
	}
}
