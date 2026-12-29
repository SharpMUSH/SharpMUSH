using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// Attributes that store object IDs only (<c>LightningDatabase.ObjidLists.cs</c>): what a write stores, and that no
/// list names an object that does not exist, whichever way the object or the list changed.
/// </summary>
public class ObjidListTests : LightningDatabaseFixture
{
	private const string Friends = "FRIENDS";

	private async Task<SharpPlayer> God() => (await Db.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();

	private async Task<DBRef> ThingAsync(string name)
	{
		var room = (await Db.GetObjectNodeAsync(new DBRef(2))).Expect<AnySharpObject>().AsOptionalContainer.Expect<AnySharpContainer>();
		var number = (await Db.CreateThingAsync(name, room, await God(), room)).Number;
		return (await Db.GetObjectNodeAsync(new DBRef(number))).Expect<AnySharpObject>().Object().DBRef;
	}

	private async Task SetAsync(DBRef holder, string value, string name = Friends)
		=> await Db.SetAttributeAsync(new DBRef(holder.Number), name.Split('`'), MarkupText.Plain(value), await God());

	private async Task<string?> GetAsync(DBRef holder, string name = Friends)
		=> (await Db.GetAttributeAsync(new DBRef(holder.Number), name.Split('`')).ToListAsync()).LastOrDefault()?.Value.ToPlainText();

	private async Task<ObjidListSet> TurnOnAsync(string name = Friends)
	{
		await Db.CreateOrUpdateAttributeEntryAsync(name, []);
		return (await Db.SetAttributeObjidsAsync(name, true)).Expect<ObjidListSet>();
	}

	private Task RecoverAsync(DBRef objid)
		=> Db.RestoreRecoverEntryAsync(new RecoverRestore(objid, new DBRef(1), new DBRef(2), new DBRef(2), null, null, false)).AsTask();

	[Test]
	public async Task AWriteStoresObjidsAndLeavesOutObjectsThatDoNotExist()
	{
		await TurnOnAsync();
		var (holder, a, b) = (await ThingAsync("Holder"), await ThingAsync("A"), await ThingAsync("B"));

		await SetAsync(holder, $"#{b.Number}  {a} #99999 #{a.Number}:5 word {b}");

		await Assert.That(await GetAsync(holder)).IsEqualTo($"{b} {a} {b}")
			.Because("order and repeats stay, and an objid of another creation time names nothing");
		await Assert.That(Dump(Tables.AttrObjid).Length).IsEqualTo(2);

		await SetAsync(holder, a.ToString());
		await Assert.That(Dump(Tables.AttrObjid).Length).IsEqualTo(1);
		await SetAsync(holder, "");
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task DestroyingAnObjectTakesItOutOfEveryList(bool retire)
	{
		await TurnOnAsync();
		await TurnOnAsync("PARTY`MEMBERS");
		var (one, two, a, b) = (await ThingAsync("One"), await ThingAsync("Two"), await ThingAsync("A"), await ThingAsync("B"));
		await SetAsync(one, $"{a} {b} {a}");
		await SetAsync(two, $"{a}", "PARTY`MEMBERS");
		await SetAsync(a, $"{a} {b}");

		var changes = (retire ? await Db.RetireObjectFromListsAsync(a, null) : await Db.DeleteObjectFromListsAsync(a)).Expect<ObjidListChanges>();

		await Assert.That(await GetAsync(one)).IsEqualTo(b.ToString());
		await Assert.That(await GetAsync(two, "PARTY`MEMBERS")).IsEqualTo("");
		await Assert.That(changes.Changes.Select(change => (change.Holder, change.Name))).IsEquivalentTo([(one, Friends), (two, "PARTY`MEMBERS")]);
		await Assert.That(changes.Changes.First(change => change.Holder == one).OldValue.ToPlainText()).IsEqualTo($"{a} {b} {a}");
		await Assert.That(Dump(Tables.AttrObjid).Length).IsEqualTo(1).Because("only One's row for B is left");
	}

	[Test]
	public async Task ANewObjectWithAnOldNumberIsNotInTheList()
	{
		await TurnOnAsync();
		var (holder, a) = (await ThingAsync("Holder"), await ThingAsync("A"));
		await SetAsync(holder, a.ToString());
		await Db.DeleteObjectAsync(a);

		await Assert.That(await GetAsync(holder)).IsEqualTo("");
		await SetAsync(holder, a.ToString());
		await Assert.That(await GetAsync(holder)).IsEqualTo("");
	}

	[Test]
	public async Task ARecoveredObjectKeepsItsOwnListsCleanAndIsNotPutBackInOthers()
	{
		await TurnOnAsync();
		var (other, holder, a, b) = (await ThingAsync("Other"), await ThingAsync("Holder"), await ThingAsync("A"), await ThingAsync("B"));
		await SetAsync(other, holder.ToString());
		await SetAsync(holder, $"{a} {b}");
		await Db.RetireObjectAsync(holder, null);
		await Db.RetireObjectAsync(a, null);

		await RecoverAsync(holder);

		await Assert.That(await GetAsync(holder)).IsEqualTo(b.ToString());
		await Assert.That(await GetAsync(other)).IsEqualTo("");
		await Db.DeleteObjectAsync(b);
		await Assert.That(await GetAsync(holder)).IsEqualTo("").Because("the recovered list is kept clean again");
	}

	[Test]
	public async Task ClearingWipingAndDeletingAHolderLeaveNoRows()
	{
		await TurnOnAsync();
		await TurnOnAsync("PARTY`MEMBERS");
		var (holder, a) = (await ThingAsync("Holder"), await ThingAsync("A"));

		await SetAsync(holder, a.ToString());
		await Db.ClearAttributeAsync(holder, [Friends]);
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();

		await SetAsync(holder, a.ToString(), "PARTY`MEMBERS");
		await Db.WipeAttributeAsync(holder, ["PARTY"]);
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();

		await SetAsync(holder, a.ToString());
		await Db.DeleteObjectAsync(holder);
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();
	}

	[Test]
	public async Task TurningItOnConvertsCopiesOrChangesNothing()
	{
		await Db.CreateOrUpdateAttributeEntryAsync(Friends, []);
		var (one, two, a) = (await ThingAsync("One"), await ThingAsync("Two"), await ThingAsync("A"));
		await SetAsync(one, $"#{a.Number} #99999");
		await SetAsync(two, $"#{a.Number} Bob");

		var conflicts = (await Db.SetAttributeObjidsAsync(Friends, true)).Expect<ObjidListConflicts>();
		await Assert.That(conflicts.Total).IsEqualTo(1);
		await Assert.That(conflicts.Copies.Single()).IsEqualTo(new ObjidListConflict(two, "Bob"));
		await Assert.That(await GetAsync(one)).IsEqualTo($"#{a.Number} #99999");
		await Assert.That((await Db.GetSharpAttributeEntry(Friends))!.ObjidList).IsFalse();

		await SetAsync(two, a.ToString());
		var set = (await Db.SetAttributeObjidsAsync(Friends, true)).Expect<ObjidListSet>();
		await Assert.That((set.Copies, set.Changed)).IsEqualTo((2, 1));
		await Assert.That(await GetAsync(one)).IsEqualTo(a.ToString());

		await Db.DeleteObjectAsync(a);
		await Assert.That(await GetAsync(two)).IsEqualTo("");
	}

	[Test]
	public async Task ADbrefWrittenBeforeItsObjectWasCreatedIsLeftOut()
	{
		await Db.CreateOrUpdateAttributeEntryAsync(Friends, []);
		var holder = await ThingAsync("Holder");
		await SetAsync(holder, $"#{holder.Number + 1}");
		await Task.Delay(5);
		var later = await ThingAsync("Later");
		await Assert.That(later.Number).IsEqualTo(holder.Number + 1);

		await Db.SetAttributeObjidsAsync(Friends, true);

		await Assert.That(await GetAsync(holder)).IsEqualTo("").Because("the number named an earlier object, or none");
	}

	[Test]
	public async Task TurningItOffKeepsValuesAndStopsCleaning()
	{
		await TurnOnAsync();
		var (holder, a) = (await ThingAsync("Holder"), await ThingAsync("A"));
		await SetAsync(holder, a.ToString());

		await Db.SetAttributeObjidsAsync(Friends, false);
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();
		await Db.DeleteObjectAsync(a);
		await Assert.That(await GetAsync(holder)).IsEqualTo(a.ToString());

		await TurnOnAsync();
		await Db.DeleteAttributeEntryAsync(Friends);
		await Assert.That(Dump(Tables.AttrObjid)).IsEmpty();
	}

	[Test]
	public async Task TheSettingSurvivesARestartAndAnAccessChange()
	{
		await TurnOnAsync();
		await Db.CreateOrUpdateAttributeEntryAsync(Friends, ["wizard"]);
		await ReopenAsync();

		await Assert.That((await Db.GetSharpAttributeEntry(Friends))!.ObjidList).IsTrue();
	}

	[Test]
	public async Task ANewCreationTimeRestampsTheLists()
	{
		await TurnOnAsync();
		var (holder, a) = (await ThingAsync("Holder"), await ThingAsync("A"));
		await SetAsync(holder, a.ToString());

		await Db.SetObjectTimestampsAsync(a, 86_400_000);

		await Assert.That(await GetAsync(holder)).IsEqualTo($"#{a.Number}:86400000");
	}

	[Test]
	public async Task AnIndexOnTheListFollowsTheRemoval()
	{
		await TurnOnAsync();
		await Db.SetAttributeIndexAsync(Friends, AttributeIndexOptions.Default with { Split = " " });
		while (!(await Db.BuildAttributeIndexBatchAsync(Friends, 5_000)).Expect<AttributeIndexBuildStep>().Ready)
		{
		}

		var (holder, a, b) = (await ThingAsync("Holder"), await ThingAsync("A"), await ThingAsync("B"));
		await SetAsync(holder, $"{a} {b}");
		await Db.DeleteObjectAsync(a);

		await Assert.That((await Db.CountAttributeIndexAsync(Friends, a.ToString())).Expect<long>()).IsEqualTo(0);
		await Assert.That((await Db.CountAttributeIndexAsync(Friends, b.ToString())).Expect<long>()).IsEqualTo(1);
	}

	/// <summary>Whatever happens, every listed object exists and the rows are exactly what the values say.</summary>
	[Test]
	public async Task ManyListsStayCleanThroughManyDestroys()
	{
		await TurnOnAsync();
		var random = new Random(7);
		var alive = new List<DBRef>();
		for (var i = 0; i < 120; i++) alive.Add(await ThingAsync($"T{i}"));

		for (var step = 0; step < 300; step++)
		{
			var holder = alive[random.Next(alive.Count)];
			if (step % 4 == 3)
			{
				alive.Remove(holder);
				await Db.RetireObjectAsync(holder, null);
			}
			else
			{
				await SetAsync(holder, string.Join(' ', Enumerable.Range(0, 30).Select(_ => alive[random.Next(alive.Count)])));
			}
		}

		var exists = alive.Select(objid => objid.ToString()).ToHashSet();
		var rows = 0;
		foreach (var holder in alive)
		{
			var listed = ObjidList.Words(await GetAsync(holder) ?? "").ToHashSet();
			await Assert.That(listed.IsSubsetOf(exists)).IsTrue();
			rows += listed.Count;
		}

		await Assert.That(Dump(Tables.AttrObjid).Length).IsEqualTo(rows);
	}
}
