using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>: what they say and answer, and who may use them on what. Mira and the stranger hold
/// <c>ids.admin</c> and no other staff permission.
/// </summary>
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
		await Cmd($"@permission/allow #{_mira.DbRef.Number}=ids.admin");
		await Cmd($"@permission/allow #{_stranger.DbRef.Number}=ids.admin");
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
		await AsMira("@ids/add me/wilds=70~2/37~1/0");
		await Assert.That(await Mira("[ids(me/wilds)]|[ids(me/wilds, 72/37/0, count)]|[ids(me/wilds, 73/37/0, count)]"
			+ "|[ids(me/wilds, 70:71/37/0, list)]|[ids(me/wilds, :/36/:)]")).IsEqualTo("68:72/36:38/0|1|0|70/37/0 71/37/0|68:72/36/0");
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
		await Assert.That(await AsMira($"@ids {_board}/two words=1")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids/owner/add {_board}/posts=me")).IsEqualTo("#-1 CHOOSE ONE OPERATION");
	}

	[Test]
	public async Task OnlySomeoneWhoControlsTheObject_ReadsOrChangesItsSets()
	{
		await Assert.That(await AsStranger($"@ids/add #{_mira.DbRef.Number}/seen=5")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");
		await Assert.That(Heard(_stranger, "You do not control ")).IsTrue();
		await AsMira("@ids/add me/seen=1:9");
		await Assert.That(await Stranger($"[ids(#{_mira.DbRef.Number}/seen)]|[ids(#{_mira.DbRef.Number})]")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED|");
	}

	/// <summary>A set's name is only a name: an attribute that has it, whatever its flags, says nothing about the set.</summary>
	[Test]
	public async Task AttributesOfTheSameName_DoNotGuardASet()
	{
		await Cmd($"&bboards #{_mira.DbRef.Number}=1");
		await Cmd($"@set #{_mira.DbRef.Number}/bboards=wizard");
		await Assert.That(await AsMira("@ids/add me/bboards`seen=5")).IsEqualTo("1");
		await AsMira("&open me=1");
		await AsMira("@set me/open=visual");
		await AsMira("@ids me/open=1:3");
		await Assert.That(await Stranger($"ids(#{_mira.DbRef.Number}/open)")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");
	}

	/// <summary>The board's softcode marks posts for a player it does not control, and the player cannot change the marks.</summary>
	[Test]
	public async Task ASetGivenToAnObject_IsControlledThroughThatObjectAlone()
	{
		var mira = $"#{_mira.DbRef.Number}";
		var board = DBRef.Parse((await AsStranger($"@create {TestIsolationHelpers.GenerateUniqueName("IdOwner")}")).Trim());

		await Assert.That(await AsMira($"@ids/owner me/seen={board}")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");
		await Assert.That(await AsStranger($"@ids/owner {mira}/seen={board}")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");
		await Assert.That(DBRef.Parse(await Cmd($"@ids/owner {mira}/seen={board}")).Number).IsEqualTo(board.Number);

		await Assert.That(await AsStranger($"@ids/add {mira}/seen=4:6")).IsEqualTo("3");
		await Assert.That(await EvalAs(board, $"ids({mira}/seen)")).IsEqualTo("#-1 PERMISSION DENIED: NEEDS IDS.ADMIN OR IDS.SET.SEEN")
			.Because("being given a set is control of it, not the permission to use id sets");
		await Cmd($"@permission/allow #{board.Number}=ids.admin");
		await Assert.That(await EvalAs(board, $"ids({mira}/seen)")).IsEqualTo("4:6");
		await Assert.That(await Stranger($"ids({mira})")).IsEqualTo("SEEN");
		await Assert.That(await AsMira("@ids/remove me/seen=4")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");
		await Assert.That(await Mira("[ids(me/seen)]|[ids(me)]")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED|");

		// Emptied, it is still the board's.
		await AsStranger($"@ids {mira}/seen=");
		await Assert.That(await AsMira("@ids/add me/seen=1")).IsEqualTo("#-1 PERMISSION DENIED: NOT CONTROLLED");

		await AsStranger($"@ids/owner {mira}/seen=");
		await Assert.That(await AsMira("@ids/add me/seen=1")).IsEqualTo("1")
			.Because("giving a set to an object needs control of that object, giving it back does not");
	}

	[Test]
	public async Task WithoutThePermission_NothingWorks_EvenOnWhatIsYourOwn()
	{
		await AsMira("@ids me/seen=1:3");
		await Cmd($"@permission/clear #{_mira.DbRef.Number}=ids.admin");

		const string refused = "#-1 PERMISSION DENIED: NEEDS IDS.ADMIN";
		await Assert.That(await AsMira("@ids/add me/seen=4")).StartsWith(refused);
		await Assert.That(await AsMira("@ids me/seen")).StartsWith(refused);
		await Assert.That(await AsMira("@ids me")).IsEqualTo(refused);
		await Assert.That(await AsMira("@ids/owner me/seen=me")).IsEqualTo(refused);
		await Assert.That(await Mira("[ids(me)]|[ids(me/seen)]|[idscan(me/seen, with, me/seen)]"))
			.IsEqualTo($"{refused}|{refused} OR IDS.SET.SEEN|{refused} OR IDS.SET.SEEN");
		await Assert.That(Heard(_mira, "ids.admin")).IsTrue();
	}

	/// <summary>A board that is no wizard's, with a role for its one set, marks posts on players it does not control.</summary>
	[Test]
	public async Task ARoleForOneSet_UsesThatSetOnEveryone_AndNoOther()
	{
		var unique = TestIsolationHelpers.GenerateUniqueName("rd").ToLowerInvariant().Replace("-", "_");
		var role = $"role{unique}";
		var mira = $"#{_mira.DbRef.Number}";
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdCoder",
			DBRef.Parse((await Cmd($"@dig {TestIsolationHelpers.GenerateUniqueName("IdRoom")}")).Trim()));
		var board = DBRef.Parse((await CmdAs(player.DbRef, player.Handle, $"@create {TestIsolationHelpers.GenerateUniqueName("IdNews")}")).Trim());
		Task<string> Board(string expression) => EvalAs(board, expression);

		await Assert.That(await Board($"ids({mira}/{unique})")).StartsWith("#-1 PERMISSION DENIED: NEEDS IDS.ADMIN OR IDS.SET.");

		await Cmd($"@permission/define ids.set.{unique}=Staff/The posts players have read");
		await Cmd($"@role/create {role}=Staff");
		await Cmd($"@role/allow {role}=ids.set.{unique}");
		await Cmd($"@role/assign #{board.Number}={role}");

		await CmdAs(player.DbRef, player.Handle, $"@force #{board.Number}=@ids/add {mira}/{unique}=4:6");
		await Assert.That(await Board($"ids({mira}/{unique})")).IsEqualTo("4:6");
		await Assert.That(await Board($"idscan({mira}/{unique}, with, #{board.Number}/{unique})")).IsEqualTo("");

		await AsMira("@ids/add me/wilds=1");
		await Assert.That(await Board($"ids({mira})")).IsEqualTo(unique.ToUpperInvariant()).Because("only its own set is listed");
		await Assert.That(await Board($"ids({mira}/wilds)")).StartsWith("#-1 PERMISSION DENIED: NEEDS IDS.ADMIN");
		await Assert.That(await Board($"idscan({mira}/{unique}, without, {mira}/wilds)")).StartsWith("#-1 PERMISSION DENIED");
		await Assert.That(await CmdAs(board, player.Handle, $"@ids/owner {mira}/{unique}=#{board.Number}")).IsEqualTo("#-1 PERMISSION DENIED: NEEDS IDS.ADMIN");

		// The role is the board's: whoever made the board holds none of it.
		await Assert.That(await EvalAs(player.DbRef, $"ids({mira}/{unique})")).StartsWith("#-1 PERMISSION DENIED: NEEDS IDS.ADMIN");
		await Assert.That(await Mira($"ids(me/{unique})")).IsEqualTo("4:6");
		await ConnectionService.Disconnect(player.Handle);
	}

	[Test]
	public async Task TheWizardRole_AllowsIdSets()
	{
		var wizard = BuiltInRoles.All.Single(role => role.Slug == BuiltInRoles.WizardSlug);
		await Assert.That(wizard.Permissions.GetValueOrDefault(PortalPermission.IdsAdmin)).IsEqualTo(PermissionState.Allow);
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
