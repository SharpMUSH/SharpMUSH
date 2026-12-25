using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.World;

/// <summary>
/// A world map that shows characters only what they have seen, on a real server: what walking marks, what is left out for
/// someone who has not been there, and what staff reveal, take away and share.
/// </summary>
[NotInParallel(nameof(RealityWorldFactory))]
public class WorldExploredIntegrationTests
{
	[ClassDataSource<RealityWorldFactory>(Shared = SharedType.PerTestSession)]
	public required RealityWorldFactory Factory { get; init; }

	private T Get<T>() where T : notnull => Factory.Services.GetRequiredService<T>();
	private IConnectionService Connections => Get<IConnectionService>();

	[Before(Test)]
	public async Task SwitchRealityOn()
	{
		foreach (var command in (string[])["@reality/add umbra", "@reality/enable", "@reality/rx #1=normal umbra"]) await God(command);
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

	/// <summary>A map of 9 by 9 forest whose characters see two places far, in the ordinary world and the umbra, with a mire at 8,8.</summary>
	private async Task<(string Name, int Number)> WildsAsync(string space = "square")
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Unknown");
		await God($"@create {map}");
		await God($"@world/create {map}={space}");
		var number = int.Parse((await Eval($"num({map})")).TrimStart('#'));
		await God($"@reality/tx #{number}=normal umbra");
		await God($"@world/paint {map}/0,0:8,8=forest");
		await God($"@world/paint {map}/8,8=mire");
		await God($"&MAP`EXPLORE {map}=2");
		return (map, number);
	}

	private async Task<DBRef> PlayerAsync(string receive = "normal", string transmit = "normal")
	{
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(Factory.Services, Get<IMediator>(), "Explorer");
		await God($"@reality/rx #{player.Number}={receive}");
		await God($"@reality/tx #{player.Number}={transmit}");
		return player;
	}

	private async Task<string> RoomAsync(int map, int x, int y) => await Eval($"worldroom(#{map},{x},{y})");

	private async Task GoAsync(DBRef who, int map, int x, int y) => await God($"@tel #{who.Number}={await RoomAsync(map, x, y)}");

	private async Task<MapCellsDto> CellsAsync(DBRef viewer, int map, string? reality = null)
	{
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		return (await reader.CellsAsync(await Object(viewer.Number), map, new MapWindow(0, 0, 0, 8, 8), default, asked: reality)).Expect<MapCellsDto>();
	}

	private static HashSet<(int, int)> Places(IEnumerable<MapRunDto> runs) =>
		[.. runs.SelectMany(run => Enumerable.Range(run.From, run.To - run.From + 1).Select(x => (x, run.Y)))];

	[Test]
	public async Task ACharacterIsSentOnlyWhatTheyHaveSeen()
	{
		var (map, number) = await WildsAsync();
		var walker = await PlayerAsync();
		await Assert.That((await CellsAsync(walker, number)).Cells).IsEmpty();

		await GoAsync(walker, number, 0, 0);
		var first = await CellsAsync(walker, number);
		await Assert.That(first.Cells.All(cell => cell.X <= 2 && cell.Y <= 2)).IsTrue();
		await Assert.That(first.Cells.Any(cell => (cell.X, cell.Y) == (2, 0))).IsTrue();
		await Assert.That(Places(first.Explored!.Unexplored).Count + first.Cells.Count).IsEqualTo(81);
		await Assert.That(first.Explored.Remembered).IsEmpty();

		await GoAsync(walker, number, 6, 0);
		var second = await CellsAsync(walker, number);
		await Assert.That(Places(second.Explored!.Remembered)).IsEquivalentTo(first.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet())
			.Because("what they saw before is still drawn, as seen before");
		await Assert.That(second.Cells.Any(cell => (cell.X, cell.Y) == (6, 0))).IsTrue();

		await Assert.That((await CellsAsync(new DBRef(1), number)).Explored).IsNull().Because("whoever may examine the map sees all of it");
		await God($"&MAP`EXPLORE {map}");
		await Assert.That((await CellsAsync(walker, number)).Cells.Count).IsEqualTo(81);
	}

