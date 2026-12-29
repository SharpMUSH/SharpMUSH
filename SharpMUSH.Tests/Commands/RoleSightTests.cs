using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// Who may learn which roles a character holds: the character, whoever controls it and staff may; another player is refused
/// with the same answer whether the role is held or not.
/// </summary>
public class RoleSightTests : ServerTestBase
{
	private const string Refused = "#-1 PERMISSION DENIED: NOT CONTROLLED, NEEDS PLAYERS.VIEW";

	private TestIsolationHelpers.TestPlayer _wizard = null!;
	private TestIsolationHelpers.TestPlayer _helper = null!;
	private TestIsolationHelpers.TestPlayer _member = null!;
	private TestIsolationHelpers.TestPlayer _outsider = null!;
	private string _role = null!;
	private string _scope = null!;

	[Before(Test)]
	public async Task GiveTheMemberARole()
	{
		_wizard = await PlayerAsync("RsWiz");
		_helper = await PlayerAsync("RsHelper");
		_member = await PlayerAsync("RsMember");
		_outsider = await PlayerAsync("RsOutside");
		var wizard = (await Mediator.Send(new GetObjectNodeQuery(_wizard.DbRef))).Expect<SharpPlayer>();
		await Assert.That(await Mediator.Send(new SetObjectFlagCommand(wizard, (await Mediator.Send(new GetObjectFlagQuery("WIZARD")))!))).IsTrue();

		var unique = Guid.NewGuid().ToString("N")[..10];
		_role = "r" + unique;
		_scope = $"test{unique}.enter";
		await Heard(_wizard, $"@permission/define {_scope}=Staff/Enter the hideout");
		await Heard(_wizard, $"@role/create {_role}=Staff");
		await Heard(_wizard, $"@role/allow {_role}={_scope}");
		await Heard(_wizard, $"@role/assign {Ref(_member)}={_role}");
		await Heard(_wizard, $"@permission/allow {Ref(_helper)}=players.view");
	}

