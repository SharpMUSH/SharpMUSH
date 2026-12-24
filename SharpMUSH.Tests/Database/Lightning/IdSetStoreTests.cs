using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary><see cref="IIdSetStore"/> against the Lightning provider directly.</summary>
public class IdSetStoreTests : LightningDatabaseFixture
{
	private static readonly DBRef Holder = new(1);

	private static IdSetRef Set(string name, DBRef? holder = null) => new(holder ?? Holder, name);

	private static IdSelection Ids(string text) => IdText.Parse(text).Expect<IdSelection>();

	private async Task<IdSetChanged> ChangeAsync(IdSetRef set, string ids, IdSetChange change)
		=> (await Db.ChangeIdSetAsync(set, Ids(ids), change)).Expect<IdSetChanged>();

	private async Task<string> ReadAsync(IdSetRef set, string within = "all")
		=> IdText.Format((await Db.ScanIdSetsAsync(IdSetScan.Of(set, Ids(within), 1000))).Boxes);

	private async Task<string> ScanAsync(IdSetRef[] sets, IdSetFilter filter, IdSetRef[] others, string within = "all")
		=> IdText.Format((await Db.ScanIdSetsAsync(new IdSetScan(sets, filter, others, Ids(within), 1000))).Boxes);

	[Test]
	public async Task AddRemoveAndReplace_CountWhatChanged()
	{
		var set = Set("SEEN");
		await Assert.That(await ChangeAsync(set, "1 2 4 5 1020:1030", IdSetChange.Add)).IsEqualTo(new IdSetChanged(15, 0));
		await Assert.That(await ChangeAsync(set, "4:6", IdSetChange.Add)).IsEqualTo(new IdSetChanged(1, 0));
		await Assert.That(await ReadAsync(set)).IsEqualTo("1:2 4:6 1020:1030");
		await Assert.That(await ReadAsync(set, "2:4 1025:")).IsEqualTo("2 4 1025:1030");
		await Assert.That(await ChangeAsync(set, "5:1024", IdSetChange.Remove)).IsEqualTo(new IdSetChanged(0, 7));
		await Assert.That(await ReadAsync(set)).IsEqualTo("1:2 4 1025:1030");
		await Assert.That(await ChangeAsync(set, "2:3 9223372036854775807", IdSetChange.Replace)).IsEqualTo(new IdSetChanged(2, 8));
		await Assert.That(await ReadAsync(set)).IsEqualTo("2:3 9223372036854775807");
		await Assert.That(await ChangeAsync(set, "all", IdSetChange.Remove)).IsEqualTo(new IdSetChanged(0, 3));
		await Assert.That(Db.Store.Read(tx => tx.Range(Tables.IdSet, []).Count())).IsEqualTo(0).Because("an empty set leaves no rows");
	}

	[Test]
	public async Task Places_AreJoinedIntoBoxesAcrossBlocks()
	{
		var set = Set("PLACES");
		await Assert.That((await ChangeAsync(set, "-40:40/-3:70/0 5/5/1 7 8", IdSetChange.Add)).Added).IsEqualTo(81 * 74 + 1 + 2);
		await Assert.That(await ReadAsync(set)).IsEqualTo("7:8 -40:40/-3:70/0 5/5/1");
		await Assert.That(await ReadAsync(set, "0~2/0~10/:")).IsEqualTo("-2:2/-3:10/0");
		await ChangeAsync(set, "0/0/0", IdSetChange.Remove);
		await Assert.That(await ReadAsync(set, "-1:1/-1:1/0")).IsEqualTo("-1:1/-1/0 -1/0/0 1/0/0 -1:1/1/0");
		await Assert.That(await ReadAsync(set, ":/:")).IsEqualTo("").Because("x/y places are not x/y/z places");

		var found = await Db.ScanIdSetsAsync(IdSetScan.Of(set, Ids(":/:/:"), 2));
		await Assert.That((found.Count, found.First.ToString(), found.Last.ToString(), found.Truncated))
			.IsEqualTo((81 * 74, "-40/-3/0", "5/5/1", true));
	}

	[Test]
	[Arguments(2, "-1073741824:1073741823")]
	[Arguments(3, "-1048576:1048575")]
	[Arguments(4, "-16384:16383")]
	[Arguments(5, "-2048:2047")]
	[Arguments(6, "-512:511")]
	public async Task EveryNumberOfAxes_ReachesItsEdges(int axes, string reach)
	{
		await Assert.That(new IdBox(IdBox.Reach(axes)).ToString()).IsEqualTo(reach);
		var set = Set("EDGES");
		var (low, high) = (reach.Split(':')[0], reach.Split(':')[1]);
		var corners = $"{string.Join('/', Enumerable.Repeat(low, axes))} {string.Join('/', Enumerable.Repeat(high, axes))}";
		await ChangeAsync(set, corners, IdSetChange.Add);
		await Assert.That(await ReadAsync(set)).IsEqualTo(corners);
		await Assert.That(await ReadAsync(set, string.Join('/', Enumerable.Repeat(":", axes)))).IsEqualTo(corners);
	}

