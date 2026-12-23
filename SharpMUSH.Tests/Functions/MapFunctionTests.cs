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

		await Assert.That(await Eval($"mapdraw({gate})")).IsEqualTo("[@]-[$]");
		await Assert.That(await Eval($"mapdraw({shop},20,5,X)")).IsEqualTo("[ ]-[X]");
		await Assert.That(await Eval($"mapdraw({cellar})")).IsEqualTo("[@]");
		await Assert.That(await Eval($"mapdraw({cellar},,,😀😀)")).IsEqualTo("[😀]");
		await Assert.That(await Eval($"mapdraw({gate},3,3)")).IsEqualTo("[@]");
	}

	[Test]
	public async Task AsJsonItSaysWhatItDrew()
	{
		var (_, gate, shop, _) = await Town();

		var json = $"mapdraw({gate},,,,json)";
		await Assert.That(await Eval($"json_query({json},extract,$.text)")).IsEqualTo("[@]-[$]");
		await Assert.That(await Eval($"json_query({json},get,level)")).IsEqualTo("0");
		await Assert.That(await Eval($"json_query({json},get,rooms)")).IsEqualTo($"[\"{gate.Split(':')[0]}\",\"{shop.Split(':')[0]}\"]");
		await Assert.That(await Eval($"json_query({json},get,hidden)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,exits)")).IsEqualTo("[]");
		await Assert.That(await Eval($"json_query({json},get,kinds)")).IsEqualTo("[{\"char\":\"$\",\"label\":\"Market stall\"}]");
	}

	[Test]
	public async Task ItSaysWhyItCanNotDraw()
	{
		var (map, gate, _, _) = await Town();
		var loose = await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("Loose")})");

		await Assert.That(await Eval($"mapdraw({loose})")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw({map})")).StartsWith("#-1");
		await Assert.That(await Eval($"mapdraw({gate},2)")).IsEqualTo("#-1 SIZE MUST BE 3 TO 500");
		await Assert.That(await Eval($"mapdraw({gate},80,wide)")).IsEqualTo("#-1 SIZE MUST BE 3 TO 500");
		await Assert.That(await Eval($"mapdraw({gate},,,,xml)")).IsEqualTo("#-1 OUTPUT MUST BE TEXT OR JSON");
		await God($"&MAP`KIND {map}=coordinates");
		await Assert.That(await Eval($"mapdraw({gate})")).IsEqualTo("#-1 NO PLACE ON THE MAP");
	}
}