	/// <summary>A connected player in a room of its own, so nobody else's arrivals are heard.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		return await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
	}

	[After(Test)]
	public async Task Cleanup()
	{
		await Heard(_wizard, $"@role/delete {_role}");
		await Heard(_wizard, $"@permission/undefine {_scope}");
		foreach (var player in new[] { _wizard, _helper, _member, _outsider })
			await ConnectionService.Disconnect(player.Handle);
	}

	private static string Ref(TestIsolationHelpers.TestPlayer player) => $"#{player.DbRef.Number}";

	private async Task<string> Heard(TestIsolationHelpers.TestPlayer who, string command)
	{
		var before = WebAppFactoryArg.Notifications.CountFor(who.DbRef);
		await CmdAs(who.DbRef, who.Handle, command);
		return string.Join("\n", WebAppFactoryArg.Notifications.For(who.DbRef).Skip(before));
	}

	private Task<string> Eval(TestIsolationHelpers.TestPlayer who, string expression) => EvalAs(who.DbRef, expression);

	private string[] Questions(TestIsolationHelpers.TestPlayer about) =>
	[
		$"hasrole({Ref(about)},{_role})", $"hasrole({Ref(about)},{_role},1)", $"permission({Ref(about)},{_scope})",
		$"testlock(ROLE^{_role},{Ref(about)})", $"testlock(PERM^{_scope},{Ref(about)})",
	];

	[Test]
	public async Task TheHolderAndStaffAreAnswered()
	{
		foreach (var asker in new[] { _member, _wizard, _helper })
		{
			foreach (var question in Questions(_member))
				await Assert.That(await Eval(asker, question)).IsEqualTo("1").Because($"{asker.Name}: {question}");
			await Assert.That(await Eval(asker, $"roles({Ref(_member)})")).Contains(_role);
			await Assert.That(await Eval(asker, $"isapproved({Ref(_member)})")).IsEqualTo("0");
		}
	}

	[Test]
	public async Task APlayerIsRefusedWhetherOrNotTheRoleIsHeld()
	{
		foreach (var about in new[] { _member, _helper })
		{
			foreach (var question in Questions(about).Append($"roles({Ref(about)})").Append($"roles({Ref(about)},Staff)")
				.Append($"isapproved({Ref(about)})").Append($"testlock(!ROLE^{_role},{Ref(about)})")
				.Append($"lockfilter(ROLE^{_role},{Ref(about)})"))
				await Assert.That(await Eval(_outsider, question)).IsEqualTo(Refused).Because(question);
		}
	}

	[Test]
	public async Task ALockThatAsksForNoRoleStillAnswers()
	{
		await Assert.That(await Eval(_outsider, $"testlock(TYPE^PLAYER,{Ref(_member)})")).IsEqualTo("1");
		await Assert.That(await Eval(_outsider, $"testlock(FLAG^WIZARD,{Ref(_wizard)})")).IsEqualTo("1");
		await Assert.That(await Eval(_outsider, $"testlock(ROLE^player,{Ref(_outsider)})")).IsEqualTo("1");
		await Assert.That(await Eval(_outsider, $"lockfilter(ROLE^player,{Ref(_outsider)})")).IsEqualTo(Ref(_outsider));
	}

	[Test]
	public async Task ALockReachedThroughAnotherLockIsRefusedToo()
	{
		var gate = await Eval(_outsider, $"create({TestIsolationHelpers.GenerateUniqueName("RsGate")})");
		await Heard(_outsider, $"@lock {gate}=ROLE^{_role}");
		foreach (var question in new[] { $"elock({gate},{Ref(_member)})", $"testlock(@{gate},{Ref(_member)})" })
			await Assert.That(await Eval(_outsider, question)).IsEqualTo(Refused).Because(question);

		await Heard(_outsider, $"&RSASK {gate}=[hasrole(%#,{_role})]");
		await Assert.That(await Eval(_outsider, $"testlock(RSASK/1,{Ref(_member)})")).IsEqualTo("0");
	}

	[Test]
	public async Task ALockStillLetsInWhoeverTriesItThemselves()
	{
		var thing = await Eval(_outsider, $"create({TestIsolationHelpers.GenerateUniqueName("RsDoor")})");
		await Heard(_outsider, $"@lock/use {thing}=ROLE^{_role}");
		await Heard(_outsider, $"&USE {thing}=You turn the key.");
		await Heard(_outsider, $"@tel {thing}={await Eval(_outsider, "loc(me)")}");
		await Heard(_outsider, $"drop {thing}");
		await Heard(_wizard, $"@tel {Ref(_member)}={await Eval(_outsider, "loc(me)")}");
		await Assert.That(await Heard(_member, $"use {thing}")).Contains("You turn the key.");
	}

	[Test]
	public async Task AnObjectIsToldWhatItsOwnerMay()
	{
		foreach (var (owner, answer) in new[] { (_member, "1"), (_wizard, "1"), (_outsider, Refused) })
		{
			var thing = await Eval(owner, $"create({TestIsolationHelpers.GenerateUniqueName("RsThing")})");
			await Heard(owner, $"&ASK {thing}=hasrole({Ref(_member)},{_role})");
			await Assert.That(await Eval(owner, $"u({thing}/ASK)")).IsEqualTo(answer).Because(owner.Name);
		}
	}

	[Test]
	public async Task CommandsShowRolesOnlyToThoseWhoMaySeeThem()
	{
		await Heard(_member, "@set me=VISUAL");
		await Assert.That(await Heard(_outsider, $"@role/player {Ref(_member)}")).Contains("You do not control").And.DoesNotContain(_role);
		await Assert.That(await Heard(_outsider, $"examine {Ref(_member)}")).Contains(_member.Name).And.DoesNotContain(_role);
		await Assert.That(await Heard(_outsider, $"@decompile {Ref(_member)}")).DoesNotContain(_role);
		foreach (var command in new[] { "@role/player NAME", "examine NAME", "@decompile NAME" })
			await Assert.That(await Heard(_wizard, command.Replace("NAME", Ref(_member)))).Contains(_role).Because(command);
	}

	[Test]
	public async Task ASearchByRoleFindsOnlyThoseTheSearcherMaySee()
	{
		var search = $"lsearch(all,type,player,elock,ROLE^{_role})";
		await Assert.That(await Eval(_wizard, search)).Contains(Ref(_member));
		await Heard(_member, "@set me=VISUAL");
		await Assert.That(await Eval(_outsider, search)).DoesNotContain(Ref(_member));
	}

	[Test]
	public async Task AnAttributeLockReadsOnlyWhatTheLockedObjectMay()
	{
		await Heard(_member, "&RS_SECRET me=oath");
		await Heard(_member, "&RS_KNOWN me=oath");
		await Heard(_member, "@set me/RS_KNOWN=visual");
		foreach (var (asker, secret) in new[] { (_member, "1"), (_wizard, "1"), (_outsider, "0") })
		{
			await Assert.That(await Eval(asker, $"testlock(RS_SECRET:oath,{Ref(_member)})")).IsEqualTo(secret).Because(asker.Name);
			await Assert.That(await Eval(asker, $"testlock(RS_KNOWN:oath,{Ref(_member)})")).IsEqualTo("1").Because(asker.Name);
		}
	}

	/// <summary>A name below a mortal_dark branch gets one answer from someone who may not read it, whether it is there or not.</summary>
	[Test]
	public async Task AHiddenBranchDoesNotSayWhichNamesItHolds()
	{
		await Heard(_wizard, $"&RSTREE`THERE {Ref(_member)}=oath");
		await Heard(_wizard, $"@set {Ref(_member)}/RSTREE=mortal_dark");
		foreach (var function in new[]
			{
				"hasattr(NAME)", "hasattrp(NAME)", "get(NAME)", "u(NAME)", "default(NAME,none)", "udefault(NAME,none)", "flags(NAME)",
				"hasflag(NAME,wizard)", "visible(me,NAME)", "sortby(NAME,b a)"
			})
		{
			var there = await Eval(_outsider, function.Replace("NAME", $"{Ref(_member)}/RSTREE`THERE"));
			await Assert.That(await Eval(_outsider, function.Replace("NAME", $"{Ref(_member)}/RSTREE`MISSING"))).IsEqualTo(there).Because(function);
		}
		await Assert.That(await Eval(_wizard, $"hasattr({Ref(_member)}/RSTREE`THERE)")).IsEqualTo("1");
		await Assert.That(await Eval(_wizard, $"hasattr({Ref(_member)}/RSTREE`MISSING)")).IsEqualTo("0");
		await Assert.That(await Eval(_outsider, $"default({Ref(_member)}/RSOTHER`MISSING,none)")).IsEqualTo("none");
	}
}