	[Test]
	public async Task Scan_ComparesUnionsOfSets()
	{
		await ChangeAsync(Set("NEWS"), "2060 2075 2080:2090", IdSetChange.Add);
		await ChangeAsync(Set("RP"), "2061:2070 5000", IdSetChange.Add);
		await ChangeAsync(Set("SEEN"), "2060:2065 2080:2085", IdSetChange.Add);
		await ChangeAsync(Set("MUTED"), "5000", IdSetChange.Add);

		await Assert.That(await ScanAsync([Set("NEWS"), Set("RP")], IdSetFilter.Without, [Set("SEEN"), Set("MUTED")]))
			.IsEqualTo("2066:2070 2075 2086:2090");
		await Assert.That(await ScanAsync([Set("NEWS"), Set("RP")], IdSetFilter.With, [Set("SEEN"), Set("MUTED")]))
			.IsEqualTo("2060:2065 2080:2085 5000");
		await Assert.That(await ScanAsync([Set("NEWS")], IdSetFilter.Without, [Set("NOBODYMADETHIS")], "2070:2081")).IsEqualTo("2075 2080:2081");
		await Assert.That(await ScanAsync([], IdSetFilter.Without, [Set("SEEN")])).IsEqualTo("");
	}

	/// <summary>Random writes and reads over ids and places of one to three axes, against a plain set of the same ids.</summary>
	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	public async Task RandomWrites_ReadBackAsAPlainSetWould(int seed)
	{
		var random = new Random(seed);
		var (one, two) = (new HashSet<IdBox>(), new HashSet<IdBox>());
		for (var step = 0; step < 150; step++)
		{
			var (set, model) = random.Next(2) == 0 ? (Set("ONE"), one) : (Set("TWO"), two);
			var boxes = Enumerable.Range(0, random.Next(1, 4)).Select(_ => RandomBox(random)).ToArray();
			var named = boxes.SelectMany(box => box.Each()).ToHashSet();
			var change = random.Next(10) switch { < 6 => IdSetChange.Add, < 9 => IdSetChange.Remove, _ => IdSetChange.Replace };
			var expected = change switch
			{
				IdSetChange.Add => new IdSetChanged(named.Count(id => !model.Contains(id)), 0),
				IdSetChange.Remove => new IdSetChanged(0, named.Count(model.Contains)),
				_ => new IdSetChanged(named.Count(id => !model.Contains(id)), model.Count(id => !named.Contains(id)))
			};

			var changed = await ChangeAsync(set, IdText.Format(boxes), change);
			await Assert.That(changed).IsEqualTo(expected);
			if (change is IdSetChange.Replace) model.Clear();
			if (change is IdSetChange.Remove) model.ExceptWith(named);
			else model.UnionWith(named);

			var within = RandomBox(random);
			var filter = random.Next(2) == 0 ? IdSetFilter.With : IdSetFilter.Without;
			var found = await Db.ScanIdSetsAsync(new IdSetScan([Set("ONE")], filter, [Set("TWO")], IdSelection.Of(within), int.MaxValue));
			var inside = within.Each().ToHashSet();
			var wanted = one.Where(id => inside.Contains(id) && two.Contains(id) == filter is IdSetFilter.With).ToHashSet();
			var got = found.Boxes.SelectMany(box => box.Each()).ToList();
			await Assert.That(got.Count).IsEqualTo(wanted.Count).Because("no id is in two boxes");
			await Assert.That(wanted.SetEquals(got)).IsTrue();
			await Assert.That(found.Count).IsEqualTo(wanted.Count);
		}
	}

	private static IdBox RandomBox(Random random)
	{
		var axes = random.Next(1, 4);
		return new IdBox([.. Enumerable.Range(0, axes).Select(axis =>
		{
			var first = axes == 1 ? random.Next(0, 5000) : random.Next(-50, 50) / (axis == 2 ? 20 : 1);
			return new IdRange(first, first + random.Next(axes == 1 ? 1500 : axis == 2 ? 2 : 45));
		})]);
	}

	/// <summary>A million places on one object: one row per 32 by 32 square, and a window of it read back as one box.</summary>
	[Test]
	public async Task AMillionPlaces_TakeARowPerSquare()
	{
		var set = Set("WORLD");
		await Assert.That((await ChangeAsync(set, "0:1023/0:1023/0", IdSetChange.Add)).Added).IsEqualTo(IIdSetStore.MaxAdded);
		await Assert.That(Db.Store.Read(tx => tx.Range(Tables.IdSet, []).Count())).IsEqualTo(1024);
		await Assert.That(await ReadAsync(set)).IsEqualTo("0:1023/0:1023/0");
		await Assert.That(await ReadAsync(set, "500~32/500~32/0")).IsEqualTo("468:532/468:532/0");
		await Assert.That((await Db.GetIdSetsAsync(Holder)).Single()).IsEqualTo(new IdSetSummary("WORLD", 1024 * 1024));
	}

