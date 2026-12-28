using System.Security.Claims;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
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
/// The Tabletop plugin loaded into a real server and turned on by its package: storytellers and players on a painted map, through the package's
/// <c>+tabletop</c>, the wizards' <c>@tabletop</c> and the functions.
/// </summary>
[NotInParallel]
public class TabletopIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IMediator Mediator => Services.GetRequiredService<IMediator>();
	private IConnectionService Connections => Services.GetRequiredService<IConnectionService>();

	/// <summary>A tabletop with one stage: the map, the number of the tabletop, and the people in it.</summary>
	private sealed record Table(string Map, string Id, TestIsolationHelpers.TestPlayer Storyteller, TestIsolationHelpers.TestPlayer Ann, TestIsolationHelpers.TestPlayer Bob)
	{
		public string Stage => $"{Id}/1";
	}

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
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue: {(applied.Result as ObjectResult)?.Value}");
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
		var told = await RunAsync(storyteller, "+tabletop/new Thursday");
		await Assert.That(told).Contains("Thursday is tabletop ");
		var id = await Eval($"tabletops(#{storyteller.DbRef.Number})");
		await Assert.That(await RunAsync(storyteller, $"+tabletop/stage {map}=The Old Crypt")).Contains($"This is stage {id}/1.");
		await RunAsync(storyteller, $"+tabletop/member {ann.Name}");
		await RunAsync(storyteller, $"+tabletop/member {bob.Name}=player");
		await RunAsync(storyteller, "+tabletop/go Old");
		await RunAsync(storyteller, "+tabletop/go The Old Crypt");
		await RunAsync(storyteller, $"+tabletop/add *{ann.Name}=0,0");
		await RunAsync(storyteller, $"+tabletop/add *{bob.Name}=3,0");
		await Assert.That(await RunAsync(storyteller, "+tabletop/call The Old Crypt")).Contains("You call ");
		return new Table(map, id, storyteller, ann, bob);
	}

	/// <summary>The stage someone is on at a tabletop, by who the stages say is on them; empty for none.</summary>
	private Task<string> StageOfAsync(string tabletop, TestIsolationHelpers.TestPlayer who) =>
		Eval($"squish(iter(tabletopstages({tabletop}),if(member(tabletop(%i0,people),objid(#{who.DbRef.Number})),%i0)))");

	private Task<string> PlaceAsync(Table table, string token) => Eval($"tabletop({table.Stage}/{token},place)");

	[Test]
	public async Task PlayersWalkTheirOwnTokensRoundWallsAndNoFurtherThanATurnAllows()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 1,1")).Contains("is at 1,1.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move s e")).Contains("There is a wall in the way.");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("1,1").Because("a walk that can't be finished is not begun");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move e")).Contains("is at 2,1.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 3,0")).Contains($"{table.Bob.Name} stands there.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 9,9")).Contains("There is nothing there to stand on.");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/move {table.Bob.Name}=0,0")).Contains("isn't your token.");
		await Assert.That(await PlaceAsync(table, "2")).IsEqualTo("3,0");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/add Goblin=0,0")).Contains("Only a storyteller of Thursday does that.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move")).Contains("Type +tabletop/move ");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/dance")).Contains("+tabletop has no /dance switch.");

		// In turns a token has its speed, and mud costs what the map says.
		await RunAsync(table.Storyteller, $"&MAP`LEGEND`MUD`COST {table.Map}=3");
		await GodAsync($"@tabletop/refresh {table.Id}");
		await GodAsync($"@tabletop/set {table.Stage}/1/speed=4");
		await RunAsync(table.Storyteller, "+tabletop/turns");
		await RunAsync(table.Storyteller, $"+tabletop/turn {table.Ann.Name}");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 4,2")).Contains("is at 4,2.");
		await Assert.That(await Eval($"tabletop({table.Stage}/1,moved)/[tabletop({table.Stage}/1,left)]")).IsEqualTo("4/0");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move w")).Contains("can't move any further this turn");
		await Assert.That(await RunAsync(table.Bob, "+tabletop/next")).Contains("It isn't your turn.");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/turn {table.Ann.Name}")).Contains("turn already.");
		await RunAsync(table.Ann, "+tabletop/next");
		await Assert.That(await Eval($"tabletop({table.Stage},turn)")).IsEqualTo($"{table.Stage}/2");
		await RunAsync(table.Storyteller, $"+tabletop/turn {table.Ann.Name}");
		await GodAsync($"@tabletop/set {table.Stage}/2/hidden=1");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/next")).Contains("Your turn is over.").Because("she isn't told of a token that she can't see");
		await GodAsync($"@tabletop/set {table.Stage}/2/hidden=0");
		await RunAsync(table.Storyteller, "+tabletop/stop");
		await Assert.That(await Eval($"tabletop({table.Stage},round)/[tabletop({table.Stage}/1,moved)]")).IsEqualTo("0/0");
	}

	[Test]
	public async Task ARuleOnTheMapRefusesWithItsReasonAndHearsWhatHappenedByName()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"&TABLETOP`CHECK`MOVE {table.Map}=if(not(comp(%<to>,1%,0)),A pit opens before %N.)");
		await RunAsync(table.Storyteller, $"&TABLETOP`EVENT`MOVE {table.Map}=&HEARD %!=%<act> %<tabletop> %<stage> %<token> %<from> %<to> %<cost> %<land> %<who> %<character> %<storyteller>");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 1,0")).Contains($"A pit opens before {table.Ann.Name}.");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("0,0");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 1,1")).Contains("is at 1,1.");
		await Assert.That(await Eval($"get({table.Map}/HEARD)")).IsEqualTo($"move {table.Id} {table.Stage} {table.Stage}/1 0,0 1,1 1 floor {table.Ann.DbRef} {table.Ann.DbRef} {table.Storyteller.DbRef}");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/move 1=1,0")).Contains("is at 1,0.").Because("nobody asks when a storyteller puts a token down");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/rules")).Contains("TABLETOP`CHECK`MOVE").And.Contains("TABLETOP`EVENT`MOVE");

		// The halted map's rules don't run, and the storyteller is told.
		await RunAsync(table.Storyteller, $"@set {table.Map}=halt");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 0,0")).Contains("A rule of this tabletop has an error");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/rules")).Contains("halted object");
		await RunAsync(table.Storyteller, $"@set {table.Map}=!halt");

		// A rule with an error stops the move, says so, and shows the storyteller why.
		await RunAsync(table.Storyteller, $"&TABLETOP`CHECK`MOVE {table.Map}=[nosuchfunction()]");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 0,0")).Contains("A rule of this tabletop has an error");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/rules")).Contains("nosuchfunction").Or.Contains("NOSUCHFUNCTION");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/rules")).Contains("Only a storyteller of Thursday does that.");
	}

	[Test]
	public async Task HouseRulesAreAskedOnEveryStageOfTheTabletop()
	{
		var table = await SetUpAsync();
		var rules = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("HouseRules")})");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/set {table.Id}/rules={rules}")).Contains("The house rules are an object of yours.");
		await GodAsync($"@chown {rules}=#{table.Storyteller.DbRef.Number}");
		await RunAsync(table.Storyteller, $"@set {rules}=!halt");
		await RunAsync(table.Storyteller, $"&TABLETOP`CHECK`MOVE {rules}=if(not(comp(%<to>,1%,0)),Nobody goes there%, house rule.)");
		await RunAsync(table.Storyteller, $"+tabletop/set {table.Id}/rules={rules}");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 1,0")).Contains("Nobody goes there, house rule.");
	}

	[Test]
	public async Task ADoorHidesWhatIsBehindItUntilSomebodyBesideItOpensIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, "+tabletop/door 1,1,e=closed");
		await Assert.That(await Eval($"tabletopsees({table.Stage}/1,{table.Stage}/2)")).IsEqualTo("0");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/target {table.Bob.Name}")).Contains("You don't see all of them").Because("a player isn't told of what their token can't see");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop {table.Bob.Name}")).Contains("You know no tabletop, stage or token called");

		await RunAsync(table.Ann, "+tabletop/move 1,1");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move e")).Contains("The door is closed.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/open e")).Contains("opens the door.");
		await Assert.That(await Eval($"tabletopsees({table.Stage}/1,{table.Stage}/2)")).IsEqualTo("1");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/target {table.Bob.Name}")).Contains($"targets {table.Bob.Name}.");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop {table.Bob.Name}")).Contains(table.Bob.Name);
		await Assert.That(await RunAsync(table.Ann, "+tabletop/close 1,1,e")).Contains("closes the door.");

		await RunAsync(table.Storyteller, "+tabletop/door 1,1,e=locked");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/open e")).Contains("locked");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/door 1,1,x=closed")).Contains("<side>");
	}

	[Test]
	public async Task WhatTheStorytellerHidesIsThereForTheStorytellerAlone()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/add/hidden Wraith=1,0")).Contains("Wraith is at 1,0, token 3. Players don't see it.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop")).DoesNotContain("Wraith");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop")).Contains("Wraith");
		await RunAsync(table.Storyteller, "+tabletop/set Wraith/hidden=0");
		await Assert.That(await RunAsync(table.Ann, "+tabletop")).Contains("Wraith");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/bar Wraith/HP=12/20")).Contains("Wraith has HP 12/20.");
		await RunAsync(table.Storyteller, "+tabletop/bar Wraith/HP=-3");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/condition Wraith/bound")).Contains("Wraith is bound.");
		await Assert.That(await Eval($"tabletop({table.Stage}/3,conditions) [tabletop({table.Stage}/3,bar/HP)]")).IsEqualTo("bound 9/20");
		await RunAsync(table.Storyteller, "+tabletop/condition Wraith/bound=off");
		await Assert.That(await Eval($"tabletop({table.Stage}/3,conditions)")).IsEqualTo("");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/bar Wraith/HP=0")).Contains("Wraith isn't your token.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/condition Tired")).Contains($"{table.Ann.Name} is Tired.").Because("their own token is theirs to mark");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/add Bob\\[pi()\\]=0,1")).Contains("A name can't hold any of");
	}

	[Test]
	public async Task AStorytellerPutsDownAndMovesSeveralTokensAtOnceAndTakesOneCommandBack()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/add Goblin=0,2 1,2")).Contains("Goblin 1 is at 0,2 and Goblin 2 is at 1,2.");
		await RunAsync(table.Storyteller, "+tabletop/set Goblin 1,Goblin 2/speed=7");
		await RunAsync(table.Storyteller, "+tabletop/bar Goblin 2/HP=7/7");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/add Goblin=2,2")).Contains("Goblin 3 is at 2,2, token 5.").Because("the next of a kind takes the next number");
		await Assert.That(await Eval($"tabletop({table.Stage}/5,speed) [tabletop({table.Stage}/5,bar/HP)]")).IsEqualTo("7 7/7").Because("it is like the last of its kind");

		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/bar Goblin 1,Goblin 2,Goblin 3/HP=4/7")).Contains("Goblin 1 has HP 4/7, Goblin 2 has HP 4/7, and Goblin 3 has HP 4/7.");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/condition {table.Stage}/3,4/Prone")).Contains("Goblin 1 and Goblin 2 are Prone.");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/move Goblin 1,Goblin 2=2,1")).Contains("Goblin 1 is at 2,1 and Goblin 2 is at 3,1.").Because("the others keep their places beside the first");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/move Goblin 1,Nobody=2,1")).Contains("You see no token called Nobody.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/undo")).Contains("Only a storyteller");
		await GodAsync($"@tabletop/place {table.Stage}/1=#{table.Storyteller.DbRef.Number},0,1");

		// The last command first, all of what it did, and nothing of what others did since.
		await RunAsync(table.Ann, "+tabletop/move 1,1");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/undo")).Contains("has moved since.");
		await RunAsync(table.Ann, "+tabletop/move 0,1");
		await RunAsync(table.Storyteller, "+tabletop/undo");
		await RunAsync(table.Ann, "+tabletop/move 1,1");
		await RunAsync(table.Storyteller, "+tabletop/undo");
		await Assert.That($"{await PlaceAsync(table, "3")} {await PlaceAsync(table, "4")} {await PlaceAsync(table, "1")}").IsEqualTo("0,2 1,2 1,1");
		await RunAsync(table.Storyteller, "+tabletop/undo");
		await Assert.That(await Eval($"tabletop({table.Stage}/3,conditions)/[tabletop({table.Stage}/4,conditions)]/[tabletop({table.Stage}/3,bar/HP)]")).IsEqualTo("//4/7");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/remove Goblin 1,Goblin 3")).Contains("Goblin 1 and Goblin 3 are gone.");
		await RunAsync(table.Storyteller, "+tabletop/undo");
		await Assert.That(await Eval($"words(tabletoptokens({table.Stage}))")).IsEqualTo("5");
	}

	[Test]
	public async Task DistancesAreMeasuredBetweenTokensAndSquares()
	{
		var table = await SetUpAsync();
		await Assert.That(await RunAsync(table.Ann, "+tabletop/measure 4,1")).Contains($"{table.Ann.Name} and 4,1 are 4 squares apart.");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/measure {table.Ann.Name}={table.Bob.Name}")).Contains("are 3 squares apart.");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/measure 0,0=0,1")).Contains("0,0 and 0,1 are 1 square apart.");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/measure 0,1")).Contains("You have no token here to measure from.");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/measure Nobody")).Contains("There is no token or square Nobody.");
		await Assert.That(await Eval($"tabletopdistance({table.Stage}/1,{table.Stage}/4%,2)")).IsEqualTo("4").Because("a comma in a square is escaped, as in any argument");
	}

	[Test]
	public async Task AStorytellerSeesTheStageAsAPlayerSeesIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, "+tabletop/add/hidden Wraith=1,0");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/as {table.Ann.Name}")).Contains(table.Ann.Name).And.DoesNotContain("Wraith");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/as {table.Storyteller.Name}")).Contains("Only a storyteller");
	}

	[Test]
	public async Task ATokenIsWhatTheRulesSayUnlessTheStorytellerSetItOtherwise()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`TOKEN {table.Map}=[if(strmatch(%<token>,*/2),lit({{\"size\":2,\"conditions\":[\"prone\"],\"bars\":[{{\"name\":\"HP\",\"value\":12,\"max\":20}}]}}))]");
		await GodAsync($"@tabletop/refresh {table.Id}");
		await Assert.That(await Eval($"tabletop({table.Stage}/2,size)/[tabletop({table.Stage}/2,conditions)]")).IsEqualTo("2/prone");
		await RunAsync(table.Storyteller, "+tabletop/bar 2/HP=10");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop")).Contains("HP 10/20");
		await RunAsync(table.Storyteller, "+tabletop/set 2/size=1");
		await Assert.That(await Eval($"tabletop({table.Stage}/2,size)")).IsEqualTo("1").Because("one square can be chosen as well as six");
		await RunAsync(table.Storyteller, "+tabletop/set 2/size=");
		await Assert.That(await Eval($"tabletop({table.Stage}/2,size)")).IsEqualTo("2");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/set 2/character={table.Ann.Name}")).Contains($"{table.Ann.Name} is already ");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/set tone=red")).DoesNotContain("Only a storyteller");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/set 1/speed=99")).Contains("Only a storyteller");
	}

	[Test]
	public async Task BarsAndConditionsComeFromPackagesAndRulesAlone()
	{
		var table = await SetUpAsync();
		var offered = $"think <[tabletop({table.Stage},bars)]/[tabletop({table.Stage},conditions)]>";
		await Assert.That(await RunAsync(table.Storyteller, offered)).StartsWith("<HP/Blinded|").Because("the package fills its own slots for a game without a system");
		await RunAsync(table.Storyteller, "+tabletop/add Goblin=1,1");
		await RunAsync(table.Storyteller, "+tabletop/bar Goblin/hp=-3");
		await Assert.That(await Eval($"tabletop({table.Stage}/3,bars) [tabletop({table.Stage}/3,bar/HP)]")).IsEqualTo("HP 7/10").Because("a bar the token hasn't is counted from how it is offered");

		var package = (await Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("tabletop")).Single(each => each.Ref == "tabletop").Objid;
		try
		{
			await GodAsync($"&DATA`CONFIG`BARS {package}=0");
			await GodAsync($"&DATA`CONFIG`CONDITIONS {package}=0");
			await GodAsync($"@tabletop/refresh {table.Id}");
			await Assert.That(await RunAsync(table.Storyteller, offered)).IsEqualTo("</>").Because("the tabletop has none of its own");
		}
		finally
		{
			await GodAsync($"&DATA`CONFIG`BARS {package}=1");
			await GodAsync($"&DATA`CONFIG`CONDITIONS {package}=1");
		}

		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`BARS {table.Map}=lit([{{\"name\":\"Stress\",\"max\":9,\"value\":0,\"new\":1}},{{\"name\":\"Armour\",\"max\":2,\"steps\":\"1\",\"command\":\"+mark <token>=<change>\"}}])");
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`CONDITIONS {table.Map}=Vulnerable|Hidden");
		await GodAsync($"@tabletop/refresh {table.Id}");
		await Assert.That(await RunAsync(table.Storyteller, offered)).IsEqualTo("<Stress|Armour/Vulnerable|Hidden>").Because("the basic ones stay out of the way of rules");
		await RunAsync(table.Storyteller, "+tabletop/add Skeleton=0,1");
		await Assert.That(await Eval($"tabletop({table.Stage}/4,bars) [tabletop({table.Stage}/4,bar/Stress)]")).IsEqualTo("Stress 0/9").Because("a new token gets the bars that every new one has");
	}

	[Test]
	public async Task ARuleMayReadTheTokenItIsAskedAbout()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"+tabletop/set sight=1");
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`TOKEN {table.Map}=json(object,size,2,conditions,json(array,json(string,tabletop(%<token>,character)),json(string,tabletop(%<token>,name)),json(string,iter(tabletoptokens(%<stage>),tabletop(##,size)))))");
		await RunAsync(table.Storyteller, $"&TABLETOP`SYSTEM`SIGHT {table.Map}=add(3,words(tabletoptokens(%<stage>)))");
		await GodAsync($"@tabletop/refresh {table.Id}");
		await Assert.That(await RunAsync(table.Ann, $"think size <[tabletop({table.Stage}/1,size)]>")).Contains("size <2>");
		await Assert.That(await RunAsync(table.Ann, $"think conditions <[tabletop({table.Stage}/1,conditions)]>")).Contains($"conditions <{table.Ann.DbRef}|");
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/rules")).DoesNotContain("LIMIT");
		await RunAsync(table.Storyteller, "+tabletop/add Goblin=0,1");
		await Assert.That(await Eval($"tabletop({table.Stage}/3,conditions)")).StartsWith("Goblin|").Because("what the rules said while it was put down is not kept");
	}

	[Test]
	public async Task ATokenThatGoesOnItsTurnPassesTheTurnOnAndTheNextHearsOfIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, "+tabletop/add/hidden Wraith=1,0");
		await RunAsync(table.Storyteller, "+tabletop/turns");
		await RunAsync(table.Storyteller, "+tabletop/set Wraith/order=30");
		await RunAsync(table.Storyteller, "+tabletop/set 1/order=25");
		await RunAsync(table.Storyteller, "+tabletop/turn Wraith");
		var before = WebAppFactoryArg.Notifications.CountFor(table.Ann.DbRef);
		await RunAsync(table.Storyteller, "+tabletop/remove Wraith");
		await Assert.That(await Eval($"tabletop({table.Stage},turn)")).IsEqualTo($"{table.Stage}/1");
		var told = string.Join('\n', WebAppFactoryArg.Notifications.For(table.Ann.DbRef).Skip(before));
		await Assert.That(told).Contains($"It is {table.Ann.Name}'s turn.").And.DoesNotContain("Wraith");
	}

	[Test]
	public async Task EveryoneHasAPlaceOfTheirOwnAndAStorytellerCallsTheirPlayersToTheirs()
	{
		var table = await SetUpAsync();
		var other = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, Connections, "TableOther", await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("TableRoom"), (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>())));
		await RunAsync(table.Storyteller, $"+tabletop/member {other.Name}=storyteller");
		await RunAsync(other, $"+tabletop/play {table.Id}");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/copy The Old Crypt=Mine")).Contains("Only a storyteller");

		// The second storyteller plays on a copy, to which nobody goes who isn't called.
		await Assert.That(await RunAsync(other, "+tabletop/copy The Old Crypt=The Lower Crypt")).Contains($"This is stage {table.Id}/2, a copy of The Old Crypt.");
		await Assert.That(await Eval($"tabletoptokens({table.Id}/2)")).IsEqualTo("").Because("the players' tokens stay where they are");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/go The Lower Crypt")).Contains("There is no stage called The Lower Crypt that you may go to.");
		await Assert.That(await RunAsync(other, $"+tabletop/call The Lower Crypt={table.Ann.Name}")).Contains($"You call {table.Ann.Name} here.");
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo($"{table.Id}/2");
		await Assert.That(await StageOfAsync(table.Id, table.Bob)).IsEqualTo(table.Stage);
		await Assert.That(await StageOfAsync(table.Id, table.Storyteller)).IsEqualTo(table.Stage);
		await Assert.That(await Eval($"tabletopmembers({table.Id}/2)")).IsEqualTo(await Eval($"objid(#{table.Ann.DbRef.Number})"));
		await RunAsync(other, "+tabletop/go The Lower Crypt");
		await Assert.That(await RunAsync(other, "+tabletop/call=all")).DoesNotContain(table.Storyteller.Name);
		await Assert.That(await StageOfAsync(table.Id, table.Storyteller)).IsEqualTo(table.Stage).Because("nobody moves another storyteller");
		await Assert.That(await RunAsync(other, $"+tabletop/call={table.Storyteller.Name}")).Contains("is a storyteller too, and goes where they choose.");

		// Turns are a stage's own.
		await RunAsync(table.Storyteller, "+tabletop/turns");
		await Assert.That(await Eval($"tabletop({table.Stage},round)/[tabletop({table.Id}/2,round)]")).IsEqualTo("1/0");
		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/send {table.Bob.Name}=The Lower Crypt,0,1")).Contains("is here now, at 0,1.");
		await Assert.That(await Eval($"tabletoptokens({table.Id}/2,#{table.Bob.DbRef.Number})")).IsNotEqualTo("");
		await Assert.That(await StageOfAsync(table.Id, table.Bob)).IsEqualTo($"{table.Id}/2").Because("a player goes with their token");
	}

	[Test]
	public async Task WhoPlaysElsewhereIsToldOfACallAndStaysWhereTheyAre()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Ann, "+tabletop/new Another");
		var hers = await Eval($"get(#{table.Ann.DbRef.Number}/TABLETOPS`NOW)");
		await Assert.That(hers).IsNotEqualTo(table.Id);
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo("");
		var before = WebAppFactoryArg.Notifications.CountFor(table.Ann.DbRef);
		await Assert.That(await RunAsync(table.Storyteller, "+tabletop/call=all")).Contains($"You call {table.Bob.Name} here. {table.Ann.Name} plays at another tabletop now, and hears that you call.");
		await Assert.That(string.Join('\n', WebAppFactoryArg.Notifications.For(table.Ann.DbRef).Skip(before))).Contains($"+tabletop/play {table.Id} takes you there.");
		await Assert.That(await Eval($"get(#{table.Ann.DbRef.Number}/TABLETOPS`NOW)")).IsEqualTo(hers);
		await RunAsync(table.Ann, $"+tabletop/play {table.Id}");
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo(table.Stage);
	}

	[Test]
	public async Task TheWizardsCommandLetsPeopleOpenAStageAndMovesNobody()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, "+tabletop/copy The Old Crypt=The Lower Crypt");
		var lower = $"{table.Id}/2";
		await Assert.That(await Eval($"tabletop({lower},name,#{table.Ann.DbRef.Number})")).IsEqualTo("#-1 NO SUCH STAGE");

		await GodAsync($"@tabletop/member {lower}=#{table.Ann.DbRef.Number}");
		await Assert.That(await Eval($"tabletop({lower},name,#{table.Ann.DbRef.Number})")).IsEqualTo("The Lower Crypt");
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo(table.Stage).Because("she goes there when she wants to");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/go The Lower Crypt")).Contains("The Lower Crypt (stage ");
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo(lower);

		await GodAsync($"@tabletop/unmember {lower}=#{table.Ann.DbRef.Number}");
		await Assert.That(await StageOfAsync(table.Id, table.Ann)).IsEqualTo("").Because("whoever may not open a stage is not on it");
		await Assert.That(await RunAsync(table.Ann, $"&TABLETOPS`{table.Id} me={lower}")).DoesNotContain("Set.").Because("only wizards say where someone plays");
	}

	[Test]
	public async Task WhoIsOnAStageAndHasNoPartAnyMoreHearsNothingOfIt()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Storyteller, $"+tabletop/member {table.Ann.Name}=none");
		await Assert.That(await Eval($"get(#{table.Ann.DbRef.Number}/TABLETOPS`NOW)")).IsEqualTo("");
		var before = WebAppFactoryArg.Notifications.CountFor(table.Ann.DbRef);
		await Assert.That(await RunAsync(table.Bob, "+tabletop/move 4,0")).Contains("is at 4,0.");
		await Assert.That(WebAppFactoryArg.Notifications.CountFor(table.Ann.DbRef)).IsEqualTo(before);
		await Assert.That(await RunAsync(table.Ann, "+tabletop")).Contains("You play at no tabletop.");
	}

	/// <summary>What the plugin's web address for one token answers a player: over HTTP the test server signs every request in as the administrator.</summary>
	private async Task<IActionResult> ChoiceAsync(TestIsolationHelpers.TestPlayer who, string id, string stage, string token)
	{
		var controllers = new ControllerFeature();
		Services.GetRequiredService<ApplicationPartManager>().PopulateFeature(controllers);
		var controller = (ControllerBase)ActivatorUtilities.CreateInstance(Services, controllers.Controllers.Single(type => type.Name == "TabletopController"));
		var player = (await Mediator.Send(new GetObjectNodeQuery(who.DbRef))).Expect<AnySharpObject>();
		var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("character_dbref", player.Object().DBRef.ToString())], "test"));
		controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
		return await (Task<IActionResult>)controller.GetType().GetMethod("Choice")!.Invoke(controller, [id, stage, token, CancellationToken.None])!;
	}

	[Test]
	public async Task WhoIsTakenOffTheTabletopReadsNothingMoreOfTheirToken()
	{
		var table = await SetUpAsync();
		var token = (await Eval($"tabletoptokens({table.Stage},#{table.Ann.DbRef.Number})")).Split('/')[^1];
		await Assert.That(await ChoiceAsync(table.Ann, table.Id, "1", token)).IsTypeOf<OkObjectResult>();

		await Assert.That(await RunAsync(table.Storyteller, $"+tabletop/member {table.Ann.Name}=none")).Contains("no longer");

		await Assert.That(await Eval($"tabletoptokens({table.Stage},#{table.Ann.DbRef.Number})")).IsNotEqualTo("").Because("the token stays for the storyteller");
		await Assert.That(await ChoiceAsync(table.Ann, table.Id, "1", token)).IsTypeOf<NotFoundResult>();
	}

	[Test]
	public async Task PlayersMayNotRunTheWizardsCommand()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Ann, $"@tabletop/place {table.Stage}/1=#{table.Ann.DbRef.Number},4,2");
		await Assert.That(await PlaceAsync(table, "1")).IsEqualTo("0,0");
		await Assert.That(await RunAsync(table.Ann, $"think <[tabletopcreate(me,Mine)]>")).Contains("<#-1 PERMISSION DENIED>");
	}

	[Test]
	public async Task OnlyWhoRunsTheMapOrPassesItsLockSetsItUp()
	{
		var table = await SetUpAsync();
		await RunAsync(table.Ann, "+tabletop/new Mine");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/stage {table.Map}=Crypt")).Contains("isn't yours to play on.");
		await RunAsync(table.Storyteller, $"@lock/user:TABLETOP {table.Map}=#{table.Ann.DbRef.Number}");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/stage {table.Map}=Crypt")).Contains("This is stage ");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/stage {await Eval($"name({table.Map})")}=By name")).Contains("This is stage ");
		await Assert.That(await RunAsync(table.Ann, $"+tabletop/stage #{table.Ann.DbRef.Number}=Myself")).Contains("needs a map");
		await Assert.That(await RunAsync(table.Bob, $"+tabletop/end {table.Id}")).Contains("Only a storyteller of Thursday does that.");
		await Assert.That(await RunAsync(table.Bob, "+tabletop/leave")).Contains("You are no longer at Thursday.");
		await RunAsync(table.Storyteller, $"+tabletop/end {table.Id}");
		await Assert.That(await Eval($"tabletop({table.Id})")).IsEqualTo("#-1 NO SUCH TABLETOP");
	}

	[Test]
	public async Task WithoutItsPackageTheGameHasNoTabletopAndKeepsItsGames()
	{
		var table = await SetUpAsync();
		await Services.UninstallWithBridgesAsync("tabletop");
		await GodAsync("+tabletop");
		await Assert.That(await Eval($"tabletops()/[tabletop({table.Id})]")).IsEqualTo("/#-1 NO SUCH TABLETOP");
		await InstallAsync("tabletop");
		await Assert.That(await RunAsync(table.Ann, "+tabletop/move 1,1")).Contains("is at 1,1.");
	}
}
