using System.Collections.Concurrent;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Packages;

namespace SharpMUSH.Tests.Functions;

/// <summary>mapdraw(): what it takes, who it draws for and what it answers when there is nothing to draw.</summary>
public class MapFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private async Task<string> Eval(string text) => (await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain(text)))!.Message!.ToPlainText().WithAsciiLines();

	private async Task<string> Html(string text) => (await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain(text)))!.Message!.Render(MarkupFormat.Html);

	private async Task God(string text) => await WebAppFactoryArg.CommandParser.CommandParse(1,
		WebAppFactoryArg.Services.GetRequiredService<IConnectionService>(), MarkupText.Plain(text));

	private async Task<string> Dig(string name, string map)
	{
		var room = await Eval($"dig({TestIsolationHelpers.GenerateUniqueName(name)})");
		await God($"@chzone {room}={map}");
		return room;
	}

	/// <summary>A compass map of a gate, a shop east of it, and a cellar below, that says what a shop is called.</summary>
	private async Task<(string Map, string Gate, string Shop, string Cellar)> Town()
	{
		var map = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("MapdrawTown")})");
		await God($"&MAP`KIND {map}=compass");
		await God($"&MAP`LEGEND`SHOP`LABEL {map}=Market stall");
		await God($"&MAP`LEGEND`SHOP`CHAR {map}=$");
		var (gate, shop, cellar) = (await Dig("Gate", map), await Dig("Shop", map), await Dig("Cellar", map));
		await God($"&ENVIRONMENT {shop}=shop");
		await God($"@open East;e={shop},West;w,{gate}");
		await God($"@open Down;d={cellar},Up;u,{gate}");
		return (map, gate, shop, cellar);
	}

	[Test]
	public async Task ItDrawsTheRoomsRoundTheOneItIsGiven()
	{
		var (_, gate, shop, cellar) = await Town();

		await Assert.That(await Eval($"mapdraw(,{gate})")).IsEqualTo("[ ]-[$]");
		await Assert.That(await Eval($"mapdraw(,{shop},20,5,,X)")).IsEqualTo("[ ]-[X]");
		await Assert.That(await Eval($"mapdraw(,{cellar},,,,@)")).IsEqualTo("[@]");
		await Assert.That(await Eval($"mapdraw(,{cellar},,,,𝓐𝓐)")).IsEqualTo("[𝓐]");
		await Assert.That(await Eval($"mapdraw(,{gate},3,3,,@)")).IsEqualTo("[@]");
	}

	[Test]
	public async Task AsJsonItSaysWhatItDrew()
	{
		var (_, gate, shop, _) = await Town();

		var json = $"mapinfo(,{gate},,,,json)";
		await Assert.That(await Eval($"json_query({json},get,level)")).IsEqualTo("0");
		await Assert.That(await Eval($"json_query({json},get,rooms)")).IsEqualTo(
			$$"""[{"id":"{{gate.Split(':')[0]}}","char":" ","x":0,"y":0},{"id":"{{shop.Split(':')[0]}}","char":"$","x":1,"y":0,"type":"shop"}]""");
		await Assert.That(await Eval($"json_query({json},get,hidden)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,exits)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,types)")).IsEqualTo("""[{"type":"shop","char":"$","label":"Market stall"}]""");
	}

	[Test]
	public async Task FieldsAreReadAsTheWorldFunctionsReadThem()
	{
		var (_, gate, shop, _) = await Town();
		var (gateId, shopId) = (gate.Split(':')[0], shop.Split(':')[0]);

		await Assert.That(await Eval($"mapinfo(,{gate},,,,rooms)")).IsEqualTo($"{gateId} {shopId}");
		await Assert.That(await Eval($"mapinfo(,{gate},,,,rooms,/)")).IsEqualTo($"{gateId}/{shopId}");
		await Assert.That(await Eval($"mapinfo(,{gate},,,,level types)")).IsEqualTo("0|shop");
		await Assert.That(await Eval($"mapinfo(,{gate},,,,json level types)")).IsEqualTo(
			"""{"level":0,"types":[{"type":"shop","char":"$","label":"Market stall"}]}""");
	}

	[Test]
	public async Task AttributesDrawTheRoomsAndTheExits()
	{
		var (map, gate, _, _) = await Town();
		await God($"&FUN`WAY {map}=[if(%2,=,%1)]");

		await Assert.That(await Eval($"mapdraw(,{gate},,,,@,#lambda/<\\%1>)")).IsEqualTo("<@>-<$>");
		await Assert.That(await Eval($"mapdraw(,{gate},,,,,#lambda/\\%2\\%4\\%5\\%6,,!)")).IsEqualTo("31!-sho");
		await Assert.That(await Eval($"mapdraw(,{gate},,,,@,,{map}/FUN`WAY)")).IsEqualTo("[@]=[$]");
		await Assert.That(await Eval($"mapdraw(,{gate},,,,@,,#lambda/two)")).IsEqualTo("[@]-[$]")
			.Because("a character of a line stays one column wide");
		await Assert.That(await Eval($"mapdraw(,{gate},,,,@,#lambda/界)")).IsEqualTo("界 -界");
	}

	[Test]
	public async Task APositionNamesItsMap()
	{
		var (map, _, _, _) = await Town();

		await Assert.That(await Eval($"mapdraw(,{map}/1 0,,,,@)|[mapinfo(,{map}/1 0,,,,kind)]")).IsEqualTo("[ ]-[@]|compass");
		await Assert.That(await Eval($"mapdraw(,{map}/1\\,0\\,0,,,,@)")).IsEqualTo("[ ]-[@]");
		await Assert.That(await Eval($"mapinfo(,{map}/0 0 -1,,,,level)")).IsEqualTo("-1");
		foreach (var bad in new[] { "1", "1 x", "1 2 3 4", "20000000 0", "" })
			await Assert.That(await Eval($"mapdraw(,{map}/{bad})")).IsEqualTo("#-1 BAD PLACE");
	}

	[Test]
	public async Task TheKindCanBeTold()
	{
		var (map, gate, shop, _) = await Town();
		await God($"&MAP`COORDS`X {gate}=0");
		await God($"&MAP`COORDS`X {shop}=3");

		await Assert.That(await Eval($"mapdraw(,{gate},,,coordinates,@)|[mapinfo(,{gate},,,coordinates,kind)]")).IsEqualTo("[@]---------[$]|coordinates");
		await Assert.That(await Eval($"mapdraw(,{gate},,,places)")).IsEqualTo("#-1 NOT A WORLD MAP");
		await Assert.That(await Eval($"mapdraw(,{gate},,,round)")).IsEqualTo("#-1 BAD KIND");

		// A zone that is not published as a map is drawn for one who may examine it, and only when they say how.
		await God($"&MAP`KIND {map}");
		await Assert.That(await Eval($"mapdraw(,{gate})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw(,{gate},,,compass,@)")).StartsWith("[@]-").And.EndsWith("-[$]");
		var stranger = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<IMediator>(), "Stranger");
		await Assert.That(await Eval($"objeval(#{stranger.Number},mapdraw(,{gate},,,compass,@))")).IsEqualTo("#-1 NOT ON A MAP");
	}

	[Test]
	public async Task TheTargetGivesTheRoomTheScreenAndTheView()
	{
		var (map, gate, shop, _) = await Town();
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, mediator, "Walker");
		var walker = $"#{player.Number}";
		var other = $"#{(await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, mediator, "Other")).Number}";
		await God($"@tel {walker}={shop}");

		await Assert.That(await Eval($"mapdraw({walker},,,,,@)")).IsEqualTo("[ ]-[@]").Because("the target's room is where a map is drawn round");
		await Assert.That(await Eval($"mapinfo({walker})")).IsEqualTo(map.Split(':')[0]);
		await Assert.That(await Eval($"objeval({other},mapdraw({walker}))")).StartsWith("#-1 PERMISSION DENIED");

		await God($"@set {gate}=DARK");
		await Assert.That(await Eval($"words(setinter(mapinfo({walker},,,,,rooms),{gate.Split(':')[0]}))")).IsEqualTo("0").Because("the target may not see the gate");
		await Assert.That(await Eval($"words(setinter(mapinfo(,{shop},,,,rooms),{gate.Split(':')[0]}))")).IsEqualTo("1");
		await God($"@set {gate}=!DARK");

		var connections = WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
		var handle = await TestIsolationHelpers.ConnectTestHandleAsync(connections, player, "telnet",
			new ConcurrentDictionary<string, string>(new Dictionary<string, string>
			{
				["ConnectionStartTime"] = "0", ["LastConnectionSignal"] = "0", ["InternetProtocolAddress"] = "127.0.0.1", ["HostName"] = "localhost",
				["ConnectionType"] = "telnet", ["PresenceClass"] = PresenceClasses.Play, ["WIDTH"] = "5", ["HEIGHT"] = "3",
			}));
		await Assert.That(await Eval($"mapdraw({walker},,,,,@)")).IsEqualTo("[@]").Because("one room fits a screen of 5 by 3");
		await Assert.That(await Eval($"mapdraw({walker},,20,,,@)")).IsEqualTo("[ ]-[@]");
		await connections.Disconnect(handle);
	}

	[Test]
	public async Task ItSaysWhyItCanNotDraw()
	{
		var (map, gate, _, _) = await Town();
		var loose = await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("Loose")})");

		await Assert.That(await Eval($"mapdraw(,{loose})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw(,{map})")).StartsWith("#-1");
		await Assert.That(await Eval($"mapdraw(,{gate},2)")).IsEqualTo("#-1 BAD WIDTH");
		await Assert.That(await Eval($"mapdraw(,{gate},80,wide)")).IsEqualTo("#-1 BAD HEIGHT");
		await Assert.That(await Eval($"mapinfo(,{gate},,,,xml)")).IsEqualTo("#-1 BAD FIELD");
		await God($"&MAP`KIND {map}=coordinates");
		await Assert.That(await Eval($"mapdraw(,{gate})")).IsEqualTo("#-1 NO PLACE ON THE MAP");
	}

	[Test]
	public async Task MapimageSaysWhyThereIsNoPicture()
	{
		var (map, gate, _, _) = await Town();
		var loose = await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("Loose")})");

		await Assert.That(await Eval($"mapimage(,{loose})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapimage(,{gate})")).IsEqualTo("#-1 NO TILE SET");
		await Assert.That(await Eval($"mapimage(,{gate},31)")).IsEqualTo("#-1 BAD WIDTH");
		await Assert.That(await Eval($"mapimage(,{gate},,1025)")).IsEqualTo("#-1 BAD HEIGHT");
		await Assert.That(await Eval($"mapimage(,{gate},,,json(object,mark,json(string,castle)))")).IsEqualTo("#-1 BAD MARK");
		await Assert.That(await Eval($"mapimage(,{gate},,,json(object,size,3))")).StartsWith("#-1");
		await God($"&MAP`KIND {map}=graph");
		await Assert.That(await Eval($"mapimage(,{gate})")).IsEqualTo("#-1 NOT A WORLD MAP");
	}

	[Test]
	public async Task MapimageDrawsAMapOfRoomsAsATown()
	{
		var (map, gate, shop, cellar) = await Town();
		var package = TestIsolationHelpers.GenerateUniqueName("town").ToLowerInvariant().Replace('_', '-');
		var tiles = WebAppFactoryArg.Services.GetRequiredService<TileMapService>();
		var set = (await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.RoomsSet()))).PackagedTileMaps.Single();
		await tiles.ReplacePackageSetsAsync(package, [new StoredTileMap { Package = package, Set = set }]);
		await God($"&MAP`TILES {map}={package}/land");
		await God($"&ENVIRONMENT {shop}");

		var plain = await Eval($"mapimage(,{gate})");
		await Assert.That(plain).StartsWith("/api/map-pictures/");
		await Assert.That(await Eval($"mapimage(,{map}/0 0)")).IsEqualTo(plain);
		await Assert.That(await Eval($"mapimage(,{shop})")).IsEqualTo(plain).Because("the whole town is smaller than the picture");
		await Assert.That(await Eval($"mapimage(,{shop},64,64)")).IsNotEqualTo(await Eval($"mapimage(,{gate},64,64)"));
		await Assert.That(await Eval($"mapimage(,{cellar})")).IsNotEqualTo(plain).Because("the cellar is on another level");

		await God($"&MAP`TILE {shop}=village");
		var built = await Eval($"mapimage(,{gate})");
		await Assert.That(built).IsNotEqualTo(plain);
		await God($"&MAP`TILE {shop}");
		await God($"&ENVIRONMENT {shop}=village");
		await Assert.That(await Eval($"mapimage(,{gate})")).IsEqualTo(built).Because("a room's type draws the same house");

		// A level can have a set of its own, under its name. Taking the name away leaves the set.
		await God($"&ENVIRONMENT {shop}");
		var below = await Eval($"mapimage(,{cellar})");
		await God($"&MAP`LEVEL`-1 {map}=Cellar");
		await God($"&MAP`LEVEL`-1`TILES {map}=none");
		await God($"&MAP`LEVEL`-1 {map}=");
		await Assert.That(await Eval($"mapimage(,{cellar})")).IsEqualTo("#-1 NO TILE SET");
		await Assert.That(await Eval($"mapimage(,{gate})")).IsEqualTo(plain).Because("the other levels keep the map's set");
		await God($"&MAP`TILES {map}");
		await God($"&MAP`LEVEL`-1`TILES {map}={package}/land");
		await Assert.That(await Eval($"mapimage(,{cellar})")).IsEqualTo(below);
		await Assert.That(await Eval($"mapimage(,{gate})")).IsEqualTo("#-1 NO TILE SET");
		await God($"&MAP`TILES {map}={package}/land");
		await God($"&MAP`LEVEL`-1`TILES {map}");

		// The attribute runs once for each room, and the map keeps what it had.
		await God($"&ENVIRONMENT {shop}");
		await God($"&FN`DRAWN {map}=if(strmatch(%0, %3), %4)");
		await Assert.That(await Eval($"mapimage(,{gate},,,,{map}/FN`DRAWN,num({shop}),village)")).IsEqualTo(built);
		await Assert.That(await Eval($"mapimage(,{gate},,,,{map}/FN`DRAWN,num({shop}),none)")).IsNotEqualTo(plain);
		await Assert.That(await Eval($"mapimage(,{gate},,,,{map}/FN`DRAWN)")).IsEqualTo(plain);

		// The map's own set alone draws its rooms: one of a map around it does not.
		var inner = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("Inner")})");
		await God($"&MAP`KIND {inner}=compass");
		await God($"@chzone {inner}={map}");
		await Assert.That(await Eval($"mapimage(,{await Dig("Parlour", inner)})")).IsEqualTo("#-1 NO TILE SET");
		await tiles.ReplacePackageSetsAsync(package, []);
	}

	[Test]
	public async Task ARoomHasItsTypesToneItsNameAndALinkForWhoMayGoThere()
	{
		var (map, gate, shop, _) = await Town();
		await God($"&MAP`LEGEND`SHOP`TONE {map}=green");
		var inn = await Dig("Inn", map);
		await God($"@open East;e={inn},West;w,{shop}");
		var (gateName, shopName, innName) = (await Eval($"name({gate})"), await Eval($"name({shop})"), await Eval($"name({inn})"));
		var east = await Eval($"num(locate({gate},east,Ex))");
		var walker = $"#{(await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<IMediator>(), "Walker")).Number}";
		await God($"@tel {walker}={gate}");

		var drawn = await Html($"mapdraw({walker},,,,,@)");
		await Assert.That(drawn).Contains($"title=\"{gateName}\"").And.Contains($"title=\"{innName}\"")
			.And.Contains($"xch_cmd=\"goto {east}\"").And.Contains($"\"{shopName}\"").And.Contains("tone-green");
		await Assert.That(drawn).DoesNotContain("@tel").Because("a player may not teleport to a room of another's");

		await God($"@lock {east}=#0");
		await Assert.That(await Html($"mapdraw({walker},,,,,@)")).DoesNotContain("xch_cmd").Because("the exit is locked to them");
		await God($"@set {inn}=JUMP_OK");
		await Assert.That(await Html($"mapdraw({walker},,,,,@)")).Contains($"xch_cmd=\"@tel {inn.Split(':')[0]}\"");
		await God($"@set {gate}=NO_TEL");
		await Assert.That(await Html($"mapdraw({walker},,,,,@)")).DoesNotContain("xch_cmd").Because("nobody teleports out of a NO_TEL room");
		await Assert.That(await Html($"mapdraw({walker},,,,,@,#lambda/x)")).DoesNotContain("title=").Because("the attribute draws the room");
	}
}
