using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Tests.Commands;

/// <summary><c>@ids</c>, <c>ids()</c> and <c>idscan()</c>: what they say and answer, and who may use them on what.</summary>
public class IdSetCommandTests : ServerTestBase
{
	private TestIsolationHelpers.TestPlayer _mira = null!;
	private TestIsolationHelpers.TestPlayer _stranger = null!;
	private string _board = null!;
	private string _boardName = null!;

	[Before(Test)]
	public async Task CreateWorld()
	{
		var room = DBRef.Parse((await Cmd($"@dig {TestIsolationHelpers.GenerateUniqueName("IdRoom")}")).Trim());
		_mira = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdMira", room);
		_stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdStranger", room);
		_boardName = TestIsolationHelpers.GenerateUniqueName("IdBoard");
		_board = (await AsMira($"@create {_boardName}")).Trim();
	}

	[After(Test)]
	public async Task Disconnect()
	{
		foreach (var player in new[] { _mira, _stranger }) await ConnectionService.Disconnect(player.Handle);
	}

	private Task<string> AsMira(string command) => CmdAs(_mira.DbRef, _mira.Handle, command);
	private Task<string> AsStranger(string command) => CmdAs(_stranger.DbRef, _stranger.Handle, command);
	private Task<string> Mira(string expression) => EvalAs(_mira.DbRef, expression);
	private Task<string> Stranger(string expression) => EvalAs(_stranger.DbRef, expression);

	private bool Heard(TestIsolationHelpers.TestPlayer who, string text) => Notifications.For(who.DbRef).Any(line => line.Contains(text));

	[Test]
	public async Task UnreadPosts_AreTheBoardsWithoutTheReadOnes()
	{
		await Assert.That(await AsMira($"@ids {_board}/posts=2060 2075 2080:2081 2090")).IsEqualTo("5");
		await Assert.That(await AsMira("@ids/add me/seen=2060 2075 2081")).IsEqualTo("3");

		await Assert.That(await Mira($"[idscan({_board}/posts, without, me/seen)]|[idscan({_board}/posts, with, me/seen, , count)]"
			+ $"|[idscan({_board}/posts, without, me/seen, :2085, list)]|[idscan({_board}/posts, without, me/seen, , first)]"
			+ $"|[idscan({_board}/posts, without, me/seen, , last)]")).IsEqualTo("2080 2090|3|2080|2080|2090");

		await Assert.That(await AsMira($"@ids/remove {_board}/posts=2080")).IsEqualTo("1");
		await Assert.That(await AsMira("@ids/add me/seen=all")).IsEqualTo("#-1 TOO MANY IDS");
		await Assert.That(await Mira($"idscan({_board}/posts, without, me/seen)")).IsEqualTo("2090");
		await Assert.That(Heard(_mira, $"{_boardName}/POSTS - Set. 5 added, 0 removed.")).IsTrue();
		await Assert.That(Heard(_mira, "/SEEN - 3 added.")).IsTrue();
	}

	[Test]
	public async Task Places_AreGivenAsXYZ()
	{
		await AsMira("@ids/add me/map`wilds=70~2/37~1/0");
		await Assert.That(await Mira("[ids(me/map`wilds)]|[ids(me/map`wilds, 72/37/0, count)]|[ids(me/map`wilds, 73/37/0, count)]"
			+ "|[ids(me/map`wilds, 70:71/37/0, list)]|[ids(me/map`wilds, :/36/:)]")).IsEqualTo("68:72/36:38/0|1|0|70/37/0 71/37/0|68:72/36/0");
	}

	[Test]
	public async Task Commands_ShowReplaceAndClear()
	{
		await AsMira($"@ids {_board}/posts=1:5");
		await AsMira($"@ids {_board}/pinned=3");
		await Assert.That(await AsMira($"@ids {_board}")).IsEqualTo("PINNED POSTS");
		await Assert.That(await Mira($"ids({_board})")).IsEqualTo("PINNED POSTS");
		await Assert.That(await AsMira($"@ids {_board}/posts")).IsEqualTo("1:5");
		await Assert.That(Heard(_mira, $"{_boardName}/POSTS (5): 1:5")).IsTrue();
		await Assert.That(await AsMira($"@ids {_board}/posts=")).IsEqualTo("5");
		await Assert.That(await Mira($"[ids({_board})]|[ids({_board}/posts)]|[ids({_board}/posts, , count)]")).IsEqualTo("PINNED||0");
	}

