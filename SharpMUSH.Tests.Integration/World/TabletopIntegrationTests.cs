using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration.World;

/// <summary>
/// The Tabletop plugin loaded into a real server and turned on by its package: a storyteller and two players on a painted map, through
/// <c>@tabletop</c>, <c>@token</c> and the functions.
/// </summary>
[NotInParallel]
public class TabletopIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IMediator Mediator => Services.GetRequiredService<IMediator>();
	private IConnectionService Connections => Services.GetRequiredService<IConnectionService>();

	/// <summary>A game: its map, its number, and the people in it.</summary>
	private sealed record Table(string Map, string Id, TestIsolationHelpers.TestPlayer Storyteller, TestIsolationHelpers.TestPlayer Ann, TestIsolationHelpers.TestPlayer Bob);

	private async Task<string> Eval(string expression) => (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	/// <summary>Runs a command as a player, and answers everything they were told until it was done.</summary>
	private async Task<string> RunAsync(TestIsolationHelpers.TestPlayer who, string command)
	{
		var before = WebAppFactoryArg.Notifications.CountFor(who.DbRef);
		await WebAppFactoryArg.CommandParser.CommandParse(who.Handle, Connections, MarkupText.Plain(command));
		for (var step = 0; step < 3; step++) await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join('\n', WebAppFactoryArg.Notifications.For(who.DbRef).Skip(before));
	}

	private Task GodAsync(string command) => RunAsync(new TestIsolationHelpers.TestPlayer(new DBRef(1), 1, "God"), command);

	private async Task InstallAsync(string package)
	{
		var controller = ActivatorUtilities.CreateInstance<PackagesController>(Services);
		var applied = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	/// <summary>
	/// A map five squares wide and three high, with a wall between the second and third column but for its middle row, and mud in the east; Ann stands
	/// in the west and Bob in the east.
	/// </summary>
	private async Task<Table> SetUpAsync()
	{
		if (await Services.GetRequiredService<IPackageRegistryService>().GetInstalledPackageAsync("world-map") is NotFound) await InstallAsync("world-map");
		if (await Services.GetRequiredService<IPackageRegistryService>().GetInstalledPackageAsync("tabletop") is NotFound) await InstallAsync("tabletop");
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var room = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("TableRoom"), god));
		var storyteller = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, Connections, "TableTeller", room);
		var ann = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, Connections, "TableAnn", room);
		var bob = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, Connections, "TableBob", room);
		var map = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("TableMap")})");
		await GodAsync($"@chown {map}=#{storyteller.DbRef.Number}");
		await RunAsync(storyteller, $"@set {map}=!halt");
		await RunAsync(storyteller, $"@world/create {map}");
		await RunAsync(storyteller, $"@world/paint/rows {map}/0,2=f:floor m:mud|4fm/4fm/4fm");
		await RunAsync(storyteller, $"@world/wall {map}/1,0/e=wall");
		await RunAsync(storyteller, $"@world/wall {map}/1,2/e=wall");
		var told = await RunAsync(storyteller, $"@tabletop/new {map}=The Old Crypt");
		await Assert.That(told).Contains("The Old Crypt is tabletop ");
		var id = await Eval($"tabletops({map})");
		await RunAsync(storyteller, $"@token/add {id}/*{ann.Name}=0,0");
		await RunAsync(storyteller, $"@token/add {id}/*{bob.Name}=3,0");
		return new Table(map, id, storyteller, ann, bob);
	}

	private Task<string> PlaceAsync(Table table, string token) => Eval($"tabletoken({table.Id},{token},place)");

	[Test]
	public async Task PlayersWalkTheirOwnTokensRoundWallsAndNoFurtherThanATurnAllows()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Ann, "@token/move 1,1")).Contains("is at 1,1.");
		await Assert.That(await RunAsync(table.Ann, "@token/move s e")).Contains("There is a wall in the way.");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("1,1").Because("a walk that can't be finished is not begun");
		await Assert.That(await RunAsync(table.Ann, "@token/move e")).Contains("is at 2,1.");
		await Assert.That(await RunAsync(table.Ann, "@token/move 3,0")).Contains($"{table.Bob.Name} stands there.");
		await Assert.That(await RunAsync(table.Ann, "@token/move 9,9")).Contains("There is nothing there to stand on.");
		await Assert.That(await RunAsync(table.Ann, $"@token/move {table.Id}/2=0,0")).Contains("Warning").Because("Bob's token is Bob's");
		await Assert.That(await PlaceAsync(table, "2")).IsEqualTo("3,0");
		await Assert.That(await RunAsync(table.Ann, "@token/add Goblin=0,0")).Contains("Only the storyteller can do that.");

		// In turns a token has its speed, and mud costs what the map says.
		await RunAsync(table.Storyteller, $"&MAP`LEGEND`MUD`COST {table.Map}=3");
		await RunAsync(table.Storyteller, $"@tabletop/refresh {table.Id}");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/1=speed:4");
		await RunAsync(table.Storyteller, $"@tabletop/turns {table.Id}");
		await RunAsync(table.Storyteller, $"@tabletop/next {table.Id}=1");
		await Assert.That(await RunAsync(table.Ann, "@token/move 4,2")).Contains("is at 4,2.");
		await Assert.That(await Eval($"tabletoken({table.Id},1,moved)/[tabletoken({table.Id},1,left)]")).IsEqualTo("4/0");
		await Assert.That(await RunAsync(table.Ann, "@token/move w")).Contains("can't move any further this turn");
		await Assert.That(await RunAsync(table.Bob, "@token/done")).Contains("turn").And.Contains("Warning");
		await RunAsync(table.Ann, "@token/done");
		await Assert.That(await Eval($"tabletop({table.Id},turn)")).IsEqualTo("2");
		await RunAsync(table.Storyteller, $"@tabletop/stop {table.Id}");
		await Assert.That(await Eval($"tabletop({table.Id},round)/[tabletoken({table.Id},1,moved)]")).IsEqualTo("0/0");
	}

	[Test]
	public async Task ARuleOnTheMapOrFromAPackageRefusesWithItsReasonAndHearsWhatHappened()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"&TABLETOP`CHECK`MOVE {table.Map}=if(not(comp(%4,1%,0)),A pit opens before %N.)");
		await RunAsync(table.Storyteller, $"&TABLETOP`EVENT`MOVE {table.Map}=&HEARD %!=%0 %2 %3 %4 %5 %6 %#");
		await Assert.That(await RunAsync(table.Ann, "@token/move 1,0")).Contains($"A pit opens before {table.Ann.Name}.");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("0,0");
		await Assert.That(await RunAsync(table.Ann, "@token/move 1,1")).Contains("is at 1,1.");
		await Assert.That(await Eval($"get({table.Map}/HEARD)")).IsEqualTo($"move 1 0,0 1,1 1 floor #{table.Ann.DbRef.Number}");
		await Assert.That(await RunAsync(table.Storyteller, $"@token/move {table.Id}/1=1,0")).Contains("is at 1,0.").Because("nobody asks when the storyteller does it");

		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop/rules {table.Id}")).Contains("TABLETOP`CHECK`MOVE, TABLETOP`EVENT`MOVE");

		// The halted map's rules don't run, and the storyteller is told.
		await RunAsync(table.Storyteller, $"@set {table.Map}=halt");
		await Assert.That(await RunAsync(table.Ann, "@token/move 0,0")).Contains("A rule of this tabletop has an error");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop/rules {table.Id}")).Contains("halted object");
		await RunAsync(table.Storyteller, $"@set {table.Map}=!halt");

		// A rule with an error stops the move, says so, and shows the storyteller why.
		await RunAsync(table.Storyteller, $"&TABLETOP`CHECK`MOVE {table.Map}=[nosuchfunction()]");
		await Assert.That(await RunAsync(table.Ann, "@token/move 0,0")).Contains("A rule of this tabletop has an error");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop/rules {table.Id}")).Contains("nosuchfunction").Or.Contains("NOSUCHFUNCTION");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop/rules {table.Id}")).Contains("Only the storyteller can see that.");
	}

	[Test]
	public async Task ADoorHidesWhatIsBehindItUntilSomebodyBesideItOpensIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@tabletop/door {table.Id}/1,1/e=closed");
		await Assert.That(await Eval($"tabletopsees({table.Id},1,2)")).IsEqualTo("0");
		await Assert.That(await RunAsync(table.Ann, $"@token/target {table.Bob.Name}")).Contains("You see no token called").Because("a player isn't told of what their token can't see");
		await Assert.That(await RunAsync(table.Ann, "@tabletop")).DoesNotContain(table.Bob.Name);

		await RunAsync(table.Ann, "@token/move 1,1");
		await Assert.That(await RunAsync(table.Ann, "@token/move e")).Contains("The door is closed.");
		await Assert.That(await RunAsync(table.Ann, "@token/open e")).Contains("opens the door.");
		await Assert.That(await Eval($"tabletopsees({table.Id},1,2)")).IsEqualTo("1");
		await Assert.That(await RunAsync(table.Ann, $"@token/target {table.Bob.Name}")).Contains($"targets {table.Bob.Name}.");
		await Assert.That(await RunAsync(table.Ann, "@tabletop")).Contains(table.Bob.Name);

		await RunAsync(table.Storyteller, $"@tabletop/door {table.Id}/1,1/e=locked");
		await Assert.That(await RunAsync(table.Ann, "@token/open e")).Contains("locked");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop/door {table.Id}/1,1/x=closed")).Contains("x is not a side of a square there.");
	}

	[Test]
	public async Task WhatTheStorytellerHidesIsThereForTheStorytellerAlone()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@token/add/hidden {table.Id}/Wraith=1,0");
		await Assert.That(await RunAsync(table.Ann, "@tabletop")).DoesNotContain("Wraith");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop {table.Id}")).Contains("Wraith");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/Wraith=hidden:no");
		await Assert.That(await RunAsync(table.Ann, "@tabletop")).Contains("Wraith");
		await RunAsync(table.Storyteller, $"@token/bar {table.Id}/Wraith=HP:12/20");
		await RunAsync(table.Storyteller, $"@token/condition {table.Id}/Wraith=bound");
		await Assert.That(await Eval($"tabletoken({table.Id},Wraith,conditions) [json_query(tabletoken({table.Id},Wraith),extract,$.bars%[0%].value)]")).IsEqualTo("bound 12");
		await Assert.That(await RunAsync(table.Storyteller, $"@token/add {table.Id}/Bob\\[pi()\\]=0,1")).Contains("A token's name can't hold");
	}

	[Test]
	public async Task AHiddenCharacterIsKeptFromTheirPlayerAndFromWhoeverLooksOn()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@tabletop/set {table.Id}=open:on");
		await RunAsync(table.Storyteller, $"@token/remove {table.Id}/{table.Ann.Name}");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop {table.Id}")).Contains(table.Bob.Name).Because("someone without a token sees what the players' tokens see");

		await RunAsync(table.Storyteller, $"@token/set {table.Id}/{table.Bob.Name}=hidden:yes");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop {table.Id}")).DoesNotContain(table.Bob.Name);
		await Assert.That(await RunAsync(table.Bob, $"@tabletop {table.Id}")).DoesNotContain(table.Bob.Name);
		await Assert.That(await RunAsync(table.Bob, "@token/move 3,1")).Contains("You have no token on a tabletop.");
		await Assert.That(await PlaceAsync(table, "2")).IsEqualTo("3,0");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop {table.Id}")).Contains(table.Bob.Name);

		await RunAsync(table.Storyteller, $"@token/set {table.Id}/{table.Bob.Name}=hidden:no");
		await Assert.That(await RunAsync(table.Bob, "@token/move 3,1")).Contains("is at 3,1.");
	}

	[Test]
	public async Task ATokenIsWhatTheRulesSayUnlessTheStorytellerSetItOtherwise()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`TOKEN {table.Map}=[if(comp(%2,2),,lit({{\"size\":2,\"conditions\":[\"prone\"],\"bars\":[{{\"name\":\"HP\",\"value\":12,\"max\":20}}]}}))]");
		await RunAsync(table.Storyteller, $"@tabletop/refresh {table.Id}");
		await Assert.That(await Eval($"tabletoken({table.Id},2,size)/[tabletoken({table.Id},2,conditions)]")).IsEqualTo("2/prone");
		await RunAsync(table.Storyteller, $"@token/bar {table.Id}/2=HP:10");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop {table.Id}")).Contains("HP 10/20");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/2=size:1");
		await Assert.That(await Eval($"tabletoken({table.Id},2,size)")).IsEqualTo("1").Because("one square can be chosen as well as six");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/2=size:");
		await Assert.That(await Eval($"tabletoken({table.Id},2,size)")).IsEqualTo("2");

		await Assert.That(await RunAsync(table.Storyteller, $"@token/set {table.Id}/2=character:*{table.Ann.Name}")).Contains($"{table.Ann.Name} is already on this tabletop");
	}

	[Test]
	public async Task ARuleMayReadTheTokenItIsAskedAbout()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@tabletop/set {table.Id}=sight:on");
		// It reads its own token, whole and in part, and every other one, as somebody who sees only what the tokens see.
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`TOKEN {table.Map}=json(object,size,2,conditions,json(array,json(string,tabletoken(%1,%2,character)),json(string,strlen(tabletoken(%1,%2))),json(string,tabletoken(%1,%2,name)),json(string,iter(tabletop(%1,tokens),tabletoken(%1,##,size)))))");
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`SIGHT {table.Map}=add(3,words(tabletop(%1,tokens)))");
		await RunAsync(table.Storyteller, $"@tabletop/refresh {table.Id}");
		await Assert.That(await RunAsync(table.Ann, $"think size <[tabletoken({table.Id},1,size)]>")).Contains("size <2>");
		await Assert.That(await RunAsync(table.Ann, $"think conditions <[tabletoken({table.Id},1,conditions)]>")).Contains($"conditions <{table.Ann.DbRef}|");
		await Assert.That(await RunAsync(table.Storyteller, $"@tabletop/rules {table.Id}")).DoesNotContain("LIMIT");

		await RunAsync(table.Storyteller, $"@token/add {table.Id}/Goblin=0,1");
		await Assert.That(await Eval($"tabletoken({table.Id},Goblin,conditions)")).Contains("|Goblin|").Because("what the rules said while it was put down is not kept");
	}

	[Test]
	public async Task ATokenThatGoesOnItsTurnPassesTheTurnOnAndTheNextHearsOfIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@token/add/hidden {table.Id}/Wraith=1,0");
		await RunAsync(table.Storyteller, $"@tabletop/turns {table.Id}");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/Wraith=order:30");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/1=order:25");
		await RunAsync(table.Storyteller, $"@tabletop/next {table.Id}=Wraith");
		var before = WebAppFactoryArg.Notifications.CountFor(table.Ann.DbRef);
		await RunAsync(table.Storyteller, $"@token/remove {table.Id}/Wraith");
		await Assert.That(await Eval($"tabletop({table.Id},turn)")).IsEqualTo("1");
		var told = string.Join('\n', WebAppFactoryArg.Notifications.For(table.Ann.DbRef).Skip(before));
		await Assert.That(told).Contains($"It is {table.Ann.Name}'s turn.").And.DoesNotContain("Wraith");
	}

	[Test]
	public async Task ACharactersTabletopsDontTellOfOneThatIsHidden()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@tabletop/set {table.Id}=open:on");
		await RunAsync(table.Storyteller, $"@token/remove {table.Id}/1");
		await Assert.That(await RunAsync(table.Ann, $"think found <[tabletops(#{table.Bob.DbRef.Number})]>")).Contains($"found <{table.Id}>");
		await RunAsync(table.Storyteller, $"@token/set {table.Id}/2=hidden:yes");
		await Assert.That(await RunAsync(table.Ann, $"think found <[tabletops(#{table.Bob.DbRef.Number})]>")).Contains("found <>");
		await Assert.That(await RunAsync(table.Bob, "@tabletop")).DoesNotContain("The Old Crypt (tabletop").Because("they aren't told that they are on it");
	}

	[Test]
	public async Task ATabletopsNumberMayBeWrittenWithAZero()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Ann, $"@token/move 0{table.Id}/1=1,1")).Contains("is at 1,1.");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("1,1");
	}

	[Test]
	public async Task OnlyWhoRunsTheMapOrPassesItsLockStartsATabletopThere()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"@set {table.Map}=visual");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop/new {table.Map}=Mine")).Contains("You can't run a tabletop on that map.");
		await RunAsync(table.Storyteller, $"@lock/user:TABLETOP {table.Map}=#{table.Ann.DbRef.Number}");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop/new {table.Map}=Mine")).Contains("Mine is tabletop ");
		await Assert.That(await RunAsync(table.Ann, $"@tabletop/new #{table.Ann.DbRef.Number}=Mine")).Contains("A tabletop needs a map painted on a grid");
		await Assert.That(await RunAsync(table.Bob, $"@tabletop/end {table.Id}")).Contains("Only the storyteller can do that.");
		await RunAsync(table.Storyteller, $"@tabletop/end {table.Id}");
		await Assert.That(await Eval($"tabletop({table.Id},name)")).IsEqualTo("#-1 NO SUCH TABLETOP");
	}

	[Test]
	public async Task WithoutItsPackageTheGameHasNoTabletopAndKeepsItsGames()
	{
		var table = await SetUpAsync();
		await Services.UninstallWithBridgesAsync("tabletop");
		await Assert.That(await RunAsync(table.Ann, "@token/move 1,1")).Contains("This game has no tabletop.");
		await Assert.That(await Eval($"tabletops()/[tabletop({table.Id},name)]")).IsEqualTo("/#-1 NO SUCH TABLETOP");
		await InstallAsync("tabletop");
		await Assert.That(await RunAsync(table.Ann, "@token/move 1,1")).Contains("is at 1,1.");
	}
}
