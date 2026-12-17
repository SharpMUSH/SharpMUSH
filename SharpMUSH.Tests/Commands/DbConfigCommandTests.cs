using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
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
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&PREVIEW!ME {holder}=kept"));

		var messages = await AsGod("@dbconfig/preview attribute_tree_separators=!");

		await Assert.That(string.Join("\n", messages)).Contains("Attributes renamed");
		await Assert.That((await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain($"get({holder}/PREVIEW!ME)")))!
			.Message.ToPlainText()).IsEqualTo("kept");
	}
}
