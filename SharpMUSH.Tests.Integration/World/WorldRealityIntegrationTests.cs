using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.World;

/// <summary>A host on a world of its own: reality is switched on for a whole game.</summary>
public class RealityWorldFactory : ServerWebAppFactory
{
	protected override bool UsesOwnWorld => true;
}

/// <summary>
/// A world map in several realities, on a real server: what is painted and set for one of them, who is told of it, where
/// they may walk, and what the World map draws.
/// </summary>
[NotInParallel(nameof(RealityWorldFactory))]
public class WorldRealityIntegrationTests
{
	[ClassDataSource<RealityWorldFactory>(Shared = SharedType.PerTestSession)]
	public required RealityWorldFactory Factory { get; init; }

	private T Get<T>() where T : notnull => Factory.Services.GetRequiredService<T>();
	private IConnectionService Connections => Get<IConnectionService>();

	[Before(Test)]
	public async Task SwitchRealityOn()
	{
		foreach (var command in (string[])["@reality/add umbra", "@reality/add dream", "@reality/enable", "@reality/rx #1=normal umbra"]) await God(command);
	}

	private async Task<string> Eval(string expression, DBRef? who = null) =>
		(await (who is { } someone ? Factory.FunctionParserFor(someone) : Factory.FunctionParser).EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	/// <summary>Runs a command as God and answers what God was told meanwhile that mentions <paramref name="match"/>.</summary>
	private async Task<string[]> God(string command, string match = "")
	{
		var god = Connections.Get(1)!.Ref!.Value;
		await Factory.QueueBarrierAsync();
		var before = Factory.Notifications.CountFor(god);
		await Factory.CommandParser.CommandParse(1, Connections, MarkupText.Plain(command));
		await Factory.QueueBarrierAsync();
		return [.. Factory.Notifications.For(god).Skip(before).Where(line => line.Contains(match, StringComparison.Ordinal))];
	}

	private async Task<AnySharpObject> Object(int number) =>
		(await Get<IMediator>().Send(new GetObjectNodeQuery(new DBRef(number)))).Expect<AnySharpObject>();

	/// <summary>A map of 5 by 5 forest that is in the ordinary world and the umbra, with a mire and an open wall there.</summary>
	private async Task<(string Name, int Number)> WildsAsync()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Wilds");
		await God($"@create {map}");
		await God($"@world/create {map}");
		var number = int.Parse((await Eval($"num({map})")).TrimStart('#'));
		await God($"@reality/tx #{number}=normal umbra");
		await God($"@world/paint {map}/0,0:4,4=forest");
		await God($"@world/wall {map}/2,2/n=wall,A stone wall.");
		await God($"&MAP`LEGEND`FOREST`LABEL {map}=Forest");
		await God($"&MAP`REALITY`UMBRA {map}=The Umbra");
		await God($"&MAP`REALITY`UMBRA`LEGEND`FOREST`LABEL {map}=Spirit wood");
		await God($"@world/paint {map}/umbra/1,1=mire");
		await God($"@world/wall {map}/umbra/2,2/n=open");
		return (map, number);
	}

