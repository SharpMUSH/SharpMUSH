using Mediator;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>: what they say and answer, and who may use them. God defines the sets, Mira's board
/// owns them, and Mira and the stranger hold no staff permission. Set names belong to the whole game, so each test has its own.
/// </summary>
public class IdSetCommandTests : ServerTestBase
{
	private TestIsolationHelpers.TestPlayer _mira = null!;
	private TestIsolationHelpers.TestPlayer _stranger = null!;
	private string _board = null!;
	private string _boardName = null!;
	private string _posts = null!;
	private string _seen = null!;

	[Before(Test)]
	public async Task CreateWorld()
	{
		var room = DBRef.Parse((await Cmd($"@dig {TestIsolationHelpers.GenerateUniqueName("IdRoom")}")).Trim());
		_mira = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdMira", room);
		_stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdStranger", room);
		_boardName = TestIsolationHelpers.GenerateUniqueName("IdBoard");
		_board = (await AsMira($"@create {_boardName}")).Trim();
		_posts = TestIsolationHelpers.GenerateUniqueName("Posts").ToUpperInvariant();
		_seen = TestIsolationHelpers.GenerateUniqueName("Seen").ToUpperInvariant();
		await Cmd($"@ids/define {_posts}={_board}");
		await Cmd($"@ids/define {_seen}={_board}");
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

	private bool Heard(TestIsolationHelpers.TestPlayer who, params string[] texts)
		=> Notifications.For(who.DbRef).Any(line => texts.All(line.Contains));

	private const string NotControlled = "#-1 PERMISSION DENIED: NOT CONTROLLED";
	private const string NeedsAdmin = "#-1 PERMISSION DENIED: NEEDS IDS.ADMIN";

	[Test]
	public async Task UnreadPosts_AreTheBoardsWithoutTheReadOnes()
	{
		await Assert.That(await AsMira($"@ids {_board}/{_posts}=2060 2075 2080:2081 2090")).IsEqualTo("5");
		await Assert.That(await AsMira($"@ids/add me/{_seen}=2060 2075 2081")).IsEqualTo("3");

		await Assert.That(await Mira($"[idscan({_board}/{_posts}, without, me/{_seen})]|[idscan({_board}/{_posts}, with, me/{_seen}, , count)]"
			+ $"|[idscan({_board}/{_posts}, without, me/{_seen}, :2085, list)]|[idscan({_board}/{_posts}, without, me/{_seen}, , first)]"
			+ $"|[idscan({_board}/{_posts}, without, me/{_seen}, , last)]")).IsEqualTo("2080 2090|3|2080|2080|2090");

		await Assert.That(await AsMira($"@ids/remove {_board}/{_posts}=2080")).IsEqualTo("1");
		await Assert.That(await AsMira($"@ids/add me/{_seen}=all")).IsEqualTo("#-1 TOO MANY IDS");
		await Assert.That(await Mira($"idscan({_board}/{_posts}, without, me/{_seen})")).IsEqualTo("2090");
		await Assert.That(Heard(_mira, $"{_boardName}/{_posts} - Set. 5 added, 0 removed.")).IsTrue();
		await Assert.That(Heard(_mira, $"/{_seen} - 3 added.")).IsTrue();
	}

	[Test]
	public async Task Places_AreGivenAsXYZ()
	{
		await AsMira($"@ids/add me/{_seen}=70~2/37~1/0");
		await Assert.That(await Mira($"[ids(me/{_seen})]|[ids(me/{_seen}, 72/37/0, count)]|[ids(me/{_seen}, 73/37/0, count)]"
			+ $"|[ids(me/{_seen}, 70:71/37/0, list)]|[ids(me/{_seen}, :/36/:)]")).IsEqualTo("68:72/36:38/0|1|0|70/37/0 71/37/0|68:72/36/0");
	}

	[Test]
	public async Task Commands_ShowReplaceAndClear()
	{
		await AsMira($"@ids {_board}/{_posts}=1:5");
		await AsMira($"@ids {_board}/{_seen}=3");
		await Assert.That(await AsMira($"@ids {_board}")).IsEqualTo($"{_posts} {_seen}");
		await Assert.That(await Mira($"ids({_board})")).IsEqualTo($"{_posts} {_seen}");
		await Assert.That(await AsMira($"@ids {_board}/{_posts}")).IsEqualTo("1:5");
		await Assert.That(Heard(_mira, $"{_boardName}/{_posts} (5): 1:5")).IsTrue();
		await Assert.That(await AsMira($"@ids {_board}/{_posts}=")).IsEqualTo("5");
		await Assert.That(await Mira($"[ids({_board})]|[ids({_board}/{_posts})]|[ids({_board}/{_posts}, , count)]")).IsEqualTo($"{_seen}||0");
	}

	/// <summary>Owners read as objects do elsewhere: the name, with the dbref and flags for someone who may examine it.</summary>
	[Test]
	public async Task Lists_ShowTheOwnersDbrefAndFlags()
	{
		await AsMira($"@set {_board}=VISUAL");
		await AsMira($"@ids {_board}/{_posts}=1:5");
		var board = $"{_boardName}(#{DBRef.Parse(_board).Number}TV";

		await AsMira("@ids/list");
		await Assert.That(Heard(_mira, _seen, board)).IsTrue();
		await AsMira($"@ids {_board}");
		await Assert.That(Heard(_mira, $"Id sets on {board}", _posts)).IsTrue();

		// Every test shares God, so a wizard of this test's own hears the answer.
		var wizard = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "IdWizard");
		await Cmd($"@set #{wizard.DbRef.Number}=WIZARD");
		await CmdAs(wizard.DbRef, wizard.Handle, $"@ids/define {_posts}={_board}");
		await Assert.That(string.Join('\n', Notifications.For(wizard.DbRef))).Contains($"Id set {_posts} is owned by {board}");
		await ConnectionService.Disconnect(wizard.Handle);
	}

