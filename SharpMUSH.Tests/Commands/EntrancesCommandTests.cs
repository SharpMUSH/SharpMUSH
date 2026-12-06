using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>@entrances as PennMUSH's do_entrances writes it (src/wiz.c:1647).</summary>
public class EntrancesCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<string> AsGod(string expression)
		=> (await Parser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task<List<string>> RunAsync(TestIsolationHelpers.TestPlayer who, string command)
	{
		var before = WebAppFactoryArg.Notifications.For(who.DbRef).Count;
		await WebAppFactoryArg.CommandParserFor(who.DbRef, who.Handle)
			.CommandParse(who.Handle, ConnectionService, MarkupText.Plain(command));
		return [.. WebAppFactoryArg.Notifications.For(who.DbRef).Skip(before)];
	}

	[Test]
	public async ValueTask ListsExitsHomesAndDropTosWithTotals()
	{
		var placeName = TestIsolationHelpers.GenerateUniqueName("EntPlace");
		var fromName = TestIsolationHelpers.GenerateUniqueName("EntFrom");
		var exitName = TestIsolationHelpers.GenerateUniqueName("EntExit");
		var thingName = TestIsolationHelpers.GenerateUniqueName("EntThing");
		var place = await AsGod($"dig({placeName})");
		var from = await AsGod($"dig({fromName})");
		var exit = await AsGod($"open({exitName},{place},{from})");
		var thing = await AsGod($"create({thingName})");
		await AsGod($"link({thing},{place})");
		await AsGod($"link({from},{place})");

		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "EntOwn");
		foreach (var obj in new[] { place, from, exit, thing })
		{
			await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@chown {obj}=#{owner.DbRef.Number}"));
		}

		var heard = await RunAsync(owner, $"@entrances {place}");

		var listing = string.Join("\n", heard);
		var lines = listing.Split('\n');
		await Assert.That(lines.Any(line => line.Contains(exitName) && line.Contains("exit") && line.Contains(fromName))).IsTrue();
		await Assert.That(lines.Any(line => line.Contains(fromName) && line.Contains("drop-to"))).IsTrue();
		await Assert.That(lines.Any(line => line.Contains(thingName) && line.Contains("home"))).IsTrue();
		await Assert.That(listing).Contains($"Entrances to {placeName}");
		await Assert.That(listing).Contains("Rooms 1 · Exits 1 · Things 1 · Players 0");
	}

	[Test]
	public async ValueTask NothingLinkedSaysNothingFound()
	{
		var place = await AsGod($"dig({TestIsolationHelpers.GenerateUniqueName("EntEmpty")})");
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "EntNone");

		// The player hears this in a room of its own: other tests speak in the default home.
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@tel #{owner.DbRef.Number}={place}"));

		var heard = await RunAsync(owner, $"@entrances {place}");

		await Assert.That(heard).Contains("Nothing found.");
		await Assert.That(heard.Any(line => line.Contains("Entrances to"))).IsFalse();
	}

	[Test]
	public async ValueTask AnUnknownTargetSaysSoAndListsNothing()
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "EntMiss");
		var place = await AsGod($"dig({TestIsolationHelpers.GenerateUniqueName("EntMissRoom")})");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@tel #{owner.DbRef.Number}={place}"));
		var missing = TestIsolationHelpers.GenerateUniqueName("EntNoSuch");

		var heard = await RunAsync(owner, $"@entrances {missing}");

		await Assert.That(heard).Contains("I can't see that here.");
		await Assert.That(heard).DoesNotContain("Nothing found.");
		await Assert.That(heard.Any(line => line.Contains("Entrances to"))).IsFalse();
	}
}
