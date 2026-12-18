using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@dbconfig</c>: the settings that rename stored data. These tests leave the world's separators as they are:
/// changing them is game-wide, and every other test shares this world.
/// </summary>
public class DbConfigCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private DBRef God => WebAppFactoryArg.ExecutorDBRef;

	private async Task<List<string>> AsGod(string command)
	{
		var before = WebAppFactoryArg.Notifications.CountFor(God);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		return [.. WebAppFactoryArg.Notifications.For(God).Skip(before)];
	}

	[Test]
	public async ValueTask ListNamesTheSetting()
	{
		var messages = await AsGod("@dbconfig");

		await Assert.That(string.Join("\n", messages)).Contains("attribute_tree_separators");
	}

	[Test]
	public async ValueTask SetRefusesACharacterThatCannotSeparateATree()
	{
		var messages = await AsGod("@dbconfig/set attribute_tree_separators=*");

		await Assert.That(messages.Any(message => message.StartsWith("attribute_tree_separators was not changed:"))).IsTrue();
	}

	[Test]
	public async ValueTask AnUnknownSettingIsNamed()
	{
		var messages = await AsGod("@dbconfig/preview no_such_setting=x");

		await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.DbConfigNoSuchSettingFormat, "no_such_setting"));
	}

	[Test]
	public async ValueTask PreviewCountsWithoutRenaming()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DbCfgPreview");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&PREVIEW-ME {holder}=kept"));

		var messages = await AsGod("@dbconfig/preview attribute_tree_separators=-");

		await Assert.That(string.Join("\n", messages)).Contains("Attributes renamed");
		await Assert.That((await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain($"get({holder}/PREVIEW-ME)")))!
			.Message.ToPlainText()).IsEqualTo("kept");
	}

	[Test]
	public async ValueTask PreviewWarnsThatRenamingCanBreakCode()
	{
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var god = (await mediator.Send(new GetObjectNodeQuery(God))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("DbCfgWarnRoom"), god));
		var wizard = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, mediator,
			ConnectionService, "DbCfgWarnWiz", home);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set #{wizard.DbRef.Number}=WIZARD"));
		var holder = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DbCfgWarn");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WARN-ME {holder}=kept"));

		var before = WebAppFactoryArg.Notifications.CountFor(wizard.DbRef);
		await Parser.CommandParse(wizard.Handle, ConnectionService, MarkupText.Plain("@dbconfig/preview attribute_tree_separators=-"));

		await Assert.That(string.Join("\n", WebAppFactoryArg.Notifications.For(wizard.DbRef).Skip(before)))
			.Contains("[DATABASE] Warning: Renaming can break code on those objects");
	}

	[Test]
	public async ValueTask APlayerWithoutConfigAdminIsToldWhatIsMissing()
	{
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var god = (await mediator.Send(new GetObjectNodeQuery(God))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("DbCfgMortalRoom"), god));
		var mortal = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, mediator,
			ConnectionService, "DbCfgMortal", home);

		var before = WebAppFactoryArg.Notifications.CountFor(mortal.DbRef);
		await Parser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain("@dbconfig"));

		await Assert.That(WebAppFactoryArg.Notifications.For(mortal.DbRef).Skip(before))
			.Contains("Permission denied. You need the config.admin permission.");
	}
}
