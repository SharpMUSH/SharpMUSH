namespace SharpMUSH.Tests.Functions;

/// <summary>
/// objmem(), playermem(), playmem() and size() count the bytes an object holds: its name, each attribute's
/// name and value (colour as ANSI codes), and each lock's name and key, as UTF-8.
/// </summary>
public class ObjectMemoryFunctionTests : ServerTestBase
{
	private async Task<long> Number(string code) => long.Parse(await Eval(code));

	[Test]
	public async Task ObjmemCountsTheNameAndEachAttribute()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("MemThing");
		var thing = await Eval($"create({name})");
		var bare = await Number($"objmem({thing})");

		// An attribute adds its name and its stored value; ten more characters of value are ten more bytes.
		await Cmd($"&MEMA {thing}=x");
		var withShort = await Number($"objmem({thing})");
		await Assert.That(withShort).IsEqualTo(bare + "MEMA".Length + 1);
		await Cmd($"&MEMA {thing}=x0123456789");
		await Assert.That(await Number($"objmem({thing})")).IsEqualTo(withShort + 10);

		// A branch counts like any attribute, and é is two bytes.
		await Cmd($"&MEMA`SUB {thing}=x");
		var withBranch = await Number($"objmem({thing})");
		await Assert.That(withBranch - (withShort + 10)).IsEqualTo(withShort - bare + "`SUB".Length);
		await Cmd($"&MEMA`SUB {thing}=é");
		await Assert.That(await Number($"objmem({thing})")).IsEqualTo(withBranch + 1);

		// Colour counts as the ANSI codes that draw it.
		await Cmd($"&MEMA`SUB {thing}=[ansi(r,x)]");
		await Assert.That(await Number($"objmem({thing})")).IsGreaterThan(withBranch);

		await Cmd($"&MEMA`SUB {thing}");
		await Cmd($"&MEMA {thing}");
		await Assert.That(await Number($"objmem({thing})")).IsEqualTo(bare);
		await Assert.That(bare).IsGreaterThanOrEqualTo(name.Length);
	}

	[Test]
	public async Task PlayermemAddsUpWhatThePlayerOwns()
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "MemOwner");
		var one = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("MemOne")})");
		var two = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("MemTwo")})");
		await Cmd($"&BULK {one}=some text to count");
		foreach (var obj in new[] { one, two })
		{
			await Cmd($"@chown {obj}=#{owner.DbRef.Number}");
		}

		var expected = await Number($"objmem(#{owner.DbRef.Number})") + await Number($"objmem({one})") + await Number($"objmem({two})");

		await Assert.That(await Number($"playermem(#{owner.DbRef.Number})")).IsEqualTo(expected);
		await Assert.That(await Number($"playmem(#{owner.DbRef.Number})")).IsEqualTo(expected);
		await Assert.That(await Number($"size(#{owner.DbRef.Number})")).IsEqualTo(expected);
		await Assert.That(await Number($"size(#{owner.DbRef.Number},1)"))
			.IsEqualTo(await Number($"add(strlen(name(#{owner.DbRef.Number})),strlen(name({one})),strlen(name({two})))"));
		await Assert.That(await Number($"size({one},3)")).IsEqualTo(await Number($"objmem({one})"));
	}

	[Test]
	public async Task PlaymemWithNoPlayerIsTheCallers()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "MemCaller");

		await Assert.That(await EvalAs(player.DbRef, "playmem()")).IsEqualTo(await EvalAs(player.DbRef, "playermem(me)"));
	}

	[Test]
	public async Task AnObjectYouCannotExamineIsRefused()
	{
		var mortal = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "MemMortal");
		var thing = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("MemGods")})");

		await Assert.That(await EvalAs(mortal.DbRef, $"objmem({thing})")).StartsWith("#-1 PERMISSION DENIED");
		await Assert.That(await EvalAs(mortal.DbRef, "playermem(#1)")).StartsWith("#-1 PERMISSION DENIED");
		await Assert.That(await EvalAs(mortal.DbRef, "playermem(me)")).IsEqualTo(await EvalAs(mortal.DbRef, "objmem(me)"));
	}

	[Test]
	public async Task PlayermemMatchesOnlyPlayers()
	{
		var thing = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("MemNotAPlayer")})");

		await Assert.That(await Eval($"playermem({thing})")).StartsWith("#-1");
		await Assert.That(await Eval($"objmem({TestIsolationHelpers.GenerateUniqueName("MemNobody")})")).StartsWith("#-1");
	}
}