	[Test]
	public async Task Quiet_SaysNothing()
	{
		await Assert.That(await AsMira($"@ids/add/quiet {_board}/{_posts}=7")).IsEqualTo("1");
		await Assert.That(Heard(_mira, $"{_boardName}/{_posts}")).IsFalse();
	}

	[Test]
	public async Task Mistakes_AreSaid()
	{
		await Assert.That(await AsMira($"@ids/add {_board}/{_posts}=5:1")).IsEqualTo("#-1 INVALID IDS");
		await Assert.That(await AsMira($"@ids/add {_board}=5")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await AsMira("@ids")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids/add/remove {_board}/{_posts}=5")).IsEqualTo("#-1 CHOOSE ONE OPERATION");
		await Assert.That(await AsMira($"@ids/define/add {_posts}=me")).IsEqualTo("#-1 CHOOSE ONE OPERATION");
		await Assert.That(await Mira($"[ids({_board}/{_posts}, x)]|[ids({_board}/{_posts}, , x)]|[idscan({_board}/{_posts}, but, me/{_seen})]"
			+ $"|[idscan({_board}, with, me/{_seen})]")).IsEqualTo("#-1 INVALID IDS|#-1 INVALID OUTPUT|#-1 USE WITH OR WITHOUT|#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids {_board}/{new string('A', 300)}=1")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await Cmd("@ids/define two words=me")).IsEqualTo("#-1 INVALID SET NAME");
		await Assert.That(await AsMira($"@ids/add me/{_seen}none=5")).IsEqualTo("#-1 NO SUCH SET");
		await Assert.That(Heard(_mira, $"No id set named {_seen}NONE is defined.")).IsTrue();
		await Assert.That(await Mira($"ids(me/{_seen}none)")).IsEqualTo("#-1 NO SUCH SET");
		await Assert.That(await Cmd($"@ids/undefine {_seen}none")).IsEqualTo("#-1 NO SUCH SET");
	}

