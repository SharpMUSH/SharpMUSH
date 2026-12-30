using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// <see cref="IFeedStore"/> against the Lightning provider directly: kinds, feeds, members, lines kept within
/// their limits, taps, and the object-delete cascade.
/// </summary>
public class FeedStoreTests
{
	private static LightningDatabase Create(string path) => new(NullLogger<LightningDatabase>.Instance,
		new LightningStoreOptions { Path = path, MapSize = 256L << 20 }, Substitute.For<IPasswordService>(), relations: null);

	private string _path = null!;
	private LightningDatabase _db = null!;

	[Before(Test)]
	public async Task Setup()
	{
		_path = Path.Join(Path.GetTempPath(), "sharpmush-lmdb-" + Guid.NewGuid().ToString("N"));
		_db = Create(_path);
		await _db.Migrate();
	}

	[After(Test)]
	public async Task Cleanup()
	{
		await _db.DisposeAsync();
		if (Directory.Exists(_path))
		{
			try
			{
				Directory.Delete(_path, recursive: true);
			}
			catch (IOException)
			{
				// Best-effort, as the other Lightning fixtures: a lingering mdb.lck can outlive the writer.
			}
		}
	}

	private static readonly DateTimeOffset At = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

	private async Task<DBRef> NewPlayer(string name)
	{
		var created = await _db.CreatePlayerAsync(name, "pw", new DBRef(0), new DBRef(0), 0);
		return (await _db.GetObjectNodeAsync(created)).Expect<SharpPlayer>().Object.DBRef;
	}

	private static SharpFeedMessage Line(long id, DBRef speaker, string text, string key = "101.5", DateTimeOffset? at = null)
		=> new(id, "radio", key, at ?? At.AddSeconds(id), speaker, "Ann", speaker, "Ann", null, "", FeedStyles.Say, MarkupText.Plain(text),
			id == 4 ? "Ghost" : "");

	private static FeedSettings Keep(int messages = 0, long bytes = 0, TimeSpan? age = null) => new(messages, bytes, 0, age, true, "say");

	[Test]
	public async Task FutureWireDisplayDoesNotChangeFeedByteAccounting()
	{
		const string raw = "{\"v\":999,\"t\":\"future é\",\"extra\":42}";
		var speaker = await NewPlayer("FutureFeedSpeaker");
		await _db.AppendFeedMessageAsync(Line(901, speaker, "original bytes differ from future display"), Keep());
		var before = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		var key = _db.Store.Read(tx => tx.Range(Tables.FeedMessage, []).Single().Key);
		await _db.Store.WriteAsync(tx =>
		{
			tx.TryGet(Tables.FeedMessage, key, out var bytes);
			var record = _db.DecodeLine(tx, key, bytes);
			var tampered = Codec.Serialize(record with { Text = raw });
			tx.Put(Tables.FeedMessage, key, tampered);
			// The feed's stored size follows what is on disk, as every write does.
			var feedKey = Keys.Concat(Keys.Str("radio"), Keys.Sep, Keys.Str("101.5"));
			tx.TryGet(Tables.Feed, feedKey, out var feedBytes);
			var feed = Codec.Deserialize<FeedRecord>(feedBytes);
			tx.Put(Tables.Feed, feedKey, Codec.Serialize(feed with { StoredBytes = feed.StoredBytes + tampered.Length - bytes.Length }));
		});
		var shown = (await _db.GetFeedMessageAsync(901)).Expect<SharpFeedMessage>();
		await Assert.That(shown.Text.ToPlainText()).IsEqualTo("future é");
		var after = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(after.Bytes).IsEqualTo(before.Bytes);
		await _db.DeleteFeedMessageAsync(901);
		var empty = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(empty.Bytes).IsEqualTo(0);
		await Assert.That(empty.StoredBytes).IsEqualTo(0);
	}

