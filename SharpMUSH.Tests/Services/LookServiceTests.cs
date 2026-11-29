using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

public class LookServiceTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private ILookService LookService => WebAppFactoryArg.Services.GetRequiredService<ILookService>();
	private IMUSHCodeParser GodParser => WebAppFactoryArg.CommandParser;

	private async Task<List<string>> MessagesWhile(DBRef who, Func<Task> action)
	{
		var recorder = WebAppFactoryArg.Notifications;
		var before = recorder.CountFor(who);
		await action();
		return [.. recorder.For(who).Skip(before)];
	}

	/// <summary>
	/// PennMUSH <c>look_room</c> (<c>src/look.c:503</c>): an automatic look shows a TERSE player no
	/// description. The same look for a non-terse player shows it.
	/// </summary>
	[Test]
	public async ValueTask ATerseLookerSkipsTheDescriptionOnAnAutomaticLook()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TerseLooker");
		var dig = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@dig {TestIsolationHelpers.GenerateUniqueName("TerseRoom")}"));
		var roomRef = dig.Message.ToPlainText().Trim();

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {player.DbRef}={roomRef}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@describe {roomRef}=A distinctive description."));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {player.DbRef}=TERSE"));

		var roomDbRef = DBRef.Parse(roomRef);
		var room = await Mediator.Send(new GetObjectNodeQuery(roomDbRef));
		var looker = (await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>();

		var terse = await MessagesWhile(player.DbRef, async () =>
			await LookService.LookRoom(GodParser, looker, room, LookKey.Auto));

		await Assert.That(terse.Any(m => m.Contains("A distinctive description."))).IsFalse();

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {player.DbRef}=!TERSE"));

		var full = await MessagesWhile(player.DbRef, async () =>
			await LookService.LookRoom(GodParser, looker, room, LookKey.Auto));

		await Assert.That(full.Any(m => m.Contains("A distinctive description."))).IsTrue();
	}

	/// <summary>
	/// <c>unparse_room</c> through <c>real_unparse</c> (<c>src/unparse.c:118-119</c>): a room's heading
	/// carries its dbref only for a looker who may examine or link to it, or when it is JUMP_OK,
	/// CHOWN_OK or DESTROY_OK.
	/// </summary>
	[Test]
	public async ValueTask AMortalSeesARoomHeadingWithoutItsDbrefUnlessTheRoomInvitesIt()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HeadingLooker");
		var roomName = TestIsolationHelpers.GenerateUniqueName("HeadingRoom");
		var dig = await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@dig {roomName}"));
		var roomRef = dig.Message.ToPlainText().Trim();
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {player.DbRef}={roomRef}"));

		var roomDbRef = DBRef.Parse(roomRef);
		var shownRef = $"{roomName}(#{roomDbRef.Number}";
		var room = await Mediator.Send(new GetObjectNodeQuery(roomDbRef));
		var looker = (await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>();
		async Task<string> Heading() => (await MessagesWhile(player.DbRef, async () =>
			await LookService.LookRoom(GodParser, looker, room, LookKey.Normal))).First(m => m.Contains(roomName));

		await Assert.That(await Heading()).DoesNotContain(shownRef);

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {roomRef}=JUMP_OK"));

		await Assert.That(await Heading()).Contains(shownRef);
	}

	/// <summary>
	/// TERSE is its own flag, not an alias of CLOUDY (#1404): PennMUSH has both on the letter <c>x</c>,
	/// TERSE on players and things and CLOUDY on exits, and setting one does not set the other.
	/// </summary>
	[Test]
	public async ValueTask TerseAndCloudyAreSeparateFlags()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TerseFlag");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {player.DbRef}=TERSE"));

		var flags = (await GodParser.EvaluateAsync(MarkupText.Plain(
			$"[hasflag({player.DbRef},TERSE)] [hasflag({player.DbRef},CLOUDY)]"))).ToPlainText();
		await Assert.That(flags).IsEqualTo("1 0");
	}

	/// <summary>
	/// dbdefs.h <c>Terse(x)</c>: a TERSE thing is terse itself, as a thing whose owner is a TERSE player is.
	/// </summary>
	[Test]
	public async ValueTask ATerseThingSkipsTheDescriptionOnAnAutomaticLook()
	{
		var dig = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@dig {TestIsolationHelpers.GenerateUniqueName("TerseThingRoom")}"));
		var roomRef = dig.Message.ToPlainText().Trim();
		var create = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@create {TestIsolationHelpers.GenerateUniqueName("TerseThing")}"));
		var thingRef = DBRef.Parse(create.Message.ToPlainText().Trim());

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thingRef}={roomRef}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@describe {roomRef}=A thing-terse description."));

		var room = await Mediator.Send(new GetObjectNodeQuery(DBRef.Parse(roomRef)));
		var looker = (await Mediator.Send(new GetObjectNodeQuery(thingRef))).Expect<AnySharpObject>();

		var full = await MessagesWhile(thingRef, async () =>
			await LookService.LookRoom(GodParser, looker, room, LookKey.Auto));
		await Assert.That(full.Any(m => m.Contains("A thing-terse description."))).IsTrue();

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {thingRef}=TERSE"));

		var terse = await MessagesWhile(thingRef, async () =>
			await LookService.LookRoom(GodParser, looker, room, LookKey.Auto));
		await Assert.That(terse.Any(m => m.Contains("A thing-terse description."))).IsFalse();
	}

	/// <summary>
	/// An exit in the room's exit list is a command link written in the client's own dialect. Pueblo's
	/// command link is <c>&lt;A XCH_CMD&gt;</c> and MXP's is <c>&lt;SEND HREF&gt;</c>; each client prints the
	/// other's as literal text, so one tag cannot serve both.
	/// </summary>
	[Test]
	public async ValueTask ExitLinksAreWrittenInEachClientsOwnDialect()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ExitDialect");
		var exitName = TestIsolationHelpers.GenerateUniqueName("Northward");
		// The return exit of @dig is the one that lives in the new room.
		var dig = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@dig {TestIsolationHelpers.GenerateUniqueName("DialectRoom")}=,{exitName};nw"));
		var roomDbRef = DBRef.Parse(dig.Message.ToPlainText().Trim());

		var room = await Mediator.Send(new GetObjectNodeQuery(roomDbRef));
		var looker = (await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>();

		var recorder = WebAppFactoryArg.Notifications;
		var before = recorder.RawCountFor(player.DbRef);
		await LookService.LookRoom(GodParser, looker, room, LookKey.Auto);
		var exitLine = recorder.RawFor(player.DbRef).Skip(before)
			.Select(m => m is MString markup ? markup : null)
			.OfType<MString>()
			.Single(m => m.ToPlainText().Contains(exitName));

		var pueblo = exitLine.Render(MarkupFormat.Pueblo);
		var mxp = exitLine.Render(MarkupFormat.Mxp);

		await Assert.That(pueblo).Contains($"<A XCH_CMD=\"{exitName}\" XCH_HINT=\"Go {exitName}\"><SEND HREF=\"{exitName}\" HINT=\"Go {exitName}\">{exitName}</SEND></A>");
		await Assert.That(pueblo.Split("<SEND").Length - 1).IsEqualTo(1); // only the one BeipMU reads, inside the link
		await Assert.That(mxp).Contains($"<SEND HREF=\"{exitName}\" HINT=\"Go {exitName}\">{exitName}</SEND>");
		await Assert.That(mxp).DoesNotContain("XCH_CMD");
	}

	/// <summary>
	/// The description is evaluated on the caller's parser state, so
	/// <c>ParserState.FunctionRecursionDepths</c> bounds a <c>@describe</c> that evaluates itself.
	/// </summary>
	[Test]
	public async ValueTask ASelfReferentialDescriptionTerminatesWithARecursionError()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "RecursiveDesc");

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {player.DbRef}=[u(%#/describe)]"));

		var messages = await MessagesWhile(player.DbRef, async () =>
			await GodParser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain("look me")));

		await Assert.That(messages.Any(m => m.Contains("recursion", StringComparison.OrdinalIgnoreCase))).IsTrue();
	}

	/// <summary>
	/// <c>FunctionRecursionDepths</c> is keyed by attribute name, so it also bounds two descriptions
	/// that evaluate each other — neither of which repeats within one hop.
	/// </summary>
	[Test]
	public async ValueTask TwoDescriptionsThatEvaluateEachOtherTerminate()
	{
		var a = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "MutualDescA");
		var b = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "MutualDescB");

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {a.DbRef}=[u({b.DbRef}/describe)]"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {b.DbRef}=[u({a.DbRef}/describe)]"));

		var messages = await MessagesWhile(a.DbRef, async () =>
			await GodParser.CommandParse(a.Handle, ConnectionService, MarkupText.Plain($"look {b.DbRef}")));

		await Assert.That(messages.Any(m => m.Contains("recursion", StringComparison.OrdinalIgnoreCase))).IsTrue();
	}
}
