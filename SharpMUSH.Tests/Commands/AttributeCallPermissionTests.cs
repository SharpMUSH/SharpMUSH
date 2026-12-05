using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// PennMUSH's <c>fun_default</c>/<c>fun_edefault</c> (<c>src/fundb.c</c>) and <c>fetch_ufun_attrib</c>
/// (<c>src/utils.c</c>): a caller that may not read another player's attribute gets the default, never the
/// attribute's text or what it evaluates to.
/// </summary>
public class AttributeCallPermissionTests : ServerTestBase
{
	private async Task<DBRef> Thing(string prefix, DBRef owner)
	{
		var thing = DBRef.Parse(await Cmd($"@create {TestIsolationHelpers.GenerateUniqueName(prefix)}"));
		await Cmd($"@chown #{thing.Number}=#{owner.Number}");
		await Cmd($"@set #{thing.Number}=!HALT");
		return thing;
	}

	[Test]
	public async Task DefaultsAnswerTheDefaultForAnUnreadableAttribute()
	{
		var caller = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "Caller");
		var keeper = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "BoxKeeper");
		var box = await Thing("CallBox", keeper);
		await Cmd($"&FN #{box.Number}=fn:[add(2,3)]");

		await Assert.That(await EvalAs(caller, $"default(#{box.Number}/FN,dflt)")).IsEqualTo("dflt");
		await Assert.That(await EvalAs(caller, $"edefault(#{box.Number}/FN,dflt)")).IsEqualTo("dflt");
		await Assert.That(await EvalAs(caller, $"udefault(#{box.Number}/FN,dflt)")).IsEqualTo("dflt");

		await Cmd($"@set #{box.Number}/FN=visual");
		await Assert.That(await EvalAs(caller, $"default(#{box.Number}/FN,dflt)")).IsEqualTo("fn:[add(2,3)]");
		await Assert.That(await EvalAs(caller, $"edefault(#{box.Number}/FN,dflt)")).IsEqualTo("fn:5");
		await Assert.That(await EvalAs(caller, $"udefault(#{box.Number}/FN,dflt)")).IsEqualTo("fn:5");
	}
}
