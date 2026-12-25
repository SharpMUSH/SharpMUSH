using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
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

/// <summary>The scene-map package: a running scene puts a sign on its room, for the players who may read it.</summary>
public class SceneMapIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IConnectionService Connections => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	private async Task<string> Eval(string expression) => (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task<IReadOnlyList<MapMarkDto>> SignsAsync(DBRef viewer, DBRef room)
	{
		var reader = (await Mediator.Send(new GetObjectNodeQuery(viewer))).Expect<AnySharpObject>();
		return (await WebAppFactoryArg.Services.GetRequiredService<MapMarkService>().ReadAsync(reader, 1, default)).GetValueOrDefault(room.Number) ?? [];
	}

	[Test]
	public async Task ARunningSceneHasASignForThoseWhoMayReadIt()
	{
		await InstallAsync("world-map");
		await Assert.That(await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetInstalledPackageAsync("scene-map") is NotFound).IsFalse()
			.Because("it is installed when both the map and scenes are");
		try
		{
			var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
			var room = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("SignRoom"), god));
			var runner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, Connections, "SignRunner", room);
			var stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, Connections, "SignStranger", room);
			await RunAsync(1, $"@role/assign #{runner.DbRef.Number}=approved");
			var title = $"Tea, {TestIsolationHelpers.GenerateUniqueName("SignScene")} \"five\"";

			await RunAsync(runner.Handle, $"+scene/create {title}");
			var scene = await Eval($"scenefocus(#{runner.DbRef.Number})");

			var sign = (await SignsAsync(stranger.DbRef, room)).Single();
			await Assert.That(sign.Label).IsEqualTo($"Scene: {title}");
			await Assert.That((sign.Icon, sign.Tone, sign.Link, sign.Package)).IsEqualTo(("mask", "info", $"/scenes/{scene}", "scene-map"));

			await RunAsync(runner.Handle, $"+scene/policy {scene}=invite-only");
			await Assert.That((await SignsAsync(stranger.DbRef, room)).Single().Label).IsEqualTo($"Scene: {title} (invite only)");

			await RunAsync(runner.Handle, $"+scene/private {scene}");
			await Assert.That(await SignsAsync(stranger.DbRef, room)).IsEmpty().Because("a private, invite-only scene is seen only by its members and staff");
			await Assert.That((await SignsAsync(runner.DbRef, room)).Count).IsEqualTo(1);

			await RunAsync(runner.Handle, $"+scene/finish {scene}");
			await Assert.That(await SignsAsync(runner.DbRef, room)).IsEmpty();
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}

	private async Task InstallAsync(string package)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task RunAsync(long handle, string command)
	{
		await WebAppFactoryArg.CommandParser.CommandParse(handle, Connections, MarkupText.Plain(command));
		for (var step = 0; step < 4; step++) await WebAppFactoryArg.QueueBarrierAsync();
	}
}