	[Test]
	public async Task TheFunctionsTellOnlyOfWhatIsKnown()
	{
		var (_, number) = await WildsAsync();
		var walker = await PlayerAsync();
		await GoAsync(walker, number, 0, 0);

		await Assert.That(await Eval($"worldcell(#{number},1,0)/[worldcell(#{number},8,8)]/[worldrow(#{number},0,0,,5)]", walker)).IsEqualTo("forest//forest|forest|forest||");
		var rows = await Eval($"worldrows(#{number},0,8,,9,9)", walker);
		await Assert.That(rows).IsNotEqualTo(await Eval($"worldrows(#{number},0,8,,9,9)"));
		await Assert.That(await Eval($"worldrows(#{number},7,8,,2,2)", walker)).DoesNotContain("forest").Because("the northeast corner is out of sight");
		await Assert.That(await Eval($"worldrows(#{number},7,8,,2,2)")).Contains("forest");
		await Assert.That(await Eval($"worldway(#{number},0,0,0,n)/[worldway(#{number},7,7,0,n)]", walker)).IsEqualTo("open/none");
		await Assert.That(await Eval($"worldline(#{number},0 0,8 0)/[worldline(#{number},0 0,2 0)]", walker)).IsEqualTo("0/1");
		await Assert.That(await Eval($"worldexplored(#{number},,1 0)/[worldexplored(#{number},,8 8)]", walker)).IsEqualTo("1/0");
		var seen = (await CellsAsync(walker, number)).Cells.Count;
		await Assert.That(await Eval($"worldexplored(#{number},#{walker.Number},count total percent)")).IsEqualTo($"{seen}|81|{seen * 100 / 81}");
		await Assert.That(await Eval($"worldexplored(#{number},#1)", walker)).StartsWith("#-1");
	}

	[Test]
	public async Task EachRealityIsExploredOnItsOwn()
	{
		var (map, number) = await WildsAsync();
		var walker = await PlayerAsync();
		await GoAsync(walker, number, 0, 0);
		await GoAsync(walker, number, 6, 6);
		await God($"@reality/rx #{walker.Number}=normal umbra");

		await Assert.That(await Eval($"worldexplored(#{number}/normal,#{walker.Number},0 0)/[worldexplored(#{number}/umbra,#{walker.Number},0 0)]"))
			.IsEqualTo("1/0").Because("gaining the umbra shows none of what was walked before");
		await Assert.That(Places((await CellsAsync(walker, number, "umbra")).Explored!.Remembered)).IsEmpty();

		await GoAsync(walker, number, 0, 0);
		await God($"@reality/rx #{walker.Number}=normal");
		await God($"@reality/rx #{walker.Number}=normal umbra");
		await GoAsync(walker, number, 6, 6);
		await Assert.That(await Eval($"worldexplored(#{number}/umbra,#{walker.Number},0 0)")).IsEqualTo("1").Because("the marks are kept while the umbra is lost");
		await God($"@world/paint {map}/umbra/0,0=mire");
		await Assert.That((await CellsAsync(walker, number, "umbra")).Cells.Single(cell => (cell.X, cell.Y) == (0, 0)).Type).IsEqualTo("mire");
	}

	[Test]
	public async Task StaffRevealForgetAndShare()
	{
		var (map, number) = await WildsAsync();
		var ash = await PlayerAsync();
		var nyx = await PlayerAsync();
		var (ashName, nyxName) = (await Eval($"name(#{ash.Number})"), await Eval($"name(#{nyx.Number})"));
		async Task<string> Knows(DBRef who, string place) => await Eval($"worldexplored(#{number},#{who.Number},{place})");

		await Assert.That(await God($"@world/reveal {map}/3,3:4,4=#{ash.Number}", "Marked")).Contains($"Marked 4 places on {map} as seen by {ashName}.");
		await Assert.That(await Knows(ash, "4 4") + await Knows(ash, "5 5") + await Knows(nyx, "4 4")).IsEqualTo("100");

		await Assert.That(await God($"@world/share {map}=#{ash.Number},#{nyx.Number}", "Marked")).Contains($"Marked the places {ashName} has seen on {map} as seen by {nyxName}.");
		await Assert.That(await Knows(nyx, "4 4")).IsEqualTo("1");

		await Assert.That(await God($"@world/forget {map}/4,4=#{ash.Number},#{nyx.Number}", "Marked")).Contains($"Marked 4,4,0 on {map} as not seen by {ashName}, {nyxName}.");
		await Assert.That(await Knows(ash, "4 4") + await Knows(nyx, "3 3")).IsEqualTo("01");

		await Assert.That(await God($"@world/reveal {map}", "Marked")).Contains($"Marked all of {map} as seen by everyone.");
		await Assert.That(await Eval($"worldexplored(#{number}/normal,#{ash.Number},percent)")).IsEqualTo("100");
		await Assert.That(await God($"@world/forget {map}", "Stopped"))
			.Contains($"Stopped showing all of {map} to everyone. Characters still see the places they have seen themselves.");
		await Assert.That(await Knows(ash, "8 8") + await Knows(ash, "3 3")).IsEqualTo("01").Because("what a character was shown for themselves stays");

		await God($"&MAP`EXPLORE {map}");
		await Assert.That((await God($"@world/reveal {map}/1,1", "Marked")).Single()).Contains("still shows everyone every place");
	}

