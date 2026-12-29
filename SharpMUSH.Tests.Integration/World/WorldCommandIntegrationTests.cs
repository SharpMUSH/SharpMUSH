using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.World;

/// <summary>
/// The World plugin loaded into a real server: <c>@world</c> makes an object a world map and paints, walls, names and
/// fills in its places, and the <c>world…</c> functions read them back.
/// </summary>
[NotInParallel]
public class WorldCommandIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	private async Task<string> Eval(string expression) =>
		(await FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	/// <summary>
	/// Runs a command as God and answers what God was told meanwhile that mentions <paramref name="match"/>. Output of an
	/// earlier command can still arrive in that window, so callers look for their line rather than count them.
	/// </summary>
	private async Task<string[]> God(string command, string match)
	{
		var god = ConnectionService.Get(1)!.Ref!.Value;
		await WebAppFactoryArg.QueueBarrierAsync();
		var before = Notifications.CountFor(god);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return [.. Notifications.For(god).Skip(before).Where(line => line.Contains(match, StringComparison.Ordinal))];
	}

	[Test]
	public async Task ADungeonIsMadeAndTheSameSeedMakesItAgain()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Dungeon");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await Assert.That(await God($"@world/make/dungeon {map}=30x20,rooms 0", "rooms")).IsNotEmpty().Because("the setting is refused with a reason");
		await Assert.That(await Eval($"worldrows({map},0,19,0,30,20)")).IsEmpty().Or.DoesNotContain("floor");

		var made = await God($"@world/make/dungeon {map}=30x20,crypt,rooms 8,secrets 1,seed 7", "Made a crypt");
		await Assert.That(made).HasSingleItem();
		await Assert.That(made[0]).Contains("from 0,0,0 to 29,19,0").And.Contains("Seed 7");
		var rows = await Eval($"worldrows({map},0,19,0,30,20)");
		await Assert.That(rows.Split('|')[1].Split('/').Length).IsEqualTo(20);
		await Assert.That(await God($"@world/make/dungeon {map}=30x20", "painted already")).IsNotEmpty();

		await God($"@world/make/dungeon {map}/0,0=30x20,crypt,rooms 8,secrets 1,seed 7", "Made a crypt");
		await Assert.That(await Eval($"worldrows({map},0,19,0,30,20)")).IsEqualTo(rows);
	}

	[Test]
	public async Task ADoorLetsEveryoneThroughAndASecretDoorIsAWall()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Doors");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:3,3=floor", "places");
		await Assert.That(await God($"@world/wall {map}/1,1/n=door", "1,1,0")).Contains("The north side of 1,1,0 is now a door.");
		await God($"@world/wall {map}/1,1/e=secret", "1,1,0");

		await Assert.That(await Eval($"match(none closed,worldway({map},1,1,0,n))")).IsEqualTo("0");
		await Assert.That(await Eval($"worldway({map},1,1,0,e)")).IsEqualTo("wall");
		await Assert.That(await Eval($"worldcell({map},1,1,0,walls)")).Contains("n:door").And.Contains("e:secret");
		await God($"@world/wall {map}/1,1/n=lock", "1,1,0");
		await Assert.That(await Eval($"worldcell({map},1,1,0,walls)")).Contains("n:lock").Because("a lock without a key lets nobody through");
	}

	[Test]
	public async Task RowsOfPlacesArePaintedAtOnceAndReadBackTheSame()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Rows");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:9,9=forest", "places");
		const string rows = "g:grass w:water|3g2w/4gw/2-.g-";
		await Assert.That(await God($"@world/paint/rows {map}/-2,4={rows}", "places")).Contains("Painted 14 places.");
		await Assert.That(await Eval($"worldrow({map},-3,4,0,8)/[worldrow({map},-2,2,0,6)]")).IsEqualTo("|grass|grass|grass|water|water|forest|forest/||forest|grass||forest");
		await Assert.That(await Eval($"worldrows({map},-2,4,0,5,3)")).IsEqualTo("f:forest g:grass w:water|3g2w/4gw/2-fg-");
		await Assert.That(await Eval($"worldmap({map},box)")).IsEqualTo("-2 0 9 9");

		// The result of worldrows() can be painted on another map by using the function in the command.
		await God($"@world/paint/rows {map}/20,20=[worldrows({map},-2,4,0,5,3)]", "places");
		await Assert.That(await Eval($"strmatch(worldrows({map},20,20,0,5,3),worldrows({map},-2,4,0,5,3))")).IsEqualTo("1");

		foreach (var (wrong, told) in ((string, string)[])[
			("3g", "Give the terrain types, a |, and then the rows"), ("g=grass|g", "I don't understand 'g=grass'"), ("g:Two|g", "'Two' can't be a terrain type"), ("g:grass g:sand|g", "The letter g stands for two things"),
			("g:grass|3x", "letter x, but no type has that letter"), ("g:grass|999999g", "at most 262144 places at once")])
			await Assert.That(string.Join("\n", await God($"@world/paint/rows {map}/0,0={wrong}", told))).Contains(told);
		await Assert.That(await Eval($"worldrows({map},0,0,0,0,5)/[worldrows({map},x,0,0,1,1)]")).IsEqualTo("#-1 BAD WIDTH/#-1 BAD PLACE");
	}

	[Test]
	public async Task DetailsArePaintedOverManyPlacesAndReadBackTheSame()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Details");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:9,9=forest", "places");
		await God($"&MAP`LEGEND`FOREST`HEIGHT {map}=1", map);

		await Assert.That(await God($"@world/paint/height {map}/2,2:4,4=3", "height")).Contains("Set the height of 9 places.");
		await Assert.That(await God($"@world/paint/decor {map}/0,0:9,1=none", "decoration")).Contains("Set the decoration of 20 places.");
		await Assert.That(await God($"@world/paint/tile {map}/3,3=tiles-scifi/frontier/wreck on sand*2", "picture")).Contains("Set the picture of 1 place.");
		await Assert.That(await God($"@world/paint/ground {map}/3,3=water", "ground")).Contains("Set the ground of 1 place.");
		await Assert.That(await Eval($"worldcell({map},3,3,,height tile ground decor)/[worldcell({map},0,0,,height tile ground decor)]"))
			.IsEqualTo("3|tiles-scifi/frontier/wreck on sand*2|water|all/1|||none");
		var described = string.Join("\n", await God($"@world {map}/3,3", ": "));
		await Assert.That(described).Contains("Height: 3").And.Contains("Picture: tiles-scifi/frontier/wreck on sand*2").And.Contains("Ground: water");

		await Assert.That(await God($"@world/paint/height/rows {map}/0,9=a:1 b:2|2a2b/.3b/4-", "height")).Contains("Set the height of 11 places.");
		await Assert.That(await Eval($"worldrows({map},0,9,0,4,2,height)")).IsEqualTo("a:1 b:2|2a2b/-3b");
		await God($"@world/paint/tile/rows {map}/20,20=[worldrows({map},2,4,0,3,3,tile)]", "picture");
		await Assert.That(await Eval($"strmatch(worldrows({map},20,20,0,3,3,tile),worldrows({map},2,4,0,3,3,tile))")).IsEqualTo("1");
		await Assert.That(await God($"@world/paint/height {map}/2,2:4,4=", "height")).Contains("Removed the height setting of 9 places.");
		await Assert.That(await Eval($"worldcell({map},3,3,,height)/[worldrows({map},0,0,0,1,1,weather)]")).IsEqualTo("1/#-1 BAD FIELD");

		foreach (var (wrong, told) in ((string, string)[])[
			("height {0}/0,0=tall", "'tall' is not a height."), ("tile {0}/0,0=grass", "'grass' is not the name of a picture."), ("ground {0}/0,0=deep water", "'deep water' can't be a ground."),
			("decor {0}/0,0=some", "'some' is not a choice for decoration."), ("height/decor {0}/0,0=1", "Paint one kind of detail at a time"), ("height/rows {0}/0,0=3", "Give the values, each with a letter"),
			("height {0}=3", "Which places?")])
			await Assert.That(string.Join("\n", await God($"@world/paint/{string.Format(wrong, map)}", told))).Contains(told);
	}

	[Test]
	public async Task AWorldMapIsPaintedWalledNamedAndReadBack()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Wilds");
		await God($"@create {map}", map);

		var created = await God($"@world/create {map}", map);
		await Assert.That(created).Contains($"{map} is now a world map.");
		await Assert.That(created).DoesNotContain($"{map} is already a world map.");
		await Assert.That(await Eval($"get({map}/MAP`KIND)")).IsEqualTo("coordinates");
		await Assert.That(await God($"@world/create {map}", map)).Contains($"{map} is already a world map.");

		await Assert.That(await God($"@world/paint {map}/0,0:9,9=forest", "places")).Contains("Painted 100 places as forest.");
		await God($"&MAP`LEGEND`FOREST`LABEL {map}=Old forest", map);
		await Assert.That(await Eval($"worldcell({map},4,4)/[worldcell({map},4,4,,label)]/[worldcell({map},10,4)]"))
			.IsEqualTo("forest/Old forest/");

		await Assert.That(await God($"@world/wall {map}/4,4/n=wall,A fallen oak blocks the path.", "4,4,0"))
			.Contains("The north side of 4,4,0 is now a wall.");
		await Assert.That(await Eval($"worldway({map},4,4,0,n)/[worldway({map},4,4,0,n,reason)]/[worldway({map},4,5,0,s)]/[worldway({map},4,4,0,ne,to)]"))
			.IsEqualTo("wall/A fallen oak blocks the path./wall/5,5,0");

		await Assert.That(await God($"@world/lock {map}/5,5/e=me", "5,5,0")).Contains("The east side of 5,5,0 is now locked.");
		await Assert.That(await Eval($"worldway({map},5,5,0,e)/[worldway({map},5,5,0,e,state,me)]/[worldway({map},6,5,0,w,state,me)]"))
			.IsEqualTo("lock/open/open");
		await Assert.That(string.Join("\n", await God($"@world {map}/5,5", "East"))).Contains("East: lock, key #1");
		await Assert.That(string.Join("\n", await God($"@world/lock {map}/5,5/e=NoSuchKeyholder", "key")))
			.Contains("I don't understand that key: I can't find a unique object matching NoSuchKeyholder.");
		await Assert.That(await God($"@world/lock {map}/5,5/e", "5,5,0")).Contains("The east side of 5,5,0 is now open.");
		await Assert.That(await Eval($"worldway({map},5,5,0,e)")).IsEqualTo("open");

		await Assert.That(await God($"@world/place {map}/4,4=Old Oak", "4,4,0")).Contains("Named 4,4,0 Old Oak.");
		await Assert.That(await Eval($"worldcell({map},4,4,,name)")).IsEqualTo("Old Oak");

		await Assert.That(await God($$$"""@world/data {{{map}}}/4,4={"render":{"icon":"T"},"info":{"Danger":"Low"}}""", "4,4,0"))
			.Contains("Set the data of 4,4,0.");
		await God($$$"""@world/data/merge {{{map}}}/4,4={"info":null,"note":"[add(1,1)]"}""", "4,4,0");
		await Assert.That(await Eval($"worldcell({map},4,4,,data)")).IsEqualTo("""{"render":{"icon":"T"},"note":"[add(1,1)]"}""");

		await Assert.That(await Eval($"worlddraw({map},1,1,0,1,@)")).IsEqualTo("OOO\nO@O\nOOO");
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1)")).IsEqualTo(" OO\n OO\n   ");
		await Assert.That(await Eval($"worldcell(me,0,0)")).IsEqualTo("#-1 NOT A WORLD MAP");
		await Assert.That(await Eval($"mapdraw(,{map}/1 1,3,3,,@)|[mapinfo(,{map}/1 1,3,3,,kind)]")).IsEqualTo("OOO\nO@O\nOOO|places").Because("mapdraw() draws a world map's places as worlddraw() does");

		// The World map reads the same places through the plugin's map source.
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var number = int.Parse((await Eval($"num({map})")).TrimStart('#'));
		var stored = (await mediator.Send(new GetObjectNodeQuery(new DBRef(number)))).Expect<AnySharpObject>();
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var source = WebAppFactoryArg.Services.GetServices<IWorldMapSource>().Single();
		var space = (await source.SpaceAsync(stored, CancellationToken.None)).Expect<MapSpaceDto>();
		await Assert.That((space.Kind, space.Left, space.Bottom, space.Right, space.Top)).IsEqualTo((MapSpaces.Square, 0, 0, 9, 9));
		await Assert.That(space.Levels).IsEquivalentTo([0]);
		var window = await source.CellsAsync(god, stored, new MapWindow(0, 3, 3, 5, 5), CancellationToken.None);
		await Assert.That(window.Cells.Count).IsEqualTo(9);
		var oak = window.Cells.Single(cell => cell is { X: 4, Y: 4 });
		await Assert.That((oak.Type, oak.Name, oak.Icon)).IsEqualTo(("forest", (string?)"Old Oak", (string?)"T"));
		await Assert.That(window.Walls.Select(wall => (wall.X, wall.Y, wall.Side, wall.Kind, wall.Reason)))
			.IsEquivalentTo([(4, 4, "n", MapWallKinds.Wall, (string?)"A fallen oak blocks the path.")]);
	}

	[Test]
	public async Task WoodsWallsAndHighGroundDecideWhatIsSeen()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Vale");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:8,2=grass", "Painted");
		await God($"@world/paint {map}/4,0:4,2=wood", "Painted");
		await God($"@world/wall {map}/1,1/e=wall,A garden wall.", "1,1,0");
		await Assert.That(await Eval($"worldline({map},2 1,6 1)/[worldline({map},0 1,2 1)]")).IsEqualTo("1/0");

		await God($"&MAP`LEGEND`WOOD`SIGHT {map}=near", map);
		await Assert.That(await Eval($"worldline({map},2 1,6 1,clear stop distance)")).IsEqualTo("0|4,1,0|4");
		await Assert.That(await Eval($"worldline({map},6 1,2 1,places)")).IsEqualTo("5,1,0 4,1,0 3,1,0 2,1,0");
		await Assert.That(await Eval($"worldsight({map},2 1,2,x y,%b,/)")).IsEqualTo("1/2 2/2 3/2 4/2 2/1 3/1 4/1 1/0 2/0 3/0 4/0").Because("one looks past the ends of the wall");
		await Assert.That(await Eval($"worldsight({map},2 1,1,json coords type)")).Contains("""{"coords":"2,2,0","type":"grass"}""");

		await God($"@world/paint {map}/2,2=tower", "Painted");
		await God($"&MAP`LEGEND`TOWER`HEIGHT {map}=3", map);
		await Assert.That(await Eval($"worldline({map},2 1,6 1)/[worldline({map},2 2,6 2)]/[worldcell({map},2,2,0,sight height)]")).IsEqualTo("0/1/clear|3");

		await God($"@world/data/merge {map}/2,2={{\"render\":{{\"height\":0}}}}", "Set the data");
		await God($"@world/data/merge {map}/2,1={{\"render\":{{\"height\":5}}}}", "Set the data");
		await Assert.That(await Eval($"worldline({map},2 1,6 1)/[worldline({map},2 2,6 2)]/[worldcell({map},2,2,0,height)]/[worldcell({map},2,1,0,height)]")).IsEqualTo("1/0/0/5")
			.Because("a height of the place's own counts in place of its type's");
		await God($"@world/data/merge {map}/2,1={{\"render\":{{\"height\":null}}}}", "Set the data");
		await God($"@world/data/merge {map}/2,2={{\"render\":{{\"height\":null}}}}", "Set the data");
		await Assert.That(await Eval($"worldline({map},2 1,6 1)/[worldcell({map},2,2,0,height)]")).IsEqualTo("0/3");

		await Assert.That(await God($"@world/sight {map}/1,1/e=clear", "see through")).Contains("People can now see through the east side of 1,1,0.");
		await Assert.That(await Eval($"worldline({map},0 1,2 1)/[worldcell({map},2,1,0,panes)]/[worldcell({map},2,1,0,screens)]")).IsEqualTo("1/w:clear/");
		await Assert.That(string.Join('\n', await God($"@world {map}/1,1", "Sight"))).Contains("Sight east: clear");

		var reader = ActivatorUtilities.CreateInstance<SharpMUSH.Implementation.Services.WorldMapReader>(WebAppFactoryArg.Services);
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var number = int.Parse((await Eval($"num({map})")).TrimStart('#'));
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		await God($"&MAP`SIGHT`LOCK {map}=clear", map);
		var drawn = (await reader.ReadAsync(god, number, default)).Expect<MapDto>();
		await Assert.That(drawn.Sight).IsEqualTo(new MapSightRulesDto(null, "clear"));
		await Assert.That(drawn.Legend.Select(entry => (entry.Type, entry.Sight, entry.Height))).IsEquivalentTo([("tower", (string?)null, (int?)3), ("wood", "near", null)]);
		var window = new MapWindow(0, 0, 0, 8, 2);
		await Assert.That((await reader.CellsAsync(god, number, window, default)).Expect<MapCellsDto>().Panes).IsEquivalentTo([new MapPaneDto(1, 1, "e", "clear")]);

		var player = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, mediator, "Watcher");
		var watcher = (await mediator.Send(new GetObjectNodeQuery(new DBRef(player.Number)))).Expect<AnySharpObject>();
		await Assert.That((await reader.ReadAsync(watcher, number, default)).Expect<MapDto>().Sight).IsNull();
		await Assert.That((await reader.CellsAsync(watcher, number, window, default)).Expect<MapCellsDto>().Panes).IsEmpty().Because("a player learns what a side does by looking");

		await Assert.That(await Eval($"worldline({map},0 0,200 0)/[worldsight({map},0 0,99)]/[worldsight({map},nowhere)]")).IsEqualTo("#-1 TOO FAR/#-1 BAD RADIUS/#-1 BAD PLACE");
		await Assert.That(await God($"@world/sight {map}/1,1/e=dim", "own setting")).Contains("Give clear or blocked after =, or nothing there to use the map's own setting.");
	}

	[Test]
	public async Task TheSidesOfABoxOfPlacesAreSetAtOnce()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Fort");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:9,9=grass", "Painted");

		await Assert.That(await God($"@world/wall {map}/2,4:6,4/n=wall,A palisade.", "north sides")).Contains("The north sides of 5 places are now walls.");
		await Assert.That(await Eval($"worldway({map},4,5,0,s,reason)")).IsEqualTo("A palisade.");
		await Assert.That(await Eval($"iter(2 3 4 5 6,strmatch(worldway({map},##,4,0,n),wall))")).IsEqualTo("1 1 1 1 1");
		await Assert.That(await Eval($"iter(1 7,strmatch(worldway({map},##,4,0,n),wall))")).IsEqualTo("0 0");

		await Assert.That(await God($"@world/sight {map}/6,4:3,4,/n=clear", "corner")).Contains("3,4, is not a corner: give it as <x2>,<y2>.");
		await Assert.That(await God($"@world/sight {map}/6,4:3,4/n=clear", "see through")).Contains("People can now see through the north sides of 4 places.");
		await Assert.That(await Eval($"worldline({map},4 3,4 6)/[worldline({map},2 4,2 5)]")).IsEqualTo("1/0");
		await Assert.That(await God($"@world/lock {map}/3,4:4,4/n=#TRUE", "north sides")).Contains("The north sides of 2 places are now locked.");
		await Assert.That(await God($"@world/lock {map}/3,4:4,4/n=", "north sides")).Contains("The north sides of 2 places are now open.");
		await Assert.That(await Eval($"iter(2 3 4 5,strmatch(worldway({map},##,4,0,n),wall))")).IsEqualTo("1 0 0 1");

		await Assert.That(await God($"@world/wall {map}/0,0:99,99/n=wall", "at once")).Contains("That is 10000 places, more than 4096 at once; set their sides in parts.");
		await Assert.That(await God($"@world/wall {map}/x:3,4/n=wall", "Which places")).Contains("Which places? Give them as <map>/<x>,<y>[,<z>][:<x2>,<y2>].");
		await Assert.That(await God($"@world/place {map}/1,1:3,3=Fort", "is not a place")).Contains("1,1:3,3 is not a place: give it as <x>,<y> or <x>,<y>,<z>.");
	}

	[Test]
	public async Task ARowAndAWindowOfPlacesAreReadAtOnce()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Hill");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:6,4=grass", "places");
		await God($"@world/paint {map}/2,1,1:5,3=rock", "places");
		await God($"@world/paint {map}/3,2,2:4,2=rock", "places");
		await God($"&MAP`LEGEND`GRASS`LABEL {map}=Long grass", map);
		await God($"&MAP`LEGEND`GRASS`TONE {map}=green", map);
		await God($"&MAP`LEGEND`GRASS`ICON {map}=meadow", map);
		await God($"&MAP`LEGEND`ROCK`CLOSED {map}=Too steep.", map);
		await God($"@world/place {map}/1,0=Old Oak", "1,0,0");
		await God($$$"""@world/data {{{map}}}/1,0={"render":{"icon":"tree","tone":"Red","image":"/oak.png"}}""", "1,0,0");

		// A place with nothing painted keeps its position.
		await Assert.That(await Eval($"worldrow({map},-1,0,,3)")).IsEqualTo("|grass|grass");
		await Assert.That(await Eval($"worldrow({map},5,0,0,4,char,)X")).IsEqualTo("LL  X");
		await Assert.That(await Eval($"worldrow({map},0,0,0,2,label)/[worldrow({map},0,0,0,2,name)]/[worldrow({map},0,0,0,2,icon)]"))
			.IsEqualTo("Long grass|Long grass/|Old Oak/meadow|tree");
		await Assert.That(await Eval($"worldrow({map},0,0,0,2,tone)/[worldrow({map},0,0,0,2,image)]/[worldrow({map},1,1,1,2,closed)]/[worldrow({map},2,1,1,1,reason)]"))
			.IsEqualTo("green|red/|/oak.png/|1/Too steep.");
		await Assert.That(await Eval($"worldrow({map},0,0,0,2,room)")).IsEqualTo("|").Because("reading the room lends none");
		await Assert.That(await Eval($"worldcell({map},1,0,0,icon)/[worldcell({map},1,0,0,char)]/[worldcell({map},9,9,0,closed)]")).IsEqualTo("tree/L/0");
		await Assert.That(await Eval($"words(unmark(worldrow({map},0,0,0,3,type,%*<|>)),|)/[words(worldrow({map},0,0,0,3,type,%*<|>),%*<|>)]"))
			.IsEqualTo("3/3").Because("a marked separator stays marked");

		// A range of levels, in either order, is seen from above.
		await Assert.That(await Eval($"iter(4 3 2 1 0,worldrow({map},0,%i0,0:2,7,level,),,/)")).IsEqualTo("0000000/0011110/0012210/0011110/0000000");
		await Assert.That(await Eval($"worldrow({map},1,2,2:0,3)/[worldrow({map},1,2,1:9,3)]")).IsEqualTo("grass|rock|rock/|rock|rock");
		await Assert.That(await Eval($"worlddraw({map},2,2,0:2,1)")).IsEqualTo("LRR\nLRR\nLRR");
		await Assert.That(await Eval($"worlddraw({map},6,4,0,1,@,type)")).IsEqualTo("||\ngrass|@|\ngrass|grass|");
		await Assert.That(await Eval($"elements(worlddraw({map},6,4,0,1,,type,%r),7,%r)")).IsEqualTo("grass");

		// Walls are told from either side, across tiles and levels.
		await God($"@world/wall {map}/0,0/e=wall", "0,0,0");
		await God($"@world/wall {map}/1,0/n=oneway", "1,0,0");
		await God($"@world/wall {map}/1,0/w=lock", "1,0,0");
		await God($"@world/wall {map}/3,2,2/d=wall", "3,2,2");
		await Assert.That(await Eval($"worldrow({map},0,0,0,3,walls)")).IsEqualTo("e:lock|n:oneway w:lock|");
		await Assert.That(await Eval($"worldcell({map},1,1,0,walls)/[worldcell({map},3,2,1,walls)]/[worldrow({map},3,2,0:2,1,walls)]")).IsEqualTo("s:wall/u:wall/d:wall");

		await Assert.That(await Eval($"worldrow({map},0,0,0,0)/[worldrow({map},0,0,0,101)]/[worldrow({map},0,0,0,x)]")).IsEqualTo("#-1 BAD WIDTH/#-1 BAD WIDTH/#-1 BAD WIDTH");
		await Assert.That(await Eval($"worldrow({map},0,0,0:100,1)/[worldrow({map},0,0,1:2:3,1)]/[worlddraw({map},0,0,x)]/[worlddraw({map},1,lit(2,5))]")).IsEqualTo("#-1 BAD LEVELS/#-1 BAD LEVELS/#-1 BAD PLACE/#-1 BAD PLACE");
		await Assert.That(await Eval($"worldrow({map},0,0,0,1,type size)/[worlddraw({map},0,0,0,1,,json size)]/[worldrow({map},x,0,0,1)]")).IsEqualTo("#-1 BAD FIELD/#-1 BAD FIELD/#-1 BAD PLACE");
		// A place keeps its name while nothing is painted there, and an unpainted one has no room to tell of.
		await God($"@world/place {map}/20,20=Camp", "20,20,0");
		await Assert.That(await Eval($"worldcell({map},20,20,0,name)/[worldrow({map},20,20,0,1,name)]")).IsEqualTo("Camp/");
		await God($"@dig {map}Inn", map);
		var inn = await Eval($"num(search(name={map}Inn))");
		await God($"@world/room {map}/6,4={inn}", map);
		await Assert.That(await Eval($"worldcell({map},6,4,0,permanent)/[worldcell({map},6,4,0,room)]")).IsEqualTo($"1/{inn}");
		// A room that stands on a place is drawn among the places, unless the rooms are asked for.
		await Assert.That(await Eval($"mapdraw(,{inn},3,3,,@)")).IsEqualTo("LL@\nLLL\nLLL").Because("the edge of the map is the edge of the drawing");
		await Assert.That(await Eval($"mapdraw(,{map}/%q<nowhere>)")).IsEqualTo("#-1 BAD PLACE");
		await Assert.That(await Eval($"mapdraw(,{inn},9,9,coordinates,@)|[mapinfo(,{inn},9,9,coordinates,kind)]")).IsEqualTo("[@]|coordinates");
		await Assert.That(await Eval($"mapdraw(,{inn},9,9,compass,@)|[mapinfo(,{inn},9,9,compass,kind)]")).IsEqualTo("[@]|compass");
		// Coordinates of its own place its room, not its place.
		await God($"&MAP`COORDS`X {inn}=0", inn);
		await Assert.That(await Eval($"mapdraw(,{inn},3,3,,@)")).IsEqualTo("LL@\nLLL\nLLL");
		// An unpublished map, one with no kind, is drawn by its places for who may examine it, once they are asked for.
		await God($"&MAP`KIND {map}", map);
		await Assert.That(await Eval($"mapdraw(,{inn},3,3,,@)")).IsEqualTo("#-1 NOT ON A MAP");
		await Assert.That(await Eval($"mapdraw(,{inn},3,3,places,@)|[mapinfo(,{inn},3,3,places,kind)]")).IsEqualTo("LL@\nLLL\nLLL|places");
		await God($"&MAP`KIND {map}=coordinates", map);
		await Assert.That(await Eval($"mapinfo(,{map}/6 4,3,3,,json rooms)")).Contains($"\"x\":6,\"y\":4,\"type\":\"grass\",\"room\":\"{inn}\"");
		await God($"@world/paint {map}/6,4=", "Erased");
		await Assert.That(await Eval($"worldcell({map},6,4,0,permanent)/[worldcell({map},6,4,0,room)]")).IsEqualTo("0/");
		await Assert.That(await Eval($"worldrow({map},999999,0,0,4)")).IsEqualTo("|||").Because("nothing is stored past reach");
	}

	[Test]
	public async Task SeveralFieldsAreReadAtOnceWithAnyDelimiters()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Isle");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:1,1=grass", "places");
		await God($"@world/paint {map}/1,1,2=rock", "1,1,2");
		await God($"@world/place {map}/0,0=Camp", "0,0,0");
		await God($"@world/wall {map}/0,0/n=wall", "0,0,0");
		await God($"@world/wall {map}/0,0/e=lock", "0,0,0");

		await Assert.That(await Eval($"worldrow({map},0,1,0:2,3,type level)")).IsEqualTo("grass^0|rock^2|");
		await Assert.That(await Eval($"worldrow({map},0,1,0:2,3,TYPE  x y level,/,:)")).IsEqualTo("grass:0:1:0/rock:1:1:2/");
		await Assert.That(await Eval($"worlddraw({map},0,0,0:2,1,@,type level,/,;,:)")).IsEqualTo("/grass:0/rock:2;/@/grass:0;//");
		await Assert.That(await Eval($"worlddraw({map},0,0,0:2,1,,type,%b,;)")).IsEqualTo(" grass rock; grass grass;  ");
		await Assert.That(await Eval($"worldcell({map},0,0,0,name type walls)/[worldcell({map},0,0,0,name type,,)]/[worldcell({map},0,0,0,name type,~)]"))
			.IsEqualTo("Camp|grass|n:wall e:lock/#-1 FUNCTION (WORLDCELL) EXPECTS BETWEEN 3 AND 6 ARGUMENTS BUT GOT 7/Camp~grass");
		await Assert.That(await Eval($"worldcell({map},0,0,0,walls,%,)/[worldcell({map},0,0,0,ways,~)]")).IsEqualTo("n:wall,e:lock/n~e~s~w~ne~nw~se~sw~u~d");
		await Assert.That(await Eval($"worldmap({map},space levels box)/[worldmap({map},levels,~)]/[worldmap({map},space box,~)]"))
			.IsEqualTo("square|0 2|0 0 1 1/0~2/square~0 0 1 1");
		await Assert.That(await Eval($"worldway({map},0,0,0,n,state to)/[worldway({map},0,0,0,s,state to,,~)]")).IsEqualTo("wall|0,1,0/none~0,-1,0");

		await God($"@dig {map}Inn", map);
		var inn = await Eval($"num(search(name={map}Inn))");
		await Assert.That(await Eval($"worldplace({inn},json)/[worldplace({inn},x y)]")).IsEqualTo("null/");
		await God($"@world/room {map}/1,0={inn}", map);
		await Assert.That(await Eval($"worldplace({inn},x y z permanent,%b)/[worldplace({inn},json coords z permanent)]"))
			.IsEqualTo("""1 0 0 1/{"coords":"1,0,0","z":0,"permanent":true}""");
		await Assert.That(await Eval($"worldrow({map},0,0,0,2,room permanent)")).IsEqualTo($"^0|{inn}^1");
	}

	[Test]
	public async Task PlacesAndMapsAreGivenAsJson()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Chart");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:1,0=grass", "places");
		await God($"&MAP`LEGEND`GRASS`LABEL {map}=\"Long\" gräss", map);
		await God($"@world/place {map}/0,0=Camp", "0,0,0");
		await God($$$"""@world/data {{{map}}}/0,0={"render":{"icon":"tent"},"loot":[1,2]}""", "0,0,0");
		await God($"@world/wall {map}/0,0/n=wall", "0,0,0");
		await God($"@world/place {map}/9,9=Wreck", "9,9,0");

		await Assert.That(await Eval($"worldrow({map},0,0,0,3,json type level walls closed name)")).IsEqualTo(
			"""[{"type":"grass","level":0,"walls":{"n":"wall"},"closed":false,"name":"Camp"},{"type":"grass","level":0,"closed":false},null]""");
		await Assert.That(await Eval($"worldrow({map},1,0,0,1,label json)")).IsEqualTo("""[{"label":"\"Long\" gräss"}]""");
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@,json type)")).IsEqualTo(
			"""[[null,null,null],[null,{"type":"grass","mark":"@"},{"type":"grass"}],[null,null,null]]""");
		await Assert.That(await Eval($"worlddraw({map},9,9,0,0,@,json)")).IsEqualTo("""[[{"mark":"@"}]]""");
		await Assert.That(await Eval($"worldcell({map},0,0,0,json data ways)")).IsEqualTo(
			"""{"data":{"render":{"icon":"tent"},"loot":[1,2]},"ways":["n","e","s","w","ne","nw","se","sw","u","d"]}""");
		await Assert.That(await Eval($"worldcell({map},9,9,0,json)")).IsEqualTo("""{"name":"Wreck"}""");
		await Assert.That(await Eval($"json_query(json_query(worldcell({map},0,0,0,json),get,icon),unescape)/[json_query(worldcell({map},0,0,0,json),exists,ways)]")).IsEqualTo("tent/0");
		await Assert.That(await Eval($"worldmap({map},json space levels box names)")).IsEqualTo(
			"""{"space":"square","levels":[0],"box":{"left":0,"bottom":0,"right":1,"top":0}}""");
		await Assert.That(await Eval($"worldway({map},0,0,0,n,json)")).IsEqualTo("""{"state":"wall","to":"0,1,0"}""");
	}

	/// <summary>first..last gives each level on its own, in that order, with its own separator between layers.</summary>
	[Test]
	public async Task LevelsAreReadAsLayers()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Keep");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:1,1=grass", "places");
		await God($"@world/paint {map}/1,0,2=rock", "1,0,2");

		await Assert.That(await Eval($"worldrow({map},0,0,0..2,2,char)")).IsEqualTo("G|G\n | \n |R");
		await Assert.That(await Eval($"worldrow({map},0,0,2..0,2,type level,/,:,;)")).IsEqualTo("/rock:2;/;grass:0/grass:0");
		await Assert.That(await Eval($"worldrow({map},0,0,2..0,2,json level)")).IsEqualTo("""[[null,{"level":2}],[null,null],[{"level":0},{"level":0}]]""");
		await Assert.That(await Eval($"worldrow({map},0,0,2..2,2,json level)")).IsEqualTo("""[[null,{"level":2}]]""");
		await Assert.That(await Eval($"worlddraw({map},0,0,0..2,1,@)")).IsEqualTo(" GG\n @G\n   \n\n   \n @ \n   \n\n   \n @R\n   ");
		await Assert.That(await Eval($"worlddraw({map},1,0,2..1,1,,char,,/,,~)")).IsEqualTo("   / R /   ~   /   /   ");
		await Assert.That(await Eval($"worlddraw({map},1,0,0..2,0,@,json type)")).IsEqualTo(
			"""[[[{"type":"grass","mark":"@"}]],[[{"mark":"@"}]],[[{"type":"rock","mark":"@"}]]]""");
		await Assert.That(await Eval($"worldrow({map},0,0,0..100,2)/[worldrow({map},0,0,0..,2)]/[worlddraw({map},0,0,0..11,20,,type)]"))
			.IsEqualTo("#-1 BAD LEVELS/#-1 BAD LEVELS/#-1 BAD LEVELS");
	}

	/// <summary>A window's parts are counted while it is read, so one far over the output ceiling is refused, not built.</summary>
	[Test]
	public async Task AWindowOverTheOutputCeilingIsRefused()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Vast");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:40,40=grass", "places");

		foreach (var call in new[]
		{
			$"worlddraw({map},20,20,0,20,,type,[repeat(x,5000)])",
			$"worlddraw({map},20,20,0,20,,type level,|,%r,[repeat(x,5000)])",
			$"worlddraw({map},20,20,0,20,,type,|,[repeat(x,200000)])",
			$"worldrow({map},0,0,0,40,type,[repeat(x,200000)])",
			$"worldrow({map},0,0,0,40,type level,|,[repeat(x,200000)])",
			$"worldmap({map},ways,[repeat(x,800000)])",
			$"worlddraw({map},0,0,0..99,0,[repeat(x,60000)])",
			$"worlddraw({map},0,0,0..99,0,[repeat(x,60000)],type)",
			$"worlddraw({map},0,0,0..99,0,[repeat(x,60000)],json type)",
		})
			await Assert.That(await Eval($"strlen({call})")).IsEqualTo(ErrorMessages.Returns.OutputTooLarge).Because(call);

		await Assert.That(await Eval($"worldcell({map},0,0,0,[repeat(type%b,18)])")).StartsWith("grass|grass");
		await Assert.That(await Eval($"worldcell({map},0,0,0,[repeat(type%b,30)])")).IsEqualTo("#-1 BAD FIELD");

		// JSON gives a field named twice once, so it counts once.
		await God($"&MAP`LEGEND`GRASS`LABEL {map}={new string('x', 10000)}", map);
		await Assert.That(await Eval($"strlen(worldrow({map},0,0,0,40,json [repeat(label%b,17)]))")).IsEqualTo($"{40 * (10000 + 13) + 1}");
	}

	/// <summary>Data as deep as JSON is read, 64 levels, still fits inside a window's rows.</summary>
	[Test]
	public async Task DeepDataIsGivenAsJson()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Deep");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0=grass", "place");
		var data = $$$"""{"a":{{{new string('[', 63)}}}{{{new string(']', 63)}}}}""";
		await God($"@world/data {map}/0,0={data}", "0,0,0");

		await Assert.That(await Eval($"worlddraw({map},0,0,0,0,,json data)")).IsEqualTo($$$"""[[{"data":{{{data}}}}]]""");
	}

	[Test]
	public async Task AHexWindowIsReadByRowWithItsCornersEmpty()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Moor");
		await God($"@create {map}", map);
		await God($"@world/create {map}=hex", map);
		await God($"@world/paint {map}/-2,-2:2,2=heath", "places");
		await God($"@world/wall {map}/0,0/nw=wall", "0,0,0");
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,,type)")).IsEqualTo("heath|heath|\nheath|heath|heath\n|heath|heath");
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@,char,)")).IsEqualTo("HH \nH@H\n HH");
		await Assert.That(await Eval($"worldcell({map},0,0,0,walls)/[worldrow({map},-1,1,0,2,walls)]")).IsEqualTo("nw:wall/se:wall|");
	}

	[Test]
	public async Task AHiddenPlaceTellsARowOnlyItsTerrain()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Vault");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:2,0=stone", "places");
		await God($"@world/place {map}/1,0=Hoard", "1,0,0");
		await God($$$"""@world/data {{{map}}}/1,0={"render":{"hidden":true,"icon":"gem"}}""", "1,0,0");
		await God($"@world/wall {map}/1,0/w=wall", "1,0,0");
		var mapRef = await Eval($"num({map})");
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var reader = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, mediator, ConnectionService, "Reader");
		var read = $"[worldrow({mapRef},0,0,0,3)]/[worldrow({mapRef},0,0,0,3,name)]/[worldrow({mapRef},0,0,0,3,icon)]/[worldrow({mapRef},0,0,0,3,walls)]";
		await Assert.That(await Eval(read)).IsEqualTo("stone|stone|stone/|Hoard|/|gem|/e:wall|w:wall|");
		await Assert.That(await Eval($"objeval({reader.DbRef},{read})")).IsEqualTo("stone|stone|stone/||/||/||");
		var json = $"worldrow({mapRef},0,0,0,2,json type name icon walls data room permanent)";
		await Assert.That(await Eval($"objeval({reader.DbRef},{json})")).IsEqualTo(
			"""[{"type":"stone","permanent":false},{"type":"stone","permanent":false}]""");
	}

	[Test]
	public async Task APointyHexMapIsWalledDrawnAndReadOnItsSixSides()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Marsh");
		await God($"@create {map}", map);
		await Assert.That(await God($"@world/create {map}=pointy-hex", map)).Contains($"{map} is now a world map.");
		await God($"@world/paint {map}/-2,-2:2,2=grass", "places");
		await Assert.That(await Eval($"worldmap({map})/[worldmap({map},sides)]/[worldmap({map},ways)]"))
			.IsEqualTo("pointy-hex/ne e se sw w nw u d/ne e se sw w nw n s u d");

		await Assert.That(await God($"@world/wall {map}/0,0/w=wall,A dyke.", "0,0,0")).Contains("The west side of 0,0,0 is now a wall.");
		await Assert.That(string.Join("\n", await God($"@world/wall {map}/0,0/n=wall", "sides")))
			.Contains("Which side? A pointy-hex place's sides are ne, e, se, sw, w, nw, u or d");
		await Assert.That(await Eval($"worldway({map},0,0,0,w)/[worldway({map},0,0,0,ne,to)]/[worldway({map},0,0,0,n,to)]"))
			.IsEqualTo("wall/0,1,0/-1,2,0");
		await Assert.That(await Eval($"worldway({map},-1,0,0,e)")).IsEqualTo("wall").Because("the dyke is the same edge seen from the other side");

		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@)")).IsEqualTo(" G G \nG @ G\n G G ");
	}

	[Test]
	public async Task AGraphMapsPlacesAreJoinedOnlyByTheirNamedWays()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Downs");
		await God($"@create {map}", map);
		await Assert.That(await God($"@world/create {map}=graph", map)).Contains($"{map} is now a world map.");
		await God($"@world/paint {map}/0,0=grass", "places");
		await God($"@world/paint {map}/4,2,1=grass", "places");
		await Assert.That(await Eval($"worldmap({map})/[worldmap({map},sides)]/[worldmap({map},ways)]")).IsEqualTo("graph//");

		await Assert.That(await God($"@world/link {map}/0,0=4,2,1,Old Road;road,Back Road;back", "leads"))
			.Contains("Old Road leads from 0,0,0 to 4,2,1, and Back Road from 4,2,1 back.");
		await God($"@world/link {map}/4,2,1=9,9,Nowhere", "leads");
		await Assert.That(await Eval($"worldmap({map},ways)/[worldmap({map},names)]/[worldcell({map},0,0,0,ways)]"))
			.IsEqualTo("back_road nowhere old_road/Back Road;back|Nowhere|Old Road;road/old_road");
		await God($"@world/link {map}/4,2,1=0,0,Old Road;old", "leads");
		await Assert.That(await Eval($"worldmap({map},ways)/[worldmap({map},names)]"))
			.IsEqualTo("back_road nowhere old_road/Back Road;back|Nowhere|Old Road;road;old")
			.Because("one exit walks every way by a name, so it goes by all their names");
		await God($"@world/link {map}/4,2,1/old", "Removed");
		await Assert.That(await Eval($"worldway({map},0,0,0,road)/[worldway({map},0,0,0,OLD ROAD,to)]/[worldway({map},4,2,1,back,to)]"))
			.IsEqualTo("open/4,2,1/0,0,0");
		await Assert.That(await Eval($"worldway({map},0,0,0,n)/[worldway({map},0,0,0,n,to)]/[worldway({map},4,2,1,nowhere)]"))
			.IsEqualTo("none//none").Because("a graph map's places have no sides, and nothing is painted at 9,9");
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@)")).IsEqualTo("   \n @ \n   ");

		await Assert.That(await God($"@world/wall {map}/4,2,1/back=wall,The bridge is out.", "Back Road"))
			.Contains("The way Back Road out of 4,2,1 is now a wall.");
		await Assert.That(await Eval($"worldway({map},4,2,1,back)/[worldway({map},4,2,1,back,reason)]")).IsEqualTo("wall/The bridge is out.");
		await Assert.That(string.Join("\n", await God($"@world/wall {map}/4,2,1/back=oneway", "already")))
			.Contains("A graph map's way leads one way already; link one back to go both ways.");
		await God($"@world/lock {map}/0,0/road=#FALSE", "locked");
		await Assert.That(await Eval($"worldway({map},0,0,0,road)/[worldway({map},0,0,0,road,state,me)]")).IsEqualTo("lock/lock");
		await Assert.That(string.Join("\n", await God($"@world {map}/0,0", "Way"))).Contains("Way Old Road;road: to 4,2,1, lock, key #FALSE");
		await Assert.That(await God($"@world/lock {map}/0,0/road=", "open")).Contains("The way Old Road out of 0,0,0 is now open.");

		// The World map draws each way from the place it leads out of.
		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var stored = (await mediator.Send(new GetObjectNodeQuery(new DBRef(int.Parse((await Eval($"num({map})")).TrimStart('#'))))))
			.Expect<AnySharpObject>();
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var source = WebAppFactoryArg.Services.GetServices<IWorldMapSource>().Single();
		await Assert.That((await source.SpaceAsync(stored, CancellationToken.None)).Expect<MapSpaceDto>().Kind).IsEqualTo(MapSpaces.Graph);
		var window = await source.CellsAsync(god, stored, new MapWindow(1, 0, 0, 9, 9), CancellationToken.None);
		await Assert.That(window.Links.Select(link => (link.X, link.Y, link.Way, link.Names, link.ToX, link.ToY, link.ToZ, link.Kind, link.Reason)))
			.IsEquivalentTo([
				(4, 2, "back_road", "Back Road;back", 0, 0, 0, (string?)MapWallKinds.Wall, (string?)"The bridge is out."),
				(4, 2, "nowhere", "Nowhere", 9, 9, 0, null, null),
			]);
		await Assert.That(window.Walls).IsEmpty();

		await Assert.That(await God($"@world/link {map}/0,0/Old Road", "Removed")).Contains("Removed the way Old Road out of 0,0,0.");
		await Assert.That(await Eval($"worldcell({map},0,0,0,ways)/[worldway({map},4,2,1,back,to)]")).IsEqualTo("/0,0,0")
			.Because("the way back stays");
		await Assert.That(string.Join("\n", await God($"@world/wall {map}/0,0/n=wall", "no way"))).Contains("0,0,0 has no way out named n.");
	}

	[Test]
	public async Task AGraphMapsPlacesMoveWithTheirWaysAndTheRoomsOnThem()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Moors");
		await God($"@create {map}", map);
		await God($"@world/create {map}=graph", map);
		await God($"@world/paint {map}/0,0=grass", "places");
		await God($"@world/paint {map}/4,2=grass", "places");
		await God($"@world/link {map}/0,0=4,2,Old Road;road,Back Road;back", "leads");
		var hut = TestIsolationHelpers.GenerateUniqueName("Hut");
		await God($"@dig {hut}", hut);
		var room = await Eval($"num(*{hut})") is ['#', '-', ..] ? await Eval($"lsearch(all,name,{hut})") : await Eval($"num(*{hut})");
		await God($"@world/room {map}/4,2={room}", "4,2,0");

		await Assert.That(await God($"@world/move {map}/4,2=6,3", "Moved")).Contains("Moved 4,2,0 to 6,3,0.");
		await Assert.That(await Eval($"worldway({map},0,0,0,road,to)/[worldway({map},6,3,0,back,to)]/[worldcell({map},4,2,0)]")).IsEqualTo("6,3,0/0,0,0/");
		await Assert.That(await Eval($"get({room}/MAP`PLACE)")).EndsWith("/6,3,0");

		await Assert.That(await God($"@world/move {map}/0,0 6,3=0,5", "Moved")).Contains("Moved 2 places, 0,0,0 to 0,5,0 and the others with it.");
		await Assert.That(await Eval($"worldway({map},0,5,0,road,to)")).IsEqualTo("6,8,0");
		await Assert.That(string.Join("\n", await God($"@world/move {map}/0,5=6,8", "nothing moved"))).Contains("There is a place at 6,8,0 already, so nothing moved.");
		await Assert.That(string.Join("\n", await God($"@world/move {map}/1,1=2,2", "no place"))).Contains("There is no place at 1,1,0.");
		await Assert.That(string.Join("\n", await God($"@world/move {map}/0,5=away", "Move places"))).Contains("where the first of them goes.");
		await Assert.That(string.Join("\n", await God($"@world/move {map}/=0,5", "Move places"))).Contains("where the first of them goes.");
	}

	[Test]
	public async Task AHexMapIsWalledDrawnAndReadOnItsSixSides()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Steppe");
		await God($"@create {map}", map);
		await Assert.That(await God($"@world/create {map}=hex", map)).Contains($"{map} is now a world map.");
		await Assert.That(await God($"@world/create {map}=octagon", "stored")).Contains("octagon maps are not stored; a world map is square, hex, pointy-hex or graph.");
		await Assert.That(string.Join("\n", await God($"@world/link {map}/0,0=1,0,Road", "linked")))
			.Contains("Only a graph map's places are linked; give a side to /wall instead.");
		await God($"@world/paint {map}/-2,-2:2,2=grass", "places");
		await Assert.That(await Eval($"worldmap({map})/[worldmap({map},sides)]/[worldmap({map},ways)]/[worldmap({map},levels)]/[worldmap({map},box)]"))
			.IsEqualTo("hex/n ne se s sw nw u d/n ne se s sw nw e w u d/0/-2 -2 2 2");

		await Assert.That(await God($"@world/wall {map}/0,0/sw=wall,A thorn hedge.", "0,0,0"))
			.Contains("The southwest side of 0,0,0 is now a wall.");
		await Assert.That(string.Join("\n", await God($"@world/wall {map}/0,0/e=wall", "sides")))
			.Contains("Which side? A hex place's sides are n, ne, se, s, sw, nw, u or d");
		await Assert.That(await Eval($"worldway({map},0,0,0,sw)/[worldway({map},-1,0,0,ne,reason)]/[worldway({map},0,0,0,se,to)]/[worldway({map},0,0,0,e,to)]/[worldway({map},0,0,0,x)]"))
			.IsEqualTo("wall/A thorn hedge./1,-1,0/2,-1,0/#-1 BAD DIRECTION");
		await Assert.That(string.Join("\n", await God($"@world {map}/-1,0", "Northeast"))).Contains("Northeast: wall (A thorn hedge.)");

		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@)")).IsEqualTo("  G  \nG   G\n  @  \nG   G\n  G  ");
		// A glyph of two UTF-16 units keeps its place and leaves the others whole.
		await God($"&MAP`LEGEND`GRASS`CHAR {map}=\U0001F33E", map);
		await Assert.That(await Eval($"worlddraw({map},0,0,0,1,@)"))
			.IsEqualTo("  \U0001F33E  \n\U0001F33E   \U0001F33E\n  @  \n\U0001F33E   \U0001F33E\n  \U0001F33E  ");

		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var stored = (await mediator.Send(new GetObjectNodeQuery(new DBRef(int.Parse((await Eval($"num({map})")).TrimStart('#'))))))
			.Expect<AnySharpObject>();
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var source = WebAppFactoryArg.Services.GetServices<IWorldMapSource>().Single();
		await Assert.That((await source.SpaceAsync(stored, CancellationToken.None)).Expect<MapSpaceDto>().Kind).IsEqualTo(MapSpaces.Hex);
		var window = await source.CellsAsync(god, stored, new MapWindow(0, 0, 0, 0, 0), CancellationToken.None);
		await Assert.That(window.Walls.Select(wall => (wall.X, wall.Y, wall.Side, wall.Kind)))
			.IsEquivalentTo([(-1, 0, "ne", MapWallKinds.Wall)]).Because("the hedge is stored on the place to the southwest, which borders the window");
	}

	[Test]
	public async Task APlacesDownSideIsReadFromTheLevelBelow()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Stair");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:2,0=stone", "places");
		await God($"@world/paint {map}/0,0,-1:2,0=stone", "places");
		await God($"@world/wall {map}/0,0/d=wall,Bedrock.", "0,0,0");
		await God($"@world/wall {map}/1,0/d=oneway", "1,0,0");
		await God($"@world/wall {map}/2,0,-1/u=lock,A trapdoor.", "2,0,-1");

		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		var stored = (await mediator.Send(new GetObjectNodeQuery(new DBRef(int.Parse((await Eval($"num({map})")).TrimStart('#'))))))
			.Expect<AnySharpObject>();
		var god = (await mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var source = WebAppFactoryArg.Services.GetServices<IWorldMapSource>().Single();
		async Task<IEnumerable<(int, int, string, string, string?)>> Walls(int level) =>
			(await source.CellsAsync(god, stored, new MapWindow(level, 0, 0, 2, 0), CancellationToken.None))
			.Walls.Select(wall => (wall.X, wall.Y, wall.Side, wall.Kind, wall.Reason));

		await Assert.That(await Walls(0)).IsEquivalentTo([
			(0, 0, "d", MapWallKinds.Wall, (string?)"Bedrock."),
			(1, 0, "d", MapWallKinds.OneWay, (string?)null),
			(2, 0, "d", MapWallKinds.Lock, (string?)"A trapdoor."),
		]);
		await Assert.That(await Walls(-1)).IsEquivalentTo([
			(0, 0, "u", MapWallKinds.Wall, (string?)"Bedrock."),
			(2, 0, "u", MapWallKinds.Lock, (string?)"A trapdoor."),
		]).Because("the way up from below the one-way side is the level above's, as a way down");
	}

	[Test]
	public async Task AHiddenPlaceIsBareTerrainWithoutItsWallsToThoseWhoMayNotExamineTheMap()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Hollow");
		await God($"@create {map}", map);
		await God($"@world/create {map}", map);
		await God($"@world/paint {map}/0,0:4,4=forest", "places");
		await God($"@world/wall {map}/0,0/n=wall,Brambles.", "0,0,0");
		await God($"@world/wall {map}/2,2/n=wall,The hidden glade's hedge.", "2,2,0");
		await God($"@world/wall {map}/2,1/n=wall,Into the glade.", "2,1,0");
		await God($"@world/wall {map}/1,2/e=wall,Beside the glade.", "1,2,0");
		await God($"@world/place {map}/2,2=Glade", "2,2,0");
		await God($$$"""@world/data {{{map}}}/2,2={"render":{"hidden":true,"icon":"tree"}}""", "2,2,0");

		var mediator = WebAppFactoryArg.Services.GetRequiredService<IMediator>();
		async Task<AnySharpObject> Find(DBRef dbref) =>
			(await mediator.Send(new GetObjectNodeQuery(dbref))).Expect<AnySharpObject>();
		var stored = await Find(new DBRef(int.Parse((await Eval($"num({map})")).TrimStart('#'))));
		var god = await Find(new DBRef(1));
		var mortal = await Find(await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, mediator, "Walker"));
		var source = WebAppFactoryArg.Services.GetServices<IWorldMapSource>().Single();
		async Task<IEnumerable<(int, int, string)>> Walls(AnySharpObject viewer, int right) =>
			(await source.CellsAsync(viewer, stored, new MapWindow(0, 0, 0, right, 4), CancellationToken.None))
			.Walls.Select(wall => (wall.X, wall.Y, wall.Side));

		await Assert.That(await Walls(god, 4)).IsEquivalentTo([(0, 0, "n"), (2, 2, "n"), (2, 1, "n"), (1, 2, "e")]);
		await Assert.That(await Walls(mortal, 4)).IsEquivalentTo([(0, 0, "n")]);
		// The glade is past the window's right edge, and the wall leading to it still stays hidden.
		await Assert.That(await Walls(mortal, 1)).IsEquivalentTo([(0, 0, "n")]);

		async Task<MapCellDto> Glade(AnySharpObject viewer) =>
			(await source.CellsAsync(viewer, stored, new MapWindow(0, 0, 0, 4, 4), CancellationToken.None)).Cells.Single(cell => cell is { X: 2, Y: 2 });
		await Assert.That((await Glade(god)).Name).IsEqualTo("Glade");
		var bare = await Glade(mortal);
		await Assert.That((bare.Type, bare.Name, bare.Icon)).IsEqualTo(("forest", (string?)null, (string?)null))
			.Because("the glade is drawn as the forest around it, with nothing of the place itself");
		await Assert.That(await Eval($"worldcell({map},2,2,0,name)")).IsEqualTo("Glade").Because("God may examine the map");
		await Assert.That(await source.HiddenAsync(mortal, stored, 2, 2, 0, CancellationToken.None)).IsTrue();
		await Assert.That(await source.HiddenAsync(god, stored, 2, 2, 0, CancellationToken.None)).IsFalse();
		await Assert.That(await source.HiddenAsync(mortal, stored, 1, 2, 0, CancellationToken.None)).IsFalse();
	}
}
