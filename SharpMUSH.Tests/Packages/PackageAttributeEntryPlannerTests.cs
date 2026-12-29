using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>What a package's attribute entries (format 1.5) do on install, upgrade and removal.</summary>
public class PackageAttributeEntryPlannerTests
{
	private static readonly PackageAttributeEntrySpec Status =
		new("JOB`STATUS", ["no_command"], Enum: ["new", "held", "closed"]);

	private static PackageDeclarations Declared(params PackageAttributeEntrySpec[] entries) => new([], [], [], [], entries);

	private static PackageDeclarationLiveState Live(
		IReadOnlyList<SharpAttributeEntry>? table = null,
		IReadOnlyDictionary<(PackageDeclarationKind, string), string>? others = null,
		IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyList<string>>>? copies = null,
		IReadOnlyDictionary<string, long>? indexCopies = null)
		=> new(
			[.. Categories.RoleSeeds],
			[.. Categories.PermissionSeeds],
			[],
			[],
			new HashSet<string>(),
			others ?? new Dictionary<(PackageDeclarationKind, string), string>(),
			table ?? [],
			PackageManifestService.AttributeEntryFlags,
			copies,
			indexCopies);

	private static SharpAttributeEntry Entry(PackageAttributeEntrySpec spec) => new()
	{
		Name = spec.Name, DefaultFlags = [.. spec.Flags], Limit = spec.Limit, Enum = spec.Enum?.ToArray(), EnumDelimiter = spec.EnumDelimiter,
		Index = spec.Index is { } index ? new AttributeIndexDefinition(index, true, 0) : null,
		Watch = spec.Watch,
		ObjidList = spec.Objids
	};

	private static PackageDeclarationChange ChangeOf(PackageDeclarationPlan plan, string name)
		=> plan.Changes.Single(c => c.Kind == PackageDeclarationKind.Attribute && c.Name == name);

	private static readonly PackageAttributeEntrySpec Friends = new("FRIENDS", []) { Objids = true };

	private static PackageDeclarationLiveState LiveWithConflict(params SharpAttributeEntry[] table) => Live(table) with
	{
		ObjidConflicts = new Dictionary<string, ObjidListConflicts>
		{
			["FRIENDS"] = new([new ObjidListConflict(new DBRef(5, 100), "Bob")], 1)
		}
	};

