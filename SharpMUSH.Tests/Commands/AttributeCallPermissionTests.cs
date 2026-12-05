using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// A caller that may not read another player's attribute is refused by <c>default()</c>, <c>edefault()</c>,
/// <c>udefault()</c> and <c>message()</c>: never the attribute's text or what it evaluates to, and never the default,
/// which PennMUSH answers (compatibility profile "A refusal says why").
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
	public async Task DefaultsRefuseAnUnreadableAttribute()
	{
		var caller = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "Caller");
		var keeper = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "BoxKeeper");
		var box = await Thing("CallBox", keeper);
		await Cmd($"&FN #{box.Number}=fn:[add(2,3)]");

		await Assert.That(await EvalAs(caller, $"default(#{box.Number}/FN,dflt)")).IsEqualTo("#-1 NO PERMISSION TO GET ATTRIBUTE");
		await Assert.That(await EvalAs(caller, $"edefault(#{box.Number}/FN,dflt)")).IsEqualTo("#-1 NO PERMISSION TO GET ATTRIBUTE");
		await Assert.That(await EvalAs(caller, $"udefault(#{box.Number}/FN,dflt)")).IsEqualTo("#-1 NO PERMISSION TO GET ATTRIBUTE");
		await Assert.That(await EvalAs(caller, $"message(#{caller.Number},dflt,#{box.Number}/FN)")).IsEqualTo("#-1 NO PERMISSION TO GET ATTRIBUTE");
		await Assert.That(await EvalAs(caller, $"udefault(#{box.Number}/NOTHERE,dflt)")).IsEqualTo("dflt")
			.Because("a missing attribute is still the default");

		await Cmd($"@set #{box.Number}/FN=visual");
		await Assert.That(await EvalAs(caller, $"default(#{box.Number}/FN,dflt)")).IsEqualTo("fn:[add(2,3)]");
		await Assert.That(await EvalAs(caller, $"edefault(#{box.Number}/FN,dflt)")).IsEqualTo("fn:5");
		await Assert.That(await EvalAs(caller, $"udefault(#{box.Number}/FN,dflt)")).IsEqualTo("fn:5");
	}
}