	/// <summary>Control of the object a set is on is no use, even when it is the player's own character.</summary>
	[Test]
	public async Task OnlySomeoneWhoControlsTheOwner_UsesASet()
	{
		await AsMira($"@ids/add #{_stranger.DbRef.Number}/{_seen}=1:9");
		await Assert.That(await Mira($"[ids(#{_stranger.DbRef.Number}/{_seen})]|[ids(#{_stranger.DbRef.Number})]")).IsEqualTo($"1:9|{_seen}");

		await Assert.That(await AsStranger($"@ids/add me/{_seen}=5")).IsEqualTo(NotControlled);
		await Assert.That(await AsStranger($"@ids me/{_seen}")).IsEqualTo(NotControlled);
		await Assert.That(await AsStranger("@ids me")).IsEqualTo("");
		await Assert.That(await AsStranger("@ids/list")).IsEqualTo("");
		await Assert.That(await Stranger($"[ids(me/{_seen})]|[ids(me)]|[idscan(me/{_seen}, with, me/{_seen})]")).IsEqualTo($"{NotControlled}||{NotControlled}");
		await Assert.That(Heard(_stranger, $"You do not control {_boardName}.")).IsTrue();
	}

	/// <summary>A board that is no wizard's marks posts on anyone, and reaches no set but its own.</summary>
	[Test]
	public async Task AnOwnersSoftcode_UsesItsSetsOnEveryone_AndNoOthers()
	{
		var stranger = $"#{_stranger.DbRef.Number}";
		var board = DBRef.Parse(_board);
		var other = $"{_seen}OTHER";
		await Cmd($"@ids/define {other}=me");
		await Cmd($"@ids/add {stranger}/{other}=1");

		await AsMira($"@force {_board}=@ids/add {stranger}/{_seen}=4:6");
		await Assert.That(await EvalAs(board, $"[ids({stranger}/{_seen})]|[ids({stranger})]|[ids({stranger}/{other})]")).IsEqualTo($"4:6|{_seen}|{NotControlled}");
		await Assert.That(await EvalAs(board, $"idscan({stranger}/{_seen}, without, {stranger}/{other})")).IsEqualTo(NotControlled);
	}

	[Test]
	public async Task DefiningASet_NeedsThePermission_AndControlOfBothOwners()
	{
		var name = $"{_seen}NEW";
		await Assert.That(await AsMira($"@ids/define {name}=me")).IsEqualTo(NeedsAdmin);
		await Assert.That(await AsMira($"@ids/define {_seen}=me")).IsEqualTo(NeedsAdmin).Because("using a set is not defining it");
		await Assert.That(await AsMira($"@ids/undefine {_seen}")).IsEqualTo(NeedsAdmin);

		await Cmd($"@permission/allow #{_stranger.DbRef.Number}=ids.admin");
		await Assert.That(await AsStranger($"@ids/define {name}={_board}")).IsEqualTo(NotControlled);
		await Assert.That(await AsStranger($"@ids/define {_seen}=me")).IsEqualTo(NotControlled).Because("it is the board's");
		await Assert.That(await AsStranger($"@ids/undefine {_seen}")).IsEqualTo(NotControlled);
		await Assert.That(await AsStranger($"@ids/add me/{_seen}=1")).IsEqualTo(NotControlled).Because("the permission defines sets, control uses them");

		await Assert.That(DBRef.Parse(await AsStranger($"@ids/define {name}=me")).Number).IsEqualTo(_stranger.DbRef.Number);
		await Assert.That(await AsStranger("@ids/list")).IsEqualTo(name);
		await Assert.That(await AsStranger($"@ids/add me/{name}=1")).IsEqualTo("1");
	}