	[Test]
	public async Task Quiet_SaysNothing()
	{
		await Assert.That(await AsMira($"@ids/add/quiet {_board}/posts=7")).IsEqualTo("1");
		await Assert.That(Heard(_mira, $"{_boardName}/POSTS")).IsFalse();
	}

	[Test]
	public async Task Mistakes_AreSaid()
	{
		await Assert.That(await AsMira($"@ids/add {_board}/posts=5:1")).IsEqualTo("#-1 INVALID IDS");
		await Assert.That(await AsMira($"@ids/add {_board}=5")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids/add/remove {_board}/posts=5")).IsEqualTo("#-1 CHOOSE ONE OPERATION");
		await Assert.That(await Mira($"[ids({_board}/posts, x)]|[ids({_board}/posts, , x)]|[idscan({_board}/posts, but, me/seen)]"
			+ $"|[idscan({_board}, with, me/seen)]")).IsEqualTo("#-1 INVALID IDS|#-1 INVALID OUTPUT|#-1 USE WITH OR WITHOUT|#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids {_board}/{new string('A', 300)}=1")).IsEqualTo("#-1 INVALID SET NAME");
	}

	[Test]
	public async Task OnlySomeoneWhoControlsTheObject_ChangesItsSets()
	{
		await Assert.That(await AsStranger($"@ids/add #{_mira.DbRef.Number}/seen=5")).IsEqualTo("#-1 NO PERMISSION TO SET ATTRIBUTE");
		await Assert.That(Heard(_stranger, "Permission denied.")).IsTrue();
		await AsMira("@ids/add me/seen=1:9");
		await Assert.That(await Stranger($"[ids(#{_mira.DbRef.Number}/seen)]|[ids(#{_mira.DbRef.Number})]")).IsEqualTo("#-1 NO PERMISSION TO GET ATTRIBUTE|");
	}

	/// <summary>A set is guarded as the attribute of its name is, so a flag on a tree covers the sets named under it.</summary>
	[Test]
	public async Task AnAttributesFlags_GuardTheSetsUnderIt()
	{
		await Cmd($"&bboards #{_mira.DbRef.Number}=1");
		await Cmd($"@set #{_mira.DbRef.Number}/bboards=wizard");
		await Assert.That(await AsMira("@ids/add me/bboards`seen=5")).IsEqualTo("#-1 NO PERMISSION TO SET ATTRIBUTE");
		await Assert.That(await Cmd($"@ids/add #{_mira.DbRef.Number}/bboards`seen=5")).IsEqualTo("1");
		await Assert.That(await Mira("ids(me/bboards`seen)")).IsEqualTo("5");

		await AsMira("&open me=1");
		await AsMira("@set me/open=visual");
		await AsMira("@ids me/open=1:3");
		await Assert.That(await Stranger($"[ids(#{_mira.DbRef.Number}/open)]|[ids(#{_mira.DbRef.Number})]")).IsEqualTo("1:3|OPEN");
	}

	[Test]
	public async Task DestroyedObjects_TakeTheirSetsWithThem()
	{
		var box = (await AsMira($"@create {TestIsolationHelpers.GenerateUniqueName("IdBox")}")).Trim();
		await AsMira($"@ids {box}/posts=1:5");
		var number = DBRef.Parse(box);
		await Assert.That(await Mediator.Send(new GetIdSetsQuery(number))).Count().IsEqualTo(1);
		await Mediator.Send(new DeleteObjectCommand(number));
		await Assert.That(await Mediator.Send(new GetIdSetsQuery(number))).IsEmpty();
	}
}
