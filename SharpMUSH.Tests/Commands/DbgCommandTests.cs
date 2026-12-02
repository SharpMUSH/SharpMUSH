using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using System.Text.RegularExpressions;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>dbg</c> shows its player the DEBUG output of the objects they control that the command reaches, through
/// everything it queues, without any flag set, and says when the trace is over.
/// </summary>
public class DbgCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private List<string> Heard(DBRef who, string pattern) =>
	[
		.. WebAppFactoryArg.Notifications.DeliveriesFor(who)
			.Where(delivery => Regex.IsMatch(delivery.Message, pattern))
			.Select(delivery => delivery.Message)
	];

	private async Task ExpectHeard(DBRef who, params string[] patterns) =>
		await Assert.That(() => patterns.All(pattern => Heard(who, pattern).Count > 0))
			.WaitsFor(all => all.IsTrue(), timeout: TimeSpan.FromSeconds(10), pollingInterval: TimeSpan.FromMilliseconds(20));

	private async Task ExpectEnded(DBRef who, string key) =>
		await Assert.That(() => WebAppFactoryArg.Notifications.Localized(key).Any(call => call.Handle is not null
				&& ConnectionService.Get(call.Handle.Value)?.Ref is { } bound && bound.Equals(who)))
			.WaitsFor(ended => ended.IsTrue(), timeout: TimeSpan.FromSeconds(10), pollingInterval: TimeSpan.FromMilliseconds(20));

	private async Task<TestIsolationHelpers.TestPlayer> PlayerWithObjectAsync(string prefix, string objName, string code)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);
		await Run(player, $"@create {objName}");
		await Run(player, $"@set {objName}=!no_command");
		await Run(player, $"&cmd {objName}={code}");
		return player;
	}

	private Task Run(TestIsolationHelpers.TestPlayer player, string line)
		=> Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(line)).AsTask();

	[Test]
	public async Task DebugOutputFollowsTheCommandThroughDolistAndWait()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgObj");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbgverb").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgFollow", name,
			$"${verb}:@dolist 1 2=@pemit %#=[add(##,7100)];@wait 0=@pemit %#=[add(3,7100)]");

		await Run(player, $"dbg {verb}");

		await ExpectHeard(player.DbRef,
			@"^#\d+! +\[add\(##,7100\)\] => 7101$",
			@"^#\d+! +\[add\(##,7100\)\] => 7102$",
			@"^#\d+! +\[add\(3,7100\)\] => 7103$");
		await ExpectEnded(player.DbRef, nameof(ErrorMessages.Notifications.DebugTraceFinished));
	}

	[Test]
	public async Task NoFlagIsSet()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgFlags");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbgflag").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgFlags", name, $"${verb}:think [add(1,7200)]");

		await Run(player, $"dbg/verbose {verb}");
		await ExpectHeard(player.DbRef, @"\[add\(1,7200\)\] => 7201$");
		await Run(player, $"think FLAGS-[hasflag({name},DEBUG)][hasflag({name},VERBOSE)]");

		await ExpectHeard(player.DbRef, "^FLAGS-00$");
	}

	[Test]
	public async Task VerboseShowsEachCommandTheObjectRuns()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgVerb");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbgverbose").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgVerbose", name, $"${verb}:@pemit %#=Marker7300");

		await Run(player, $"dbg/verbose {verb}");

		await ExpectHeard(player.DbRef, @"^#\d+\] @pemit %#=Marker7300$");
	}

	[Test]
	public async Task AnObjectThePlayerDoesNotControlShowsNothing()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgTheirs");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbgtheirs").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgTheirs", name, $"${verb}:@pemit %#=[add(1,7400)]");
		var other = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DbgOwner");
		await Run(player, $"think OBJ-[num({name})]");
		await ExpectHeard(player.DbRef, "^OBJ-#");
		var obj = Heard(player.DbRef, "^OBJ-#").Single()["OBJ-".Length..];
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@chown {obj}={other.DbRef}"));
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {obj}=!halt"));

		await Run(player, $"dbg {verb}");

		await ExpectHeard(player.DbRef, "^7401$");
		await ExpectEnded(player.DbRef, nameof(ErrorMessages.Notifications.DebugTraceFinished));
		await Assert.That(Heard(player.DbRef, @"add\(1,7400\)")).IsEmpty();
	}

	[Test]
	public async Task StopWithNothingRunningSaysSo()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DbgStop");

		await Run(player, "dbg/stop");

		await Assert.That(WebAppFactoryArg.Notifications.Localized(nameof(ErrorMessages.Notifications.DebugTraceNoneRunning))
			.Any(call => call.Recipient is { } who && who.Equals(player.DbRef))).IsTrue();
	}

	[Test]
	public async Task ATraceWithALogKeepsWhatItShowsInsteadOfTellingTheWatcher()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgLog");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbglog").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgLog", name, $"${verb}:@pemit %#=[add(1,7500)]");
		var watcher = await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(player.DbRef));
		var log = new SharpMUSH.Library.Services.DebugTraceLog();
		var trace = new SharpMUSH.Library.Services.DebugTrace(
			watcher.Expect<SharpMUSH.Library.DiscriminatedUnions.AnySharpObject>(), verbose: true, puppet: false)
		{ Log = log };

		using (SharpMUSH.Library.Services.DebugTrace.Begin(trace))
		{
			await Run(player, verb);
		}

		await Assert.That(() => log.Lines.Any(line => Regex.IsMatch(line, @"\[add\(1,7500\)\] => 7501$")))
			.WaitsFor(kept => kept.IsTrue(), timeout: TimeSpan.FromSeconds(10), pollingInterval: TimeSpan.FromMilliseconds(20));
		await Assert.That(log.Lines.Any(line => Regex.IsMatch(line, @"\] @pemit %#=\[add\(1,7500\)\]$"))).IsTrue();
		var lines = log.Lines;
		var outputs = log.Outputs;
		var returned = lines.Select((line, at) => (line, output: outputs[at]))
			.First(kept => Regex.IsMatch(kept.line, @"\[add\(1,7500\)\] => 7501$"));
		await Assert.That(returned.output).IsEqualTo("7501".Length);
		await Assert.That(lines.Select((line, at) => (line, output: outputs[at]))
			.Where(kept => kept.line.EndsWith(" :") || kept.line.Contains("] @pemit")).All(kept => kept.output == 0)).IsTrue();
		await ExpectHeard(player.DbRef, "^7501$");
		await Assert.That(Heard(player.DbRef, @"add\(1,7500\)")).IsEmpty();
	}

	[Test]
	public async Task ATraceWithALogKeepsTheLinesOfAnObjectWhoseDebugTheWatcherHearsAnyway()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("DbgLogOwn");
		var verb = TestIsolationHelpers.GenerateUniqueName("dbglogown").ToLowerInvariant();
		var player = await PlayerWithObjectAsync("DbgLogOwn", name, $"${verb}:@pemit %#=[add(1,7600)]");
		await Run(player, $"@set {name}=DEBUG");
		await Run(player, $"@set {name}=VERBOSE");
		var watcher = await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(player.DbRef));
		var log = new SharpMUSH.Library.Services.DebugTraceLog();
		var trace = new SharpMUSH.Library.Services.DebugTrace(
			watcher.Expect<SharpMUSH.Library.DiscriminatedUnions.AnySharpObject>(), verbose: true, puppet: false)
		{ Log = log };

		using (SharpMUSH.Library.Services.DebugTrace.Begin(trace))
		{
			await Run(player, verb);
		}

		await Assert.That(() => log.Lines.Any(line => Regex.IsMatch(line, @"\[add\(1,7600\)\] => 7601$")))
			.WaitsFor(kept => kept.IsTrue(), timeout: TimeSpan.FromSeconds(10), pollingInterval: TimeSpan.FromMilliseconds(20));
		await Assert.That(log.Lines.Any(line => Regex.IsMatch(line, @"\] @pemit %#=\[add\(1,7600\)\]$"))).IsTrue();
		await ExpectHeard(player.DbRef, @"\[add\(1,7600\)\] => 7601$");
	}
}