	private async Task<DBRef> PlayerAsync(string receive, string transmit)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(Factory.Services, Get<IMediator>(), "Walker");
		await God($"@reality/rx #{player.Number}={receive}");
		await God($"@reality/tx #{player.Number}={transmit}");
		return player;
	}

	[Test]
	public async Task APlaceIsPaintedAndDescribedForOneReality()
	{
		var (map, _) = await WildsAsync();

		await Assert.That(await God($"@world/paint {map}/Umbra/3,3=mire", "Painted")).Contains("Painted 1 place as mire in umbra.");
		await Assert.That(await Eval($"worldcell({map}/umbra,3,3)/[worldcell({map},3,3)]/[worldcell({map}/umbra,0,0,,label)]/[worldcell({map},0,0,,label)]"))
			.IsEqualTo("mire/forest/Spirit wood/Forest");
		await Assert.That(await God($"@world/paint {map}/umbra/3,3", "Erased")).Contains("Erased 1 place in umbra. The ordinary land shows there again.");
		await Assert.That(await Eval($"worldcell({map}/umbra,3,3)")).IsEqualTo("forest");
		await Assert.That(await God($"@world/wall {map}/umbra/2,2/n=", "north")).Contains("The north side of 2,2,0 in umbra is as it ordinarily is.");
		await Assert.That(await Eval($"worldway({map}/umbra,2,2,0,n)")).IsEqualTo("wall");
		await Assert.That(await God($"@world/paint {map}/shadow/3,3=mire", "no reality")).Contains(
			"There is no reality named shadow: @reality/list names them. A place is <x>,<y> or <x>,<y>,<z>.");
		var number = await Eval($"num({map})");
		await Assert.That(await God($"@world/paint {map}/dream/3,3=cloud", "dream")).Contains(
			$"Painted 1 place as cloud in dream. {map} is not in dream yet: @reality/tx {number}=normal umbra dream puts it there.");
		await Assert.That(string.Join('\n', await God($"@world {map}", "world map"))).Contains("Only in dream, painted from 3,3 to 3,3 on level 0; the map is not in it.");
		await Assert.That(await Eval($"worldmap({map},realities)")).IsEqualTo("normal umbra");
	}

	[Test]
	public async Task SomeoneWalksInTheRealitiesTheyArePresentIn()
	{
		var (map, number) = await WildsAsync();
		var mortal = await PlayerAsync("normal", "normal");
		var seer = await PlayerAsync("normal umbra", "normal");
		var spirit = await PlayerAsync("normal umbra", "umbra");
		var both = await PlayerAsync("normal umbra", "normal umbra");

		async Task<string> North(DBRef mover) => await Eval($"worldway({map},2,2,0,n,state,#{mover.Number})");
		await Assert.That(await North(mortal)).IsEqualTo("wall");
		await Assert.That(await North(seer)).IsEqualTo("wall").Because("seeing the umbra is not being in it");
		await Assert.That(await North(spirit)).IsEqualTo("open");
		await Assert.That(await North(both)).IsEqualTo("open");
		await Assert.That(await Eval($"worldway({map}/umbra,2,2,0,n,state,#{mortal.Number})")).IsEqualTo("open").Because("a reality named is the one asked about");

		var ghost = await PlayerAsync("normal umbra", "dream");
		await Assert.That(await Eval($"worldway(#{number},0,0,0,n,state reason,me,|)", ghost)).IsEqualTo("none|").Because("they are in none of the map's realities");
	}

	[Test]
	public async Task TheUmbraSeesThroughWallsAndAWardStopsIt()
	{
		var (map, number) = await WildsAsync();
		await God($"@world/wall {map}/1,1/e=wall");
		await God($"&MAP`REALITY`UMBRA`SIGHT`WALL {map}=clear");
		var mortal = await PlayerAsync("normal", "normal");
		var seer = await PlayerAsync("normal umbra", "normal");

		async Task<string> Sees(string land, DBRef? viewer = null) =>
			await Eval($"worldline({land},0 1,3 1{(viewer is { } who ? $",,,#{who.Number}" : "")})");
		await Assert.That((await Sees(map), await Sees($"{map}/umbra"))).IsEqualTo(("0", "1"));
		await Assert.That((await Sees(map, mortal), await Sees(map, seer))).IsEqualTo(("0", "1")).Because("a viewer sees with every reality they perceive");
		await Assert.That(await Eval($"worldsight(#{number},0 1,3,type,%b)", seer)).DoesNotContain("mire").Because("without a viewer it is the ordinary land that is asked about");

		await Assert.That(await God($"@world/sight {map}/umbra/1,1/e=blocked", "see through")).Contains("People can no longer see through the east side of 1,1,0 in umbra.");
		await Assert.That((await Sees($"{map}/umbra"), await Sees(map, seer))).IsEqualTo(("0", "0"));
		await God($"@world/sight {map}/1,1/e=clear");
		await Assert.That((await Sees(map), await Sees($"{map}/umbra"))).IsEqualTo(("1", "0")).Because("the ward is the umbra's own");
		await Assert.That(await God($"@world/sight {map}/umbra/1,1/e=", "view setting")).Contains("Removed the view setting of the east side of 1,1,0 in umbra. The setting for every reality applies there.");
		await Assert.That(await Sees($"{map}/umbra")).IsEqualTo("1");
	}

	[Test]
	public async Task SomeoneWhoDoesNotPerceiveARealityIsToldOfNone()
	{
		var (map, number) = await WildsAsync();
		var mortal = await PlayerAsync("normal", "normal");
		var seer = await PlayerAsync("normal umbra", "normal");

		await Assert.That(await Eval($"worldcell(#{number}/umbra,1,1)", mortal)).IsEqualTo("#-1 NO SUCH REALITY");
		await Assert.That(await Eval($"worldcell(#{number}/umbra,1,1)", seer)).IsEqualTo("mire");
		await Assert.That(await Eval($"mapdraw(,#{number}/umbra/1 1,3,3)", mortal)).IsEqualTo("#-1 NO SUCH REALITY");
		await Assert.That(await Eval($"mapdraw(,#{number}/umbra/1 1,3,3)", seer)).IsEqualTo("SSS\nSMS\nSSS");
		await Assert.That(await Eval($"mapdraw(,#{number}/1 1,3,3)", seer)).IsEqualTo("FFF\nFFF\nFFF");

		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		var plain = (await reader.ReadAsync(await Object(mortal.Number), number, default)).Expect<MapDto>();
		await Assert.That((plain.Realities.Count, plain.Reality)).IsEqualTo((0, null));
		var window = new MapWindow(0, 0, 0, 4, 4);
		await Assert.That((await reader.CellsAsync(await Object(mortal.Number), number, window, default)).Expect<MapCellsDto>().Elsewhere).IsEmpty();

		var seen = (await reader.ReadAsync(await Object(seer.Number), number, default)).Expect<MapDto>();
		await Assert.That(seen.Realities).IsEquivalentTo([new MapRealityDto("normal", "normal"), new MapRealityDto("umbra", "The Umbra")]);
		await Assert.That((seen.Reality, seen.Legend.Single(entry => entry.Type == "forest").Label)).IsEqualTo(("normal", "Forest"));
		var cells = (await reader.CellsAsync(await Object(seer.Number), number, window, default)).Expect<MapCellsDto>();
		await Assert.That(cells.Elsewhere.Select(place => (place.X, place.Y, string.Join(' ', place.Realities)))).IsEquivalentTo([(2, 2, "umbra"), (1, 1, "umbra")]);

		var umbra = (await reader.ReadAsync(await Object(seer.Number), number, default, asked: "umbra")).Expect<MapDto>();
		await Assert.That((umbra.Reality, umbra.Legend.Single(entry => entry.Type == "forest").Label)).IsEqualTo(("umbra", "Spirit wood"));
	}

	[Test]
	public async Task ABuilderReadsTheLandOfEveryRealityOrWhatOneHasOfItsOwn()
	{
		var (map, number) = await WildsAsync();
		await God($"@world/paint {map}/umbra/6,7=mire");
		await God($"&MAP`TILES {map}=land/overworld");
		await God($"&MAP`LEVEL`0 {map}=Ground");
		await God($"&MAP`REALITY`UMBRA`LEVEL`0 {map}=none");
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);

		var every = (await reader.ReadAsync(await Object(1), number, default, asked: "*")).Expect<MapDto>();
		await Assert.That((every.Reality, every.Realities.Count, every.OwnSettings.Count, every.Tiles!.OwnSet, every.LevelNames.GetValueOrDefault(0)))
			.IsEqualTo((null, 2, 0, "land/overworld", "Ground"));
		await Assert.That((every.Space!.Right, every.Space.Top)).IsEqualTo((6, 7)).Because("a place only the umbra has is within the map's reach in every reality");

		var umbra = (await reader.ReadAsync(await Object(1), number, default, asked: "umbra")).Expect<MapDto>();
		await Assert.That(umbra.OwnSettings).IsEquivalentTo(["MAP`LEGEND`FOREST`LABEL", "MAP`LEVEL`0"]);
		await Assert.That((umbra.Tiles!.Set, umbra.Tiles.OwnSet, umbra.Tiles.InheritedSet, umbra.LevelNames.Count)).IsEqualTo(("land/overworld", null, "land/overworld", 0));

		await God($"&MAP`LEVEL`0`TILES {map}=land/cave");
		await Assert.That(await TilesAsync()).IsEqualTo(("land/cave", 0, 1)).Because("a reality with no set of its own has the level's");
		await God($"&MAP`REALITY`UMBRA`TILES {map}=land/spirit");
		await Assert.That(await TilesAsync()).IsEqualTo(("land/spirit", 0, 1)).Because("a set for the reality comes before what the level has in every reality");
		await God($"&MAP`REALITY`UMBRA`LEVEL`0`TILES {map}=land/shadow");
		await Assert.That(await TilesAsync()).IsEqualTo(("land/shadow", 1, 1));

		var seer = await PlayerAsync("normal umbra", "normal");
		var seen = (await reader.ReadAsync(await Object(seer.Number), number, default, asked: "*")).Expect<MapDto>();
		await Assert.That((seen.Reality, seen.OwnSettings.Count)).IsEqualTo(("normal", 0)).Because("only a builder is given the ordinary land");
		var mortal = await PlayerAsync("normal", "normal");
		await Assert.That((await reader.ReadAsync(await Object(mortal.Number), number, default)).Expect<MapDto>().Space!.Right).IsEqualTo(4)
			.Because("how far the umbra reaches would tell them of it");

		async Task<(string?, int, int)> TilesAsync()
		{
			var tiles = (await reader.ReadAsync(await Object(1), number, default, asked: "umbra")).Expect<MapDto>().Tiles!;
			return (tiles.At(0).Set, tiles.OwnLevelSets.Count, tiles.InheritedLevelSets.Count);
		}
	}

	[Test]
	public async Task ALentRoomIsDescribedInTheRealityItsLookerLooksAt()
	{
		var (map, number) = await WildsAsync();
		var parent = TestIsolationHelpers.GenerateUniqueName("CellParent");
		await God($"@create {parent}");
		await God($"&DESCRIBE {parent}={CellAttribute("DESCRIBE")}");
		await God($"&MAP`CELLPARENT {map}={await Eval($"num({parent})")}");
		await God($"&MAP`LEGEND`FOREST`DESC {map}=Tall oaks.");
		await God($"&MAP`REALITY`UMBRA`LEGEND`MIRE`DESC {map}=Black water.");
		var room = await Eval($"worldroom(#{number},1,1)");
		var mortal = await PlayerAsync("normal", "normal");
		var seer = await PlayerAsync("normal umbra", "normal umbra");
		await God($"&PREF`PORTAL`MAP`REALITY #{seer.Number}=umbra");

		await God($"@set {room}=visual");
		await Assert.That(await Eval($"parent({room})")).IsEqualTo(await Eval($"num({parent})"));
		await Assert.That(await Eval($"u({room}/DESCRIBE)", mortal)).IsEqualTo("Tall oaks.");
		await Assert.That(await Eval($"u({room}/DESCRIBE)", seer)).IsEqualTo("Black water.");

		var spirit = await PlayerAsync("normal umbra", "umbra");
		await Assert.That(await Eval($"u({room}/DESCRIBE)", spirit)).IsEqualTo("Black water.")
			.Because("until they choose, someone looks at the reality they are in, which the room itself does not perceive");
	}

	[Test]
	public async Task TheExitsForAMapsWaysAreInTheRealitiesOfTheMap()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Vale");
		await God($"@dig {map}");
		var number = await Eval($"first(lsearch(all,rooms,{map}))");
		await God($"@reality/tx {number}=normal umbra");
		await God($"@world/create {number}");
		await God($"@world/paint {number}/0,0:1,0=forest");
		var way = await Eval($"open(East;e,variable,{number})");
		await God($"&MAP`WAY {way}=e");
		var other = await Eval($"open(Trapdoor,variable,{number})");

		await Eval($"worldroom({number},0,0)");

		var layers = Get<IRealityLayers>();
		await Assert.That(await layers.TransmittedAsync(DBRef.Parse(way))).IsEquivalentTo(["normal", "umbra"]);
		await Assert.That(await layers.TransmittedAsync(DBRef.Parse(other))).IsEquivalentTo(["normal"]).Because("it walks no way of the map");
	}

	[Test]
	public async Task ALentRoomIsHeadedWithTheNameItsPlaceHasInTheRealityItsLookerLooksAt()
	{
		var (map, number) = await WildsAsync();
		var parent = TestIsolationHelpers.GenerateUniqueName("CellParent");
		await God($"@create {parent}");
		await God($"&NAMEFORMAT {parent}={CellAttribute("NAMEFORMAT")}");
		await God($"&MAP`CELLPARENT {map}={await Eval($"num({parent})")}");
		await God($"@world/place {map}/umbra/1,1=Bridge of Sighs");
		var named = await Eval($"worldroom(#{number},1,1)");
		var painted = await Eval($"worldroom(#{number},2,1)");
		var mortal = await PlayerAsync("normal", "normal");
		var seer = await PlayerAsync("normal umbra", "normal umbra");
		await God($"&PREF`PORTAL`MAP`REALITY #{seer.Number}=umbra");
		await God($"@set {named}=visual");
		await God($"@set {painted}=visual");
		Task<string> Header(string room, DBRef looker) => Eval($"u({room}/NAMEFORMAT,{room},name({room})%(#1Rn%))", looker);

		await Assert.That(await Header(named, mortal)).Contains(await Eval($"name({named})")).And.DoesNotContain("Sighs");
		await Assert.That(await Header(named, seer)).Contains("Bridge of Sighs(#1Rn)").Because("what follows the name stays");
		await Assert.That(await Header(painted, seer)).Contains("Spirit wood (2,1,0)(#1Rn)").Because("a place with no name is called what its terrain is there, and where it is");
	}

	/// <summary>An attribute the world-grid package gives the parent of the rooms a map lends.</summary>
	private static string CellAttribute(string name)
	{
		var package = File.ReadAllText(Path.Join(TestPaths.RepositoryRoot, "examples", "packages", "world-grid", "package.yaml"));
		var at = package.IndexOf($"      {name}: |-\n", StringComparison.Ordinal);
		return package[at..].Split('\n')[1].Trim();
	}

	[Test]
	public async Task TheRealitySomeoneLastChoseIsTheOneDrawn()
	{
		var (_, number) = await WildsAsync();
		var seer = await PlayerAsync("normal umbra", "normal");
		await God($"&PREF`PORTAL`MAP`REALITY #{seer.Number}=umbra");

		await Assert.That(await Eval($"mapdraw(,#{number}/1 1,3,3)|[mapinfo(,#{number}/1 1,3,3,,reality)]", seer)).IsEqualTo("SSS\nSMS\nSSS|umbra");
		await Assert.That(await Eval($"worldmap(#{number},reality,,#{seer.Number})", seer)).IsEqualTo("umbra");

		await God($"@reality/rx #{seer.Number}=normal");
		await Assert.That(await Eval($"mapdraw(,#{number}/1 1,3,3)", seer)).IsEqualTo("FFF\nFFF\nFFF").Because("a choice they no longer perceive is passed over");
	}

	[Test]
	public async Task ARoomAPlaceIsLentIsInTheRealitiesOfItsMap()
	{
		var (map, number) = await WildsAsync();
		var room = await Eval($"worldroom({map},1,1)");
		await Assert.That(await Eval($"txlevel({room})")).IsEqualTo("normal umbra");
		await God($"@reality/tx #{number}=umbra");
		await Assert.That(await Eval($"worldroom(#{number},1,1)")).IsEqualTo(room);
		await Assert.That(await Eval($"txlevel({room})")).IsEqualTo("umbra").Because("a room follows its map");
		await God($"@reality/tx #{number}=normal umbra");

		await God($"@world/paint {map}/umbra/9,9=crypt");
		var crypt = await Eval($"worldroom(#{number},9,9)");
		await Assert.That(await Eval($"txlevel({crypt})")).IsEqualTo("umbra").Because("the ordinary map has nothing there");
		await God($"@world/paint {map}/umbra/9,9");
		await Assert.That(await Eval($"worldroom(#{number},9,9)")).IsEqualTo(crypt);
		await Assert.That(await Eval($"txlevel({crypt})")).IsEqualTo("umbra").Because("a room whose place was erased is shown to nobody new");
		await God($"@world/paint {map}/9,9=forest");
		await Assert.That(await Eval($"worldroom(#{number},9,9)")).IsEqualTo(crypt);
		await Assert.That(await Eval($"txlevel({crypt})")).IsEqualTo("normal umbra");
	}

	[Test]
	public async Task TheMapCallsALentRoomWhatItsPlaceIsCalledInTheRealityOnShow()
	{
		var (map, number) = await WildsAsync();
		await God($"@world/place {map}/umbra/1,1=Bridge of Sighs");
		await God($"@world/place {map}/umbra/3,3=Bell tower");
		var lent = await Eval($"worldroom(#{number},1,1)");
		var tower = TestIsolationHelpers.GenerateUniqueName("Tower");
		await God($"@dig {tower}");
		var placed = await Eval($"first(lsearch(all,rooms,{tower}))");
		await God($"@reality/tx {placed}=normal umbra");
		await God($"@zone {placed}={map}");
		await God($"@world/room {map}/3,3={placed}");
		var seer = await Object((await PlayerAsync("normal umbra", "normal umbra")).Number);
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		async Task<string?> Called(string room, string reality) => (await reader.ReadAsync(seer, number, default, asked: reality))
			.Expect<MapDto>().Rooms.FirstOrDefault(drawn => drawn.Id == room)?.Name;

		await Assert.That(await Called(lent, "umbra")).IsEqualTo("Bridge of Sighs");
		await Assert.That(await Called(lent, "normal")).IsEqualTo("Forest (1,1,0)");
		await Assert.That(await Called(placed, "umbra")).IsEqualTo(tower).Because("a room placed there has a name of its own");
	}

	[Test]
	public async Task AnItemStandsInOneRealityAlone()
	{
		var (map, number) = await WildsAsync();
		await God($"@world/data/merge {map}/2,2={{\"render\":{{\"tile\":\"a/b/castle\",\"tile_size\":2}}}}");
		await God($"@world/data/merge {map}/umbra/2,2={{\"render\":{{\"tile\":\"\",\"tile_size\":null}}}}");
		await God($"@world/data/merge {map}/umbra/3,3={{\"render\":{{\"tile\":\"a/b/ruin\",\"tile_size\":1}}}}");
		var god = await Object(1);
		async Task<string[]> Items(string reality) => [.. (await Factory.Services.GetServices<IWorldMapSource>().OfType<IWorldMapRealitySource>().First()
			.CellsAsync(god, await Object(number), new(0, 2, 2, 3, 3), reality, [], CancellationToken.None)).Cells.Where(cell => cell.Tile is not null)
			.Select(cell => $"{cell.X},{cell.Y} {cell.Tile} {cell.TileSize}")];

		await Assert.That(await Items("normal")).IsEquivalentTo(["2,2 a/b/castle 2"]);
		await Assert.That(await Items("umbra")).IsEquivalentTo(["3,3 a/b/ruin 1"]).Because("an empty picture takes the ordinary one away");
	}

	[Test]
	public async Task AWayIsLockedForOneRealityAndPutBack()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Roads");
		await God($"@create {map}");
		await God($"@world/create {map}=graph");
		await God($"@reality/tx {await Eval($"num({map})")}=normal umbra");
		await God($"@world/paint {map}/0,0:1,0=town");
		await God($"@world/link {map}/0,0=1,0,Old Road;road");
		await God($"@world/wall {map}/0,0/road=wall,Fallen stones.");
		await God($"@world/wall {map}/umbra/0,0/road=open");
		await Assert.That(await Eval($"worldway({map},0,0,0,road)/[worldway({map}/umbra,0,0,0,road)]")).IsEqualTo("wall/open");

		await Assert.That(await God($"@world/wall {map}/umbra/0,0/road=", "way")).Contains("The way Old Road out of 0,0,0 in umbra is as it ordinarily is.");
		await Assert.That(await Eval($"worldway({map}/umbra,0,0,0,road,state reason,,|)")).IsEqualTo("wall|Fallen stones.");
		await God($"@world/wall {map}/umbra/0,0/road=open");
		await God($"@world/lock {map}/umbra/0,0/road=");
		await Assert.That(await Eval($"worldway({map}/umbra,0,0,0,road)")).IsEqualTo("wall");
	}

	[Test]
	public async Task ALegendDescriptionOfNoneLeavesTheTerrainsLabel()
	{
		var (map, number) = await WildsAsync();
		var parent = TestIsolationHelpers.GenerateUniqueName("CellParent");
		await God($"@create {parent}");
		await God($"&DESCRIBE {parent}={CellAttribute("DESCRIBE")}");
		await God($"&MAP`CELLPARENT {map}={await Eval($"num({parent})")}");
		await God($"&MAP`LEGEND`FOREST`DESC {map}=Tall pines.");
		var room = await Eval($"worldroom(#{number},0,0)");
		await God($"@set {room}=visual");
		var seer = await PlayerAsync("normal umbra", "normal umbra");
		await God($"&PREF`PORTAL`MAP`REALITY #{seer.Number}=umbra");
		Task<string> Described() => Eval($"u({room}/DESCRIBE)", seer);

		await Assert.That(await Described()).IsEqualTo("Tall pines.");
		await God($"&MAP`REALITY`UMBRA`LEGEND`FOREST`DESC {map}=Pale trunks.");
		await Assert.That(await Described()).IsEqualTo("Pale trunks.");
		await God($"&MAP`REALITY`UMBRA`LEGEND`FOREST`DESC {map}=none");
		await Assert.That(await Described()).IsEqualTo("Spirit wood.");
	}

	[Test]
	public async Task ALevelIsTitledAsTheRealityOnShowCallsIt()
	{
		var (map, _) = await WildsAsync();
		var holder = TestIsolationHelpers.GenerateUniqueName("MapCommand");
		await God($"@create {holder}");
		var package = File.ReadAllText(Path.Join(TestPaths.RepositoryRoot, "examples", "packages", "world-map", "package.yaml"));
		var title = package[package.IndexOf("      FUN`TITLE:\n", StringComparison.Ordinal)..].Split('\n')[2].Trim();
		await God($"&FUN`TITLE {holder}={title}");
		await God($"&MAP`LEVEL`1 {map}=Upper floor");
		Task<string> Title(string shown) => Eval($"u({holder}/FUN`TITLE,num({map}),1,,{shown})");

		await Assert.That(await Title("umbra")).IsEqualTo($"{map} · Upper floor");
		await God($"&MAP`REALITY`UMBRA`LEVEL`1 {map}=Canopy");
		await Assert.That(await Title("umbra") + "/" + await Title("normal")).IsEqualTo($"{map} · Canopy/{map} · Upper floor");
		await God($"&MAP`REALITY`UMBRA`LEVEL`1 {map}=none");
		await Assert.That(await Title("umbra")).IsEqualTo($"{map} · Level 1");
	}

	[Test]
	public async Task ARealityThereIsNotIsToldApartFromABadPlace()
	{
		var (map, number) = await WildsAsync();
		var room = await Eval($"worldroom(#{number},1,1)");

		await Assert.That(await Eval($"mapdraw(,{room}/shadow)/[mapdraw(,{map}/shadow/1 1)]")).IsEqualTo("#-1 NO SUCH REALITY/#-1 NO SUCH REALITY");
		await Assert.That(await Eval($"mapdraw(,{map}/1 x)")).IsEqualTo("#-1 BAD PLACE");
		await Assert.That(await God($"think worldmap({map},realities,,Nobody{map})", "can't see")).IsNotEmpty().Because("a lookup that finds no one says so");
	}

	[Test]
	public async Task NothingOfRealitiesIsDrawnWhileRealityIsOff()
	{
		var (map, number) = await WildsAsync();
		var both = await PlayerAsync("normal umbra", "normal umbra");
		await God("@reality/disable");

		await Assert.That(await Eval($"worldcell({map}/umbra,1,1)")).IsEqualTo("#-1 NO SUCH REALITY").Because("nor for someone who may examine the map");
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		var read = (await reader.ReadAsync(await Object(both.Number), number, default, asked: "umbra")).Expect<MapDto>();
		await Assert.That((read.Reality, read.Realities.Count, read.Legend.Single(entry => entry.Type == "forest").Label)).IsEqualTo((null, 0, "Forest"));
		await Assert.That(await Eval($"worldway({map},2,2,0,n,state,#{both.Number})")).IsEqualTo("wall");
	}
}
