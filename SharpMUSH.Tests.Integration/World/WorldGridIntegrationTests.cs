using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration.World;

/// <summary>
/// The bundled world-grid package over the World plugin: +map/exits opens a direction exit for each way of a world map,
/// a player walks between the rooms its places are lent and is refused by walls and the locks they do not pass with
/// their reasons, the cell parent
/// describes a lent room from the legend and lists its ways, and world-map's +map draws the places around the player with a key, or on
/// a map of rooms the rooms and the exits between them. Not in parallel: the packages' commands are global.
/// </summary>
[NotInParallel]
public class WorldGridIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;

	private async Task<string> Eval(string expression) =>
		(await FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	private async Task<string> God(string command)
	{
		var god = ConnectionService.Get(1)!.Ref!.Value;
		await WebAppFactoryArg.QueueBarrierAsync();
		var before = Notifications.CountFor(god);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(god).Skip(before));
	}

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		return await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
	}

	/// <summary>Whether this test installed world-map, which world-grid needs, and so removes it again.</summary>
	private bool _installedWorldMap;

	private async Task InstallAsync()
	{
		var controller = await InstallWorldMapAsync();
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, "world-grid", null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because("world-grid must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task<PackagesController> InstallWorldMapAsync()
	{
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
		var controller = new PackagesController(
			registry,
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
		if (await registry.GetInstalledPackageAsync("world-map") is not InstalledPackageRecord)
		{
			var map = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, "world-map", null, null, null), CancellationToken.None);
			await Assert.That(map.Result).IsTypeOf<OkObjectResult>().Because("world-map must install from the catalogue");
			_installedWorldMap = true;
		}
		await WebAppFactoryArg.QueueBarrierAsync();
		return controller;
	}

	private async Task<string> Dig(string prefix, string zone)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix);
		await God($"@dig {name}");
		var room = await Eval($"num(search(name={name}))");
		await God($"@chzone {room}={zone}");
		return room;
	}

	[Test]
	public async Task PlusMapFindsAPlaceForARoomWhoseCellIsTaken()
	{
		try
		{
			await InstallWorldMapAsync();
			var map = TestIsolationHelpers.GenerateUniqueName("Town");
			await God($"@create {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"&MAP`KIND {mapRef}=compass");
			var gate = await Dig("Gate", mapRef);
			var square = await Dig("Square", mapRef);
			var street = await Dig("Street", mapRef);
			var lane = await Dig("Lane", mapRef);
			var alley = await Dig("Alley", mapRef);
			// North, east, south and west lead back to the gate's cell, which the alley would share.
			await God($"@open North;n={square},South;s,{gate}");
			await God($"@open East;e={street},West;w,{square}");
			await God($"@open South;s={lane},North;n,{street}");
			await God($"@open West;w={alley},East;e,{lane}");
			var walker = await Player("Walker");
			await God($"@tel {walker.DbRef}={gate}");

			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("    [ ]-[ ]\n     |   |\n[ ]--+--[ ]\n     |\n    [@]")
				.And.DoesNotContain("Not drawn");

			await God($"@set {alley}=DARK");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("[ ]-[ ]\n |   |\n[@] [ ]")
				.Because("a room the walker may not see is not drawn, and takes no space");
			await God($"@set {alley}=!DARK");

			// The other exits put the square north of the alley, so an exit south to it fits nowhere.
			await God($"@open South;s={square},,{alley}");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains($"Exits not drawn: {await Eval($"name({alley})")} to {await Eval($"name({square})")}");

			// Two rooms stored on one cell of a grid share it too.
			await God($"&MAP`KIND {mapRef}=coordinates");
			foreach (var room in (string[])[gate, square])
			{
				await God($"&MAP`COORDS`X {room}=0");
				await God($"&MAP`COORDS`Y {room}=0");
			}
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("{@}").And.Contains($"Not drawn: {await Eval($"name({square})")}");
		}
		finally
		{
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}

	[Test]
	public async Task MapimageGivesTheAddressOfAPictureOfAWorldMap()
	{
		try
		{
			var controller = await InstallWorldMapAsync();
			var tiles = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, "tiles-fantasy", null, null, null), CancellationToken.None);
			await Assert.That(tiles.Result).IsTypeOf<OkObjectResult>();
			var map = TestIsolationHelpers.GenerateUniqueName("Vale");
			await God($"@create {map}");
			await God($"@world/create {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"@world/paint {mapRef}/0,0:39,39=grass");
			await God($"@world/paint {mapRef}/20,20:21,21=water");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20)")).IsEqualTo("#-1 NO TILE SET");
			await God($"&MAP`TILES {mapRef}=tiles-fantasy/overworld");

			var plain = await Eval($"mapimage(,{mapRef}/20 20)");
			await Assert.That(plain).StartsWith("/api/map-pictures/").And.EndsWith(".webp");
			await Assert.That(await SizeAsync(plain)).IsEqualTo((480, 320, 0));
			await Assert.That(await SizeAsync(await Eval($"mapimage(,{mapRef}/20 20,200,100,json(object,moving,json(boolean,1)))"))).IsEqualTo((200, 100, 4)).Because("water moves in four frames");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,json(object,palette,json(string,winter)))")).StartsWith("/api/map-pictures/").And.IsNotEqualTo(plain);
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,json(object,mark,json(string,tiles-fantasy/overworld/houses)))")).StartsWith("/api/map-pictures/").And.IsNotEqualTo(plain);
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,json(object,mark,json(string,tiles-fantasy/overworld/dragon)))")).IsEqualTo("#-1 NO SUCH PICTURE");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,json(object,mark,json(string,castle)))")).IsEqualTo("#-1 BAD MARK");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,json(object,palette,json(string,none)))")).IsEqualTo("#-1 NO SUCH PALETTE");

			// The attribute is told the place, its terrain and what stands on it, and says what to draw.
			await God($"&FUN`PLACE {mapRef}=[if(strmatch(%1,water),%3)]");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,,{mapRef}/FUN`PLACE,grass)")).StartsWith("/api/map-pictures/").And.IsNotEqualTo(plain);
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,,{mapRef}/FUN`PLACE,water)")).IsEqualTo(plain).Because("water drawn as water is the same picture");
			await God($"&FUN`NONE {mapRef}=none");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20,,,,{mapRef}/FUN`NONE)")).IsEqualTo("#-1 NOTHING TO DRAW");

			// The map's own palette attribute may not ask for a picture of the map: that would never end.
			await God($"&MAP`PALETTE {mapRef}=[mapimage(,{mapRef}/20 20)]");
			await Assert.That(await Eval($"mapimage(,{mapRef}/20 20)")).IsEqualTo(plain);
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("tiles-fantasy");
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}

		// The width and height of a drawn picture, and how many frames it has when it moves.
		async Task<(int Width, int Height, int Frames)> SizeAsync(string address)
		{
			var pictures = WebAppFactoryArg.Services.GetRequiredService<MapPictureService>();
			using var codec = SkiaSharp.SKCodec.Create(new MemoryStream((await pictures.PictureAsync(Path.GetFileNameWithoutExtension(address), default)).Expect<byte[]>()));
			return (codec.Info.Width, codec.Info.Height, codec.FrameCount);
		}
	}

	[Test]
	public async Task PlusMapDrawsTheRoomsOfACompassMapAroundThePlayer()
	{
		try
		{
			await InstallWorldMapAsync();
			var map = TestIsolationHelpers.GenerateUniqueName("Bay");
			await God($"@create {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"&MAP`KIND {mapRef}=compass");
			await God($"&MAP`LEGEND`MARKET`LABEL {mapRef}=Market");
			await God($"&MAP`LEGEND`WATER`LABEL {mapRef}=Open water");
			await God($"&MAP`LEGEND`WATER`CHAR {mapRef}=~");
			var quay = await Dig("Quay", mapRef);
			var market = await Dig("Market", mapRef);
			var pier = await Dig("Pier", mapRef);
			var cave = await Dig("Cave", mapRef);
			await God($"&ENVIRONMENT {market}=market");
			await God($"&ENVIRONMENT {pier}=water");
			await God($"@open East;e={market},West;w,{quay}");
			await God($"@open Southwest;sw={pier},,{quay}");
			await God($"@open North;n={cave},,{quay}");
			await God($"@set {cave}=DARK");

			var walker = await Player("Sailor");
			await God($"@tel {walker.DbRef}={quay}");
			// The DARK cave and the way to it are not drawn for the walker, so the map is two rows high.
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains($"{map}\n    [@]-[M]\n   /\n[~]")
				.And.Contains("Key: @ you · M Market · ~ Open water").And.DoesNotContain("|");
			var keeper = await Player("Keeper");
			await God($"@set {keeper.DbRef}=WIZARD");
			await God($"@tel {keeper.DbRef}={quay}");
			await Assert.That((await As(keeper, "+map")).WithAsciiLines()).Contains("    [ ]\n     |\n    [@]-[M]");

			// A coordinate map places a room by its MAP`COORDS; a room without them has no place on it.
			await God($"&MAP`KIND {mapRef}=coordinates");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("has no place on");
			await God($"&MAP`COORDS`X {quay}=0");
			await God($"&MAP`COORDS`Y {quay}=0");
			await God($"&MAP`COORDS`X {pier}=-1");
			await God($"&MAP`COORDS`Y {pier}=-2");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("    [@]\n   /\n |\n |\n[~]");

			await God($"@tel {walker.DbRef}={await Dig("Shed", "none")}");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("You are not on a map.");
		}
		finally
		{
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}

	[Test]
	public async Task APlayerWalksAWorldMapThroughTheRoomsItsPlacesAreLent()
	{
		try
		{
			await InstallAsync();
			var map = TestIsolationHelpers.GenerateUniqueName("Wilds");
			await God($"@dig {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"@world/create {mapRef}");
			await God($"@world/paint {mapRef}/0,0:2,2=forest");
			await God($"&MAP`LEGEND`FOREST`LABEL {mapRef}=Old forest");
			await God($"&MAP`LEGEND`FOREST`DESC {mapRef}=Oaks crowd the path.");
			await God($"@world/wall {mapRef}/1,1/n=wall,A fallen oak blocks the path.");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Opened 10 direction exits on {map}.");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"{map} has every direction exit.");

			var walker = await Player("Walker");
			var start = await Eval($"worldroom({mapRef},1,1)");
			await God($"@tel {walker.DbRef}={start}");

			await Assert.That(await As(walker, "north")).Contains("A fallen oak blocks the path.");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(start);

			var walked = await As(walker, "east");
			var east = await Eval($"worldcell({mapRef},2,1,,room)");
			await Assert.That(east).StartsWith("#");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(east);
			await Assert.That(walked).Contains("Old forest (2,1,0)").And.Contains("Oaks crowd the path.");
			// look lists the map's ways that lead somewhere from here: none east, the map ends there.
			await Assert.That(walked).Contains("Obvious exits:").And.Contains("North").And.Contains("West").And.DoesNotContain("East");

			// A DARK direction exit is left out for whoever can't see it.
			var westExit = await Eval($"first(iter(lexits({mapRef}),if(strmatch(name(%i0),West),%i0)))");
			await God($"@set {westExit}=DARK");
			await Assert.That(await As(walker, "look")).Contains("North").And.DoesNotContain("West");
			await God($"@set {westExit}=!DARK");
			// An exit of the room's own, by any name or alias in any case, stands in for the map's way.
			await God($"@open w;WEST={start},,{east}");
			await Assert.That(await As(walker, "look")).Contains("w, Southwest").And.Contains("and North").And.DoesNotContain("West");

			await Assert.That(await As(walker, "e")).Contains("You can't go that way.");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("   OO@").And.Contains("Key: @ you · O Old forest");
			await God($"&MAP`LEGEND`FOREST`CHAR {mapRef}=f");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("   ff@").And.Contains("Key: @ you · f Old forest");
			await Assert.That(await As(walker, "+map/keep")).Contains($"You do not control {map}.");

			// A locked side opens for whoever passes its key, as an exit's lock does.
			await God($"@world/wall {mapRef}/2,1/n=lock,The gate is barred.");
			await Assert.That(await As(walker, "north")).Contains("The gate is barred.");
			await God($"@world/lock {mapRef}/2,1/n={walker.DbRef}");
			await As(walker, "north");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},2,2,,room)"));

			// The legend locks moving into a terrain from another one.
			await God($"@world/paint {mapRef}/1,2=mountain");
			await God($"&MAP`LEGEND`MOUNTAIN`LOCK {mapRef}=CLIMBER:yes");
			await God($"&MAP`LEGEND`MOUNTAIN`FAILURE {mapRef}=The slope is too steep.");
			await Assert.That(await As(walker, "west")).Contains("The slope is too steep.");
			await God($"&CLIMBER {walker.DbRef}=yes");
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},1,2,,room)"));
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-grid");
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}

	[Test]
	public async Task APlayerWalksAHexMapOnItsSixSides()
	{
		try
		{
			await InstallAsync();
			var map = TestIsolationHelpers.GenerateUniqueName("Steppe");
			await God($"@dig {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"@world/create {mapRef}=hex");
			await God($"@world/paint {mapRef}/-1,-1:1,1=grass");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Opened 10 direction exits on {map}.");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),get(%i0/MAP`WAY)))")).IsEqualTo("d e n ne nw s se sw u w");

			var walker = await Player("Rider");
			await God($"@tel {walker.DbRef}={await Eval($"worldroom({mapRef},0,0)")}");
			var walked = await As(walker, "northeast");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},1,0,,room)"));
			// From 1,0 the map goes on north, south, southwest and northwest; it ends northeast and southeast.
			await Assert.That(walked).Contains("North").And.Contains("South").And.Contains("Southwest").And.Contains("Northwest")
				.And.DoesNotContain("Northeast").And.DoesNotContain("Southeast");
			await Assert.That((await As(walker, "+map")).WithAsciiLines()).Contains("@");

			// West faces a corner: it leads round it to the place two columns over.
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},-1,1,,room)"));
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-grid");
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}

	[Test]
	public async Task APlayerWalksAGraphMapByItsNamedWays()
	{
		try
		{
			await InstallAsync();
			var map = TestIsolationHelpers.GenerateUniqueName("Downs");
			await God($"@dig {map}");
			var mapRef = await Eval($"num(search(name={map}))");
			await God($"@world/create {mapRef}=graph");
			await God($"@world/paint {mapRef}/0,0=grass");
			await God($"@world/paint {mapRef}/4,2=grass");
			await God($"@world/paint {mapRef}/9,9=grass");
			await God($"@world/link {mapRef}/0,0=4,2,Old Road;road,Back Road;back");
			await God($"@world/link {mapRef}/4,2=9,9,Ford");
			await God($"@world/wall {mapRef}/4,2/ford=wall,The river is in flood.");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Opened 3 way exits on {map}.");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"{map} has every way exit.");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),fullname(%i0),,|),,|,|)")).IsEqualTo("Back Road;back|Ford|Old Road;road");

			var walker = await Player("Drover");
			var start = await Eval($"worldroom({mapRef},0,0)");
			await God($"@tel {walker.DbRef}={start}");
			await Assert.That(await As(walker, "look")).Contains("Old Road").And.DoesNotContain("Back Road").And.DoesNotContain("Ford");

			var walked = await As(walker, "road");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},4,2,,room)"));
			// From 4,2 the road leads back; the ford is walled, so look leaves it out.
			await Assert.That(walked).Contains("Back Road").And.DoesNotContain("Old Road").And.DoesNotContain("Ford");
			await Assert.That(await As(walker, "ford")).Contains("The river is in flood.");
			await Assert.That(await As(walker, "road")).Contains("You can't go that way.");
			await As(walker, "back");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(start);

			// A way out of another place by the same first name shares the exit, which takes its names too.
			await God($"@world/link {mapRef}/9,9=0,0,Old Road;old");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Renamed 1 way exits on {map}");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),fullname(%i0),,|),,|,|)")).IsEqualTo("Back Road;back|Ford|Old Road;road;old");
			await As(walker, "old");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},4,2,,room)"))
				.Because("the exit takes the way out of the walker's own place, whichever of its names they use");

			// Ways that go by no alias any more leave the exit none.
			await God($"@world/link {mapRef}/9,9/old_road");
			await God($"@world/link {mapRef}/0,0/old_road");
			await God($"@world/link {mapRef}/0,0=4,2,Old Road");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Renamed 1 way exits on {map}");
			await Assert.That(await Eval($"squish(iter(lexits({mapRef}),if(strmatch(get(%i0/MAP`WAY),old_road),fullname(%i0)),,|),|)")).IsEqualTo("Old Road");
			await Assert.That(await God($"+map/exits {mapRef}")).DoesNotContain("Renamed");

			// A name ways out of two places go by is an exit of its own, which walks whichever of them leaves the mover's place.
			await God($"@world/link {mapRef}/4,2/back_road");
			await God($"@world/link {mapRef}/4,2=0,0,Back Road;west");
			await God($"@world/link {mapRef}/9,9=0,0,Hill Path;west");
			var shared = await God($"+map/exits {mapRef}");
			await Assert.That(shared).Contains($"Renamed 1 way exits on {map}");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),fullname(%i0),,|),,|,|)")).IsEqualTo("Back Road|Ford|Hill Path|Old Road|west");
			var origin = await Eval($"worldroom({mapRef},0,0)");
			await God($"@tel {walker.DbRef}=[worldroom({mapRef},4,2)]");
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(origin).Because("from 4,2 west is the Back Road");
			await God($"@tel {walker.DbRef}=[worldroom({mapRef},9,9)]");
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(origin).Because("from 9,9 west is the Hill Path");
			await Assert.That(await As(walker, "look")).DoesNotContain("west").Because("look lists the ways by their own names");

			// The name keeps its exit once only one way goes by it, so no two exits ever answer to it.
			await God($"@world/link {mapRef}/9,9/hill_path");
			await Assert.That(await God($"+map/exits {mapRef}")).DoesNotContain("Renamed");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),fullname(%i0),,|),,|,|)")).IsEqualTo("Back Road|Ford|Hill Path|Old Road|west");
			await God($"@tel {walker.DbRef}=[worldroom({mapRef},4,2)]");
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(origin);

			// A way first named it takes the name's exit, which look then lists.
			await God($"@world/link {mapRef}/9,9=4,2,West");
			await Assert.That(await God($"+map/exits {mapRef}")).Contains($"Renamed 1 way exits on {map}");
			await Assert.That(await Eval($"sort(iter(lexits({mapRef}),fullname(%i0),,|),,|,|)")).IsEqualTo("Back Road|Ford|Hill Path|Old Road|West");
			await Assert.That(await Eval($"squish(iter(lexits({mapRef}),if(hasattr(%i0,MAP`SHARED),%i0)))")).IsEqualTo(string.Empty);
			await God($"@tel {walker.DbRef}=[worldroom({mapRef},9,9)]");
			await Assert.That(await As(walker, "look")).Contains("West");
			await As(walker, "west");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(await Eval($"worldcell({mapRef},4,2,,room)"));

			// A shared name is keyed as a way's is, and its exit answers to it as it was written too.
			await God($"@world/link {mapRef}/4,2=0,0,Mill Lane;old_mill");
			await God($"@world/link {mapRef}/9,9=0,0,Mill Race;Old Mill");
			await God($"+map/exits {mapRef}");
			await Assert.That((await Eval($"iter(lexits({mapRef}),fullname(%i0),,|)")).Split('|'))
				.IsEquivalentTo(["Back Road", "Ford", "Hill Path", "Mill Lane", "Mill Race", "Old Road", "West", "old mill;old_mill"]);
			await God($"@tel {walker.DbRef}=[worldroom({mapRef},9,9)]");
			await As(walker, "old_mill");
			await Assert.That(await Eval($"num(loc({walker.DbRef}))")).IsEqualTo(origin).Because("from 9,9 the old mill is the Mill Race");
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-grid");
			if (_installedWorldMap) await WebAppFactoryArg.Services.UninstallWithBridgesAsync("world-map");
		}
	}
}
