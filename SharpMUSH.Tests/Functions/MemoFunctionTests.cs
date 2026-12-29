using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// memo() answers as u() does, gives a kept answer again while what it read is unchanged, and refuses code with side
/// effects. Each test works on objects of its own: the memo store is shared by the session.
/// </summary>
public class MemoFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;

	private async Task Command(string command)
		=> await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));

	private async Task<string> Evaluate(string expression)
		=> (await Parser.FunctionParse(MarkupText.Plain(expression)))!.Message.ToPlainText();

	/// <summary>A new thing, by dbref.</summary>
	private async Task<string> Thing(string prefix)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix);
		await Command($"@create {name}");
		return await Evaluate($"[locate(me,{name},*)]");
	}

	[Test]
	public async Task ARecursiveFibonacciThatRunsOutOfCallsUnderUFinishesUnderMemo()
	{
		var thing = await Thing("MemoFib");
		await Command($"&FIB {thing}=if(lt(%0,2),%0,add(u(FIB,sub(%0,1)),u(FIB,sub(%0,2))))");
		await Command($"&MFIB {thing}=if(lt(%0,2),%0,add(memo(MFIB,sub(%0,1)),memo(MFIB,sub(%0,2))))");

		await Assert.That(await Evaluate($"[u({thing}/FIB,30)]")).IsEqualTo("#-1 FUNCTION INVOCATION LIMIT EXCEEDED");
		await Assert.That(await Evaluate($"[memo({thing}/MFIB,30)]")).IsEqualTo("832040");
	}

	[Test]
	public async Task AnswersAsUDoes()
	{
		var thing = await Thing("MemoDouble");
		await Command($"&DOUBLE {thing}=mul(%0,2)");

		await Assert.That(await Evaluate($"[memo({thing}/DOUBLE,21)]")).IsEqualTo("42");
		await Assert.That(await Evaluate($"[memo({thing}/DOUBLE,21)]")).IsEqualTo("42");
		await Assert.That(await Evaluate($"[memo({thing}/DOUBLE,5)]")).IsEqualTo("10");
	}

	[Test, NotInParallel]
	public async Task AKeptAnswerIsGivenAgainWithoutRunningTheCode()
	{
		var thing = await Thing("MemoName");
		await Command($"&WHO {thing}=name(%!)");

		await Assert.That(await IsKept($"{thing}/WHO")).IsTrue();
	}

	/// <summary>
	/// Whether memo() answers <paramref name="call"/> without running the code, once it has been asked and
	/// <paramref name="between"/> evaluated: it is then the only function call made. Tried a few times, in case the
	/// server changes #1, which runs the code, meanwhile. A test that expects true runs alone: others change #1 and roles
	/// all the time.
	/// </summary>
	private async Task<bool> IsKept(string call, string between = "")
	{
		for (var attempt = 0; attempt < 5; attempt++)
		{
			var counted = (await Evaluate($"[null(memo({call}))]{between}%?|[memo({call})]|%?")).Split('|');
			if (int.Parse(counted[^1].Split(' ')[0]) - int.Parse(counted[0].Split(' ')[0]) == 1) return true;
		}

		return false;
	}

	/// <summary>
	/// Whatever the code looked at, a change to it is in the next answer. <c>{0}</c> is the object looked at and
	/// <c>{1}</c> another one.
	/// </summary>
	[Test, NotInParallel]
	[Arguments("name(%0)", "@name {0}={1}renamed")]
	[Arguments("hasflag(%0,OPAQUE)", "@set {0}=OPAQUE")]
	[Arguments("haspower(%0,See_All)", "@power {0}=See_All")]
	[Arguments("hasrole(%0,royalty)", "@set {0}=ROYALTY")]
	[Arguments("name(loc(%0))", "@tel {0}={1}")]
	[Arguments("words(lcon(%0))", "@tel {1}={0}")]
	[Arguments("name(parent(%0))", "@parent {0}={1}")]
	[Arguments("name(zone(%0))", "@chzone {0}={1}")]
	[Arguments("name(home(%0))", "@link {0}={1}")]
	[Arguments("lock(%0/use)", "@lock/use {0}={1}")]
	[Arguments("hasflag(%0/NOTE,visual)", "@set {0}/NOTE=visual")]
	public async Task AChangeToWhatItLookedAtIsInTheNextAnswer(string code, string change)
	{
		var holder = await Thing("MemoHolder");
		var seen = await Thing("MemoSeen");
		var other = await Thing("MemoOther");
		await Command($"&NOTE {seen}=text");
		await Command($"&FN {holder}={code}");
		var before = await Evaluate($"[memo({holder}/FN,{seen})]");
		await Assert.That(await IsKept($"{holder}/FN,{seen}")).IsTrue();

		await Command(string.Format(change, seen, other));

		var after = await Evaluate($"[memo({holder}/FN,{seen})]");
		await Assert.That(after).IsNotEqualTo(before);
		await Assert.That(after).IsEqualTo(await Evaluate($"[u({holder}/FN,{seen})]"));
	}

	/// <summary>
	/// A lock test follows everything the lock looks at: the lock itself, the player's roles, and the attributes, names,
	/// places and other locks its key names. <c>{0}</c> is the locked object, <c>{1}</c> who is tested, <c>{2}</c> another.
	/// </summary>
	[Test, NotInParallel]
	[Arguments("=#0", "@lock/user:bbread {0}={1}")]
	[Arguments("={1}", "@lock/user:bbread {0}=#0")]
	[Arguments("=#0", "@unlock/user:bbread {0}")]
	[Arguments("=FLAG^OPAQUE", "@set {1}=OPAQUE")]
	[Arguments("=POWER^SEE_ALL", "@power {1}=See_All")]
	[Arguments("=FLAG^ROYALTY", "@set {1}=ROYALTY")]
	[Arguments("=RANK:3", "&RANK {1}=3")]
	[Arguments("=NAME^Changed*", "@name {1}=Changed Name")]
	[Arguments("=CHECK/1", "&NEEDED {2}=1")]
	[Arguments("=PLACE/1", "@tel {1}={2}")]
	[Arguments("=@{2}", "@lock {2}={1}")]
	[Arguments("=+{2}", "@tel {2}={1}")]
	public async Task ALockTestFollowsWhatTheLockLooksAt(string key, string change)
	{
		var board = await Thing("MemoBoard");
		var reader = await Thing("MemoReader");
		var other = await Thing("MemoLockOther");
		await Command($"@lock {other}=#0");
		await Command($"&CHECK {board}=get({other}/NEEDED)");
		await Command($"&PLACE {board}=strmatch(loc(%#),before({other},:))");
		await Command($"@lock/user:bbread {board}" + string.Format(key, board, reader, other));
		await Command($"&FN {board}=elock(me/bbread,%0)");
		var before = await Evaluate($"[memo({board}/FN,{reader})]");
		await Assert.That(await IsKept($"{board}/FN,{reader}")).IsTrue();

		await Command(string.Format(change, board, reader, other));

		var after = await Evaluate($"[memo({board}/FN,{reader})]");
		await Assert.That($"{before} {after}").IsEqualTo(key == "={1}" ? "1 0" : "0 1");
	}

	/// <summary>An eval lock that reads the clock or connections makes memo() refuse, as the same code outside a lock does.</summary>
	[Test]
	[Arguments("[gt(secs(),0)]")]
	[Arguments("[gte(conn(%#),-1)]")]
	[Arguments("[gte(words(lwho()),0)]")]
	public async Task ALockWhoseAnswerVariesIsRefused(string code)
	{
		var board = await Thing("MemoVaryingBoard");
		await Command($"&CHECK {board}={code}");
		await Command($"@lock/user:bbread {board}=CHECK/1");
		await Command($"&FN {board}=elock(me/bbread,%0)");

		await Assert.That(await Evaluate($"[elock({board}/bbread,me)]")).IsEqualTo("1");
		await Assert.That(await Evaluate($"[memo({board}/FN,me)]")).IsEqualTo("#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS");
	}

	[Test]
	public async Task RenamingWhatACodeReachedThroughAnotherObjectDropsTheAnswer()
	{
		var seen = await Thing("MemoInside");
		var room = await Thing("MemoBag");
		await Command($"@tel {seen}={room}");
		await Command($"&FN {seen}=name(loc(me))");
		await Evaluate($"[memo({seen}/FN)]");

		var renamed = TestIsolationHelpers.GenerateUniqueName("MemoRebag");
		await Command($"@name {room}={renamed}");

		await Assert.That(await Evaluate($"[memo({seen}/FN)]")).IsEqualTo(renamed);
	}

	/// <summary>Storing data on an object is common, and does not drop answers that read other things about it.</summary>
	[Test, NotInParallel]
	public async Task AWriteToAnAttributeItDidNotReadKeepsTheAnswer()
	{
		var thing = await Thing("MemoOtherAttribute");
		await Command($"&FN {thing}=name(me) [v(READ)]");
		await Command($"&READ {thing}=1");

		await Assert.That(await IsKept($"{thing}/FN", $"[attrib_set({thing}/UNREAD,rand(1000000000))]")).IsTrue();
		await Assert.That(await IsKept($"{thing}/FN", $"[attrib_set({thing}/READ,rand(1000000000))]")).IsFalse();
	}

	[Test]
	public async Task AnEnclosingMemoDependsOnTheObjectsAnInnerKeptAnswerLookedAt()
	{
		var thing = await Thing("MemoNestedName");
		var seen = await Thing("MemoNestedSeen");
		await Command($"&INNER {thing}=name(%0)");
		await Command($"&OUTER {thing}=<[memo(me/INNER,%0)]>");
		await Evaluate($"[memo({thing}/INNER,{seen})]");
		await Evaluate($"[memo({thing}/OUTER,{seen})]");

		var renamed = TestIsolationHelpers.GenerateUniqueName("MemoNestedNew");
		await Command($"@name {seen}={renamed}");

		await Assert.That(await Evaluate($"[memo({thing}/OUTER,{seen})]")).IsEqualTo($"<{renamed}>");
	}

	/// <summary>Nothing says when these answers change, so they are worked out every time.</summary>
	[Test]
	[Arguments("words(lsearch(me,name,NoSuchThing))")]
	[Arguments("msecs(me)")]
	[Arguments("mtime(me)")]
	[Arguments("ids(me)")]
	[Arguments("hasflag(%#,CONNECTED)")]
	[Arguments("orflags(%#,c)")]
	[Arguments("flags(%#)")]
	[Arguments("rule(auto)")]
	public async Task AnAnswerNothingSaysWhenToDropIsNotKept(string code)
	{
		var thing = await Thing("MemoUnkept");
		await Command($"&FN {thing}={code}");

		await Assert.That(await IsKept($"{thing}/FN")).IsFalse();
	}

	[Test]
	public async Task AChangedAttributeItReadDropsTheAnswer()
	{
		var thing = await Thing("MemoBonus");
		await Command($"&BONUS {thing}=10");
		await Command($"&TOTAL {thing}=add(%0,v(BONUS))");
		await Assert.That(await Evaluate($"[memo({thing}/TOTAL,5)]")).IsEqualTo("15");

		await Command($"&BONUS {thing}=20");

		await Assert.That(await Evaluate($"[memo({thing}/TOTAL,5)]")).IsEqualTo("25");
	}

	/// <summary>
	/// Kept answers that share a read check it once in a queue entry. A write in between makes the next
	/// call check again.
	/// </summary>
	[Test]
	public async Task AChangeWithinOneEntryDropsEveryAnswerThatReadIt()
	{
		var thing = await Thing("MemoShared");
		await Command($"&BONUS {thing}=10");
		await Command($"&TOTAL {thing}=add(%0,v(BONUS))");
		var both = $"[memo({thing}/TOTAL,1)] [memo({thing}/TOTAL,2)]";
		using var budget = new ExecutionBudget(TimeSpan.FromMinutes(5));
		using var entry = budget.Enter();
		await Assert.That(await Evaluate(both)).IsEqualTo("11 12");

		await Assert.That(await Evaluate($"{both}[attrib_set({thing}/BONUS,20)] {both}")).IsEqualTo("11 12 21 22");
	}

	[Test]
	public async Task AnAttributeThatAppearsDropsTheAnswer()
	{
		var thing = await Thing("MemoAppear");
		await Command($"&READ {thing}=[default(me/EXTRA,none)]");
		await Assert.That(await Evaluate($"[memo({thing}/READ)]")).IsEqualTo("none");

		await Command($"&EXTRA {thing}=some");

		await Assert.That(await Evaluate($"[memo({thing}/READ)]")).IsEqualTo("some");
	}

	[Test]
	public async Task ChangingTheCodeDropsTheAnswer()
	{
		var thing = await Thing("MemoCode");
		await Command($"&FN {thing}=first");
		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("first");

		await Command($"&FN {thing}=second");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("second");
	}

	[Test]
	public async Task AnEnclosingMemoDependsOnWhatAnInnerKeptAnswerRead()
	{
		var thing = await Thing("MemoNested");
		await Command($"&DATA {thing}=stone");
		await Command($"&INNER {thing}=ucstr(v(DATA))");
		await Command($"&OUTER {thing}=<[memo(me/INNER)]>");
		// The inner answer is kept first, so the outer one is built from a kept answer, not from a read of DATA.
		await Assert.That(await Evaluate($"[memo({thing}/INNER)]")).IsEqualTo("STONE");
		await Assert.That(await Evaluate($"[memo({thing}/OUTER)]")).IsEqualTo("<STONE>");

		await Command($"&DATA {thing}=water");

		await Assert.That(await Evaluate($"[memo({thing}/OUTER)]")).IsEqualTo("<WATER>");
	}

	[Test]
	public async Task ASideEffectIsRefused()
	{
		var thing = await Thing("MemoSet");
		await Command($"&MARK {thing}=[attrib_set(%!/SEEN,1)]done");

		await Assert.That(await Evaluate($"[memo({thing}/MARK)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");
		await Assert.That(await Evaluate($"[hasattr({thing},SEEN)]")).IsEqualTo("0");
	}

	[Test]
	public async Task ASideEffectReachedThroughUIsRefused()
	{
		var thing = await Thing("MemoDeep");
		await Command($"&WRITE {thing}=[attrib_set(%!/SEEN,1)]");
		await Command($"&FN {thing}=[u(me/WRITE)]done");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");
		await Assert.That(await Evaluate($"[hasattr({thing},SEEN)]")).IsEqualTo("0");
	}

	[Test]
	public async Task ARefusedAnswerIsNotKept()
	{
		var thing = await Thing("MemoRefusedOnce");
		await Command($"&FN {thing}=[attrib_set(%!/SEEN,1)]done");
		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");
		await Assert.That(await Evaluate($"[hasattr({thing},SEEN)]")).IsEqualTo("0");
	}

	[Test]
	public async Task RecordingARollIsRefused()
	{
		var thing = await Thing("MemoRoll");
		await Command($"&FN {thing}=[roll(1d6,,record)]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS");
		using (SideEffectFreeEvaluation.Enter())
		{
			await Assert.That(await Evaluate("[roll(1d6,,record)]")).IsEqualTo("#-1 FUNCTION DISABLED")
				.Because("recording writes the roll, even where varying answers are allowed");
		}
	}

	[Test]
	[Arguments("[rand(100)]")]
	[Arguments("[shuffle(a b c)]")]
	[Arguments("[secs()]")]
	[Arguments("[timefmt($Y)]")]
	[Arguments("[timecalc(now)]")]
	[Arguments("[idle(me)]")]
	[Arguments("[conn(me)]")]
	[Arguments("[pid()]")]
	[Arguments("[lwho()]")]
	[Arguments("[mwho()]")]
	[Arguments("[nwho()]")]
	[Arguments("[cwho(Public)]")]
	[Arguments("[ports(me)]")]
	[Arguments("[doing(me)]")]
	[Arguments("[width(me)]")]
	[Arguments("[strlen(%c)]")]
	[Arguments("[strlen(%u)]")]
	public async Task AFunctionWhoseAnswerVariesIsRefused(string code)
	{
		var thing = await Thing("MemoVaries");
		await Command($"&FN {thing}={code}");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS");
	}

	[Test]
	public async Task AFunctionWhoseAnswerVariesIsRefusedThroughU()
	{
		var thing = await Thing("MemoVariesDeep");
		await Command($"&ROLL {thing}=[rand(100)]");
		await Command($"&FN {thing}=[u(me/ROLL)]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS");
	}

	[Test]
	public async Task StoppingAnEventIsRefused()
	{
		var thing = await Thing("MemoStopEvent");
		await Command($"&FN {thing}=[stopevent()]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");
	}

	[Test]
	public async Task ANewAttributeInAListingItReadDropsTheAnswer()
	{
		var thing = await Thing("MemoListing");
		await Command($"&LIST {thing}=[words(lattr(me))]");
		await Assert.That(await Evaluate($"[memo({thing}/LIST)]")).IsEqualTo("1");

		await Command($"&MORE {thing}=1");

		await Assert.That(await Evaluate($"[memo({thing}/LIST)]")).IsEqualTo("2");
	}

	[Test]
	public async Task AChangedValueInAPatternItReadDropsTheAnswer()
	{
		var thing = await Thing("MemoGrep");
		await Command($"&DATA`ONE {thing}=red");
		await Command($"&FIND {thing}=[grep(me,DATA`*,blue)]");
		await Assert.That(await Evaluate($"[memo({thing}/FIND)]")).IsEqualTo("");

		await Command($"&DATA`ONE {thing}=blue");

		await Assert.That(await Evaluate($"[memo({thing}/FIND)]")).IsEqualTo("DATA`ONE");
	}

	[Test]
	public async Task AGivenTimeIsNotRefused()
	{
		var thing = await Thing("MemoGivenTime");
		await Command($"&FN {thing}=[timefmt($Y,0,UTC)]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("1970");
	}

	[Test]
	public async Task ASideEffectInABranchNotTakenIsStillRefused()
	{
		var thing = await Thing("MemoBranch");
		await Command($"&FN {thing}=[if(0,attrib_set(%!/SEEN,1),fine)]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo("#-1 MEMO REFUSES SIDE EFFECTS");
	}

	[Test]
	public async Task TheReadingFormOfASideEffectFunctionIsAllowed()
	{
		var thing = await Thing("MemoReadName");
		await Command($"&FN {thing}=[strlen(name(%!))]");

		await Assert.That(await Evaluate($"[memo({thing}/FN)]")).IsEqualTo(await Evaluate($"[strlen(name({thing}))]"));
	}

	[Test]
	public async Task TheCodeHasRegistersOfItsOwn()
	{
		var thing = await Thing("MemoRegs");
		await Command($"&FN {thing}=\\[%q0\\][setq(0,inside)]%q0");

		await Assert.That(await Evaluate($"[setq(0,outside)][memo({thing}/FN)]-%q0")).IsEqualTo("[]inside-outside");
	}

	[Test]
	public async Task TheCodeCannotReachTheCallersLoop()
	{
		var thing = await Thing("MemoLoop");
		await Command($"&FN {thing}=[ibreak()]x");

		var first = await Evaluate($"[iter(a b,memo({thing}/FN))]");

		await Assert.That(await Evaluate($"[iter(a b,memo({thing}/FN))]")).IsEqualTo(first);
		await Assert.That(first).IsEqualTo("#-1 OUT OF RANGEx #-1 OUT OF RANGEx")
			.Because("ibreak() inside memo() has no loop of the caller's to stop, so both items run");
	}

	[Test]
	public async Task ALambdaIsMemoized()
	{
		await Assert.That(await Evaluate(@"[memo(#lambda/add\(\%0\,\%1\),2,3)]")).IsEqualTo("5");
	}

	[Test]
	public async Task AMissingAttributeAnswersAsUDoes()
	{
		var thing = await Thing("MemoMissing");

		await Assert.That(await Evaluate($"[memo({thing}/NOSUCH)]")).IsEqualTo(await Evaluate($"[u({thing}/NOSUCH)]"));
	}
}
