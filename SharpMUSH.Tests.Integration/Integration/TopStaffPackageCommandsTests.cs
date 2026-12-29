using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>A host with a world of its own, since RhostMUSH's staff levels change the whole game.</summary>
public class RhostLevelsWebAppFactory : ServerWebAppFactory
{
	protected override bool UsesOwnWorld => true;
}

/// <summary>
/// The bundled packages' staff commands, typed by the staff who run a game: a wizard, and an immortal on a game with
/// RhostMUSH's levels. Neither is given a package's own role or permission first.
/// </summary>
[NotInParallel]
public class TopStaffPackageCommandsTests
{
	private static readonly string[] Packages = ["achievements", "bboards", "finger", "info", "relationships", "roster", "who-where", "status"];

	[ClassDataSource<RhostLevelsWebAppFactory>(Shared = SharedType.PerClass)]
	public required RhostLevelsWebAppFactory Factory { get; init; }

	private IMediator Mediator => Factory.Services.GetRequiredService<IMediator>();
	private IConnectionService Connections => Factory.Services.GetRequiredService<IConnectionService>();
	private ValueTask SettleAsync() => Factory.Services.GetRequiredService<ITaskScheduler>().DrainImmediateQueueForTests(TimeSpan.FromSeconds(60));

	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		await SettleAsync();
		var before = Factory.Notifications.CountFor(player.DbRef);
		await Factory.CommandParser.CommandParse(player.Handle, Connections, MarkupText.Plain(command));
		await SettleAsync();
		return string.Join("\n", Factory.Notifications.For(player.DbRef).Skip(before));
	}

	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix, string? role = null)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Factory.Services, Mediator, Connections, prefix, home);
		if (role is not null)
		{
			await Factory.CommandParser.CommandParse(1, Connections, MarkupText.Plain($"@role/assign #{player.DbRef.Number}={role}"));
			await SettleAsync();
		}

		return player;
	}

	[Test]
	[Arguments(BuiltInRoles.WizardSlug)]
	[Arguments(BuiltInRoles.ImmortalSlug)]
	public async Task TopStaffRunEveryPackage(string role)
	{
		var roles = Factory.Services.GetRequiredService<IRoleRegistryService>();
		foreach (var level in BuiltInRoles.RhostLevels)
			if (await roles.GetRoleAsync(level.Slug) is not SharpRole) await roles.UpsertRoleAsync(level);
		await Factory.Services.GetRequiredService<IExpandedObjectDataService>()
			.SetExpandedServerDataAsync(new StaffLevelChoice { Set = StaffLevelSets.RhostMUSH });
		await Factory.Services.GetRequiredService<IBundledPackageBootstrap>().InstallBundledAsync(Packages, CancellationToken.None);
		await SettleAsync();

		var staff = await Player("TopStaff", role);
		var player = await Player("TopPlayer");
		var recruit = await Player("TopRecruit");
		var word = TestIsolationHelpers.GenerateUniqueName("top");

		foreach (var (command, answer) in new[]
		{
			($"+achievements/create {word}=A plaque", word),
			($"+bbnewgroup {word}", word),
			($"+finger/set {player.Name}/quote={word}", player.Name),
			($"+info/lset {player.Name}/{word}=Locked text", word),
			($"+roster/add {recruit.Name}", recruit.Name),
			($"+status/off {player.Name}", player.Name),
		})
		{
			var said = await As(staff, command);
			await Assert.That(said).Contains(answer).Because(command);
			await Assert.That(said).DoesNotContain("ermission").Because(command);
		}

		await Assert.That(await As(staff, "think permission(me,softcode.relationships.see)")).IsEqualTo("1");
	}
}
