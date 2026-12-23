using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>mapdraw(): what it takes, who it draws for and what it answers when there is nothing to draw.</summary>
public class MapFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private async Task<string> Eval(string text) => (await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain(text)))!.Message!.ToPlainText();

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

		await Assert.That(await Eval($"mapdraw({gate})")).IsEqualTo("[ ]-[$]");
		await Assert.That(await Eval($"mapdraw({shop},20,5,X)")).IsEqualTo("[ ]-[X]");
		await Assert.That(await Eval($"mapdraw({cellar},,,@)")).IsEqualTo("[@]");
		await Assert.That(await Eval($"mapdraw({cellar},,,😀😀)")).IsEqualTo("[😀]");
		await Assert.That(await Eval($"mapdraw({gate},3,3,@)")).IsEqualTo("[@]");
	}

	[Test]
	public async Task AsJsonItSaysWhatItDrew()
	{
		var (_, gate, shop, _) = await Town();

		var json = $"mapdraw({gate},,,@,json)";
		await Assert.That(await Eval($"json_query({json},extract,$.text)")).IsEqualTo("[@]-[$]");
		await Assert.That(await Eval($"json_query({json},get,level)")).IsEqualTo("0");
		await Assert.That(await Eval($"json_query({json},get,rooms)")).IsEqualTo(
			$$"""[{"id":"{{gate.Split(':')[0]}}","char":"@","x":0,"y":0},{"id":"{{shop.Split(':')[0]}}","char":"$","x":1,"y":0,"type":"shop"}]""");
		await Assert.That(await Eval($"json_query({json},get,hidden)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,exits)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,types)")).IsEqualTo("""[{"type":"shop","char":"$","label":"Market stall"}]""");
	}

	[Test]
	public async Task FieldsAreReadAsTheWorldFunctionsReadThem()
	{
		var (_, gate, shop, _) = await Town();
		var (gateId, shopId) = (gate.Split(':')[0], shop.Split(':')[0]);

		await Assert.That(await Eval($"mapdraw({gate},,,,rooms)")).IsEqualTo($"{gateId} {shopId}");
		await Assert.That(await Eval($"mapdraw({gate},,,,rooms,/)")).IsEqualTo($"{gateId}/{shopId}");
		await Assert.That(await Eval($"mapdraw({gate},,,@,level types text)")).IsEqualTo("0|shop|[@]-[$]");
		await Assert.That(await Eval($"mapdraw({gate},,,@,json level types)")).IsEqualTo(
			"""{"level":0,"types":[{"type":"shop","char":"$","label":"Market stall"}]}""");
	}

	[Test]
	public async Task AttributesDrawTheRoomsAndTheExits()
	{
		var (map, gate, _, _) = await Town();
		await God($"&FUN`WAY {map}=[if(%2,=,%1)]");

		await Assert.That(await Eval($"mapdraw({gate},,,@,,,,#lambda/<\\%1>)")).IsEqualTo("<@>-<$>");
		await Assert.That(await Eval($"mapdraw({gate},,,,,,,#lambda/\\%2\\%4\\%5\\%6,,!)")).IsEqualTo("31!-sho");
		await Assert.That(await Eval($"mapdraw({gate},,,@,,,,,{map}/FUN`WAY)")).IsEqualTo("[@]=[$]");
		await Assert.That(await Eval($"mapdraw({gate},,,@,,,,,#lambda/two)")).IsEqualTo("[@]-[$]")
			.Because("a character of a line stays one column wide");
		await Assert.That(await Eval($"mapdraw({gate},,,@,,,,#lambda/界)")).IsEqualTo("界 -界");
	}

	[Test]
	public async Task APositionNamesItsMap()
	{
		var (map, _, _, _) = await Town();

		await Assert.That(await Eval($"mapdraw({map}/1 0,,,@,text kind)")).IsEqualTo("[ ]-[@]|compass");
		await Assert.That(await Eval($"mapdraw({map}/1\\,0\\,0,,,@)")).IsEqualTo("[ ]-[@]");
		await Assert.That(await Eval($"mapdraw({map}/0 0 -1,,,@,level)")).IsEqualTo("-1");
		foreach (var bad in new[] { "1", "1 x", "1 2 3 4", "20000000 0", "" })
			await Assert.That(await Eval($"mapdraw({map}/{bad})")).IsEqualTo("#-1 BAD PLACE");
	}

	[Test]
	public async Task TheKindCanBeTold()
	{
		var (map, gate, shop, _) = await Town();
		await God($"&MAP`COORDS`X {gate}=0");
		await God($"&MAP`COORDS`X {shop}=3");

		await Assert.That(await Eval($"mapdraw({gate},,,@,text kind,|,coordinates)")).IsEqualTo("[@]---------[$]|coordinates");
		await Assert.That(await Eval($"mapdraw({gate},,,,,,places)")).IsEqualTo("#-1 NOT A WORLD MAP");
		await Assert.That(await Eval($"mapdraw({gate},,,,,,round)")).IsEqualTo("#-1 BAD KIND");

		// A zone that is not published as a map is drawn for one who may examine it, and only when they say how.
		await God($"&MAP`KIND {map}");
		await Assert.That(await Eval($"mapdraw({gate})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw({gate},,,@,,,compass)")).StartsWith("[@]-").And.EndsWith("-[$]");
		var stranger = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<IMediator>(), "Stranger");
		await Assert.That(await Eval($"objeval(#{stranger.Number},mapdraw({gate},,,@,,,compass))")).IsEqualTo("#-1 NOT ON A MAP");
	}

	[Test]
	public async Task ItSaysWhyItCanNotDraw()
	{
		var (map, gate, _, _) = await Town();
		var loose = await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("Loose")})");

		await Assert.That(await Eval($"mapdraw({loose})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw({map})")).StartsWith("#-1");
		await Assert.That(await Eval($"mapdraw({gate},2)")).IsEqualTo("#-1 BAD WIDTH");
		await Assert.That(await Eval($"mapdraw({gate},80,wide)")).IsEqualTo("#-1 BAD HEIGHT");
		await Assert.That(await Eval($"mapdraw({gate},,,,xml)")).IsEqualTo("#-1 BAD FIELD");
		await God($"&MAP`KIND {map}=coordinates");
		await Assert.That(await Eval($"mapdraw({gate})")).IsEqualTo("#-1 NO PLACE ON THE MAP");
	}
}