	[Test]
	public async Task AKind_IsWrittenReadAndReplaced()
	{
		var owner = await NewPlayer("RadioOwner");
		var kind = new SharpFeedKind("radio", owner, "Short-wave", new FeedSettings(MaxMessages: 50, MaxAge: TimeSpan.FromDays(2)),
			new Dictionary<string, string> { ["read"] = "role^police", ["send"] = "LK`MEMBER/1" });
		await _db.SetFeedKindAsync(kind);

		var read = (await _db.GetFeedKindAsync("radio")).Expect<SharpFeedKind>();
		await Assert.That(read with { Locks = kind.Locks }).IsEqualTo(kind);
		await Assert.That(read.Locks).IsEquivalentTo(kind.Locks);
		await Assert.That(await _db.GetFeedKindAsync("text") is NotFound).IsTrue();

		await _db.SetFeedKindAsync(kind with { Description = "Radio" });
		var kinds = await _db.GetFeedKindsAsync();
		await Assert.That(kinds.Count).IsEqualTo(1);
		await Assert.That(kinds[0].Description).IsEqualTo("Radio");
	}

	[Test]
	public async Task Lines_AreKeptWithinMaxMessages_OldestGoingFirst()
	{
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= 5; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep(messages: 3));

		var lines = await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0);
		await Assert.That(lines.Select(line => line.Id)).IsEquivalentTo(new long[] { 3, 4, 5 });
		await Assert.That(lines.Select(line => line.Text.ToPlainText())).IsEquivalentTo(new[] { "line 3", "line 4", "line 5" });

		var feed = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(feed.Messages).IsEqualTo(3);
		await Assert.That(feed.LastId).IsEqualTo(5);
		await Assert.That(await _db.GetFeedMessageAsync(1) is NotFound).IsTrue();
		await Assert.That((await _db.GetFeedMessageAsync(4)).Expect<SharpFeedMessage>().Feed).IsEqualTo("radio/101.5");
		await Assert.That((await _db.GetFeedMessageAsync(4)).Expect<SharpFeedMessage>().DisplayName).IsEqualTo("Ghost");
	}

	[Test]
	public async Task Lines_AreKeptWithinMaxBytesAndMaxAge()
	{
		var ann = await NewPlayer("Ann");
		await _db.AppendFeedMessageAsync(Line(1, ann, "old", at: At), Keep(age: TimeSpan.FromHours(1)));
		await _db.AppendFeedMessageAsync(Line(2, ann, "new", at: At.AddHours(2)), Keep(age: TimeSpan.FromHours(1)));
		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0)).Select(l => l.Id)).IsEquivalentTo(new long[] { 2 });

		var size = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().Bytes;
		await _db.AppendFeedMessageAsync(Line(3, ann, "new", at: At.AddHours(2)), Keep(bytes: size));
		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0)).Select(l => l.Id)).IsEquivalentTo(new long[] { 3 });
		await Assert.That((await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().Bytes).IsEqualTo(size);
	}

	[Test]
	public async Task Recall_TakesTheNewestAfterAnId_OldestFirst()
	{
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= 6; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());
		await _db.AppendFeedMessageAsync(Line(7, ann, "elsewhere", key: "99.1"), Keep());

		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 2, 0)).Select(l => l.Id)).IsEquivalentTo(new long[] { 5, 6 });
		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 0, 4)).Select(l => l.Id)).IsEquivalentTo(new long[] { 5, 6 });
		await Assert.That((await _db.GetFeedsAsync("radio")).Select(f => f.Name)).IsEquivalentTo(new[] { "radio/101.5", "radio/99.1" });
	}

	[Test]
	public async Task Members_AreReadBothWays_AndEndWithTheirObject()
	{
		var owner = await NewPlayer("RadioOwner");
		var ann = await NewPlayer("Ann");
		var bo = await NewPlayer("Bo");
		await _db.SetFeedKindAsync(new SharpFeedKind("radio", owner, "", FeedSettings.None, FeedLocks.None));
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(ann, 0, false, 0));
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(bo, 0, true, 0));
		await _db.SetFeedMemberAsync("radio", "99.1", new SharpFeedMember(ann, 3, false, 4));

		var members = await _db.GetFeedMembersAsync("radio", "101.5");
		await Assert.That(members.Select(m => m.Member)).IsEquivalentTo(new[] { ann, bo });
		await Assert.That(members.Single(m => m.Member == bo).Gag).IsTrue();
		await Assert.That(await _db.GetMemberFeedsAsync(ann, "radio")).IsEquivalentTo(new[] { ("radio", "101.5"), ("radio", "99.1") });

		await _db.DeleteObjectAsync(ann);

		await Assert.That((await _db.GetFeedMembersAsync("radio", "101.5")).Select(m => m.Member)).IsEquivalentTo(new[] { bo });
		await Assert.That(await _db.GetFeedMembersAsync("radio", "99.1")).IsEmpty();
	}

	[Test]
	public async Task AMember_IsReadByItsOwnKey_AndNotByALaterHolderOfItsDbref()
	{
		var ann = await NewPlayer("Ann");
		var bo = await NewPlayer("Bo");
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(ann, 2, true, 7));

		var member = (await _db.GetFeedMemberAsync("radio", "101.5", ann)).Expect<SharpFeedMember>();
		await Assert.That(member).IsEqualTo(new SharpFeedMember(ann, 2, true, 7));
		await Assert.That(await _db.GetFeedMemberAsync("radio", "101.5", bo) is NotFound).IsTrue();
		await Assert.That(await _db.GetFeedMemberAsync("radio", "99.1", ann) is NotFound).IsTrue();

		// The same dbref with another creation time is another object: Ann's membership is not theirs.
		var recycled = new DBRef(ann.Number, ann.CreationMilliseconds!.Value + 1);
		await Assert.That(await _db.GetFeedMemberAsync("radio", "101.5", recycled) is NotFound).IsTrue();
	}

	/// <summary>Marks sent at once settle on the furthest, and a mark never undoes a gag or a leave.</summary>
	[Test]
	public async Task AMark_MovesOnOnly_AndLeavesTheRestOfTheMembership()
	{
		var ann = await NewPlayer("Ann");
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(ann, 2, true, 7));

		await Task.WhenAll(Enumerable.Range(1, 200).Select(id => Task.Run(async () => await _db.AdvanceFeedMemberAsync("radio", "101.5", ann, id))));
		var back = (await _db.AdvanceFeedMemberAsync("radio", "101.5", ann, 3)).Expect<SharpFeedMember>();
		await Assert.That(back).IsEqualTo(new SharpFeedMember(ann, 2, true, 200));
		await Assert.That((await _db.GetFeedMemberAsync("radio", "101.5", ann)).Expect<SharpFeedMember>()).IsEqualTo(back);

		await _db.RemoveFeedMemberAsync("radio", "101.5", ann);
		await Assert.That(await _db.AdvanceFeedMemberAsync("radio", "101.5", ann, 300) is NotFound).IsTrue();
		await Assert.That(await _db.GetFeedMemberAsync("radio", "101.5", ann) is NotFound).IsTrue();
	}

	[Test]
	public async Task MembersAndLines_AreCountedAndListedFromTheirKeys()
	{
		var ann = await NewPlayer("Ann");
		var bo = await NewPlayer("Bo");
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(ann, 0, false, 0));
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(bo, 0, true, 0));
		await _db.SetFeedMemberAsync("radio", "101", new SharpFeedMember(ann, 0, false, 0));
		for (var id = 1; id <= 6; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());
		await _db.AppendFeedMessageAsync(Line(7, ann, "elsewhere", key: "101"), Keep());

		// "101" is a prefix of "101.5" as text, never as a feed: the keys end each feed with a separator.
		await Assert.That(await _db.CountFeedMembersAsync("radio", "101.5")).IsEqualTo(2);
		await Assert.That(await _db.CountFeedMembersAsync("radio", "101")).IsEqualTo(1);
		await Assert.That(await _db.CountFeedMembersAsync("radio", "none")).IsEqualTo(0);

		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101.5", 0)).IsEqualTo(6);
		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101.5", 4)).IsEqualTo(2);
		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101.5", 6)).IsEqualTo(0);
		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101.5", long.MaxValue)).IsEqualTo(0);
		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101", 0)).IsEqualTo(1);

		await Assert.That(await _db.GetFeedMessageIdsAsync("radio", "101.5", 0, 0)).IsEquivalentTo(new long[] { 1, 2, 3, 4, 5, 6 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(await _db.GetFeedMessageIdsAsync("radio", "101.5", 2, 0)).IsEquivalentTo(new long[] { 5, 6 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(await _db.GetFeedMessageIdsAsync("radio", "101.5", 0, 4)).IsEquivalentTo(new long[] { 5, 6 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(await _db.GetFeedMessageIdsAsync("radio", "101", 0, 0)).IsEquivalentTo(new long[] { 7 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ALongFeed_DropsOnlyWhatIsOverItsLimit_InOneWrite()
	{
		const int held = 5000;
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= held; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());
		await _db.AppendFeedMessageAsync(Line(held + 1, ann, "elsewhere", key: "99.1"), Keep(messages: 1));

		// Keeping every line, a line is added and none goes.
		await _db.AppendFeedMessageAsync(Line(held + 2, ann, "kept"), Keep());
		await Assert.That((await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().Messages).IsEqualTo(held + 1);

		// A limit of 100 drops the oldest 4,902 in the one write that adds the next line.
		await _db.AppendFeedMessageAsync(Line(held + 3, ann, "last"), Keep(messages: 100));
		var ids = await _db.GetFeedMessageIdsAsync("radio", "101.5", 0, 0);
		await Assert.That(ids.Count).IsEqualTo(100);
		await Assert.That(ids[0]).IsEqualTo(held - 97);
		await Assert.That(ids[^1]).IsEqualTo(held + 3);
		await Assert.That(await _db.GetFeedMessageAsync(held - 98) is NotFound).IsTrue();
		await Assert.That(await _db.CountFeedMessagesAsync("radio", "101.5", 0)).IsEqualTo(100);

		// The text counted is what the same 100 lines come to in a feed of their own.
		foreach (var line in await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0))
			await _db.AppendFeedMessageAsync(line with { Id = line.Id + 100_000, Key = "101.6" }, Keep());
		var feed = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		var copy = (await _db.GetFeedAsync("radio", "101.6")).Expect<SharpFeed>();
		await Assert.That(feed.Messages).IsEqualTo(100);
		await Assert.That(feed.Bytes).IsEqualTo(copy.Bytes);
		await Assert.That((await _db.GetFeedMessageIdsAsync("radio", "99.1", 0, 0))).IsEquivalentTo(new long[] { held + 1 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task Taps_AreAddedOnceAndEndWithTheirObject()
	{
		var logger = await NewPlayer("Logger");
		var tap = new SharpFeedTap("radio", logger, "LOG`RADIO");
		await _db.AddFeedTapAsync(tap);
		await _db.AddFeedTapAsync(tap);
		await _db.AddFeedTapAsync(new SharpFeedTap("*", logger, "LOG`ALL"));

		await Assert.That(await _db.GetFeedTapsAsync("radio")).IsEquivalentTo(new[] { tap });
		await Assert.That((await _db.GetFeedTapsAsync(null)).Count).IsEqualTo(2);

		await _db.DeleteObjectAsync(logger);
		await Assert.That(await _db.GetFeedTapsAsync(null)).IsEmpty();
	}

	[Test]
	public async Task DeletingAKind_TakesItsFeedsMembersLinesAndTaps()
	{
		var owner = await NewPlayer("RadioOwner");
		var ann = await NewPlayer("Ann");
		await _db.SetFeedKindAsync(new SharpFeedKind("radio", owner, "", FeedSettings.None, FeedLocks.None));
		await _db.SetFeedMemberAsync("radio", "101.5", new SharpFeedMember(ann, 0, false, 0));
		await _db.AppendFeedMessageAsync(Line(1, ann, "hello"), Keep());
		await _db.AddFeedTapAsync(new SharpFeedTap("radio", owner, "LOG"));

		await Assert.That(await _db.DeleteFeedKindAsync("radio")).IsTrue();

		await Assert.That(await _db.GetFeedsAsync("radio")).IsEmpty();
		await Assert.That(await _db.GetMemberFeedsAsync(ann, null)).IsEmpty();
		await Assert.That(await _db.GetFeedMessageAsync(1) is NotFound).IsTrue();
		await Assert.That(await _db.GetFeedTapsAsync(null)).IsEmpty();
		await Assert.That(await _db.DeleteFeedKindAsync("radio")).IsFalse();
	}

	[Test]
	public async Task Purge_DropsLinesBeforeATime()
	{
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= 4; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());

		await Assert.That(await _db.PurgeFeedAsync("radio", "101.5", At.AddSeconds(3))).IsEqualTo(2);
		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0)).Select(l => l.Id)).IsEquivalentTo(new long[] { 3, 4 });
		await Assert.That((await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().Messages).IsEqualTo(2);
	}

	[Test]
	public async Task DeletingALine_TakesItFromRecallAndTheCounts()
	{
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= 3; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());
		var before = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();

		await Assert.That(await _db.DeleteFeedMessageAsync(2)).IsTrue();

		await Assert.That((await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0)).Select(l => l.Id)).IsEquivalentTo(new long[] { 1, 3 });
		await Assert.That(await _db.GetFeedMessageAsync(2) is NotFound).IsTrue();
		var after = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(after.Messages).IsEqualTo(2);
		await Assert.That(after.Bytes).IsEqualTo(before.Bytes / 3 * 2).Because("the three lines are the same length");
		await Assert.That(await _db.DeleteFeedMessageAsync(2)).IsFalse();
	}

	[Test]
	public async Task Usage_TotalsEachKind_AndStoredBytesFollowTheLinesKept()
	{
		var ann = await NewPlayer("Ann");
		for (var id = 1; id <= 4; id++) await _db.AppendFeedMessageAsync(Line(id, ann, $"line {id}"), Keep());
		await _db.AppendFeedMessageAsync(Line(5, ann, "elsewhere", key: "99.1"), Keep());

		var feed = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(feed.StoredBytes).IsGreaterThan(feed.Bytes).Because("a stored line holds names and keys besides its text");

		var usage = (await _db.GetFeedUsageAsync()).Single();
		var other = (await _db.GetFeedAsync("radio", "99.1")).Expect<SharpFeed>();
		await Assert.That(usage).IsEqualTo(new SharpFeedUsage("radio", 2, 5, feed.Bytes + other.Bytes, feed.StoredBytes + other.StoredBytes));

		// Every way a line goes takes its stored size with it.
		await _db.PurgeFeedAsync("radio", "101.5", null);
		await _db.AppendFeedMessageAsync(Line(6, ann, "one"), Keep(messages: 1));
		await _db.AppendFeedMessageAsync(Line(7, ann, "two"), Keep(messages: 1));
		await Assert.That((await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().StoredBytes).IsEqualTo(OnDisk("radio", "101.5"));
		await _db.PurgeFeedAsync("radio", "101.5", null);
		await Assert.That((await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>().StoredBytes).IsEqualTo(0);

		await _db.DeleteFeedAsync("radio", "101.5");
		await _db.DeleteFeedAsync("radio", "99.1");
		await Assert.That(await _db.GetFeedUsageAsync()).IsEmpty();
	}

	private static readonly MString Styled = MarkupText.Concat([MarkupText.Plain("calling "), MarkupText.Wrap(AnsiMarkup.Create(bold: true), "ALL"), MarkupText.Plain(" units")]);

	private static MString Delivered(MString text) => MarkupText.Concat([MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), "<Ops>"), MarkupText.Plain(" Ann says, \""), text, MarkupText.Plain("\"")]);

	private FeedMessageRecord StoredRecord(long id) => _db.Store.Read(tx =>
	{
		var (key, bytes) = StoredValue(tx, id);
		return _db.DecodeLine(tx, key, bytes);
	});

	private static (byte[] Key, byte[] Value) StoredValue(ITx tx, long id)
	{
		tx.TryGet(Tables.FeedMessageId, Keys.Dbref(id), out var key);
		tx.TryGet(Tables.FeedMessage, key, out var bytes);
		return (key, bytes);
	}

	/// <summary>What the lines of a feed take on disk: each value, its key, and its id index entry.</summary>
	private long OnDisk(string kind, string key) => _db.Store.Read(tx =>
		tx.Range(Tables.FeedMessage, Keys.Concat(Keys.Str(kind), Keys.Sep, Keys.Str(key), Keys.Sep))
			.Sum(entry => (long)entry.Value.Length + entry.Key.Length * 2 + 8));

	/// <summary>
	/// A delivered line that holds its message is stored as what surrounds the message, and comes back whole, markup
	/// and all; one that does not is stored as itself.
	/// </summary>
	[Test]
	public async Task ALine_IsStoredAroundItsMessage_AndComesBackWhole()
	{
		var ann = await NewPlayer("Ann");
		await _db.AppendFeedMessageAsync(Line(1, ann, "") with { Text = Styled, Line = Delivered(Styled) }, Keep());
		var reworded = MarkupText.Plain("Ann radios something else entirely.");
		await _db.AppendFeedMessageAsync(Line(2, ann, "") with { Text = Styled, Line = reworded }, Keep());

		var around = StoredRecord(1);
		await Assert.That(around.Line).IsNull();
		await Assert.That(around.LineBefore).IsNotNull();
		await Assert.That(StoredRecord(2).Line).IsNotNull().Because("the line does not hold the message");

		var lines = await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0);
		await Assert.That(MarkupTextSerializer.Serialize(lines[0].Line!)).IsEqualTo(MarkupTextSerializer.Serialize(Delivered(Styled)));
		await Assert.That(MarkupTextSerializer.Serialize(lines[0].Text)).IsEqualTo(MarkupTextSerializer.Serialize(Styled));
		await Assert.That(MarkupTextSerializer.Serialize(lines[1].Line!)).IsEqualTo(MarkupTextSerializer.Serialize(reworded));
	}

	/// <summary>Fields left out when empty or the same as the speaker's come back as they were sent.</summary>
	[Test]
	public async Task ALine_KeepsEveryField()
	{
		var ann = await NewPlayer("Ann");
		var bob = await NewPlayer("Bob");
		var sent = new SharpFeedMessage(1, "radio", "101.5", At, new DBRef(-1), "Mercutio", bob, "Bob", ann, "Hall é",
			FeedStyles.Pose, MarkupText.Plain("waves <hi> & \"bye\""), "[D] Mercutio", null, "seeall",
			new ExternalFeedIdentity("discord", "1234", "Mercutio", "https://cdn.example/a.png"), "#5");
		await _db.AppendFeedMessageAsync(sent, Keep());
		await _db.AppendFeedMessageAsync(Line(2, ann, "plain"), Keep());

		var lines = await _db.GetFeedMessagesAsync("radio", "101.5", 0, 0);
		await Assert.That(lines[0] with { Text = MarkupText.Empty }).IsEqualTo(sent with { Text = MarkupText.Empty });
		await Assert.That(lines[0].Text.ToPlainText()).IsEqualTo("waves <hi> & \"bye\"");
		await Assert.That(lines[1].Executor).IsEqualTo(ann);
		await Assert.That(lines[1].ExecutorName).IsEqualTo("Ann");
		await Assert.That(lines[1].Line).IsNull();
		await Assert.That(lines[1].DisplayName).IsEqualTo("");

		// An outside speaker whose executor is the same #-1 leaves the executor out, and reads back as #-1.
		var outside = sent with { Id = 3, Executor = new DBRef(-1), ExecutorName = "Mercutio" };
		await _db.AppendFeedMessageAsync(outside, Keep());
		await Assert.That(StoredRecord(3).Executor).IsNull();
		var read = (await _db.GetFeedMessageAsync(3)).Expect<SharpFeedMessage>();
		await Assert.That(read.Executor).IsEqualTo(new DBRef(-1));
		await Assert.That(read.ExecutorName).IsEqualTo("Mercutio");
	}

	/// <summary>
	/// A line written in the long form, every property named in full and its markup an escaped string, is rewritten in
	/// the short form by the migration, reads back the same, and the feed's stored size follows it.
	/// </summary>
	[Test]
	public async Task Migration_RewritesLongLines()
	{
		var ann = await NewPlayer("Ann");
		await _db.AppendFeedMessageAsync(Line(1, ann, "seed"), Keep());
		var key = _db.Store.Read(tx => tx.Range(Tables.FeedMessage, []).Single().Key);
		var text = MarkupTextSerializer.Serialize(Styled);
		var line = MarkupTextSerializer.Serialize(Delivered(Styled));
		var old = new System.Text.Json.Nodes.JsonObject
		{
			["Id"] = 1, ["AtMs"] = At.ToUnixTimeMilliseconds(), ["Speaker"] = ann.ToString(), ["SpeakerName"] = "Ann",
			["Executor"] = ann.ToString(), ["ExecutorName"] = "Ann", ["LocationName"] = "", ["Style"] = "say",
			["Text"] = text, ["DisplayName"] = "", ["Line"] = line, ["Audience"] = "", ["Picture"] = "",
			["Bytes"] = 77, ["StoredBytes"] = 900
		};
		await _db.Store.WriteAsync(tx =>
		{
			tx.Put(Tables.FeedMessage, key, System.Text.Encoding.UTF8.GetBytes(old.ToJsonString()));
			tx.TryGet(Tables.Feed, Keys.Concat(Keys.Str("radio"), Keys.Sep, Keys.Str("101.5")), out var feedBytes);
			var feed = Codec.Deserialize<FeedRecord>(feedBytes);
			tx.Put(Tables.Feed, Keys.Concat(Keys.Str("radio"), Keys.Sep, Keys.Str("101.5")), Codec.Serialize(feed with { Bytes = 77, StoredBytes = 900 }));
			tx.Delete(Tables.Meta, Keys.Str("mig:" + LightningDatabase.FeedLineMigrationId));
		});

		await _db.Migrate();

		var record = StoredRecord(1);
		await Assert.That(record.Text).IsEqualTo(text);
		await Assert.That(record.Line).IsNull();
		await Assert.That(record.Bytes).IsEqualTo(77);
		var message = (await _db.GetFeedMessageAsync(1)).Expect<SharpFeedMessage>();
		await Assert.That(MarkupTextSerializer.Serialize(message.Line!)).IsEqualTo(line);
		await Assert.That(message.Executor).IsEqualTo(ann);
		var after = (await _db.GetFeedAsync("radio", "101.5")).Expect<SharpFeed>();
		await Assert.That(after.StoredBytes).IsEqualTo(OnDisk("radio", "101.5"));
		await Assert.That(after.StoredBytes).IsLessThan(900);
		await Assert.That(after.Bytes).IsEqualTo(77);
	}
}