	[Test]
	[Arguments("all")]
	[Arguments("5:")]
	[Arguments("0:1048576")]
	[Arguments("1:600000 700000:1300000")]
	[Arguments("0/0/0:100000")]
	public async Task PuttingInTooMany_IsRefusedAndChangesNothing(string ids)
	{
		await Assert.That((await Db.ChangeIdSetAsync(Set("BIG"), Ids(ids), IdSetChange.Add)).Expect<Error<string>>().Value).IsEqualTo(IIdSetStore.TooManyIds);
		await Assert.That(await ReadAsync(Set("BIG"))).IsEqualTo("");
	}

	[Test]
	public async Task Sets_AreListedByNameWithTheirCounts_AndDoNotReachIntoEachOther()
	{
		await ChangeAsync(Set("SEEN"), "1:3000", IdSetChange.Add);
		await ChangeAsync(Set("SEEN`WILDS"), "1/1 2/2", IdSetChange.Add);
		await ChangeAsync(Set("SEENALL"), "9", IdSetChange.Add);

		await Assert.That(await Db.GetIdSetsAsync(Holder)).IsEquivalentTo(
			new[] { new IdSetSummary("SEEN", 3000), new IdSetSummary("SEENALL", 1), new IdSetSummary("SEEN`WILDS", 2) });
		await ChangeAsync(Set("SEEN"), "all", IdSetChange.Remove);
		await Assert.That(await ReadAsync(Set("SEEN`WILDS"))).IsEqualTo("1/1 2/2");
		await Assert.That(await ReadAsync(Set("SEENALL"))).IsEqualTo("9");
	}

	[Test]
	public async Task AnObjectThatTookTheNumber_IsNotReadForTheOneThatHadIt()
	{
		await ChangeAsync(Set("SEEN"), "1:3", IdSetChange.Add);
		var now = (await Db.GetObjectNodeAsync(Holder)).Expect<SharpPlayer>().Object.DBRef;
		var before = new DBRef(now.Number, now.CreationMilliseconds - 1);

		await Assert.That(await ReadAsync(Set("SEEN", now))).IsEqualTo("1:3");
		await Assert.That(await ReadAsync(Set("SEEN", before))).IsEqualTo("");
		await Assert.That(await ScanAsync([Set("SEEN", now)], IdSetFilter.With, [Set("SEEN", before)])).IsEqualTo("");
		await Assert.That(await Db.GetIdSetsAsync(before)).IsEmpty();
	}

	[Test]
	public async Task ARowOfManySeparatePlaces_IsReadInOnePass()
	{
		// Every other column of 8,192 squares: 8,192 runs a row that all go on to the next.
		var columns = string.Join(' ', Enumerable.Range(0, 8192).Select(column => $"{column * 32}/0:31"));
		await ChangeAsync(Set("STRIPES"), columns, IdSetChange.Add);
		var found = await Db.ScanIdSetsAsync(IdSetScan.Of(Set("STRIPES"), IdSelection.All, 10000));
		await Assert.That((found.Count, found.Boxes.Count)).IsEqualTo((8192L * 32, 8192));
	}

	[Test]
	public async Task ACutShortScan_KeepsTheBoxesWithTheLowestCorners()
	{
		await ChangeAsync(Set("SEEN"), "0/0:5 10/1 20/3", IdSetChange.Add);
		var found = await Db.ScanIdSetsAsync(IdSetScan.Of(Set("SEEN"), IdSelection.All, 2));
		await Assert.That((IdText.Format(found.Boxes), found.Truncated, found.Count)).IsEqualTo(("0/0:5 10/1", true, 8L));
	}

	[Test]
	public async Task ASetStaysOnTheRecoverList_AndGoesWithItsObject()
	{
		var god = (await Db.GetObjectNodeAsync(Holder)).Expect<SharpPlayer>();
		var room = await Db.CreateRoomAsync("Hall", god);
		await ChangeAsync(Set("VISITORS", room), "1:5", IdSetChange.Add);

		await Db.RetireObjectAsync(room, null);
		await Assert.That(await ReadAsync(Set("VISITORS", room))).IsEqualTo("1:5");

		await Db.PurgeRecoverEntryAsync(room, false);
		await Assert.That(await ReadAsync(Set("VISITORS", room))).IsEqualTo("");
		await Assert.That((await Db.ChangeIdSetAsync(Set("VISITORS", room), Ids("1"), IdSetChange.Add)) is Error<string>).IsTrue()
			.Because("nothing is written for an object that is gone");
	}