	[Test]
	public async Task WhoeverControlsTheMapIsToldWhatIsMarked()
	{
		var (map, number) = await WildsAsync();
		var ash = await PlayerAsync();
		await God($"@world/reveal {map}/3,3:4,3=#{ash.Number}");
		await God($"@world/reveal {map}/0,0");
		var name = await Eval($"name(#{ash.Number})");
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		async Task<Found<MapMarksDto>> Marks(int viewer, string character) =>
			await reader.MarksAsync(await Object(viewer), number, new MapWindow(0, 0, 0, 8, 8), character, default);

		await Assert.That((await Marks(1, name)).Expect<MapMarksDto>().Seen).IsEquivalentTo([new MapRunDto(3, 3, 4)]);
		await Assert.That((await Marks(1, "")).Expect<MapMarksDto>().Seen).IsEquivalentTo([new MapRunDto(0, 0, 0)]);
		await Assert.That(await Marks(1, "Nobody Of That Name") is NotFound).IsTrue();
		await Assert.That(await Marks(ash.Number, name) is NotFound).IsTrue().Because("a player may not ask what the map has marked");
	}

	[Test]
	public async Task PlacesWalkedWhileShownToEveryoneStaySeenAfterwards()
	{
		var (map, number) = await WildsAsync();
		var walker = await PlayerAsync();
		await God($"@world/reveal {map}");
		await GoAsync(walker, number, 4, 4);
		await God($"@tel #{walker.Number}=#0");
		await God($"@world/forget {map}");

		await Assert.That(await Eval($"worldexplored(#{number},#{walker.Number},4 4)/[worldexplored(#{number},#{walker.Number},0 0)]")).IsEqualTo("1/0");
	}

	[Test]
	public async Task APlayerInAThingSeesFromWhereItGoes()
	{
		var (_, number) = await WildsAsync();
		var passenger = await PlayerAsync();
		var boat = TestIsolationHelpers.GenerateUniqueName("Boat");
		await God($"@create {boat}");
		await God($"@set {boat}=enter_ok");
		await God($"@tel #{passenger.Number}={await Eval($"num({boat})")}");
		await God($"@tel {boat}={await RoomAsync(number, 4, 4)}");

		await Assert.That(await Eval($"worldexplored(#{number},#{passenger.Number},5 4)/[worldexplored(#{number},#{passenger.Number},8 4)]")).IsEqualTo("1/0");
	}

	[Test]
	public async Task RoomsAndPeopleOnPlacesOutOfSightAreNotTold()
	{
		var (_, number) = await WildsAsync();
		var walker = await PlayerAsync();
		var (near, far) = (await RoomAsync(number, 1, 0), await RoomAsync(number, 8, 8));
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(Factory.Services);
		async Task<string[]> Rooms() => [.. (await reader.ReadAsync(await Object(walker.Number), number, default)).Expect<MapDto>().Rooms.Select(room => room.Id)];

		await GoAsync(walker, number, 0, 0);
		await Assert.That(await Rooms()).Contains(near);
		await Assert.That(await Rooms()).DoesNotContain(far);
		await GoAsync(walker, number, 8, 8);
		await Assert.That(await Rooms()).Contains(far);
	}

	[Test]
	public async Task OnAGraphMapSomeoneSeesWhereTheWaysLead()
	{
		var map = TestIsolationHelpers.GenerateUniqueName("Lines");
		await God($"@create {map}");
		await God($"@world/create {map}=graph");
		var number = int.Parse((await Eval($"num({map})")).TrimStart('#'));
		await God($"@world/paint {map}/0,0:3,0=station");
		foreach (var from in (int[])[0, 1, 2]) await God($"@world/link {map}/{from},0={from + 1},0,East;e");
		await God($"&MAP`EXPLORE {map}=1");
		var walker = await PlayerAsync();
		await GoAsync(walker, number, 0, 0);

		var cells = await CellsAsync(walker, number);
		await Assert.That(cells.Cells.Select(cell => cell.X)).IsEquivalentTo([0, 1]);
		await Assert.That(cells.Links.Count).IsEqualTo(1);
	}
}
