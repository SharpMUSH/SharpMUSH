using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

public class NameListCallbackTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private async Task<DBRef> CallbackObject(string body)
	{
		var connection = WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
		var created = await WebAppFactoryArg.CommandParser.CommandParse(1, connection,
			MarkupText.Plain($"@create NameListCallback_{Guid.NewGuid():N}"));
		var dbref = DBRef.Parse(created.Message.ToPlainText());
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var obj = (await mediator.Send(new GetObjectNodeQuery(dbref))).Expect<AnySharpObject>();
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var attributes = WebAppFactoryArg.Services.GetRequiredService<IAttributeService>();
		await attributes.SetAttributeAsync(god, obj, "CALLBACK", MarkupText.Plain(body.Replace("$OBJECT", dbref.ToString())));
		return dbref;
	}

	[Test]
	public async Task CallbackEvaluatesExpressionWithEnvironmentArguments()
	{
		var obj = await CallbackObject("setq(namelist_callback,strcat(%0,|,%1))");
		var missing = $"Missing_{Guid.NewGuid():N}";
		var result = await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain($"[namelist({missing},{obj}/CALLBACK)]|[r(namelist_callback)]"));
		await Assert.That(result.ToPlainText()).IsEqualTo($"#-1|{missing}|#-1");
	}

	[Test]
	public async Task CallbackDoesNotExecuteCommandText()
	{
		var obj = await CallbackObject("&COMMAND_EXECUTED $OBJECT=yes");
		await WebAppFactoryArg.FunctionParser.FunctionParse(
			MarkupText.Plain($"namelist(Missing_{Guid.NewGuid():N},{obj}/CALLBACK)"));
		var result = await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain($"hasattr({obj},COMMAND_EXECUTED)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("0");
	}

	[Test]
	public async Task DbrefEntriesResolveOnlyLiveObjects()
	{
		// A bare dbref names a live object; a number nothing holds, or an objid whose creation time is
		// not the live object's, does not.
		var result = await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain("namelist(#1 #99999999 #1:1)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("#1 #-1 #-1");
	}

	[Test]
	public async Task NamesFindPlayersInOtherRoomsAndOnlyPlayers()
	{
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var connection = WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
		var name = $"Name List {Guid.NewGuid():N}"[..24];
		var room = DBRef.Parse((await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain($"dig(NameListRoom_{Guid.NewGuid():N})"))).ToPlainText());
		var player = await mediator.Send(new CreatePlayerCommand(name, "Name-List-Password-1", room, room, 0));
		var thing = $"NameListThing_{Guid.NewGuid():N}";
		await WebAppFactoryArg.CommandParser.CommandParse(1, connection, MarkupText.Plain($"@create {thing}"));

		var result = await WebAppFactoryArg.FunctionParser.EvaluateAsync(
			MarkupText.Plain($"namelist(\"{name}\" {thing})"));

		await Assert.That(result.ToPlainText()).IsEqualTo($"#{player.Number} #-1");
	}
}