	[Test]
	public async Task AnObjectIdEntryIsCreatedAndSaysSo()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Friends), null, Live(), 5);

		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(ChangeOf(plan, "FRIENDS").Detail!).Contains("Stores object IDs only.");
		await Assert.That(plan.AttributeEntryWrites.Single().Entry.Objids).IsTrue();
	}

	[Test]
	public async Task CopiesThatHoldSomethingElseBlockAnObjectIdEntry()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Friends), null, LiveWithConflict(), 5);

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(ChangeOf(plan, "FRIENDS").Detail!).Contains("1 existing copy holds something else, such as \"Bob\" on #5.");
	}

	[Test]
	public async Task TheGamesEntryMustStoreObjectIdsOnlyToo()
	{
		var theirs = Entry(Friends with { Objids = false });
		await Assert.That(ChangeOf(PackageDeclarationPlanner.Plan(Declared(Friends), null, Live([theirs]), 5), "FRIENDS").Detail!)
			.Contains("@attribute/objids FRIENDS");
		await Assert.That(ChangeOf(PackageDeclarationPlanner.Plan(Declared(Friends), null, Live([Entry(Friends)]), 5), "FRIENDS").Action)
			.IsEqualTo(PackageDeclarationAction.Existing);
	}

	[Test]
	public async Task AnUpgradeCanStartStoringObjectIdsOnlyUnlessStaffGaveTheEntryAnEnum()
	{
		var before = Friends with { Objids = false };
		var owned = Declared(before);

		var plan = PackageDeclarationPlanner.Plan(Declared(Friends), owned, Live([Entry(before)]), 5);
		await Assert.That(ChangeOf(plan, "FRIENDS").Detail!).Contains("It stores object IDs only from now on.");

		var refused = PackageDeclarationPlanner.Plan(Declared(Friends), owned, Live([Entry(before with { Enum = ["a"] })]), 5);
		await Assert.That(refused.IsBlocked).IsTrue();
		await Assert.That(ChangeOf(refused, "FRIENDS").Detail!).Contains("has an enum");
	}

	[Test]
	public async Task AnUpgradeCannotAddAnEnumToAnEntryStaffMadeStoreObjectIdsOnly()
	{
		var before = Friends with { Objids = false };

		var plan = PackageDeclarationPlanner.Plan(Declared(before with { Enum = ["a"] }), Declared(before), Live([Entry(Friends)]), 5);

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(ChangeOf(plan, "FRIENDS").Detail!).Contains("@attribute/objids FRIENDS=off");
	}

	[Test]
	public async Task AFreshInstallCreatesAndOwnsTheEntry()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), null, Live(), 5);

		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(ChangeOf(plan, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.Create);
		var write = plan.AttributeEntryWrites.Single();
		await Assert.That(write.Entry.SameAs(Status)).IsTrue();
		await Assert.That(write.Retroactive).IsFalse();
		await Assert.That(plan.Owned.AttributeEntries.Single().SameAs(Status)).IsTrue();
	}

	[Test]
	public async Task AnEntryTheGameHasThatAgreesIsLeftAlone()
	{
		var theirs = Entry(Status with { Flags = ["wizard"] });
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), null, Live([theirs]), 5);

		await Assert.That(plan.IsBlocked).IsFalse();
		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Existing);
		await Assert.That(change.Detail!).Contains("default flags stay WIZARD");
		await Assert.That(plan.AttributeEntryWrites).IsEmpty();
		await Assert.That(plan.Owned.AttributeEntries).IsEmpty();
	}

	[Test]
	public async Task AnEntryTheGameHasWithNoRestrictionDeclaredIsTheGames()
	{
		var theirs = Entry(Status);
		var plan = PackageDeclarationPlanner.Plan(Declared(new PackageAttributeEntrySpec("JOB`STATUS", ["no_command"])), null, Live([theirs]), 5);

		await Assert.That(ChangeOf(plan, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.Existing);
	}

	[Test]
	[Arguments("enum")]
	[Arguments("limit")]
	public async Task AnEntryTheGameHasThatContradictsBlocks(string kind)
	{
		var theirs = kind == "enum"
			? Entry(Status with { Enum = ["open", "closed"] })
			: Entry(Status with { Enum = null, Limit = "^[a-z]+$" });
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), null, Live([theirs]), 5);

		await Assert.That(plan.IsBlocked).IsTrue();
		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Blocked);
		await Assert.That(change.Detail!).Contains("enum new held closed");
		await Assert.That(plan.AttributeEntryWrites).IsEmpty();
	}

	[Test]
	public async Task AnEntryAnotherPackageOwnsBlocks()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), null,
			Live([Entry(Status)], new Dictionary<(PackageDeclarationKind, string), string> { [(PackageDeclarationKind.Attribute, "JOB`STATUS")] = "jobs-classic" }), 5);

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(ChangeOf(plan, "JOB`STATUS").Detail!).Contains("jobs-classic");
	}

	[Test]
	public async Task AFlagTheGameLacksBlocks()
	{
		var live = Live() with { AttributeFlags = new HashSet<string> { "wizard" } };
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), null, live, 5);

		await Assert.That(ChangeOf(plan, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.Blocked);
	}

	[Test]
	public async Task AnUnchangedOwnedEntryStays()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), Declared(Status), Live([Entry(Status)]), 5);

		await Assert.That(ChangeOf(plan, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.NoChange);
		await Assert.That(plan.AttributeEntryWrites).IsEmpty();
		await Assert.That(plan.Owned.AttributeEntries.Single().SameAs(Status)).IsTrue();
	}

	/// <summary>
	/// The administrator changed the flags; the new version changes only the enum. The game's flags stay and the
	/// new enum goes in.
	/// </summary>
	[Test]
	public async Task AnUpgradeMergesFieldByField()
	{
		var mine = Entry(Status with { Flags = ["no_command", "wizard"] });
		var next = Status with { Enum = ["new", "held", "closed", "reopened"] };
		var plan = PackageDeclarationPlanner.Plan(Declared(next), Declared(Status), Live([mine]), 5);

		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Update);
		var written = plan.AttributeEntryWrites.Single().Entry;
		await Assert.That(written.Flags).IsEquivalentTo(["no_command", "wizard"]);
		await Assert.That(written.Enum!).IsEquivalentTo(["new", "held", "closed", "reopened"]);
		await Assert.That(plan.Owned.AttributeEntries.Single().SameAs(next)).IsTrue();
	}

	/// <summary>The administrator replaced the enum with a limit; a version that changes only the flags keeps the limit.</summary>
	[Test]
	public async Task AnUpgradeKeepsTheGamesRestrictionWhenTheVersionLeavesItAlone()
	{
		var mine = Entry(Status with { Enum = null, Limit = "^[a-z]+$" });
		var next = Status with { Flags = ["no_command", "safe"] };
		var plan = PackageDeclarationPlanner.Plan(Declared(next), Declared(Status), Live([mine]), 5);

		var written = plan.AttributeEntryWrites.Single().Entry;
		await Assert.That(written.Flags).IsEquivalentTo(["no_command", "safe"]);
		await Assert.That(written.Limit).IsEqualTo("^[a-z]+$");
		await Assert.That(written.Enum).IsNull();
	}

	[Test]
	public async Task AnOwnedEntryTheGameDeletedIsMadeAgain()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Status), Declared(Status), Live(), 5);

		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Create);
		await Assert.That(change.Detail!).Contains("deleted");
	}

	[Test]
	public async Task ADroppedEntryAndUninstallRemoveIt()
	{
		var dropped = PackageDeclarationPlanner.Plan(Declared(), Declared(Status), Live([Entry(Status)]), 5);
		await Assert.That(ChangeOf(dropped, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.Remove);
		await Assert.That(dropped.AttributeEntryRemovals.Single()).IsEqualTo("JOB`STATUS");
		await Assert.That(dropped.Owned.AttributeEntries).IsEmpty();

		var uninstall = PackageDeclarationPlanner.Plan(PackageDeclarations.None, Declared(Status), Live([Entry(Status)]), 5);
		await Assert.That(uninstall.AttributeEntryRemovals.Single()).IsEqualTo("JOB`STATUS");

		// Already gone: nothing to remove.
		var gone = PackageDeclarationPlanner.Plan(PackageDeclarations.None, Declared(Status), Live(), 5);
		await Assert.That(gone.AttributeEntryRemovals).IsEmpty();
		await Assert.That(gone.Changes).IsEmpty();
	}

	/// <summary>
	/// A retroactive entry counts the copies already on objects whose flags differ from the new defaults, a copy's
	/// branch flag aside; the review screen shows the count and waits for a confirm.
	/// </summary>
	[Test]
	public async Task ARetroactiveEntryCountsTheCopiesItChanges()
	{
		var retro = Status with { Retroactive = true };
		IReadOnlyList<IReadOnlyList<string>> found = [["no_command"], ["no_command", "branch"], [], ["wizard"]];
		var copies = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> { ["JOB`STATUS"] = found };
		var plan = PackageDeclarationPlanner.Plan(Declared(retro), null, Live(copies: copies), 5);

		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Retroactive).IsEqualTo(2);
		await Assert.That(change.Detail!).Contains("2 existing copies");
		await Assert.That(plan.AttributeEntryWrites.Single().Retroactive).IsTrue();
	}

	[Test]
	public async Task ARetroactiveEntryWhoseFlagsDoNotChangeChangesNoCopies()
	{
		var retro = Status with { Retroactive = true };
		var next = retro with { Enum = ["new", "closed"] };
		var plan = PackageDeclarationPlanner.Plan(Declared(next), Declared(retro), Live([Entry(retro)]), 5);

		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Update);
		await Assert.That(change.Retroactive).IsNull();
		await Assert.That(plan.AttributeEntryWrites.Single().Retroactive).IsFalse();
	}

	[Test]
	public async Task AVersionThatTurnsRetroactiveOnChangesTheCopies()
	{
		var retro = Status with { Retroactive = true };
		IReadOnlyList<IReadOnlyList<string>> found = [["no_command"], []];
		var copies = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> { ["JOB`STATUS"] = found };
		var plan = PackageDeclarationPlanner.Plan(Declared(retro), Declared(Status), Live([Entry(Status)], copies: copies), 5);

		var change = ChangeOf(plan, "JOB`STATUS");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Update);
		await Assert.That(change.Retroactive).IsEqualTo(1);
		await Assert.That(plan.AttributeEntryWrites.Single().Retroactive).IsTrue();
	}

	[Test]
	public async Task AnEntryAlreadyRetroactiveWithNothingChangedStays()
	{
		var retro = Status with { Retroactive = true };
		var plan = PackageDeclarationPlanner.Plan(Declared(retro), Declared(retro), Live([Entry(retro)]), 5);

		await Assert.That(ChangeOf(plan, "JOB`STATUS").Action).IsEqualTo(PackageDeclarationAction.NoChange);
		await Assert.That(plan.AttributeEntryWrites).IsEmpty();
	}

	private static readonly PackageAttributeEntrySpec Level =
		new("JOB`LEVEL", [], Index: new AttributeIndexOptions(Numeric: true));

	[Test]
	public async Task AnIndexedEntrySaysHowManyObjectsItBuildsOver()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Level), null,
			Live(indexCopies: new Dictionary<string, long> { ["JOB`LEVEL"] = 42 }), 5);

		var change = ChangeOf(plan, "JOB`LEVEL");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Create);
		await Assert.That(change.Detail!).Contains("Builds an index");
		await Assert.That(change.Detail!).Contains("on 42 objects");
		await Assert.That(plan.AttributeEntryWrites.Single().Entry.Index).IsEqualTo(Level.Index);
	}

	[Test]
	public async Task TheGamesEntryWithoutTheIndexBlocks()
	{
		var theirs = Entry(Level with { Index = null });
		var plan = PackageDeclarationPlanner.Plan(Declared(Level), null, Live([theirs]), 5);

		var change = ChangeOf(plan, "JOB`LEVEL");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Blocked);
		await Assert.That(change.Detail!).Contains("@attribute/index JOB`LEVEL=numeric");
	}

	[Test]
	public async Task TheGamesEntryWithTheSameIndexIsUsed()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Level), null, Live([Entry(Level)]), 5);

		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(ChangeOf(plan, "JOB`LEVEL").Action).IsEqualTo(PackageDeclarationAction.Existing);
	}

	[Test]
	public async Task AnUpgradeThatAddsAnIndexUpdatesTheEntry()
	{
		var before = Level with { Index = null };
		var plan = PackageDeclarationPlanner.Plan(Declared(Level), Declared(before),
			Live([Entry(before)], indexCopies: new Dictionary<string, long> { ["JOB`LEVEL"] = 1 }), 5);

		var change = ChangeOf(plan, "JOB`LEVEL");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Update);
		await Assert.That(change.Detail!).Contains("on 1 object.");
		await Assert.That(plan.AttributeEntryWrites.Single().Entry.Index).IsEqualTo(Level.Index);
	}

	[Test]
	public async Task AnIndexStaffChangedSurvivesAnUpgradeThatKeepsTheDeclaredOne()
	{
		var staffs = Level with { Index = new AttributeIndexOptions(Numeric: true, Exact: true) };
		var plan = PackageDeclarationPlanner.Plan(Declared(Level), Declared(Level), Live([Entry(staffs)]), 5);

		await Assert.That(ChangeOf(plan, "JOB`LEVEL").Action).IsEqualTo(PackageDeclarationAction.NoChange);
	}

	private static readonly PackageAttributeEntrySpec Hp = new("HP", [], Watch: "WATCH`HP WATCH`HP`*");

	[Test]
	public async Task AWatchedEntrySaysSoWhenCreated()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Hp), null, Live(), 5);

		var change = ChangeOf(plan, "HP");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Create);
		await Assert.That(change.Detail!).Contains("Watched: every change runs the event handler's WATCH`HP WATCH`HP`*.");
		await Assert.That(plan.AttributeEntryWrites.Single().Entry.Watch).IsEqualTo(Hp.Watch);
	}

	[Test]
	public async Task TheGamesEntryWithoutTheWatchBlocks()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Hp), null, Live([Entry(Hp with { Watch = null })]), 5);

		var change = ChangeOf(plan, "HP");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Blocked);
		await Assert.That(change.Detail!).Contains("@attribute/watch HP=WATCH`HP WATCH`HP`*");
	}

	[Test]
	public async Task TheGamesEntryWithTheSameWatchIsUsed()
	{
		var plan = PackageDeclarationPlanner.Plan(Declared(Hp), null, Live([Entry(Hp)]), 5);

		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(ChangeOf(plan, "HP").Action).IsEqualTo(PackageDeclarationAction.Existing);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnUpgradeThatAddsOrDropsAWatchUpdatesTheEntry(bool adds)
	{
		var (before, after) = adds ? (Hp with { Watch = null }, Hp) : (Hp, Hp with { Watch = null });
		var plan = PackageDeclarationPlanner.Plan(Declared(after), Declared(before), Live([Entry(before)]), 5);

		var change = ChangeOf(plan, "HP");
		await Assert.That(change.Action).IsEqualTo(PackageDeclarationAction.Update);
		await Assert.That(change.Detail!).Contains(adds
			? "Its no watch becomes watch WATCH`HP WATCH`HP`*."
			: "Its watch WATCH`HP WATCH`HP`* becomes no watch.");
		await Assert.That(plan.AttributeEntryWrites.Single().Entry.Watch).IsEqualTo(after.Watch);
	}

	[Test]
	public async Task AWatchStaffChangedSurvivesAnUpgradeThatKeepsTheDeclaredOne()
	{
		var staffs = Hp with { Watch = "WATCH`HP`MINE" };
		var plan = PackageDeclarationPlanner.Plan(Declared(Hp), Declared(Hp), Live([Entry(staffs)]), 5);

		await Assert.That(ChangeOf(plan, "HP").Action).IsEqualTo(PackageDeclarationAction.NoChange);
	}
}