	[Test]
	public async Task UndefiningASet_RemovesItEverywhere_AndNoOther()
	{
		var longer = $"{_seen}LONGER";
		await Cmd($"@ids/define {longer}={_board}");
		var holders = new[] { "me", _board, $"#{_stranger.DbRef.Number}" };
		foreach (var holder in holders)
		{
			await AsMira($"@ids/add {holder}/{_seen}=1:3000 5/5");
			await AsMira($"@ids/add {holder}/{longer}=1");
		}

		await Assert.That(await Cmd($"@ids/undefine {_seen}")).IsEqualTo(_seen);
		await Assert.That(await Mira($"ids(me/{_seen})")).IsEqualTo("#-1 NO SUCH SET");
		await Cmd($"@ids/define {_seen}={_board}");
		foreach (var holder in holders)
			await Assert.That(await Mira($"[ids({holder}/{_seen})]|[ids({holder}/{longer})]")).IsEqualTo("|1");
	}

	[Test]
	public async Task ASetWhoseOwnerIsGone_WaitsForANewOne()
	{
		await AsMira($"@ids/add me/{_seen}=1:3");
		await Mediator.Send(new DeleteObjectCommand(DBRef.Parse(_board)));
		await Assert.That(await Mira($"[ids(me/{_seen})]|[ids(me)]")).IsEqualTo($"{NeedsAdmin}|");

		await Cmd($"@ids/define {_seen}=#{_mira.DbRef.Number}");
		await Assert.That(await Mira($"ids(me/{_seen})")).IsEqualTo("1:3");
	}

	/// <summary>The board is destroyed after it is found and before anyone asks who controls it.</summary>
	[Test]
	public async Task AnOwnerDestroyedWhileItIsRead_CountsAsGone()
	{
		var board = DBRef.Parse(_board);
		var definition = new IdSetDefinition(_seen, board);
		var mira = (await Mediator.Send(new GetObjectNodeQuery(_mira.DbRef))).Expect<AnySharpObject>();
		var found = await Mediator.Send(new GetObjectNodeQuery(board));
		await Mediator.Send(new DeleteObjectCommand(board));

		var requests = Substitute.For<IMediator>();
		requests.Send(Arg.Any<GetIdSetDefinitionsQuery>(), Arg.Any<CancellationToken>())
			.Returns(ValueTask.FromResult<IReadOnlyList<IdSetDefinition>>([definition]));
		requests.Send(Arg.Any<GetIdSetDefinitionQuery>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<Found<IdSetDefinition>>(definition));
		requests.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult(found));
		requests.Send(Arg.Any<GetOwnerOfQuery>(), Arg.Any<CancellationToken>())
			.Returns(call => Mediator.Send(call.Arg<GetOwnerOfQuery>()));
		var parser = Substitute.For<IMUSHCodeParser>();
		parser.ServiceProvider.Returns(new ServiceCollection()
			.AddSingleton(requests)
			.AddSingleton(WebAppFactoryArg.Services.GetRequiredService<IPermissionService>())
			.BuildServiceProvider());

		await Assert.That(await IdSets.ReadableDefinitionsAsync(parser, mira)).IsEmpty();
		(await IdSets.ReadableAsync(parser, mira, mira, _seen)).Expect<PermissionRefusal>();
		(await IdSets.WritableAsync(parser, mira, mira, _seen)).Expect<PermissionRefusal>();
	}

	[Test]
	public async Task DestroyedObjects_TakeTheirSetsWithThem()
	{
		var box = (await AsMira($"@create {TestIsolationHelpers.GenerateUniqueName("IdBox")}")).Trim();
		await AsMira($"@ids {box}/{_posts}=1:5");
		var number = DBRef.Parse(box);
		await Assert.That(await Mediator.Send(new GetIdSetsQuery(number))).IsEquivalentTo(new[] { new IdSetSummary(_posts, 5) });
		await Mediator.Send(new DeleteObjectCommand(number));
		await Assert.That(await Mediator.Send(new GetIdSetsQuery(number))).IsEmpty();
	}

	[Test]
	public async Task TheWizardRole_AllowsDefiningIdSets()
	{
		var wizard = BuiltInRoles.All.Single(role => role.Slug == BuiltInRoles.WizardSlug);
		await Assert.That(wizard.Permissions.GetValueOrDefault(PortalPermission.IdsAdmin)).IsEqualTo(PermissionState.Allow);
	}
}
