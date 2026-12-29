using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@attribute/objids</c> through commands and functions: what staff and players are told, and that a cached read never
/// answers an object that has been destroyed. Each test uses an attribute name and objects of its own.
/// </summary>
public class ObjidListCommandTests : ServerTestBase
{
	private async Task<List<string>> Told(string command)
	{
		var god = WebAppFactoryArg.ExecutorDBRef;
		var before = Notifications.CountFor(god);
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		return [.. Notifications.For(god).Skip(before)];
	}

	private async Task<string> Thing(string prefix) => await Eval($"objid(create({TestIsolationHelpers.GenerateUniqueName(prefix)}))");

	private async Task<string> Attribute()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("OL").ToUpperInvariant();
		await Cmd($"@attribute/access {name}=none");
		return name;
	}

	/// <summary>Reads whose cache keeps the value; <c>get()</c> loads it from the database each time.</summary>
	private async Task<(string Own, string Inherited)> CachedValues(string holder, string child, string name)
	{
		var own = await Mediator.CreateStream(new GetAttributeQuery(DBRef.Parse(holder), [name])).LastAsync();
		var inherited = await Mediator.CreateStream(new GetAttributeWithInheritanceQuery(DBRef.Parse(child), [name])).FirstAsync();
		return (own.Value.ToPlainText(), inherited.Attributes.Last().Value.ToPlainText());
	}

	// Another test that changes the attributes' owner drops the cached copies too, and would hide a missed one.
	[Test, NotInParallel]
	public async Task ADestroyedObjectLeavesACachedList()
	{
		var name = await Attribute();
		var (holder, child, a, b) = (await Thing("Holder"), await Thing("Child"), await Thing("A"), await Thing("B"));
		await Cmd($"@parent {child}={holder}");
		await Told($"@attribute/objids {name}");
		await Cmd($"&{name} {holder}={DBRef.Parse(a).ToString().Split(':')[0]} {b}");
		await Assert.That(await Eval($"get({holder}/{name})")).IsEqualTo($"{a} {b}");
		await Assert.That(await Eval($"get({child}/{name})")).IsEqualTo($"{a} {b}");

		await Assert.That(await CachedValues(holder, child, name)).IsEqualTo(($"{a} {b}", $"{a} {b}"));

		await Mediator.Send(new RetireObjectCommand(DBRef.Parse(a), null));
		await Assert.That(await CachedValues(holder, child, name)).IsEqualTo((b, b));
		await Assert.That(await Eval($"get({holder}/{name})")).IsEqualTo(b);
		await Assert.That(await Eval($"get({child}/{name})")).IsEqualTo(b);

		await Mediator.Send(new DeleteObjectCommand(DBRef.Parse(b)));
		await Assert.That(await Eval($"get({holder}/{name})")).IsEqualTo("");
	}

	// Another test that changes the attributes' owner drops the cached copies too, and would hide a missed one.
	[Test, NotInParallel]
	public async Task ANewCreationTimeReachesACachedList()
	{
		var name = await Attribute();
		var (holder, child, a) = (await Thing("Holder"), await Thing("Child"), await Thing("A"));
		await Cmd($"@parent {child}={holder}");
		await Cmd($"@attribute/objids {name}");
		await Cmd($"&{name} {holder}={a}");
		await Assert.That(await CachedValues(holder, child, name)).IsEqualTo((a, a));

		await Mediator.Send(new SetObjectTimestampsCommand(DBRef.Parse(a), 86_400_000));

		var restamped = $"#{DBRef.Parse(a).Number}:86400000";
		await Assert.That(await CachedValues(holder, child, name)).IsEqualTo((restamped, restamped));
	}

	[Test]
	public async Task AnyOtherWordRefusesTheSet()
	{
		var name = await Attribute();
		var (holder, a) = (await Thing("Holder"), await Thing("A"));
		await Cmd($"@attribute/objids {name}");
		await Cmd($"&{name} {holder}={a}");

		var told = await Told($"&{name} {holder}={a} Bob");

		await Assert.That(string.Join('\n', told)).Contains(string.Format(ErrorMessages.Notifications.AttributeValueNotObjidFormat, name, "Bob"));
		await Assert.That(await Eval($"get({holder}/{name})")).IsEqualTo(a);
		await Assert.That(await Eval($"valid(attrvalue,{a},{name})")).IsEqualTo("1");
		await Assert.That(await Eval($"valid(attrvalue,Bob,{name})")).IsEqualTo("0");
	}

	[Test]
	public async Task TurningItOnListsTheCopiesThatPreventIt()
	{
		var name = await Attribute();
		var holder = await Thing("Holder");
		await Cmd($"&{name} {holder}=Bob");

		var told = await Told($"@attribute/objids {name}");

		await Assert.That(told).Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsConflictsFormat, name, 1));
		await Assert.That(told).Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsConflictFormat, $"#{DBRef.Parse(holder).Number}", "Bob"));
		await Assert.That(await Eval($"get({holder}/{name})")).IsEqualTo("Bob");
	}

	[Test]
	public async Task TheEntryShowsDecompilesRenamesAndTurnsOff()
	{
		var name = await Attribute();
		await Assert.That(await Told($"@attribute/objids {name}"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsSetFormat, name, 0, 0));
		await Assert.That(await Told($"@attribute/objids {name}"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsUnchangedFormat, name));
		await Assert.That(await Told($"@attribute {name}")).Contains(ErrorMessages.Notifications.AttributeCommandObjidsDescribe);
		await Assert.That(await Told($"@attribute/decompile {name}")).Contains($"@attribute/objids {name}");
		await Assert.That(await Told($"@attribute/enum {name}=a b"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandEnumOnObjidsFormat, name));
		await Assert.That(await Told($"@attribute/objids {name}=yes"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsUsageFormat, name));

		await Cmd($"@attribute/access {name}=visual");
		var holder = await Thing("Holder");
		await Cmd($"&{name}X {holder}=Bob");
		await Assert.That(await Told($"@attribute/rename {name}={name}X"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsConflictsFormat, $"{name}X", 1));
		await Cmd($"&{name}X {holder}");
		await Cmd($"@attribute/rename {name}={name}X");
		await Assert.That(await Told($"@attribute/objids {name}X=off"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsRemovedFormat, $"{name}X"));
		await Assert.That(await Told($"@attribute/objids {name}X=off"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsNoneFormat, $"{name}X"));
	}

	[Test]
	public async Task AnEnumMustGoFirst()
	{
		var name = await Attribute();
		await Cmd($"@attribute/enum {name}=a b");
		await Assert.That(await Told($"@attribute/objids {name}"))
			.Contains(string.Format(ErrorMessages.Notifications.AttributeCommandObjidsHasEnumFormat, name));
	}

	[Test]
	public async Task AWatchedListRunsItsHandlerWhenAnObjectIsDestroyed()
	{
		var name = await Attribute();
		var (holder, a, b) = (await Thing("Holder"), await Thing("A"), await Thing("B"));
		await Cmd($"@attribute/objids {name}");
		await Cmd($"&{name} {holder}={a} {b}");
		await Cmd($"&WATCH`{name} #9=&LOG_{name} #9=%1|%2|%3|[num(%4)]");
		await Cmd($"@attribute/watch {name}");
		try
		{
			await Mediator.Send(new RetireObjectCommand(DBRef.Parse(a), null));
			await WebAppFactoryArg.QueueBarrierAsync();

			await Assert.That(await Eval($"get(#9/LOG_{name})")).IsEqualTo($"{name}|{a} {b}|{b}|#1");
		}
		finally
		{
			await Cmd($"@attribute/delete {name}");
			await Cmd($"&WATCH`{name} #9");
			await Cmd($"&LOG_{name} #9");
		}
	}

	[Test]
	public async Task APlayerCannotTurnItOn()
	{
		var name = await Attribute();
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, "ObjidPlayer");

		await CommandParser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@attribute/objids {name}"));

		await Assert.That((await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetAttributeEntryQuery(name)))!.ObjidList).IsFalse();
	}
}
