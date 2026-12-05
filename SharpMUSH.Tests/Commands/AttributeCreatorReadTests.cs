using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// PennMUSH's <c>can_read_attr_internal</c> (<c>src/attrib.c</c>): an attribute on an object the viewer may not examine is
/// still readable, level by level, when the attribute's creator has the viewer's owner, unless the viewer is MISTRUST.
/// </summary>
public class AttributeCreatorReadTests : ServerTestBase
{
	private async Task<DBRef> Thing(string prefix, DBRef owner)
	{
		var thing = DBRef.Parse(await Cmd($"@create {TestIsolationHelpers.GenerateUniqueName(prefix)}"));
		await Cmd($"@chown #{thing.Number}=#{owner.Number}");
		await Cmd($"@set #{thing.Number}=!HALT");
		return thing;
	}

	[Test]
	public async Task AnObjectReadsAnAttributeItsOwnerCreatedOnAnotherPlayersObject()
	{
		var archer = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "Archer");
		var keeper = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "Keeper");
		var helper = await Thing("DiceHelper", keeper);
		var target = await Thing("ArcheryTarget", archer);
		var stranger = await Thing("Stranger", keeper);
		await Cmd($"&GET_SKILL_FUN #{helper.Number}=rolled [add(1,1)]");
		await Cmd($"&OTHER_FUN #{helper.Number}=not yours");
		await Cmd($"@atrchown #{helper.Number}/GET_SKILL_FUN=#{archer.Number}");

		await Assert.That(await EvalAs(target, $"u(#{helper.Number}/GET_SKILL_FUN)")).IsEqualTo("rolled 2");
		await Assert.That(await EvalAs(archer, $"get(#{helper.Number}/GET_SKILL_FUN)")).IsEqualTo("rolled [add(1,1)]");
		await Assert.That(await EvalAs(target, $"lattr(#{helper.Number}/*_FUN)")).IsEqualTo("GET_SKILL_FUN");

		await Assert.That(await EvalAs(target, $"get(#{helper.Number}/OTHER_FUN)")).StartsWith("#-1");
		await Assert.That(await EvalAs(stranger, $"get(#{helper.Number}/GET_SKILL_FUN)")).IsEqualTo("rolled [add(1,1)]")
			.Because("the keeper controls its own helper");

		await Cmd($"@set #{target.Number}=MISTRUST");
		await Assert.That(await EvalAs(target, $"u(#{helper.Number}/GET_SKILL_FUN)")).StartsWith("#-1")
			.Because("a MISTRUST object does not share its owner's standing");
	}

	[Test]
	public async Task EachLevelOfATreeMustBeReadable()
	{
		var archer = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "TreeArcher");
		var keeper = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "TreeKeeper");
		var helper = await Thing("TreeHelper", keeper);
		await Cmd($"&BRANCH #{helper.Number}=branch");
		await Cmd($"&BRANCH`LEAF #{helper.Number}=leaf");
		await Cmd($"@atrchown #{helper.Number}/BRANCH`LEAF=#{archer.Number}");

		await Assert.That(await EvalAs(archer, $"get(#{helper.Number}/BRANCH`LEAF)")).StartsWith("#-1")
			.Because("the branch above the leaf is someone else's and not visual");

		await Cmd($"@set #{helper.Number}/BRANCH=visual");
		await Assert.That(await EvalAs(archer, $"get(#{helper.Number}/BRANCH`LEAF)")).IsEqualTo("leaf");
	}
}