	[Test]
	public async Task Undefining_TakesTheSetOffWhatTheRecoverListHolds()
	{
		var god = (await Db.GetObjectNodeAsync(Holder)).Expect<SharpPlayer>();
		var room = await Db.CreateRoomAsync("Hall", god);
		await Db.DefineIdSetAsync("VISITORS", Holder);
		await ChangeAsync(Set("KEPT", room), "1:5", IdSetChange.Add);
		var without = await RetiredBytesAsync();
		await ChangeAsync(Set("VISITORS", room), "1:5 9000", IdSetChange.Add);
		await Assert.That(await RetiredBytesAsync(leave: true)).IsGreaterThan(without);

		await Db.UndefineIdSetAsync("VISITORS");
		await Assert.That((await Db.MeasureRecoverListAsync()).Bytes).IsEqualTo(without);

		async Task<long> RetiredBytesAsync(bool leave = false)
		{
			await Db.RetireObjectAsync(room, null);
			var bytes = (await Db.MeasureRecoverListAsync()).Bytes;
			if (!leave) await Db.RestoreRecoverEntryAsync(new RecoverRestore(room, Holder, Holder, null, null, null, false));
			return bytes;
		}
	}

	[Test]
	public async Task ADefinition_NamesItsOwner_AndIsThereAfterARestart()
	{
		var god = (await Db.GetObjectNodeAsync(Holder)).Expect<SharpPlayer>();
		var board = await Db.CreateRoomAsync("Board", god);
		await Assert.That(await Db.GetIdSetDefinitionAsync("SEEN") is NotFound).IsTrue();

		await Assert.That(await Db.DefineIdSetAsync("SEEN", board) is Success).IsTrue();
		await Assert.That(await Db.DefineIdSetAsync("PINNED", Holder) is Success).IsTrue();
		await ReopenAsync();
		await Assert.That((await Db.GetIdSetDefinitionAsync("SEEN")).Expect<IdSetDefinition>()).IsEqualTo(new IdSetDefinition("SEEN", board));
		await Assert.That((await Db.GetIdSetDefinitionsAsync()).Select(definition => definition.Name)).IsEquivalentTo(new[] { "PINNED", "SEEN" });

		await Db.DefineIdSetAsync("SEEN", Holder);
		await Assert.That((await Db.GetIdSetDefinitionAsync("SEEN")).Expect<IdSetDefinition>().Owner.Number).IsEqualTo(Holder.Number);

		await Db.RetireObjectAsync(board, null);
		await Db.PurgeRecoverEntryAsync(board, false);
		await Assert.That(await Db.DefineIdSetAsync("SEEN", board) is Error<string>).IsTrue();
	}

	/// <summary>Accounts' holders have numbers below zero, which come last in key order, -1 the very last.</summary>
	[Test]
	public async Task Undefining_RemovesTheSetFromEveryHolder_AndNoOtherSet()
	{
		var account = AccountHolders.ForAccount((await Db.CreateAccountAsync("reader", null, "password")).Id)!.Value;
		var god = (await Db.GetObjectNodeAsync(Holder)).Expect<SharpPlayer>();
		DBRef[] holders = [Holder, await Db.CreateRoomAsync("One", god), await Db.CreateRoomAsync("Two", god), account];
		var bare = await Db.CreateRoomAsync("Three", god);
		foreach (var holder in holders)
		{
			await ChangeAsync(Set("SEEN", holder), "1:5000 3/3", IdSetChange.Add);
			await ChangeAsync(Set("SEE", holder), "1", IdSetChange.Add);
			await ChangeAsync(Set("SEENALL", holder), "2", IdSetChange.Add);
		}

		await ChangeAsync(Set("SEENALL", bare), "2", IdSetChange.Add);
		await Db.DefineIdSetAsync("SEEN", Holder);

		await Assert.That(await Db.UndefineIdSetAsync("SEEN")).IsTrue();
		await Assert.That(await Db.UndefineIdSetAsync("SEEN")).IsFalse();
		foreach (var holder in holders)
			await Assert.That(await Db.GetIdSetsAsync(holder)).IsEquivalentTo(new[] { new IdSetSummary("SEE", 1), new IdSetSummary("SEENALL", 1) });
		await Assert.That(await Db.GetIdSetsAsync(bare)).IsEquivalentTo(new[] { new IdSetSummary("SEENALL", 1) });
	}

	[Test]
	public async Task ASet_IsThereAfterARestart()
	{
		await ChangeAsync(Set("SEEN"), "1:2 4:5 3/4/5", IdSetChange.Add);
		await ReopenAsync();
		await Assert.That(await ReadAsync(Set("SEEN"))).IsEqualTo("1:2 4:5 3/4/5");
	}
}
