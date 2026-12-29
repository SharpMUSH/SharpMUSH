using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration.Scenes;

/// <summary>
/// <c>+event</c> is <c>+scene</c>, and both take a plural, on the word and on a switch that names a thing. Also the lists of one
/// character's scenes. Not in parallel: the Scene Logger is the game's own.
/// </summary>
[NotInParallel]
public class SceneEventNamesTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

	private async Task<string> Eval(string expression) =>
		(await FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task God(string command) =>
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	private async Task<string> LoggerAsync()
	{
		var registry = (IPackageRegistryService)WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
		var logger = DBRef.Parse((await registry.GetPackageObjectsAsync("scene")).Single(o => o.Ref == "logger").Objid);
		await God($"@teleport {logger}=#2");
		return $"#{logger.Number}";
	}

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix, DBRef home)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
		await God($"@role/assign #{player.DbRef.Number}=approved");
		return player;
	}

	private async Task<DBRef> RoomAsync(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		return await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName(prefix), god));
	}

	private async Task InstallAsync(string package)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			Installer,
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Server.Services.PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Services.Interfaces.IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	[Test]
	public async Task Event_is_scene_and_both_take_plurals()
	{
		await LoggerAsync();
		await InstallAsync("scene-rooms");
		await InstallAsync("highlights");
		var room = await RoomAsync("EventRoom");
		var owner = await PlayerAsync("EvtOwner", room);
		var other = await PlayerAsync("EvtOther", room);
		var title = TestIsolationHelpers.GenerateUniqueName("Fair");

		await Assert.That(await As(owner, $"+event/create {title}=A pitch")).Contains("created and focused");
		var id = await Eval($"scenefocus(#{owner.DbRef.Number})");
		foreach (var list in new[] { "+scene", "+event", "+event/list", "+scenes/lists", $"+event {id}", $"+events/info {id}" })
		{
			await Assert.That(await As(owner, list)).Contains(title).Because(list);
		}

		await Assert.That(await As(other, $"+scenes/join {id}")).Contains($"Joined and focused on scene {id}.");
		await As(owner, "pose waves at the crowd.");
		foreach (var (typed, says) in new[]
		{
			($"+event/titles {id}={title}Two", $"{title}Two"), ($"+scenes/pitches {id}=A new pitch", "Pitch set for scene"),
			($"+event/limits {id}=5", "5"), ($"+events/policies {id}=open", "open"), ($"+event/invites {id}={other.Name}", other.Name),
			("+event/logs", "waves at the crowd."), ("+event/recall", "waves at the crowd."), ("+scene/type", "layout.admin"), ("+event/types ic", "layout.admin"),
			("+event/tags", "+scene/tag <id>"), ("+events/policies", "+scene/policy"), ("+event/dances", "+scene has no /dances switch."),
			("+event/rooms", "room"), ("+scenes/highlights", "HIGHLIGHTS"),
		})
		{
			await Assert.That(await As(owner, typed)).Contains(says).Because(typed);
		}
	}

	[Test]
	public async Task The_running_list_says_how_many_are_scheduled_and_the_plurals_alone_list_them()
	{
		await LoggerAsync();
		var owner = await PlayerAsync("EvtSched", await RoomAsync("EventSchedRoom"));
		var title = TestIsolationHelpers.GenerateUniqueName("Gala");

		await Assert.That(await As(owner, $"+event/schedules +3d/{title}=Soon")).Contains(title);
		await Assert.That(await As(owner, "+event")).Contains("scheduled: +scene/upcoming");
		foreach (var list in new[] { "+events all", "+scenes all", "+event/upcoming all", "+scenes/upcoming all" })
		{
			await Assert.That(await As(owner, list)).Contains(title).Because(list);
		}

		await Assert.That(await As(owner, "+scenes 1")).DoesNotContain(title).Because("the scene is three days off");
	}

	[Test]
	public async Task A_name_after_list_or_old_shows_that_characters_scenes()
	{
		await LoggerAsync();
		var room = await RoomAsync("EventNameRoom");
		var owner = await PlayerAsync("EvtNamed", room);
		var reader = await PlayerAsync("EvtReader", room);
		var title = TestIsolationHelpers.GenerateUniqueName("Heist");
		var secret = TestIsolationHelpers.GenerateUniqueName("Secret");

		await As(owner, $"+scene/create {title}");
		var id = await Eval($"scenefocus(#{owner.DbRef.Number})");
		await As(owner, $"+scene/create {secret}");
		await As(owner, "+scene/private");
		await As(owner, "+scene/policy invite-only");

		await Assert.That(await As(reader, $"+scene/list {owner.Name}")).Contains(title).And.DoesNotContain(secret)
			.Because("a private, invite-only scene stays hidden from those not invited");
		await Assert.That(await As(owner, "+scene/list me")).Contains(title).And.Contains(secret);
		await Assert.That(await As(reader, $"+scene/old {owner.Name}")).DoesNotContain(title);
		await As(owner, $"+scene/finish {id}");
		await Assert.That(await As(reader, $"+event/old {owner.Name}")).Contains(title).And.DoesNotContain(secret);
		await Assert.That(await As(reader, $"+scene/list {owner.Name}")).DoesNotContain(title);
		await Assert.That(await As(reader, "+scene/old NobodyAtAll")).Contains("No such player: NobodyAtAll");
	}
}
