namespace SharpMUSH.Tests.Parser;

/// <summary>
/// Examples in the softcode skill that no other guide test runs: the escapes of its language rules, the pieces in
/// <c>references/web.md</c>, and the helpers in <c>references/packages.md</c> that run a slot.
/// </summary>
public class SoftcodeSkillExampleTests : ServerTestBase
{
	[Test]
	[Arguments("cat(a%,b,c)", "a,b c")]
	[Arguments("strlen(%[%]%(%))", "4")]
	[Arguments("if(match(yes no,yes),yes,no)", "yes")]
	[Arguments("t(member(recruit member officer,off*))", "0")]
	[Arguments("tip(AC 15,Armour Class: 10 + Dex + armour)", "AC 15 (Armour Class: 10 + Dex + armour)")]
	[Arguments("copy(+join 7f3a)", "+join 7f3a")]
	[Arguments("when(2026-12-24 20:00,America/Chicago,,long)", "Thursday 24 December 2026, 20:00 UTC-6")]
	[Arguments("t(pos(Str,chart(bar,15|14|13,Str|Dex|Con,|,{{\"max\":20}})))", "1")]
	[Arguments("t(pos(<Two>,areas({{\"joined\":true}},head head|side main,head,box(x,<Two>),side,Str,main,Gear)))", "1")]
	[Arguments("areas(,head head|side,head,x,side,y)", "#-1 INVALID AREA TEMPLATE")]
	public async Task Evaluates(string code, string expected)
		=> await Assert.That(await Eval(code)).IsEqualTo(expected);

	[Test]
	public async Task ASlotRunsItsContributionsThenTheStepsSetByHand()
	{
		var host = (await Cmd($"@create {TestIsolationHelpers.GenerateUniqueName("SkillSlotHost")}")).Trim();
		await Cmd($"&FUN`TRANSFORMS {host}=setunion(v(SLOT`%0),iter(lattr(%!/TRANSFORM`%0`*),%!/%i0),,keep)");
		await Cmd($"&FUN`FILTER {host}=chain(u(%!/FUN`TRANSFORMS,%0),%1,%2,%3)");

		await Assert.That(await Eval($"u({host}/FUN`FILTER,CARD,Body,7)")).IsEqualTo("Body")
			.Because("an empty slot returns the value unchanged");

		await Cmd($"&TRANSFORM`CARD`STAMP {host}=%0 stamped %1");
		await Cmd($"&TRANSFORM`CARD`BYHAND {host}=%0 noted");
		await Cmd($"@set {host}=SLOT`CARD:[objid({host})]/TRANSFORM`CARD`STAMP");

		await Assert.That(await Eval($"u({host}/FUN`FILTER,CARD,Body,7)")).IsEqualTo("Body stamped 7 noted");
	}
}
