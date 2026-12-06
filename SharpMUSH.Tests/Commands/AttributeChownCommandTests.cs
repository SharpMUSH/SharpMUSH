using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// PennMUSH's <c>@chown object/attribute=player</c> is <c>@atrchown</c> (<c>src/cmds.c:293</c>), and
/// <c>do_atrchown</c> finds the new owner by player name wherever they are (<c>lookup_player</c>).
/// </summary>
public class AttributeChownCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<string> AsGod(string expression)
		=> (await Parser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	/// <summary>A player in a room of their own, so only a lookup by player name can find them.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> ElsewherePlayer(string prefix)
	{
		var room = DBRef.Parse(await AsGod($"dig({TestIsolationHelpers.GenerateUniqueName(prefix + "Room")})"));
		return await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, prefix, room);
	}

	private async Task<DBRef> ThingWithAttribute(string prefix, string attribute)
	{
		var item = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, prefix);
		await AsGod($"attrib_set({item}/{attribute},value)");
		return item;
	}

	[Test]
	public async ValueTask ChownWithAnAttributeChangesTheAttributesOwner()
	{
		var receiver = await ElsewherePlayer("ChownAttrTo");
		var item = await ThingWithAttribute("ChownAttrItem", "CHOWNATTR");

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@chown {item}/CHOWNATTR={receiver.Name}"));

		await Assert.That(await AsGod($"owner({item}/CHOWNATTR)")).IsEqualTo($"#{receiver.DbRef.Number}");
		await Assert.That(await AsGod($"owner({item})")).IsNotEqualTo($"#{receiver.DbRef.Number}");
	}

	[Test]
	public async ValueTask AtrchownFindsAPlayerByNameAnywhere()
	{
		var receiver = await ElsewherePlayer("AtrChownTo");
		var item = await ThingWithAttribute("AtrChownItem", "ATRCHOWNATTR");

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@atrchown {item}/ATRCHOWNATTR={receiver.Name}"));

		await Assert.That(await AsGod($"owner({item}/ATRCHOWNATTR)")).IsEqualTo($"#{receiver.DbRef.Number}");
	}

	[Test]
	public async ValueTask AtrchownToMeTakesTheAttribute()
	{
		var receiver = await ElsewherePlayer("AtrChownMeFrom");
		var item = await ThingWithAttribute("AtrChownMeItem", "ATRCHOWNME");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@atrchown {item}/ATRCHOWNME={receiver.Name}"));

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@atrchown {item}/ATRCHOWNME=me"));

		await Assert.That(await AsGod($"owner({item}/ATRCHOWNME)")).IsEqualTo("#1");
	}

	[Test]
	public async ValueTask AtrchownToNobodyLeavesTheOwner()
	{
		var item = await ThingWithAttribute("AtrChownNobodyItem", "ATRCHOWNNOBODY");

		await Parser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@atrchown {item}/ATRCHOWNNOBODY={TestIsolationHelpers.GenerateUniqueName("NoSuchPlayer")}"));

		await Assert.That(await AsGod($"owner({item}/ATRCHOWNNOBODY)")).IsEqualTo("#1");
	}

	[Test]
	public async ValueTask AtrchownTakesNoPrefixOfAConnectedPlayer()
	{
		var receiver = await ElsewherePlayer("AtrChownPrefix");
		var item = await ThingWithAttribute("AtrChownPrefixItem", "ATRCHOWNPREFIX");

		await Parser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@atrchown {item}/ATRCHOWNPREFIX={receiver.Name[..^2]}"));

		await Assert.That(await AsGod($"owner({item}/ATRCHOWNPREFIX)")).IsEqualTo("#1");
	}
}
