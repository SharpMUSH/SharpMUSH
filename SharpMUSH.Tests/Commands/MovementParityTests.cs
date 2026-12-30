using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// Movement produces the messages PennMUSH produces, in PennMUSH's order.
/// Reference: <c>src/move.c</c> <c>moveit</c> / <c>enter_room</c>.
/// </summary>
/// <remarks>
/// <para>
/// Most tests here call <see cref="IMoveService.EnterRoom"/> directly and hand it this class's own
/// parser, so none of them can see whether <c>GOTO</c> passes the caller's parser or builds a fresh
/// one — a fresh parser carries fresh counters, which would silently defeat both the
/// <c>MoveDepth</c> cap and the function-recursion guard that
/// <see cref="TheAutomaticLookRunsOnTheCallersRecursionCounters"/> pins, while every one of those
/// tests still passed. <see cref="GotoHandsTheMovePipelineTheCallersCounters"/> is the
/// command-level shape that protects that layer.
/// </para>
/// </remarks>
public class MovementParityTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private ITaskScheduler Scheduler => WebAppFactoryArg.Services.GetRequiredService<ITaskScheduler>();
	private IMoveService MoveService => WebAppFactoryArg.Services.GetRequiredService<IMoveService>();
	private IOptionsMonitor<SharpMUSHOptions> Configuration =>
		WebAppFactoryArg.Services.GetRequiredService<IOptionsMonitor<SharpMUSHOptions>>();
	private IMUSHCodeParser GodParser => WebAppFactoryArg.CommandParser;

	private async Task<AnySharpObject> Node(string reference)
		=> (await Mediator.Send(new GetObjectNodeQuery(DBRef.Parse(reference)))).Expect<AnySharpObject>();

	private async Task<AnySharpObject> Node(DBRef reference)
		=> (await Mediator.Send(new GetObjectNodeQuery(reference))).Expect<AnySharpObject>();

	private async Task<string> LocationOf(string reference)
	{
		var loc = await GodParser.FunctionParse(MarkupText.Plain($"[loc({reference})]"));
		return BareDbref(loc!.Message.ToPlainText().Trim());
	}

	private async Task<List<string>> MessagesWhile(DBRef who, Func<Task> action)
	{
		var recorder = WebAppFactoryArg.Notifications;
		var before = recorder.CountFor(who);
		await action();
		return [.. recorder.For(who).Skip(before)];
	}

	private async Task<string> Dig(string prefix)
	{
		var result = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@dig {TestIsolationHelpers.GenerateUniqueName(prefix)}"));
		return result.Message.ToPlainText().Trim();
	}

	/// <summary>
	/// Two rooms joined by an exit named <c>out</c>, and a mover standing in the first. The exit is
	/// opened with <c>@open</c>'s source-room argument, so God never leaves <c>#0</c>: the factory is
	/// shared for the whole session and <c>DbrefFunctionUnitTests</c> asserts <c>loc(#1)</c> is <c>#0</c>.
	/// </summary>
	private async Task<(TestIsolationHelpers.TestPlayer Mover, string From, string To, string Exit)> Corridor(string prefix)
	{
		var from = await Dig($"{prefix}From");
		var to = await Dig($"{prefix}To");

		var open = await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@open out={to},,{from}"));
		var exit = open.Message.ToPlainText().Trim();

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, $"{prefix}Mover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={from}"));

		return (mover, from, to, exit);
	}

	/// <summary>
	/// A connected WIZARD to act where a test reads what the actor was told. God hears every test in
	/// the session, so a message like <c>"Teleported."</c> in God's stream proves nothing either way.
	/// </summary>
	private async Task<TestIsolationHelpers.TestPlayer> Wizard(string prefix)
	{
		var wizard = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {wizard.DbRef}=WIZARD"));
		return wizard;
	}

	/// <summary>
	/// The number half of a reference that may have been rendered as a full objid (<c>#N:creation</c>).
	/// Everything here renders objids — <c>@dig</c>'s answer, <c>loc()</c>, and a triad's <c>%0</c>
	/// alike — but the creation stamp of a room dug in one test is noise when it is compared against a
	/// dbref captured in another, so both sides of a comparison go through this.
	/// </summary>
	private static string BareDbref(string reference)
	{
		var colon = reference.IndexOf(':');
		return colon < 0 ? reference : reference[..colon];
	}

	[Test]
	public async ValueTask WalkingThroughAnExitAnnouncesDepartureAndArrival()
	{
		var (mover, from, to, _) = await Corridor("Walk");
		var watcherHere = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "WalkStay");
		var watcherThere = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "WalkGreet");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcherHere.DbRef}={from}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcherThere.DbRef}={to}"));

		var departure = await MessagesWhile(watcherHere.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		await Assert.That(departure.Any(m => m == $"{mover.Name} has left.")).IsTrue();
	}

	[Test]
	public async ValueTask WalkingThroughAnExitAnnouncesArrivalInTheDestination()
	{
		var (mover, from, to, _) = await Corridor("Arrive");
		var greeter = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ArriveGreet");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {greeter.DbRef}={to}"));

		var arrival = await MessagesWhile(greeter.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		await Assert.That(arrival.Any(m => m == $"{mover.Name} has arrived.")).IsTrue();
	}

	/// <summary>
	/// <c>notify_except2</c> leaves the mover out of its own OENTER. The move replaces the mover's
	/// cached node, so the destination's contents hold a different instance from the one the move
	/// started with, and the exclusion has to match on the object, not the instance.
	/// </summary>
	[Test]
	public async ValueTask TheMoverDoesNotHearItsOwnArrival()
	{
		var (mover, _, to, _) = await Corridor("SelfArrive");
		var greeter = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SelfArriveGreet");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {greeter.DbRef}={to}"));

		var greeterBefore = WebAppFactoryArg.Notifications.CountFor(greeter.DbRef);

		var heard = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		var greeterHeard = WebAppFactoryArg.Notifications.For(greeter.DbRef).Skip(greeterBefore).ToList();

		await Assert.That(heard.Any(m => m.Contains("has arrived."))).IsFalse();

		// The control: the arrival was sent, to the room, just not to the mover.
		await Assert.That(greeterHeard.Any(m => m == $"{mover.Name} has arrived.")).IsTrue();
	}

	[Test]
	public async ValueTask ADarkWizardArrivesSilently()
	{
		var (mover, from, to, _) = await Corridor("Sneak");
		var greeter = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SneakGreet");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {greeter.DbRef}={to}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {mover.DbRef}=WIZARD"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {mover.DbRef}=DARK"));

		var arrival = await MessagesWhile(greeter.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		await Assert.That(arrival.Any(m => m.Contains("has arrived."))).IsFalse();

		// The control: a command that failed outright would satisfy the silence above on its own.
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(to))
			.Because("the wizard is silent because they are DARK, not because they never moved");
	}

	[Test]
	public async ValueTask ANonHearingThingFiresItsActionAttributeButSendsNoMessage()
	{
		var room = await Dig("SilentThingRoom");
		var destination = await Dig("SilentThingDest");
		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SilentWatch");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcher.DbRef}={destination}"));

		// OLEAVE goes to the room being LEFT (moveit's `loc` is `old`), so a watcher standing in the
		// destination is not evidence about it either way — the departure needs its own witness.
		var leftBehind = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SilentStay");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {leftBehind.DbRef}={room}"));

		var thing = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "SilentThing");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thing}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&AENTER {destination}=&ARRIVED me=yes"));

		var departureBefore = WebAppFactoryArg.Notifications.CountFor(leftBehind.DbRef);

		var arrival = await MessagesWhile(watcher.DbRef, async () =>
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport {thing}={destination}")));

		var departure = WebAppFactoryArg.Notifications.For(leftBehind.DbRef).Skip(departureBefore).ToList();

		// The non-hearer branch suppresses the enter and leave messages specifically. The MOVE
		// triad is gated on nomovemsgs, not on hearing, so assert the two separately rather than
		// letting one absent string stand for both.
		await Assert.That(arrival.Any(m => m.Contains("has arrived."))).IsFalse();
		await Assert.That(departure.Any(m => m.Contains("has left."))).IsFalse();

		await Scheduler.SettleForTestsAsync();
		var arrived = await GodParser.FunctionParse(MarkupText.Plain($"[get({destination}/ARRIVED)]"));
		await Assert.That(arrived!.Message.ToPlainText().Trim()).IsEqualTo("yes");
	}

	[Test]
	public async ValueTask ANonHearingThingStillRunsItsOwnMoveTriad()
	{
		var room = await Dig("MoveTriadRoom");
		var destination = await Dig("MoveTriadDest");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "MoveTriadThing");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thing}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&AMOVE {thing}=&MOVED me=yes"));

		// `moveit` gates MOVE/OMOVE/AMOVE on nomovemsgs alone, outside the Hearer branch.
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport {thing}={destination}"));
		await Scheduler.SettleForTestsAsync();

		var moved = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({thing}/MOVED)]"));
		await Assert.That(moved.ToPlainText().Trim()).IsEqualTo("yes");
	}

	[Test]
	public async ValueTask OxEnterIsShownInTheOriginRoomAndOxLeaveInTheDestination()
	{
		var origin = await Dig("OxOrigin");
		var destinationRoom = await Dig("OxDest");

		// OXENTER/OXLEAVE only fire for non-room containers (move.c:122-127), so the mover moves
		// between two vehicles rather than between two rooms.
		var fromVehicle = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "FromCar");
		var toVehicle = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "ToCar");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {fromVehicle}={origin}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {toVehicle}={destinationRoom}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&OXLEAVE {fromVehicle}=climbs out of the car."));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "OxMover");
		var destinationWatcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "OxDestWatch");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={fromVehicle}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {destinationWatcher.DbRef}={toVehicle}"));

		// OXLEAVE is set on the container being LEFT and is shown to the people where the mover ARRIVES.
		var seen = await MessagesWhile(destinationWatcher.DbRef, async () =>
			await GodParser.CommandParse(1, ConnectionService,
				MarkupText.Plain($"@teleport {mover.DbRef}={toVehicle}")));

		await Assert.That(seen.Any(m => m == $"{mover.Name} climbs out of the car.")).IsTrue();
	}

	/// <summary>
	/// <c>did_it_with(what, where, "ENTER", …, "AENTER", where, old, NOTHING, …)</c>
	/// (<c>move.c:138</c>): the enter triad's <c>%0</c> is the container the mover LEFT, and it has
	/// no <c>%1</c>. The mover is a player because only the hearer branch carries an environment —
	/// the non-hearer branch queues a bare <c>did_it</c> (<c>move.c:154</c>) with none.
	/// </summary>
	[Test]
	public async ValueTask TheEnterTriadReceivesTheContainerLeftAsPercentZero()
	{
		var origin = await Dig("EnterEnvOrigin");
		var destination = await Dig("EnterEnvDest");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "EnterEnvMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={origin}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&AENTER {destination}=&ENTERENV me=%0/%1/"));

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport {mover.DbRef}={destination}"));
		await Scheduler.SettleForTestsAsync();

		var seen = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({destination}/ENTERENV)]"));
		var parts = seen.ToPlainText().Trim().Split('/');

		await Assert.That(BareDbref(parts[0])).IsEqualTo(BareDbref(origin));
		await Assert.That(parts[1]).IsEqualTo(string.Empty);
	}

	/// <summary>
	/// <c>did_it_with(what, what, "MOVE", …, "AMOVE", where, where, old, …)</c> (<c>move.c:163</c>):
	/// the move triad's <c>%0</c> is the destination and its <c>%1</c> is the origin.
	/// </summary>
	[Test]
	public async ValueTask TheMoveTriadReceivesDestinationThenOrigin()
	{
		var origin = await Dig("MoveEnvOrigin");
		var destination = await Dig("MoveEnvDest");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "MoveEnvThing");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thing}={origin}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&AMOVE {thing}=&MOVEENV me=%0/%1"));

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport {thing}={destination}"));
		await Scheduler.SettleForTestsAsync();

		var seen = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({thing}/MOVEENV)]"));
		var parts = seen.ToPlainText().Trim().Split('/');

		await Assert.That(BareDbref(parts[0])).IsEqualTo(BareDbref(destination));
		await Assert.That(BareDbref(parts[1])).IsEqualTo(BareDbref(origin));
	}

	/// <summary>
	/// <c>OXLEAVE</c> goes through <c>did_it_interact</c> (<c>move.c:120</c>), which passes
	/// <c>pe_regs = NULL</c> (<c>predicat.c:191</c>) — so it gets no environment at all, and an
	/// unset <c>%0</c> is an empty string rather than the dbref the with-environment triads carry.
	/// </summary>
	[Test]
	public async ValueTask OxLeaveReceivesNoEnvironment()
	{
		var origin = await Dig("NoEnvOrigin");
		var destinationRoom = await Dig("NoEnvDest");

		var fromVehicle = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "NoEnvFromCar");
		var toVehicle = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "NoEnvToCar");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {fromVehicle}={origin}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {toVehicle}={destinationRoom}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&OXLEAVE {fromVehicle}=climbs out carrying [strlen(%0)] items."));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NoEnvMover");
		var destinationWatcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NoEnvWatch");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={fromVehicle}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {destinationWatcher.DbRef}={toVehicle}"));

		var seen = await MessagesWhile(destinationWatcher.DbRef, async () =>
			await GodParser.CommandParse(1, ConnectionService,
				MarkupText.Plain($"@teleport {mover.DbRef}={toVehicle}")));

		await Assert.That(seen.Any(m => m == $"{mover.Name} climbs out carrying 0 items.")).IsTrue();
	}

	/// <summary>
	/// <c>enter_room</c> (<c>src/move.c:279</c>) ends in <c>look_room(player, loc, LOOK_AUTO, NULL)</c>.
	/// </summary>
	/// <remarks>
	/// Drives <see cref="IMoveService.EnterRoom"/> rather than a command, so the assertion is about
	/// the pipeline itself rather than about either command's wiring onto it.
	/// </remarks>
	[Test]
	public async ValueTask ArrivingSomewhereLooksAtIt()
	{
		var from = await Dig("AutoLookFrom");
		var to = await Dig("AutoLookTo");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "AutoLookMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={from}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {to}=An unmistakable arrival room."));

		var moverNode = await Node(mover.DbRef);
		var destination = await Node(to);

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await MoveService.EnterRoom(GodParser, moverNode.AsOptionalContent.Expect<AnySharpContent>(), destination.AsOptionalContainer.Expect<AnySharpContainer>(),
				noMoveMsgs: false, mover.DbRef, "test"));

		await Assert.That(seen.Any(m => m.Contains("An unmistakable arrival room."))).IsTrue();
	}

	/// <summary>
	/// The automatic look is not gated on <c>nomovemsgs</c> — <c>move.c:279</c> runs it after the
	/// branch at <c>move.c:162</c> that the flag controls, so a silent move still shows the room.
	/// </summary>
	[Test]
	public async ValueTask ASilentArrivalStillLooks()
	{
		var from = await Dig("SilentLookFrom");
		var to = await Dig("SilentLookTo");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SilentLookMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={from}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {to}=Silently arrived."));

		var moverNode = await Node(mover.DbRef);
		var destination = await Node(to);

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await MoveService.EnterRoom(GodParser, moverNode.AsOptionalContent.Expect<AnySharpContent>(), destination.AsOptionalContainer.Expect<AnySharpContainer>(),
				noMoveMsgs: true, mover.DbRef, "test"));

		await Assert.That(seen.Any(m => m.Contains("Silently arrived."))).IsTrue();
	}

	/// <summary>
	/// <c>move.c:232-235</c>: <c>if (deep++ > 15)</c> abandons the move. The counter here rides
	/// <see cref="ParserState.MoveDepth"/> rather than Penn's process-global <c>static int deep</c>,
	/// so one evaluation's depth cannot abort another's.
	/// </summary>
	[Test]
	public async ValueTask EnterRoomAbandonsTheMoveAtTheDepthCap()
	{
		var from = await Dig("DepthFrom");
		var to = await Dig("DepthTo");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DepthMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={from}"));

		var moverNode = await Node(mover.DbRef);
		var destination = await Node(to);

		// Fifteen frames already active is the last depth Penn still moves at: `deep++ > 15` compares
		// the value before the increment.
		var atCap = new InvocationCounter();
		for (var i = 0; i < 15; i++)
		{
			atCap.Increment();
		}

		var allowed = await MoveService.EnterRoom(
			GodParser.Push(GodParser.CurrentState with { MoveDepth = atCap }),
			moverNode.AsOptionalContent.Expect<AnySharpContent>(), destination.AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(allowed.Value).IsTypeOf<Success>();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(to));

		// One frame deeper and the move is abandoned rather than run.
		var pastCap = new InvocationCounter();
		for (var i = 0; i < 16; i++)
		{
			pastCap.Increment();
		}

		var refused = await MoveService.EnterRoom(
			GodParser.Push(GodParser.CurrentState with { MoveDepth = pastCap }),
			(await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(), (await Node(from)).AsOptionalContainer.Expect<AnySharpContainer>(),
			noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(refused.Expect<Error<string>>().Value).IsEqualTo(ErrorMessages.Notifications.TooManyContainers);
		await Assert.That(await LocationOf(mover.DbRef.ToString()))
			.IsEqualTo(BareDbref(to))
			.Because("the refused move must not have happened");

		// The guard restores what it spent, so the same counter is reusable.
		await Assert.That(pastCap.Count).IsEqualTo(16);
	}

	/// <summary>
	/// The automatic look is entered on the caller's parser state, so the counters that bound an
	/// evaluation survive the hop from <c>EnterRoom</c> into <c>LookRoom</c>: a move made from inside
	/// an evaluation that has already spent its <c>DESCRIBE</c> budget trips the recursion limit in
	/// the arrival room's description instead of evaluating it afresh.
	/// </summary>
	/// <remarks>
	/// This replaces the stand-in in <c>LookServiceTests</c>, which handed <c>LookRoom</c> a spent
	/// state directly because nothing re-entered it. <c>EnterRoom</c> is the real caller.
	/// </remarks>
	[Test]
	public async ValueTask TheAutomaticLookRunsOnTheCallersRecursionCounters()
	{
		var from = await Dig("DeepLookFrom");
		var shallowTo = await Dig("DeepLookShallow");
		var deepTo = await Dig("DeepLookDeep");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DeepLookMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={from}"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {shallowTo}=A description from depth."));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@describe {deepTo}=A description from depth."));

		// The control: a shallow parser shows the description, so the assertion below is about depth
		// and not about the room being unreadable.
		var shallow = await MessagesWhile(mover.DbRef, async () =>
			await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
				(await Node(shallowTo)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test"));

		await Assert.That(shallow.Any(m => m.Contains("A description from depth."))).IsTrue();

		// AttributeService errors once the per-attribute depth passes the limit, so a budget already
		// at the limit is one the arrival room's DESCRIBE cannot afford.
		var limit = (int)Configuration.CurrentValue.Limit.FunctionRecursionLimit;
		var spent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["DESCRIBE"] = limit };
		var deepParser = GodParser.Push(GodParser.CurrentState with { FunctionRecursionDepths = spent });

		var deep = await MessagesWhile(mover.DbRef, async () =>
			await MoveService.EnterRoom(deepParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
				(await Node(deepTo)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test"));

		await Assert.That(deep.Any(m => m.Contains("A description from depth."))).IsFalse();
		await Assert.That(deep.Any(m => m.Contains(ErrorMessages.Returns.Recursion))).IsTrue();

		// The move itself still happened; only the description's evaluation was bounded.
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(deepTo));
	}

	/// <summary>
	/// <c>move.c:270-273</c> into <c>maybe_dropto</c> (<c>move.c:203</c>) and <c>send_contents</c>
	/// (<c>move.c:173</c>): once the last Dropper leaves a STICKY room, everything left behind that is
	/// not itself a Dropper goes through the room's drop-to. This is the one path that re-enters
	/// <c>EnterRoom</c> synchronously.
	/// </summary>
	[Test]
	public async ValueTask AVacatedStickyRoomSendsItsContentsThroughItsDropTo()
	{
		var room = await Dig("DropToRoom");
		var dropTo = await Dig("DropToTarget");
		var leavingFor = await Dig("DropToExitRoom");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {room}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}={dropTo}"));

		var luggage = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "DropToLuggage");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {luggage}={room}"));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DropToMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));

		await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(leavingFor)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(await LocationOf(luggage.ToString())).IsEqualTo(BareDbref(dropTo));
	}

	/// <summary>
	/// A drop-to of <c>HOME</c> (<c>@link here=home</c>, PennMUSH's <c>Location(room) == HOME</c>):
	/// <c>send_contents</c>' <c>safe_tel</c> resolves HOME for each item, so the vacated STICKY room
	/// sends each thing to its own home. <c>loc()</c> of the room answers <c>#-3</c>.
	/// </summary>
	[Test]
	public async ValueTask AVacatedStickyRoomDroppingHomeSendsEachThingHome()
	{
		var room = await Dig("HomeDropToRoom");
		var luggageHome = await Dig("HomeDropToLuggageHome");
		var leavingFor = await Dig("HomeDropToExitRoom");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {room}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}=home"));
		await Assert.That(await LocationOf(room)).StartsWith("#-3");

		var luggage = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "HomeDropToLuggage");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {luggage}={luggageHome}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {luggage}={room}"));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HomeDropToMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));

		await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(leavingFor)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(await LocationOf(luggage.ToString())).IsEqualTo(BareDbref(luggageHome));
	}

	/// <summary>
	/// <c>do_drop</c> (<c>move.c:751-755</c>) in a room whose drop-to is <c>HOME</c>: the thing goes to its
	/// own home. <c>@unlink</c> takes the HOME drop-to off again (<c>create.c:278-282</c>).
	/// </summary>
	[Test]
	public async ValueTask DroppingInARoomDroppingHomeSendsTheThingHome()
	{
		var room = await Dig("DropHomeRoom");
		var thingHome = await Dig("DropHomeThingHome");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}=home"));

		var dropper = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DropHomeDropper");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {dropper.DbRef}={room}"));
		var thingName = TestIsolationHelpers.GenerateUniqueName("DropHomeThing");
		var created = await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@create {thingName}"));
		var thing = created.Message.ToPlainText().Trim();
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {thing}={thingHome}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thing}={dropper.DbRef}"));

		await GodParser.CommandParse(dropper.Handle, ConnectionService, MarkupText.Plain($"drop {thingName}"));

		await Assert.That(await LocationOf(thing)).IsEqualTo(BareDbref(thingHome));

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@unlink {room}"));
		await Assert.That(await LocationOf(room)).IsEqualTo(ErrorMessages.Returns.NoDropTo);
	}

	/// <summary>
	/// The same room without its STICKY flag keeps what is left in it (<c>move.c:272</c> tests
	/// <c>Sticky(old)</c> before <c>maybe_dropto</c> is reached at all).
	/// </summary>
	[Test]
	public async ValueTask AVacatedRoomThatIsNotStickyKeepsItsContents()
	{
		var room = await Dig("NoDropToRoom");
		var dropTo = await Dig("NoDropToTarget");
		var leavingFor = await Dig("NoDropToExitRoom");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}={dropTo}"));

		var luggage = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "NoDropToLuggage");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {luggage}={room}"));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NoDropToMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));

		await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(leavingFor)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(await LocationOf(luggage.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>safe_tel</c> (<c>move.c:311</c>): crossing between owners, anything carried that the mover
	/// does not control, is STICKY, and is not homed to the mover goes home instead of travelling.
	/// </summary>
	[Test]
	public async ValueTask TeleportingAcrossOwnersSendsStickyCarriedObjectsHome()
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "StickyOwner");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "StickyMover");

		var home = await Dig("StickyHome");
		var start = await Dig("StickyStart");
		var elsewhere = await Dig("StickyElsewhere");

		// Only the destination changes hands, which is all safe_tel's owner comparison looks at.
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@chown/preserve {elsewhere}={owner.DbRef}"));

		var sticky = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "StickyItem");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {sticky}={home}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {sticky}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={start}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {sticky}={mover.DbRef}"));

		var result = await MoveService.SafeTel(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(elsewhere)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await Assert.That(await LocationOf(sticky.ToString())).IsEqualTo(BareDbref(home));
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(elsewhere));
	}

	/// <summary>
	/// <c>move.c:294</c>: when both ends share an owner, <c>safe_tel</c> is a plain
	/// <c>enter_room</c> and strips nothing, however STICKY the luggage is.
	/// </summary>
	[Test]
	public async ValueTask TeleportingWithinOneOwnerKeepsStickyCarriedObjects()
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SameOwnerMover");

		var home = await Dig("SameOwnerHome");
		var start = await Dig("SameOwnerStart");
		var elsewhere = await Dig("SameOwnerElsewhere");

		var sticky = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "SameOwnerItem");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {sticky}={home}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {sticky}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={start}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {sticky}={mover.DbRef}"));

		var result = await MoveService.SafeTel(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(elsewhere)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		// The control: luggage stays on the mover whenever the teleport does not happen at all, so
		// the move has to be shown to have happened before its location says anything about safe_tel.
		await Assert.That(result.Value).IsTypeOf<Success>();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(elsewhere));

		await Assert.That(await LocationOf(sticky.ToString()))
			.IsEqualTo(BareDbref(mover.DbRef.ToString()));
	}

	/// <summary>
	/// <c>send_contents</c> (<c>move.c:187</c>): the drop-to is not where a STICKY object goes. It
	/// goes home, and the room's own drop-to takes everything else.
	/// </summary>
	[Test]
	public async ValueTask AVacatedStickyRoomSendsAStickyItemHomeRatherThanThroughItsDropTo()
	{
		var room = await Dig("StickyLuggageRoom");
		var dropTo = await Dig("StickyLuggageTarget");
		var itemHome = await Dig("StickyLuggageHome");
		var leavingFor = await Dig("StickyLuggageExitRoom");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {room}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}={dropTo}"));

		var sticky = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "StickyLuggage");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {sticky}={itemHome}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {sticky}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {sticky}={room}"));

		var plain = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "StickyLuggageCompanion");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {plain}={room}"));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "StickyLuggageMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));

		await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(leavingFor)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(await LocationOf(sticky.ToString())).IsEqualTo(BareDbref(itemHome));
		await Assert.That(await LocationOf(plain.ToString())).IsEqualTo(BareDbref(dropTo));
	}

	/// <summary>
	/// <c>maybe_dropto</c> (<c>move.c:212-215</c>): one Dropper still standing in the room and
	/// nothing leaves, however STICKY the room is and wherever it drops to.
	/// </summary>
	[Test]
	public async ValueTask AVacatedStickyRoomKeepsItsContentsWhileADropperRemains()
	{
		var room = await Dig("DropperStaysRoom");
		var dropTo = await Dig("DropperStaysTarget");
		var leavingFor = await Dig("DropperStaysExitRoom");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {room}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {room}={dropTo}"));

		var luggage = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "DropperStaysLuggage");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {luggage}={room}"));

		var stayer = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DropperStayer");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {stayer.DbRef}={room}"));

		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DropperStaysMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));

		await MoveService.EnterRoom(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(leavingFor)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		await Assert.That(await LocationOf(luggage.ToString())).IsEqualTo(BareDbref(room));
		await Assert.That(await LocationOf(stayer.DbRef.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>safe_tel</c>'s first condition (<c>move.c:311</c>, <c>!controls(player, tmp)</c>): a STICKY
	/// object the mover controls travels with the mover even across owners.
	/// </summary>
	[Test]
	public async ValueTask TeleportingAcrossOwnersKeepsStickyObjectsTheMoverControls()
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ControlledStickyOwner");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ControlledStickyMover");

		var home = await Dig("ControlledStickyHome");
		var start = await Dig("ControlledStickyStart");
		var elsewhere = await Dig("ControlledStickyElsewhere");

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@chown/preserve {elsewhere}={owner.DbRef}"));

		var sticky = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "ControlledStickyItem");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {sticky}={home}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {sticky}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@chown/preserve {sticky}={mover.DbRef}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={start}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {sticky}={mover.DbRef}"));

		var result = await MoveService.SafeTel(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(elsewhere)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, mover.DbRef, "test");

		// The control: luggage stays on the mover whenever the teleport does not happen at all, so
		// the move has to be shown to have happened before its location says anything about safe_tel.
		await Assert.That(result.Value).IsTypeOf<Success>();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(elsewhere));

		await Assert.That(await LocationOf(sticky.ToString()))
			.IsEqualTo(BareDbref(mover.DbRef.ToString()));
	}

	/// <summary>
	/// <c>safe_tel</c>'s last condition (<c>move.c:311</c>, <c>Home(tmp) != player</c>): a STICKY
	/// object homed to the mover is not sent home, because home is where it already is.
	/// </summary>
	/// <remarks>
	/// Sending it anyway would leave it in the same place, so the guard is invisible in the
	/// object's location. It is visible in the triads: the skipped <c>enter_room</c> would fire the
	/// object's own AMOVE (<c>move.c:96</c>), which is what this asserts did not happen. That needs
	/// <c>nomovemsgs</c> off, since <c>moveit</c> gates the move triad on it.
	/// </remarks>
	[Test]
	public async ValueTask TeleportingAcrossOwnersKeepsStickyObjectsHomedToTheMover()
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HomedStickyOwner");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HomedStickyMover");

		var start = await Dig("HomedStickyStart");
		var elsewhere = await Dig("HomedStickyElsewhere");

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@chown/preserve {elsewhere}={owner.DbRef}"));

		// Owned by God, so the mover does not control it; homed to the mover, so it stays anyway.
		var sticky = await TestIsolationHelpers.CreateTestThingAsync(
			GodParser, ConnectionService, "HomedStickyItem");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {sticky}={mover.DbRef}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {sticky}=STICKY"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={start}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {sticky}={mover.DbRef}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&AMOVE {sticky}=&MOVED me=yes"));

		await MoveService.SafeTel(GodParser, (await Node(mover.DbRef)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(elsewhere)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: false, mover.DbRef, "test");
		await Scheduler.SettleForTestsAsync();

		await Assert.That(await LocationOf(sticky.ToString()))
			.IsEqualTo(BareDbref(mover.DbRef.ToString()));

		var moved = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({sticky}/MOVED)]"));
		await Assert.That(moved.ToPlainText().Trim()).IsEqualTo(string.Empty);

		// Positive control: an empty MOVED only means the skip fired if the AMOVE would otherwise
		// have run. Move the item itself and the triad must set it.
		await MoveService.EnterRoom(GodParser, (await Node(sticky.ToString())).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(elsewhere)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: false, mover.DbRef, "test");
		await Scheduler.SettleForTestsAsync();

		var movedNow = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({sticky}/MOVED)]"));
		await Assert.That(movedNow.ToPlainText().Trim()).IsEqualTo("yes");
	}

	/// <summary>
	/// <c>could_doit</c> (<c>src/predicat.c:75</c>) is the exit's basic lock, and a failed one runs
	/// <c>fail_lock(player, exit, Basic_Lock, …)</c> (<c>src/move.c:516</c>) — which evaluates the
	/// <c>@fail</c> attribute rather than echoing its stored text.
	/// </summary>
	[Test]
	public async ValueTask AnExitWhoseBasicLockFailsRunsTheFailureTriad()
	{
		var (mover, from, _, exit) = await Corridor("Locked");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@lock {exit}=#0"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&FAILURE {exit}=The door is [switch(1,1,stuck)]."));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		// Evaluated, not echoed raw.
		await Assert.That(seen.Any(m => m == "The door is stuck.")).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(from));
	}

	/// <summary>
	/// The leave lock on the room the mover is standing in is evaluated before the exit's own lock
	/// (<c>src/move.c:441</c>), and fails through <c>LFAIL</c>.
	/// </summary>
	[Test]
	public async ValueTask AFailedLeaveLockRunsTheLeaveFailureTriad()
	{
		var (mover, from, _, _) = await Corridor("LeaveLocked");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@lock/leave {from}=#0"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&LFAIL {from}=The walls hold you."));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		await Assert.That(seen.Any(m => m == "The walls hold you.")).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(from));
	}

	/// <summary>
	/// <c>did_it_with(player, exit, "SUCCESS", …)</c> then <c>did_it(player, exit, "DROP", …, var_dest)</c>
	/// (<c>src/move.c:480-484</c>).
	/// </summary>
	[Test]
	public async ValueTask AnExitFiresItsSuccessTriadAndItsDropTriadInTheDestination()
	{
		var (mover, _, to, exit) = await Corridor("Triads");
		var greeter = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TriadGreet");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {greeter.DbRef}={to}"));

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&SUCCESS {exit}=You slip through."));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&ODROP {exit}=slips in."));

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));
		await Assert.That(moverSaw.Any(m => m == "You slip through.")).IsTrue();

		// @odrop on an exit is shown where the mover arrives (move.c:483, loc = var_dest).
		var greeterSaw = WebAppFactoryArg.Notifications.For(greeter.DbRef).ToList();
		await Assert.That(greeterSaw.Any(m => m == $"{mover.Name} slips in.")).IsTrue();
	}

	/// <summary>
	/// Every write must name the container it came out of. A <c>MoveObjectCommand</c> sent without
	/// one falls back to the global <c>CacheTags.ObjectContents</c> tag, which drops every
	/// container's cached contents on every step through an exit.
	/// </summary>
	/// <remarks>
	/// This has to observe the INVALIDATION, not the value. <c>CacheTags.ObjectContents</c> is
	/// over-invalidation, never wrong answers, so nothing observable downstream distinguishes the two:
	/// an <c>lcon()</c> re-reads and returns the identical list either way, and a bystander's cache
	/// entry is repopulated on the next read regardless. The declared tag set is the observable, and
	/// <c>engine-data-trunk.md</c> makes it the contract — caching policy is data on the request.
	/// </remarks>
	[Test]
	public async ValueTask AMoveExpiresOnlyTheTwoContainersItNames()
	{
		var origin = DBRef.Parse(await Dig("TagOrigin"));
		var destination = DBRef.Parse(await Dig("TagDest"));
		var thing = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "TagThing");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {thing}={origin}"));

		var mover = (await Mediator.Send(new GetObjectNodeQuery(thing))).Expect<AnySharpObject>().AsOptionalContent.Expect<AnySharpContent>();
		var into = (await Mediator.Send(new GetObjectNodeQuery(destination))).Expect<AnySharpObject>().AsOptionalContainer.Expect<AnySharpContainer>();

		var move = new MoveObjectCommand(mover, into, origin);

		await Assert.That(move.CacheTags).Contains(CacheKeys.ContentsTag(origin.Number))
			.Because("the origin's contents list is what the move actually changes");
		await Assert.That(move.CacheTags).Contains(CacheKeys.ContentsTag(destination.Number));
		await Assert.That(move.CacheTags).DoesNotContain(CacheTags.ObjectContents)
			.Because("expiring every container in the game is what naming the origin exists to avoid");
		await Assert.That(move.CacheKeys).Contains(CacheKeys.Contents(origin));
		await Assert.That(move.CacheKeys).Contains(CacheKeys.Contents(destination));
	}

	/// <summary>
	/// <c>GOTO</c> hands <see cref="IMoveService.EnterRoom"/> the caller's parser, so the counters
	/// that bound an evaluation still bound the move it makes.
	/// </summary>
	/// <remarks>
	/// This is the one assertion in the class that can see the command's wiring. Every other test
	/// calls <c>EnterRoom</c> itself, so a <c>GOTO</c> that built a fresh parser — fresh counters,
	/// no bound at all — would leave all of them green.
	/// </remarks>
	[Test]
	public async ValueTask GotoHandsTheMovePipelineTheCallersCounters()
	{
		var (mover, from, to, _) = await Corridor("CounterThread");

		ParserState AsMover(InvocationCounter depth) => GodParser.CurrentState with
		{
			Executor = mover.DbRef,
			Enactor = mover.DbRef,
			Caller = mover.DbRef,
			MoveDepth = depth
		};

		// One frame past enter_room's cap (move.c:232): the move must be abandoned.
		var pastCap = new InvocationCounter();
		for (var i = 0; i < 16; i++)
		{
			pastCap.Increment();
		}

		await GodParser.Push(AsMover(pastCap)).CommandParse(MarkupText.Plain("goto out"));

		await Assert.That(await LocationOf(mover.DbRef.ToString()))
			.IsEqualTo(BareDbref(from))
			.Because("GOTO must spend the caller's MoveDepth, not a counter of its own");

		// Control: the same walk on a fresh counter goes through, so the refusal above is the
		// counter and not the corridor.
		await GodParser.Push(AsMover(new InvocationCounter())).CommandParse(MarkupText.Plain("goto out"));

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(to));
	}

	/// <summary>
	/// <c>follower_command</c> (<c>src/move.c:1458</c>) re-issues the leader's <c>GOTO</c> for every
	/// follower who was standing with them.
	/// </summary>
	[Test]
	public async ValueTask AFollowerTrailsItsLeaderThroughAnExit()
	{
		var (leader, from, to, _) = await Corridor("Follow");
		var follower = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "FollowTrail");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {follower.DbRef}={from}"));
		await GodParser.CommandParse(follower.Handle, ConnectionService, MarkupText.Plain($"follow {leader.Name}"));
		await GodParser.CommandParse(leader.Handle, ConnectionService, MarkupText.Plain("out"));
		await Scheduler.SettleForTestsAsync();

		await Assert.That(await LocationOf(follower.DbRef.ToString())).IsEqualTo(BareDbref(to));
	}

	/// <summary>
	/// <c>Connected(follower) || IsThing(follower)</c> (<c>src/move.c:1481</c>): a player who is not
	/// logged in is left where they stood rather than walked around the game by whoever they last
	/// followed. The FOLLOWERS attribute outlives the connection, so nothing else stops this.
	/// </summary>
	[Test]
	public async ValueTask ALoggedOutFollowerIsLeftBehind()
	{
		var (leader, from, _, _) = await Corridor("FollowOffline");
		var follower = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "FollowOfflineTrail");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {follower.DbRef}={from}"));
		await GodParser.CommandParse(follower.Handle, ConnectionService, MarkupText.Plain($"follow {leader.Name}"));

		await ConnectionService.Disconnect(follower.Handle);

		await GodParser.CommandParse(leader.Handle, ConnectionService, MarkupText.Plain("out"));
		await Scheduler.SettleForTestsAsync();

		await Assert.That(await LocationOf(follower.DbRef.ToString()))
			.IsEqualTo(BareDbref(from))
			.Because("follower_command skips a follower that is neither connected nor a thing");
	}

	/// <summary>
	/// <c>Dark(Location(follower)) &amp;&amp; !Light(leader)</c> (<c>src/move.c:1482</c>): a departure
	/// the follower could not have seen is not one they can follow. The leader here is not
	/// <c>DarkLegal</c> — the room is what hides them.
	/// </summary>
	[Test]
	public async ValueTask AFollowerInADarkRoomDoesNotSeeAnUnlitLeaderLeave()
	{
		var (leader, from, _, _) = await Corridor("FollowDark");
		var follower = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "FollowDarkTrail");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {follower.DbRef}={from}"));
		await GodParser.CommandParse(follower.Handle, ConnectionService, MarkupText.Plain($"follow {leader.Name}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {from}=DARK"));

		await GodParser.CommandParse(leader.Handle, ConnectionService, MarkupText.Plain("out"));
		await Scheduler.SettleForTestsAsync();

		await Assert.That(await LocationOf(follower.DbRef.ToString()))
			.IsEqualTo(BareDbref(from))
			.Because("the leader is neither lit nor visible, so there was nothing to follow");
	}

	/// <summary>
	/// <c>@teleport/silent</c> passes <c>nomovemsgs</c> to <c>safe_tel</c> and skips the <c>TPORT</c>
	/// triad (<c>src/wiz.c:568-579</c>). It reaches neither the <c>ENTER</c> triad nor the automatic
	/// look, both of which are inside <c>enter_room</c> below that flag.
	/// </summary>
	[Test]
	public async ValueTask SilentTeleportSuppressesTheMoveTriadButNotTheEnterTriad()
	{
		var destination = await Dig("SilentSplit");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "SilentSplitMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&AMOVE {mover.DbRef}=&MOVED me=yes"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&AENTER {destination}=&ENTERED me=yes"));

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@teleport/silent {mover.DbRef}={destination}"));
		await Scheduler.SettleForTestsAsync();

		var moved = await GodParser.FunctionParse(MarkupText.Plain($"[get({mover.DbRef}/MOVED)]"));
		var entered = await GodParser.EvaluateAsync(MarkupText.Plain($"[get({destination}/ENTERED)]"));

		await Assert.That(moved!.Message.ToPlainText().Trim()).IsEmpty();
		await Assert.That(entered.ToPlainText().Trim()).IsEqualTo("yes");
	}

	/// <summary>
	/// <c>did_it_with(victim, victim, "TPORT", …, "OTPORT", …, "ATPORT", …)</c>
	/// (<c>src/wiz.c:578</c>) — the attributes are <c>TPORT</c>, not <c>TELEPORT</c>.
	/// </summary>
	[Test]
	public async ValueTask TeleportFiresTheTportTriad()
	{
		var destination = await Dig("TportDest");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TportMover");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&TPORT {mover.DbRef}=The world folds."));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(1, ConnectionService,
				MarkupText.Plain($"@teleport {mover.DbRef}={destination}")));

		await Assert.That(seen.Any(m => m == "The world folds.")).IsTrue();
	}

	/// <summary>
	/// <c>did_it_with(player, exit, "SUCCESS", …, NOTHING, Location(player), NOTHING, …)</c>
	/// (<c>src/move.c:480-482</c>): the exit's success triad runs with the room being LEFT in
	/// <c>%0</c>, not with the destination and not with nothing.
	/// </summary>
	[Test]
	public async ValueTask AnExitsSuccessTriadSeesTheRoomBeingLeftInEnvZero()
	{
		var (mover, from, to, exit) = await Corridor("SuccessEnv");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&SUCCESS {exit}=%0"));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("out")));

		await Assert.That(seen.Any(m => BareDbref(m.Trim()) == BareDbref(from)))
			.IsTrue()
			.Because($"%0 must be the departure room {BareDbref(from)}, not {BareDbref(to)} or empty");
	}

	/// <summary>
	/// <c>recursive_member(destination, victim, 0) || (victim == destination)</c> (<c>src/wiz.c:440</c>)
	/// answers "Bad destination." and returns — before <c>OXTPORT</c>, so a refused teleport never
	/// tells the room that someone left.
	/// </summary>
	[Test]
	public async ValueTask ARefusedTeleportAnnouncesNoDeparture()
	{
		var teleporter = await Wizard("BadDestTeleporter");
		var room = await Dig("BadDestRoom");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "BadDestBox");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));

		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "BadDestWatcher");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcher.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&OXTPORT {box}=folds out of the world."));

		var watcherBefore = WebAppFactoryArg.Notifications.CountFor(watcher.DbRef);

		var teleporterSaw = await MessagesWhile(teleporter.DbRef, async () =>
			await As(teleporter.Handle, $"@teleport {box}={box}"));

		var watcherSaw = WebAppFactoryArg.Notifications.For(watcher.DbRef).Skip(watcherBefore).ToList();

		await Assert.That(teleporterSaw.Any(m => m == ErrorMessages.Notifications.BadDestination)).IsTrue();
		await Assert.That(watcherSaw.Any(m => m.Contains("folds out of the world."))).IsFalse();
		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>src/wiz.c:585-588</c>: the TELEPORTER is told "Teleported.", and only when the victim is
	/// someone other than themselves.
	/// </summary>
	[Test]
	public async ValueTask TeleportingSomeoneElseConfirmsToTheTeleporterAndNotToThemselves()
	{
		var teleporter = await Wizard("ConfirmTeleporter");
		var destination = await Dig("ConfirmDest");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ConfirmMover");

		var teleporterSaw = await MessagesWhile(teleporter.DbRef, async () =>
			await As(teleporter.Handle, $"@teleport {mover.DbRef}={destination}"));

		await Assert.That(teleporterSaw.Any(m => m == ErrorMessages.Notifications.Teleported)).IsTrue();

		// JUMP_OK because the mover is a mortal and does not own this room: tport_dest_ok
		// (wiz.c:302) is what admits a stranger, and without the flag the move is refused before
		// wiz.c:585 is reached at all — which would make the silence below prove nothing.
		var elsewhere = await OpenRoom("ConfirmSelf");
		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService,
				MarkupText.Plain($"@teleport {elsewhere}")));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.Teleported))
			.IsFalse()
			.Because("victim == player is exactly the case wiz.c:585 excludes");

		// The control: a @teleport that was refused outright would say nothing either.
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(elsewhere))
			.Because("the silence has to come from the victim==player branch, not from a failed move");
	}

	/// <summary>
	/// <c>src/wiz.c:483</c>: sending a player TO a player lands them beside that player.
	/// <c>@teleport/inside</c> is what asks for the containment instead.
	/// </summary>
	[Test]
	public async ValueTask TeleportingAPlayerToAPlayerLandsBesideThemUnlessInside()
	{
		var room = await Dig("InsideRoom");
		var host = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "InsideHost");
		var guest = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "InsideGuest");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {host.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport {guest.DbRef}={host.DbRef}"));

		await Assert.That(await LocationOf(guest.DbRef.ToString()))
			.IsEqualTo(BareDbref(room))
			.Because("without /inside the guest arrives in the host's room, not in the host");

		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@teleport/inside {guest.DbRef}={host.DbRef}"));

		await Assert.That(await LocationOf(guest.DbRef.ToString()))
			.IsEqualTo(BareDbref(host.DbRef.ToString()));
	}

	/// <summary>
	/// <c>Tel_Anywhere(x) = Hasprivs(x) || has_power_by_name(x, "TPORT_ANYWHERE")</c>
	/// (<c>hdrs/mushdb.h:17-18</c>), where <c>Hasprivs</c> is God, Wizard <b>or Royalty</b>
	/// (<c>hdrs/dbdefs.h:195</c>). The refusal at <c>wiz.c:446</c> — a mortal cannot make a player a
	/// destination for another player at all — must therefore let Royalty and a
	/// <c>Tport_Anywhere</c>-power holder through exactly as it lets a Wizard through, even though
	/// neither is a Wizard.
	/// </summary>
	[Test]
	[Arguments("ROYALTY", null)]
	[Arguments(null, "Tport_Anywhere")]
	public async ValueTask ARoyaltyOrTportAnywherePlayerPassesTheSamePlayerToPlayerCheckAsAWizard(
		string? flag, string? power)
	{
		var room = await Dig("TelAnywhereRoom");
		var host = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelAnywhereHost");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelAnywhereMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {host.DbRef}={room}"));

		if (flag is not null)
		{
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {mover.DbRef}={flag}"));
		}

		if (power is not null)
		{
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@power {mover.DbRef}={power}"));
		}

		// wiz.c:446 fires on a plain mortal self-teleporting onto another player: neither flag nor
		// power is Wizard, so a predicate that only tested IsWizard() would refuse this exactly as it
		// would refuse a mortal.
		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService,
				MarkupText.Plain($"@teleport me={host.DbRef}")));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.BadDestination))
			.IsFalse()
			.Because("Royalty and a Tport_Anywhere holder are Tel_Anywhere just like a Wizard");
		await Assert.That(await LocationOf(mover.DbRef.ToString()))
			.IsEqualTo(BareDbref(room))
			.Because("without /inside the mover lands beside the host, in the host's room");
	}

	/// <summary>
	/// The mortal control for <see cref="ARoyaltyOrTportAnywherePlayerPassesTheSamePlayerToPlayerCheckAsAWizard"/>:
	/// without Wizard, Royalty or <c>Tport_Anywhere</c>, <c>wiz.c:446</c> refuses before the move.
	/// </summary>
	[Test]
	public async ValueTask AMortalCannotTeleportSelfOntoAnotherPlayer()
	{
		var room = await Dig("TelAnywhereMortalRoom");
		var host = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelAnywhereMortalHost");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelAnywhereMortalMover");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {host.DbRef}={room}"));

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService,
				MarkupText.Plain($"@teleport me={host.DbRef}")));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.BadDestination)).IsTrue();
	}

	/// <summary>
	/// <c>do_enter</c> hands the whole move to <c>safe_tel</c> (<c>src/move.c:962</c>), which reaches
	/// <c>moveit</c>'s enter triad exactly once. A command that fires the triad itself as well shows
	/// up here as a doubled message.
	/// </summary>
	[Test]
	public async ValueTask EnteringAContainerFiresItsEnterTriadExactlyOnce()
	{
		var room = await Dig("EnterOnce");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "EnterOnceMover");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "EnterBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&ENTER {box}=You squeeze inside."));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain($"enter {box}")));

		await Assert.That(seen.Count(m => m == "You squeeze inside.")).IsEqualTo(1);
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(box.ToString()));
	}

	/// <summary>
	/// <c>fail_lock(player, thing, Enter_Lock, "Permission denied.", NOTHING)</c>
	/// (<c>src/move.c:954</c>): the <c>EFAIL</c> attribute is evaluated, not echoed, and
	/// <c>OEFAIL</c> reaches the room the mover is standing in.
	/// </summary>
	[Test]
	public async ValueTask AFailedEnterLockRunsTheEnterFailureTriad()
	{
		var room = await Dig("EfailRoom");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "EfailMover");
		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "EfailWatch");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "EfailBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcher.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@lock/enter {box}=#0"));
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&EFAIL {box}=The lid is [switch(1,1,shut)]."));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&OEFAIL {box}=rattles the lid."));

		var watcherBefore = WebAppFactoryArg.Notifications.CountFor(watcher.DbRef);

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain($"enter {box}")));

		await Assert.That(seen.Any(m => m == "The lid is shut.")).IsTrue();
		await Assert.That(WebAppFactoryArg.Notifications.For(watcher.DbRef).Skip(watcherBefore)
			.Any(m => m.Contains("rattles the lid."))).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// With no <c>EFAIL</c> to evaluate, <c>fail_lock</c>'s default is <c>"Permission denied."</c>
	/// (<c>src/move.c:954</c>) — and a container that is neither <c>ENTER_OK</c> nor controlled takes
	/// exactly that path rather than a separate message of its own (<c>move.c:952-955</c>).
	/// </summary>
	[Test]
	public async ValueTask EnteringSomethingNotEnterOkIsTheSameRefusalAsAFailedEnterLock()
	{
		var room = await Dig("NotEnterOkRoom");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NotEnterOkMover");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "NotEnterOkBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&EFAIL {box}=Not a chance."));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain($"enter {box}")));

		await Assert.That(seen.Any(m => m == "Not a chance.")).IsTrue()
			.Because("move.c:952-955 is one condition and one fail_lock, so EFAIL covers both halves");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>do_enter</c> adds <c>MAT_ABSOLUTE</c> to its match flags only for <c>Hasprivs</c>
	/// (<c>src/move.c:930-931</c>). Without that gate <c>enter #N</c> is a free teleport: any mortal
	/// who learns the dbref of an <c>ENTER_OK</c> thing anywhere in the game walks into it.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async ValueTask OnlyAPrivilegedPlayerMayEnterARemoteThingByDbref(bool privileged)
	{
		var here = await Dig("RemoteEnterHere");
		var elsewhere = await Dig("RemoteEnterElsewhere");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "RemoteEnterMover");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "RemoteEnterBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={elsewhere}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={here}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));

		if (privileged)
		{
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {mover.DbRef}=WIZARD"));
		}

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService,
				MarkupText.Plain($"enter #{box.Number}")));

		if (privileged)
		{
			await Assert.That(await LocationOf(mover.DbRef.ToString()))
				.IsEqualTo(BareDbref(box.ToString()))
				.Because("Hasprivs carries MAT_ABSOLUTE and is exempt from the same-room test (move.c:930-931, 946-948)");
		}
		else
		{
			await Assert.That(seen.Any(m => m == ErrorMessages.Notifications.CantSeeThat)).IsTrue()
				.Because("without MAT_ABSOLUTE the dbref is not a name a mortal can match at all");
			await Assert.That(await LocationOf(mover.DbRef.ToString()))
				.IsEqualTo(BareDbref(here))
				.Because("a mortal naming a remote ENTER_OK thing by dbref must not move");
		}
	}

	/// <summary>
	/// <c>MAT_PLAYER</c> resolves <c>*Name</c> game-wide, so stripping <c>MAT_ABSOLUTE</c> is not on
	/// its own enough: <c>src/move.c:946-948</c> refuses any non-<c>Hasprivs</c> enter whose target is
	/// not in the mover's own location, whatever scope matched it.
	/// </summary>
	[Test]
	public async ValueTask AMortalCannotEnterARemotePlayerMatchedByStarName()
	{
		var here = await Dig("StarEnterHere");
		var elsewhere = await Dig("StarEnterElsewhere");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "StarEnterMover");
		var host = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "StarEnterHost");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {host.DbRef}={elsewhere}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={here}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {host.DbRef}=ENTER_OK"));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService,
				MarkupText.Plain($"enter *{host.Name}")));

		await Assert.That(seen.Any(m => m == ErrorMessages.Notifications.DontSeeThatHere)).IsTrue()
			.Because("move.c:947 answers a remote enter with \"I don't see that here.\"");
		await Assert.That(await LocationOf(mover.DbRef.ToString()))
			.IsEqualTo(BareDbref(here))
			.Because("only Hasprivs may enter something that is not in the mover's location");
	}

	/// <summary>
	/// <c>do_leave</c> is <c>enter_room(player, Location(loc), …)</c> (<c>src/move.c:986</c>), whose
	/// leave triad fires once and whose automatic look is the command's only look.
	/// </summary>
	[Test]
	public async ValueTask LeavingAContainerFiresItsLeaveTriadExactlyOnce()
	{
		var roomName = TestIsolationHelpers.GenerateUniqueName("LeaveOnce");
		var room = (await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@dig {roomName}"))).Message.ToPlainText().Trim();
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveOnceMover");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "LeaveBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&LEAVE {box}=You climb out."));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={box}"));

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("leave")));

		await Assert.That(seen.Count(m => m == "You climb out.")).IsEqualTo(1);

		// enter_room's look is the only one: a trailing `look` in the command would name the room twice.
		await Assert.That(seen.Count(m => m.Contains(roomName, StringComparison.Ordinal))).IsEqualTo(1);
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>IsRoom(loc)</c>, <c>NoLeave(loc)</c> and a failed leave lock are the same
	/// <c>fail_lock(player, loc, Leave_Lock, "You can't leave.", NOTHING)</c> (<c>src/move.c:981-983</c>),
	/// so each runs the <c>LFAIL</c> triad rather than a message of its own.
	/// </summary>
	[Test]
	[Arguments("NO_LEAVE")]
	[Arguments(null)]
	public async ValueTask LeavingSomethingThatRefusesRunsTheLeaveFailureTriad(string? flag)
	{
		var room = await Dig("LfailRoom");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LfailMover");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "LfailBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&LFAIL {box}=The lid won't budge."));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={box}"));

		if (flag is null)
		{
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@lock/leave {box}=#0"));
		}
		else
		{
			await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}={flag}"));
		}

		var seen = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("leave")));

		await Assert.That(seen.Any(m => m == "The lid won't budge.")).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(box.ToString()));
	}

	/// <summary>
	/// <c>do_move</c>'s home branch (<c>src/move.c:407-418</c>): one broadcast to the room, three
	/// identical lines to the mover, then <c>safe_tel</c>.
	/// </summary>
	[Test]
	public async ValueTask GoingHomeSaysSoThreeTimesAndTellsTheRoom()
	{
		var room = await Dig("HomeStart");
		var home = await Dig("HomeTarget");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HomeMover");
		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HomeWatch");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {mover.DbRef}={home}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcher.DbRef}={room}"));

		var watcherBefore = WebAppFactoryArg.Notifications.CountFor(watcher.DbRef);

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("home")));

		await Assert.That(moverSaw.Count(m => m == ErrorMessages.Notifications.NoPlaceLikeHome)).IsEqualTo(3);
		await Assert.That(WebAppFactoryArg.Notifications.For(watcher.DbRef).Skip(watcherBefore)
			.Any(m => m.Contains($"{mover.Name} goes home."))).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(home));
	}

	/// <summary>
	/// <c>move.c:407</c> gates the broadcast on both the mover and the room it stands in being lit;
	/// a Dark mover leaves without announcing it.
	/// </summary>
	[Test]
	public async ValueTask ADarkMoverGoesHomeWithoutTellingTheRoom()
	{
		var room = await Dig("DarkHomeStart");
		var home = await Dig("DarkHomeTarget");
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DarkHomeMover");
		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DarkHomeWatch");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@link {mover.DbRef}={home}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {mover.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {watcher.DbRef}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {mover.DbRef}=DARK"));

		var watcherBefore = WebAppFactoryArg.Notifications.CountFor(watcher.DbRef);

		await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("home"));

		await Assert.That(WebAppFactoryArg.Notifications.For(watcher.DbRef).Skip(watcherBefore)
			.Any(m => m.Contains("goes home."))).IsFalse();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(home));
	}

	/// <summary>
	/// <c>do_enter</c> opens with <c>if (!Mobile(player)) return;</c> (<c>src/move.c:928</c>), before
	/// it matches anything. <c>ENTER</c> is <c>CB.Default</c>, so <c>@force</c> and <c>@trigger</c> can
	/// run it with a room as executor — and a room is not content, so asking it where it stands throws
	/// instead of refusing.
	/// </summary>
	[Test]
	public async ValueTask EnterRefusesARoomExecutorRatherThanThrowing()
	{
		var room = await Dig("RoomEnterExecutor");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "RoomEnterExecutorBox");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {box}={room}"));
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {box}=ENTER_OK"));
		// Hasprivs is what admits MAT_ABSOLUTE (move.c:930-931); without it the room never matches the
		// target at all and the command returns before it can misread the executor.
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {room}=WIZARD"));

		var roomDbRef = DBRef.Parse(room);
		var asRoom = GodParser.CurrentState with
		{
			Executor = roomDbRef,
			Enactor = roomDbRef,
			Caller = roomDbRef
		};

		var result = await GodParser.Push(asRoom).CommandParse(MarkupText.Plain($"enter #{box.Number}"));

		// A command that throws is caught by the visitor and answered with an exception report, so the
		// empty CallState is what says the guard refused rather than AsContent blowing up.
		await Assert.That(result.Message.ToPlainText()).IsEmpty()
			.Because("move.c:928 refuses a non-Mobile silently, before anything can throw");
		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(room))
			.Because("nothing moved, because a room cannot enter anything");
	}

	/// <summary>
	/// <c>do_teleport_one</c> moves an exit by rewriting its <c>Source</c> and returns before
	/// <c>safe_tel</c> is reached (<c>src/wiz.c:450-479</c>), so neither Penn's <c>safe_tel</c> nor
	/// SharpMUSH's sees one by way of <c>@TELEPORT</c> — nor of <c>tel()</c>, which shares that branch
	/// through <c>TeleportHelpers</c>. An exit IS <c>AnySharpContent</c> though, so the callers that
	/// reach <c>SafeTel</c> directly — <c>GOTO</c>'s non-room destination, and this test — still hand it
	/// one; it is not a container, and reading its contents to strip them throws.
	/// </summary>
	[Test]
	public async ValueTask SafeTelRefusesAnExitRatherThanReadingItAsAContainer()
	{
		var (_, _, _, exit) = await Corridor("ExitSafeTel");
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ExitSafeTelOwner");
		var destination = await Dig("ExitSafeTelDestination");

		// move.c:294 short-circuits to a plain enter_room when both ends share an owner; the
		// stripping pass is only reached across owners.
		await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@chown/preserve {destination}={owner.DbRef}"));

		var result = await MoveService.SafeTel(GodParser, (await Node(exit)).AsOptionalContent.Expect<AnySharpContent>(),
			(await Node(destination)).AsOptionalContainer.Expect<AnySharpContainer>(), noMoveMsgs: true, new DBRef(1), "test");

		await Assert.That(result.Value).IsTypeOf<Error<string>>()
			.Because("only a Mobile is moved by enter_room (move.c:243)");
		await Assert.That(await LocationOf(exit)).IsNotEqualTo(BareDbref(destination));
	}

	// --- Lane H: @TELEPORT authority (issues #1068 - #1073) ------------------------------------

	private async Task God(string command)
		=> await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain(command));

	private async Task As(long handle, string command)
		=> await GodParser.CommandParse(handle, ConnectionService, MarkupText.Plain(command));

	/// <summary>A room dug by God and handed to <paramref name="owner"/>, so a mortal controls it.</summary>
	private async Task<string> OwnedRoom(string prefix, DBRef owner)
	{
		var room = await Dig(prefix);
		await God($"@chown/preserve {room}={owner}");
		return room;
	}

	/// <summary>
	/// A room any mortal may teleport into: <c>tport_dest_ok</c> (<c>wiz.c:302</c>) admits a stranger
	/// only to a JUMP_OK room, so every destination in these tests that is not owned by the teleporter
	/// has to carry the flag or the destination gate refuses before the check under test is reached.
	/// </summary>
	private async Task<string> OpenRoom(string prefix)
	{
		var room = await Dig(prefix);
		await God($"@set {room}=JUMP_OK");
		return room;
	}

	/// <summary>
	/// <c>tport_control_ok</c> (<c>wiz.c:345</c>): controlling the room something stands in is authority
	/// enough to evict it. The old gate was <c>controls(player, victim)</c> alone, which refused every
	/// legitimate eviction a room owner could perform.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ARoomOwnerMayEvictAnObjectTheyDoNotOwn(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "EvictOwner");
		var room = await OwnedRoom("EvictRoom", owner.DbRef);
		var destination = await OwnedRoom("EvictDest", owner.DbRef);
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "EvictBox");

		await God($"@teleport/silent {box}={room}");
		await God($"@teleport/silent {owner.DbRef}={room}");

		await Teleport(owner.Handle, via, box.ToString(), destination);

		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(destination))
			.Because("owning the room the box stands in is authority to move it out of that room");
	}

	/// <summary>
	/// <c>wiz.c:345</c>: "mortals can't @tel HEAVY players just on basis of location ownership".
	/// The room owner from <see cref="ARoomOwnerMayEvictAnObjectTheyDoNotOwn"/>, refused by one flag.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ARoomOwnerMayNotEvictAHeavyObjectTheyDoNotOwn(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "HeavyOwner");
		var room = await OwnedRoom("HeavyRoom", owner.DbRef);
		var destination = await OwnedRoom("HeavyDest", owner.DbRef);
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "HeavyBox");

		await God($"@teleport/silent {box}={room}");
		await God($"@teleport/silent {owner.DbRef}={room}");
		await God($"@set {box}=HEAVY");

		var ownerSaw = await MessagesWhile(owner.DbRef, async () =>
			await Teleport(owner.Handle, via, box.ToString(), destination));

		await Assert.That(ownerSaw.Any(m => m.StartsWith("Permission denied. You do not control "))).IsTrue();
		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(room))
			.Because("HEAVY is exactly the case location ownership does not cover");
	}

	/// <summary>
	/// <c>Tel_Anything</c> (<c>hdrs/mushdb.h:19</c>) is seeded as the <c>Tport_Anything</c> power and
	/// was read nowhere: it waives the authority check over the victim entirely.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask TportAnythingMovesSomethingTheTeleporterDoesNotControl(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "AnythingMover");
		var room = await Dig("AnythingRoom");
		var destination = await OpenRoom("AnythingDest");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "AnythingBox");

		await God($"@teleport/silent {box}={room}");
		await God($"@teleport/silent {mover.DbRef}={room}");

		// The control: without the power, neither the box nor the room it stands in is theirs.
		await Teleport(mover.Handle, via, box.ToString(), destination);
		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(room));

		await God($"@power {mover.DbRef}=Tport_Anything");
		await Teleport(mover.Handle, via, box.ToString(), destination);

		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(destination))
			.Because("Tel_Anything is the whole of tport_control_ok for a holder");
	}

	/// <summary>
	/// A <c>Tport_Anything</c> held with a reach (RhostMUSH's TEL_ANYTHING at a level) moves what holders
	/// of that role or a lower one own, and not what #1 owns.
	/// </summary>
	[Test]
	public async ValueTask TportAnythingWithAReachMovesOnlyWhatItReaches()
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ReachMover");
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ReachOwner");
		var room = await Dig("ReachRoom");
		var destination = await OpenRoom("ReachDest");
		var godsBox = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ReachGodBox");
		var playersBox = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ReachPlayerBox");

		await God($"@chown {playersBox}={owner.DbRef}");
		await God($"@teleport/silent {godsBox}={room}");
		await God($"@teleport/silent {playersBox}={room}");
		await God($"@teleport/silent {mover.DbRef}={room}");
		await God($"@permission/allow {mover.DbRef}=game.tport_anything/moderator");

		await Teleport(mover.Handle, Via.Command, godsBox.ToString(), destination);
		await Teleport(mover.Handle, Via.Command, playersBox.ToString(), destination);

		await Assert.That(await LocationOf(godsBox.ToString())).IsEqualTo(BareDbref(room))
			.Because("#1 ranks above moderator, out of the power's reach");
		await Assert.That(await LocationOf(playersBox.ToString())).IsEqualTo(BareDbref(destination))
			.Because("a player with no staff role ranks below moderator");
	}

	/// <summary>
	/// <c>wiz.c:572</c>: a FIXED player moves nothing, including themselves. FIXED is read on the
	/// OWNER (<c>hdrs/dbdefs.h:84</c>), and the teleport path read it nowhere at all.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AFixedPlayerTeleportsNothingAtAll(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "FixedMover");
		var room = await OpenRoom("FixedRoom");
		var destination = await OpenRoom("FixedDest");

		await God($"@teleport/silent {mover.DbRef}={room}");
		await God($"@set {mover.DbRef}=FIXED");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.PermissionDeniedTeleportFixed)).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		await God($"@set {mover.DbRef}=!FIXED");
		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("the refusal has to come from FIXED and nothing else in the setup");
	}

	/// <summary>
	/// <c>wiz.c:543</c> reads NO_TEL off <c>absolute_room(victim)</c>. Reading the immediate container
	/// instead let anyone step around a room's NO_TEL by standing inside a vehicle parked in it.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask NoTelIsReadOnTheAbsoluteRoomNotTheImmediateContainer(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NoTelNestedMover");
		var room = await Dig("NoTelNestedRoom");
		var destination = await OpenRoom("NoTelNestedDest");
		var vehicle = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "NoTelVehicle");

		await God($"@teleport/silent {vehicle}={room}");
		await God($"@set {vehicle}=ENTER_OK");
		await God($"@teleport/silent {mover.DbRef}={room}");
		await As(mover.Handle, $"enter {vehicle}");

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()))
			.Because("the whole point is that the immediate container is not the room");

		await God($"@set {room}=NO_TEL");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.TeleportsNotAllowed)).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()));

		await God($"@set {room}=!NO_TEL");
		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("the refusal has to come from the room's NO_TEL and nothing else");
	}

	/// <summary>
	/// PennMUSH <c>do_dig</c> (<c>src/create.c:518-521</c>): <c>@dig/teleport</c> runs
	/// <c>@teleport me=#room</c> once the room is dug. The switch was declared and never read.
	/// </summary>
	[Test]
	public async ValueTask DigTeleportMovesTheBuilderIntoTheRoomItDug()
	{
		var builder = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DigTelBuilder");
		var start = await OpenRoom("DigTelStart");
		await God($"@teleport/silent {builder.DbRef}={start}");

		var dug = await GodParser.CommandParse(builder.Handle, ConnectionService,
			MarkupText.Plain($"@dig/teleport {TestIsolationHelpers.GenerateUniqueName("DigTelRoom")}"));
		var room = BareDbref(dug.Message.ToPlainText().Trim());

		await Assert.That(room).StartsWith("#");
		await Assert.That(await LocationOf(builder.DbRef.ToString())).IsEqualTo(room);
	}

	/// <summary><c>/quiet</c> leaves out what was built, on <c>@dig</c> and <c>@open</c>, and still says why nothing was.</summary>
	[Test]
	public async ValueTask QuietBuildingSaysOnlyWhatWentWrong()
	{
		var builder = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "QuietBuilder");
		var home = BareDbref((await GodParser.CommandParse(builder.Handle, ConnectionService,
			MarkupText.Plain($"@dig/teleport {TestIsolationHelpers.GenerateUniqueName("QuietHome")}"))).Message.ToPlainText().Trim());
		var heard = WebAppFactoryArg.Notifications.CountFor(builder.DbRef);

		var room = BareDbref((await GodParser.CommandParse(builder.Handle, ConnectionService,
			MarkupText.Plain($"@dig/quiet {TestIsolationHelpers.GenerateUniqueName("QuietRoom")}=Up;u,Down;d"))).Message.ToPlainText().Trim());
		var exit = (await GodParser.CommandParse(builder.Handle, ConnectionService,
			MarkupText.Plain($"@open/quiet Side;s={room},Back;b"))).Message.ToPlainText().Trim();

		await Assert.That(room).StartsWith("#");
		await Assert.That(exit).StartsWith("#");
		var exits = await GodParser.FunctionParse(MarkupText.Plain($"[words(lexits({home}))] [words(lexits({room}))]"));
		await Assert.That(exits!.Message!.ToPlainText()).IsEqualTo("2 2");
		await Assert.That(WebAppFactoryArg.Notifications.For(builder.DbRef).Skip(heard)).IsEmpty();

		await GodParser.CommandParse(builder.Handle, ConnectionService, MarkupText.Plain("@open/quiet Nowhere=#-5"));
		await Assert.That(WebAppFactoryArg.Notifications.For(builder.DbRef).Skip(heard)).HasSingleItem();
	}

	/// <summary>
	/// Penn digs first and teleports through the full <c>@teleport</c> (<c>create.c:518-520</c>: "we need
	/// NO_TEL and Z_TEL checking"), so a NO_TEL room the builder does not control keeps them where
	/// they are, tells them why, and the room is still dug.
	/// </summary>
	[Test]
	public async ValueTask DigTeleportFromANoTelRoomDigsButDoesNotMoveTheBuilder()
	{
		var builder = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DigTelNoTelBuilder");
		var start = await Dig("DigTelNoTelStart");
		await God($"@teleport/silent {builder.DbRef}={start}");
		await God($"@set {start}=NO_TEL");

		var name = TestIsolationHelpers.GenerateUniqueName("DigTelNoTelRoom");
		string room = string.Empty;
		var builderSaw = await MessagesWhile(builder.DbRef, async () =>
		{
			var dug = await GodParser.CommandParse(builder.Handle, ConnectionService,
				MarkupText.Plain($"@dig/teleport {name}"));
			room = BareDbref(dug.Message.ToPlainText().Trim());
		});

		await Assert.That(room).StartsWith("#");
		var roomName = await GodParser.EvaluateAsync(MarkupText.Plain($"[name({room})]"));
		await Assert.That(roomName.ToPlainText()).IsEqualTo(name)
			.Because("the dig happens before the teleport and is not undone by its refusal");
		await Assert.That(builderSaw.Any(m => m == ErrorMessages.Notifications.TeleportsNotAllowed)).IsTrue();
		await Assert.That(await LocationOf(builder.DbRef.ToString())).IsEqualTo(BareDbref(start));
	}

	/// <summary>
	/// <c>wiz.c:543</c>: <c>!controls(player, absroom)</c>. A player is not shut inside their own
	/// NO_TEL room.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ControllingTheSourceRoomWaivesItsNoTel(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "NoTelOwner");
		var room = await OwnedRoom("NoTelOwnRoom", owner.DbRef);
		var destination = await OpenRoom("NoTelOwnDest");

		await God($"@teleport/silent {owner.DbRef}={room}");
		await God($"@set {room}=NO_TEL");

		await Teleport(owner.Handle, via, "me", destination);

		await Assert.That(await LocationOf(owner.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("controlling the room is the exemption wiz.c:519 spells out");
	}

	/// <summary>
	/// <c>wiz.c:549</c>: <c>@teleport</c> evaluates the source room's LEAVE lock and answers a refusal
	/// with <c>fail_lock</c>, exactly as GOTO and LEAVE do. It evaluated it nowhere.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask TheSourceRoomsLeaveLockRefusesATeleportAndRunsItsTriadOnce(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveLockMover");
		var stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveLockStranger");
		var room = await Dig("LeaveLockRoom");
		var destination = await OpenRoom("LeaveLockDest");

		await God($"@teleport/silent {mover.DbRef}={room}");
		await God($"@lock/leave {room}==#{stranger.DbRef.Number}");
		await God($"&LFAIL {room}=The walls hold you.");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Count(m => m == "The walls hold you.")).IsEqualTo(1)
			.Because("fail_lock runs the failure triad once");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>wiz.c:549</c>: <c>!controls(player, absroom)</c> again — the room's own owner is not held by
	/// its LEAVE lock.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ControllingTheSourceRoomWaivesItsLeaveLock(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveOwner");
		var stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveOwnerStranger");
		var room = await OwnedRoom("LeaveOwnRoom", owner.DbRef);
		var destination = await OpenRoom("LeaveOwnDest");

		await God($"@teleport/silent {owner.DbRef}={room}");
		await God($"@lock/leave {room}==#{stranger.DbRef.Number}");

		await Teleport(owner.Handle, via, "me", destination);

		await Assert.That(await LocationOf(owner.DbRef.ToString())).IsEqualTo(BareDbref(destination));
	}

	/// <summary>
	/// <c>wiz.c:561</c>: Z_TEL on the room — or on its zone object — is what pins a victim inside the
	/// zone. The command compared zone dbrefs and then evaluated the ZONE lock instead, so an unset
	/// ZONE lock (which evaluates true) made Z_TEL do nothing at all.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ZTelOnTheSourceRoomRefusesACrossZoneTeleport(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZTelMover");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelZone");
		var room = await Dig("ZTelRoom");
		var destination = await OpenRoom("ZTelDest");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@set {room}=Z_TEL");
		await God($"@teleport/silent {mover.DbRef}={room}");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.NoZoneTeleport)).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		await God($"@set {room}=!Z_TEL");
		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("Z_TEL is the flag that decides this, and it is the only thing that changed");
	}

	/// <summary>
	/// The other half of <c>wiz.c:561</c>: without Z_TEL, crossing out of a zone is not restricted at
	/// all — and in particular a ZONE lock that refuses the mover does not block the crossing, because
	/// the ZONE lock is not what this check reads.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AZoneMismatchWithoutZTelDoesNotRefuse(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZoneLockMover");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZoneLockZone");
		var room = await Dig("ZoneLockRoom");
		var destination = await OpenRoom("ZoneLockDest");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@lock/zone {room}=#FALSE");
		await God($"@teleport/silent {mover.DbRef}={room}");

		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("no Z_TEL anywhere means wiz.c:561 never fires, whatever the ZONE lock says");
	}

	/// <summary>
	/// <c>tport_dest_ok</c> (<c>wiz.c:302</c>): a room the teleporter does not control takes a stranger
	/// only when it is JUMP_OK. The command had no destination-control check and read JUMP_OK nowhere,
	/// so an unset TELEPORT lock let a mortal into any room in the database.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AStrangersRoomRefusesATeleportUnlessItIsJumpOk(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "JumpOkMover");
		var room = await OpenRoom("JumpOkStart");
		var destination = await Dig("JumpOkDest");

		await God($"@teleport/silent {mover.DbRef}={room}");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m.StartsWith("Permission denied. You do not control ") && m.Contains("JUMP_OK room"))).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		await God($"@set {destination}=JUMP_OK");
		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination));
	}

	/// <summary>
	/// <c>wiz.c:320</c>: <c>eval_lock_with(victim, dest, Tport_Lock, …)</c>. The destination's TELEPORT
	/// lock says who may ARRIVE, so the unlocker is the victim; the command evaluated it against the
	/// teleporter, which is the exact inverse for anyone moving someone other than themselves.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask TheDestinationsTeleportLockIsEvaluatedAgainstTheVictim(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TportLockOwner");
		var room = await OpenRoom("TportLockStart");
		var destination = await Dig("TportLockDest");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "TportLockBox");

		await God($"@set {destination}=JUMP_OK");
		await God($"@chown/preserve #{box.Number}={owner.DbRef}");
		await God($"@teleport/silent {owner.DbRef}={room}");
		await God($"@teleport/silent #{box.Number}={room}");

		// Locked against the teleporter rather than the box: reading the lock with the wrong unlocker
		// is what lets this one through.
		await God($"@lock/tport {destination}==#{owner.DbRef.Number}");
		await Teleport(owner.Handle, via, $"#{box.Number}", destination);

		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(room))
			.Because("the box is not the player the room admits");

		await God($"@lock/tport {destination}==#{box.Number}");
		await Teleport(owner.Handle, via, $"#{box.Number}", destination);

		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(destination))
			.Because("the victim is who the destination's TELEPORT lock is read against");
	}

	/// <summary>
	/// <c>wiz.c:450-479</c>: teleporting an exit relocates its SOURCE — the exit now leads out of the
	/// destination room — and keeps where it leads. There was no such branch, so an exit fell through
	/// to <c>safe_tel</c> and was refused by <c>enter_room</c>.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask TeleportingAnExitRewritesItsSourceRoomAndKeepsItsDestination(Via via)
	{
		var (_, from, to, exit) = await Corridor("ExitRelocate");
		var newSource = await Dig("ExitRelocateSource");

		await Teleport(1, via, exit, newSource);

		var relocated = (await Node(exit)).Expect<SharpExit>();
		var source = await relocated.Location.WithCancellation(CancellationToken.None);
		var leadsTo = await relocated.Home.WithCancellation(CancellationToken.None);

		await Assert.That(BareDbref(source.Object().DBRef.ToString())).IsEqualTo(BareDbref(newSource));
		await Assert.That(BareDbref(leadsTo.Expect<AnySharpContainer>().Object().DBRef.ToString()))
			.IsEqualTo(BareDbref(to))
			.Because("only the source moves; where the exit leads is untouched");

		var newSourceExits = await Mediator.CreateStream(new GetExitsQuery(DBRef.Parse(newSource)))
			.Select(x => x.Object.DBRef.Number).ToListAsync();
		var oldSourceExits = await Mediator.CreateStream(new GetExitsQuery(DBRef.Parse(from)))
			.Select(x => x.Object.DBRef.Number).ToListAsync();

		await Assert.That(newSourceExits).Contains(DBRef.Parse(exit).Number);
		await Assert.That(oldSourceExits).DoesNotContain(DBRef.Parse(exit).Number)
			.Because("remove_first(Exits(loc), victim) takes it off the old room's list (wiz.c:474)");
	}

	/// <summary>
	/// <c>wiz.c:453</c>: an exit is sourced in a room or nowhere.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AnExitCanOnlyBeTeleportedToARoom(Via via)
	{
		var teleporter = await Wizard("ExitToThingTeleporter");
		var (_, from, _, exit) = await Corridor("ExitToThing");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ExitToThingBox");

		var teleporterSaw = await MessagesWhile(teleporter.DbRef, async () =>
			await Teleport(teleporter.Handle, via, exit, $"#{box.Number}"));

		await Assert.That(teleporterSaw.Any(m => m == ErrorMessages.Notifications.ExitsOnlyTeleportToRooms)).IsTrue();

		var stillThere = (await Node(exit)).Expect<SharpExit>();
		var source = await stillThere.Location.WithCancellation(CancellationToken.None);

		await Assert.That(BareDbref(source.Object().DBRef.ToString())).IsEqualTo(BareDbref(from));
	}

	// --- Lane BB: one teleport for @TELEPORT and tel() (issues #1212, #1068, #1070, #1071, #1073) ---

	/// <summary>
	/// The two spellings of one operation. <c>fun_tel</c> (<c>src/fundb.c:2326</c>) is a call to
	/// <c>do_teleport</c>, the routine the command calls, so every case below has to come out the same
	/// whichever one asked for the move.
	/// </summary>
	public enum Via
	{
		/// <summary><c>@teleport &lt;victim&gt;=&lt;destination&gt;</c>.</summary>
		Command,

		/// <summary><c>tel(&lt;victim&gt;,&lt;destination&gt;)</c>.</summary>
		Function
	}

	/// <inheritdoc cref="Via"/>
	private async Task Teleport(long handle, Via via, string victim, string destination)
		=> await As(handle, via == Via.Command
			? $"@teleport {victim}={destination}"
			: $"think [tel({victim},{destination})]");

	/// <summary>
	/// <c>@teleport</c> answers with the destination it resolved — what a <c>$</c>-command's body reads
	/// back from it. The shared operation hands that destination out so the command does not resolve it
	/// twice, which is the one thing about the command's own shape the refactor could have dropped.
	/// </summary>
	[Test]
	public async ValueTask TeleportAnswersWithTheDestinationItResolved()
	{
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "TelAnswerBox");
		var destination = await Dig("TelAnswerDest");

		var result = await GodParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"@teleport/silent #{box.Number}={destination}"));

		await Assert.That(BareDbref(result.Message.ToPlainText().Trim())).IsEqualTo(BareDbref(destination));
		await Assert.That(await LocationOf(box.ToString())).IsEqualTo(BareDbref(destination));
	}

	/// <summary>
	/// <c>fun_tel</c> reached none of <c>do_teleport</c>'s policy: it checked control over the victim
	/// and called <c>safe_tel</c>, so any mortal could move anything they owned into any room in the
	/// database. It also answered <c>"1"</c>, where <c>fun_tel</c> (<c>src/fundb.c:2309-2327</c>) writes
	/// nothing to the buffer at all.
	/// </summary>
	[Test]
	public async ValueTask TelIsRefusedByTheDestinationGateAndWritesNothing()
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelGateMover");
		var room = await OpenRoom("TelGateStart");
		var destination = await Dig("TelGateDest");

		await God($"@teleport/silent {mover.DbRef}={room}");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await As(mover.Handle, $"think <[tel(me,{destination})]>"));

		await Assert.That(moverSaw).Contains("<>")
			.Because("fun_tel is do_teleport's side effect and writes nothing to the buffer");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room))
			.Because("tport_dest_ok admits a stranger only to a JUMP_OK room (wiz.c:302)");

		await God($"@set {destination}=JUMP_OK");
		await As(mover.Handle, $"think [tel(me,{destination})]");

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("JUMP_OK is the only thing that changed, so it is what the gate was reading");
	}

	/// <summary>
	/// A parser with its own copy of the command library, so a test about what <c>@tel</c> resolves to
	/// mutates nothing the rest of the session reads. <c>FunctionFlagDispatchTests.Parser</c> does the
	/// same for the function library, and <c>docs/guides/testing.md</c> asks for exactly this rather
	/// than a global mutation serialised against some tests and not others: <c>@command/add @TEL</c>
	/// would make every concurrent <c>@tel</c> reach an unimplemented command and every concurrent
	/// mortal <c>tel()</c> hit the restriction.
	/// </summary>
	private IMUSHCodeParser ParserWithCommand(DBRef executor, params (string Name, string Lock)[] extra)
	{
		var original = (MUSHCodeParser)WebAppFactoryArg.FunctionParser;
		var library = new CommandLibraryService();

		foreach (var entry in original.CommandLibrary)
		{
			library.Add(entry.Key, entry.Value);
		}

		foreach (var (name, commandLock) in extra)
		{
			library.Add(name, (new CommandDefinition(
				new SharpCommandAttribute { Name = name, Behavior = CommandBehavior.Default, CommandLock = commandLock },
				_ => ValueTask.FromResult<Option<CallState>>(new None())), true));
		}

		return (original with { CommandLibrary = library }).FromState(ParserState.RootFor(executor));
	}

	/// <summary>
	/// <c>fun_tel</c> checks <c>command_check_byname(executor, "@tel", …)</c> (<c>fundb.c:2317</c>), and
	/// Penn resolves that name through the same prefix table command dispatch uses. Normally nothing
	/// answers to <c>@TEL</c> and the abbreviation reaches <c>@TELEPORT</c> — but a game may register an
	/// exact <c>@TEL</c> (<c>@command/add</c>, or a plugin), which then takes typed dispatch, and
	/// <c>tel()</c> has to be held to that command's restrictions rather than to the ones on the command
	/// it no longer runs.
	/// </summary>
	[Test]
	public async ValueTask TelIsHeldToTheRestrictionsOfWhicheverCommandAtTelWouldRun()
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelNameMover");
		var room = await OpenRoom("TelNameStart");
		var destination = await OpenRoom("TelNameDest");

		await God($"@teleport/silent {mover.DbRef}={room}");

		var wizardsOnly = ParserWithCommand(mover.DbRef, ("@TEL", "FLAG^WIZARD"));
		var refused = await wizardsOnly.FunctionParse(MarkupText.Plain($"tel(me,{destination})"));

		await Assert.That(refused!.Message.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED: CANNOT USE @TEL")
			.Because("the restriction on the command @tel would run is the one fun_tel reads");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		var byAbbreviation = ParserWithCommand(mover.DbRef);
		var allowed = await byAbbreviation.FunctionParse(MarkupText.Plain($"tel(me,{destination})"));

		await Assert.That(allowed!.Message.ToPlainText()).IsEmpty();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("with nothing answering to @TEL the name abbreviates to @TELEPORT, which restricts nobody");
	}

	/// <summary>
	/// <c>tport_dest_ok</c> (<c>wiz.c:313</c>): past the control check, anything that is not a room is
	/// hopeless — the return is before the TELEPORT lock at <c>wiz.c:320</c> is ever read, so no flag on
	/// the thing can help. ENTER_OK is the flag that would, if anything did; JUMP_OK is ROOM-only in the
	/// flag table, here as in PennMUSH, so it cannot even be set on one.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ADestinationThingYouDoNotControlRefusesTheVictim(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DestThingMover");
		var room = await OpenRoom("DestThingRoom");
		var box = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "DestThingBox");

		await God($"@teleport/silent #{box.Number}={room}");
		await God($"@set #{box.Number}=ENTER_OK");
		await God($"@teleport/silent {mover.DbRef}={room}");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", $"#{box.Number}"));

		await Assert.That(moverSaw.Any(m => m.StartsWith("Permission denied. You do not control ") && m.Contains("JUMP_OK room"))).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room))
			.Because("ENTER_OK is what `enter` reads, and this is not `enter`");
	}

	/// <summary>
	/// <c>tport_dest_ok</c> (<c>wiz.c:308</c>): controlling the destination returns true before the
	/// TELEPORT lock is reached, so a room's own owner is not shut out of it by their own lock.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ControllingTheDestinationBypassesItsFailingTeleportLock(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DestCtrlOwner");
		var room = await OpenRoom("DestCtrlStart");
		var stranger = await OpenRoom("DestCtrlStranger");
		var own = await OwnedRoom("DestCtrlOwn", owner.DbRef);

		await God($"@teleport/silent {owner.DbRef}={room}");
		await God($"@lock/tport {stranger}=#FALSE");
		await God($"@lock/tport {own}=#FALSE");

		// The control: the same lock on a JUMP_OK room they do not control is what refuses.
		await Teleport(owner.Handle, via, "me", stranger);
		await Assert.That(await LocationOf(owner.DbRef.ToString())).IsEqualTo(BareDbref(room))
			.Because("a TELEPORT lock that refuses the victim refuses the arrival (wiz.c:320)");

		await Teleport(owner.Handle, via, "me", own);

		await Assert.That(await LocationOf(owner.DbRef.ToString())).IsEqualTo(BareDbref(own))
			.Because("control is decided at wiz.c:308, before the lock at wiz.c:320 is read");
	}

	/// <summary>
	/// <c>wiz.c:590</c>: a refused <c>@teleport</c> is answered with
	/// <c>fail_lock(player, dest, Enter_Lock, "Permission denied.", loc(player))</c> — the destination's
	/// ENTER failure triad, run once, shown in the room the teleporter is standing in. It is not a bare
	/// notification.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ARefusedTeleportRunsTheDestinationsEnterFailureTriadOnce(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelEfailMover");
		var watcher = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TelEfailWatch");
		var room = await OpenRoom("TelEfailRoom");
		var destination = await Dig("TelEfailDest");

		await God($"@teleport/silent {mover.DbRef}={room}");
		await God($"@teleport/silent {watcher.DbRef}={room}");
		await God($"&EFAIL {destination}=The door is [switch(1,1,barred)].");
		await God($"&OEFAIL {destination}=rattles the door.");
		await God($"&AEFAIL {destination}=&REFUSED me=yes");

		var watcherBefore = WebAppFactoryArg.Notifications.CountFor(watcher.DbRef);

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Count(m => m == "The door is barred.")).IsEqualTo(1)
			.Because("fail_lock evaluates the failure attribute and runs the triad once");
		await Assert.That(WebAppFactoryArg.Notifications.For(watcher.DbRef).Skip(watcherBefore)
			.Count(m => m.Contains("rattles the door."))).IsEqualTo(1)
			.Because("the o-message is shown where the teleporter stands, not in the destination");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		await Scheduler.SettleForTestsAsync();
		var refused = await GodParser.FunctionParse(MarkupText.Plain($"[get({destination}/REFUSED)]"));
		await Assert.That(refused!.Message.ToPlainText().Trim()).IsEqualTo("yes")
			.Because("fail_lock queues the action attribute rather than running it inline");
	}

	/// <summary>
	/// <c>wiz.c:549</c> reads the LEAVE lock off <c>absolute_room(victim)</c>, which is what makes
	/// nesting no escape: sitting in a vehicle parked in the room does not put the victim outside the
	/// room's policy.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask TheSourceRoomsLeaveLockHoldsAVictimInsideAVehicle(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveVehicleMover");
		var stranger = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "LeaveVehicleStranger");
		var room = await Dig("LeaveVehicleRoom");
		var destination = await OpenRoom("LeaveVehicleDest");
		var vehicle = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "LeaveVehicle");

		await God($"@teleport/silent #{vehicle.Number}={room}");
		await God($"@set #{vehicle.Number}=ENTER_OK");
		await God($"@teleport/silent {mover.DbRef}={room}");
		await As(mover.Handle, $"enter #{vehicle.Number}");

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()))
			.Because("the whole point is that the immediate container is not the room");

		await God($"@lock/leave {room}==#{stranger.DbRef.Number}");
		await God($"&LFAIL {room}=The walls hold you.");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Count(m => m == "The walls hold you.")).IsEqualTo(1)
			.Because("the absolute room's LEAVE lock is read, and its triad runs once");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()));
	}

	/// <summary>
	/// <c>wiz.c:561</c> reads <c>ZTel(absroom) || ZTel(Zone(absroom))</c>: the flag on the zone object
	/// confines everything zoned to it, without the rooms carrying the flag themselves.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ZTelOnTheZoneObjectRefusesACrossZoneTeleport(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZTelZoneObjMover");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelZoneObj");
		var room = await Dig("ZTelZoneObjRoom");
		var destination = await OpenRoom("ZTelZoneObjDest");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@set #{zone.Number}=Z_TEL");
		await God($"@teleport/silent {mover.DbRef}={room}");

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.NoZoneTeleport)).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(room));

		await God($"@set #{zone.Number}=!Z_TEL");
		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("the zone object's own Z_TEL is the only thing that changed");
	}

	/// <summary>
	/// The permitted half of <c>wiz.c:561</c>: Z_TEL confines a victim to its zone, so a destination
	/// inside the same zone is not a crossing and is allowed.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ASameZoneDestinationIsAllowedThoughZTelIsSet(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZTelSameMover");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelSameZone");
		var room = await Dig("ZTelSameRoom");
		var destination = await OpenRoom("ZTelSameDest");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@chzone {destination}=#{zone.Number}");
		await God($"@set {room}=Z_TEL");
		await God($"@teleport/silent {mover.DbRef}={room}");

		await Teleport(mover.Handle, via, "me", destination);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("Z_TEL pins the victim inside the zone, and this destination is in it");
	}

	/// <summary>
	/// <c>wiz.c:561</c> reads Z_TEL off the absolute room, for the same reason NO_TEL and the LEAVE
	/// lock do: a vehicle parked in a Z_TEL room is not a way out of the zone.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ZTelIsReadOnTheAbsoluteRoomThroughAVehicle(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZTelVehicleMover");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelVehicleZone");
		var room = await Dig("ZTelVehicleRoom");
		var destination = await OpenRoom("ZTelVehicleDest");
		var vehicle = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelVehicle");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@set {room}=Z_TEL");
		await God($"@teleport/silent #{vehicle.Number}={room}");
		await God($"@set #{vehicle.Number}=ENTER_OK");
		await God($"@teleport/silent {mover.DbRef}={room}");
		await As(mover.Handle, $"enter #{vehicle.Number}");

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()));

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw.Any(m => m == ErrorMessages.Notifications.NoZoneTeleport)).IsTrue();
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(vehicle.ToString()))
			.Because("absolute_room walks out of the vehicle to the room whose zone confines them");
	}

	/// <summary>
	/// <c>wiz.c:561</c> opens with <c>!controls(player, absroom)</c>, the same exemption NO_TEL and the
	/// LEAVE lock carry: a room's own owner is not confined by its Z_TEL.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask ControllingTheSourceRoomWaivesItsZTel(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ZTelOwner");
		var zone = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, "ZTelOwnerZone");
		var room = await OwnedRoom("ZTelOwnerRoom", owner.DbRef);
		var destination = await OpenRoom("ZTelOwnerDest");

		await God($"@chzone {room}=#{zone.Number}");
		await God($"@set {room}=Z_TEL");
		await God($"@teleport/silent {owner.DbRef}={room}");

		await Teleport(owner.Handle, via, "me", destination);

		await Assert.That(await LocationOf(owner.DbRef.ToString())).IsEqualTo(BareDbref(destination))
			.Because("controlling the absolute room is the exemption wiz.c:519 spells out");
	}

	/// <summary>An exit sourced in a room the mortal owns, leading to another room they own.</summary>
	private async Task<(string Source, string LeadsTo, string Exit)> OwnedCorridor(
		string prefix, TestIsolationHelpers.TestPlayer owner)
	{
		var source = await OwnedRoom($"{prefix}Source", owner.DbRef);
		var leadsTo = await OwnedRoom($"{prefix}LeadsTo", owner.DbRef);

		await God($"@teleport/silent {owner.DbRef}={source}");

		var open = await GodParser.CommandParse(owner.Handle, ConnectionService,
			MarkupText.Plain($"@open {TestIsolationHelpers.GenerateUniqueName("out")}={leadsTo}"));

		return (source, leadsTo, open.Message.ToPlainText().Trim());
	}

	/// <summary>Where an exit is sourced and where it leads, read back through the store.</summary>
	private async Task<(string Source, string LeadsTo)> ExitEnds(string exit)
	{
		var found = (await Node(exit)).Expect<SharpExit>();
		var source = await found.Location.WithCancellation(CancellationToken.None);
		var leadsTo = await found.Home.WithCancellation(CancellationToken.None);

		return (BareDbref(source.Object().DBRef.ToString()),
			BareDbref(leadsTo.Expect<AnySharpContainer>().Object().DBRef.ToString()));
	}

	/// <summary>
	/// <c>wiz.c:849</c>-equivalent guard at <c>wiz.c:456</c>: an exit is not relocated into a room that
	/// is being destroyed.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AnExitCannotBeTeleportedIntoACrumblingRoom(Via via)
	{
		var teleporter = await Wizard("ExitCrumblingTeleporter");
		var (_, _, _, exit) = await Corridor("ExitCrumbling");
		var before = await ExitEnds(exit);
		var destination = await Dig("ExitCrumblingDest");

		// GOING is internal (flag_tab.h), so only @destroy can put a room in that state.
		await God($"@destroy {destination}");

		var teleporterSaw = await MessagesWhile(teleporter.DbRef, async () =>
			await Teleport(teleporter.Handle, via, exit, destination));

		await Assert.That(teleporterSaw.Any(m => m == ErrorMessages.Notifications.ExitDestinationCrumbling)).IsTrue();
		await Assert.That(await ExitEnds(exit)).IsEqualTo(before)
			.Because("a refused relocation moves neither end of the exit");
	}

	/// <summary>
	/// <c>wiz.c:469</c>: <c>can_open_from(player, dest)</c>. Relocating an exit into a room is held to
	/// the same standard as opening one there, so a room that is neither controlled nor OPEN_OK refuses.
	/// The two green tests for this branch are God-driven, and God passes every gate in it.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AMortalCannotTeleportAnExitIntoARoomTheyCannotOpenIn(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ExitOpenOwner");
		var (source, leadsTo, exit) = await OwnedCorridor("ExitOpen", owner);
		var destination = await Dig("ExitOpenDest");

		var ownerSaw = await MessagesWhile(owner.DbRef, async () =>
			await Teleport(owner.Handle, via, exit, destination));

		await Assert.That(ownerSaw.Any(m => m.StartsWith("Permission denied. You do not control ") && m.EndsWith(", and it is not OPEN_OK."))).IsTrue();
		await Assert.That(await ExitEnds(exit)).IsEqualTo((BareDbref(source), BareDbref(leadsTo)))
			.Because("can_open_from refuses a room that is neither theirs nor OPEN_OK");

		await God($"@set {destination}=OPEN_OK");
		await Teleport(owner.Handle, via, exit, destination);

		await Assert.That(await ExitEnds(exit)).IsEqualTo((BareDbref(destination), BareDbref(leadsTo)))
			.Because("only the source moves; where the exit leads is untouched (wiz.c:474)");
	}

	/// <summary>
	/// <c>wiz.c:468</c>: <c>tport_control_ok(player, victim, Home(victim))</c> — the room the exit sits
	/// in decides the eviction, so an exit in someone else's room stays there.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AMortalCannotTeleportAnExitOutOfARoomTheyDoNotControl(Via via)
	{
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "ExitEvictOwner");
		var (_, _, _, exit) = await Corridor("ExitEvict");
		var before = await ExitEnds(exit);
		var destination = await OwnedRoom("ExitEvictDest", owner.DbRef);

		var ownerSaw = await MessagesWhile(owner.DbRef, async () =>
			await Teleport(owner.Handle, via, exit, destination));

		await Assert.That(ownerSaw.Any(m => m.StartsWith("Permission denied. You do not control "))).IsTrue();
		await Assert.That(await ExitEnds(exit)).IsEqualTo(before)
			.Because("owning where the exit is going is not authority to take it from where it is");
	}

	// --- #1253: a victim nested past max_depth ----------------------------------------------------

	/// <summary>
	/// Nests <paramref name="victim"/> inside <c>Limit.MaxDepth</c> things standing in
	/// <paramref name="room"/>, deep enough that <c>absolute_room</c> runs out before it reaches the
	/// room. Built from the inside out, so every move is of something standing directly in the room
	/// and neither the loop check nor the source-room walk ever sees the chain it is building.
	/// Returns the innermost container.
	/// </summary>
	private async Task<string> NestPastMaxDepth(string prefix, DBRef victim, string room)
	{
		var depth = (int)Configuration.CurrentValue.Limit.MaxDepth;
		var inner = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, $"{prefix}0");
		await God($"@teleport/silent #{inner.Number}={room}");
		await God($"@teleport/silent {victim}=#{inner.Number}");

		var outer = inner;
		for (var i = 1; i < depth; i++)
		{
			var next = await TestIsolationHelpers.CreateTestThingAsync(GodParser, ConnectionService, $"{prefix}{i}");
			await God($"@teleport/silent #{next.Number}={room}");
			await God($"@teleport/silent #{outer.Number}=#{next.Number}");
			outer = next;
		}

		return $"#{inner.Number}";
	}

	/// <summary>
	/// <c>wiz.c:529</c>: <c>absolute_room</c> answering AMBIGUOUS is a refusal. SharpMUSH read "no
	/// absolute room" as "nothing to check", so a victim nested past <c>max_depth</c> inside a NO_TEL
	/// room was teleported straight out of it. Penn tells the victim they are in too many containers
	/// and sends them home instead.
	/// </summary>
	[Test]
	[Arguments(Via.Command)]
	[Arguments(Via.Function)]
	public async ValueTask AVictimNestedPastMaxDepthIsSentHomeNotTeleportedOut(Via via)
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TooDeepMover");
		var room = await Dig("TooDeepRoom");
		var destination = await OpenRoom("TooDeepDest");
		var home = BareDbref((await GodParser.FunctionParse(MarkupText.Plain($"[home({mover.DbRef})]")))!
			.Message.ToPlainText().Trim());

		await God($"@set {room}=NO_TEL");
		var innermost = await NestPastMaxDepth("TooDeepBox", mover.DbRef, room);

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(innermost);

		var moverSaw = await MessagesWhile(mover.DbRef, async () =>
			await Teleport(mover.Handle, via, "me", destination));

		await Assert.That(moverSaw).Contains(ErrorMessages.Notifications.TooManyContainers);
		await Assert.That(moverSaw.Count(m => m == ErrorMessages.Notifications.NoPlaceLikeHome)).IsEqualTo(3)
			.Because("wiz.c:533 sends the victim home through do_move, which says it three times");
		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(home)
			.Because("the source room's NO_TEL is never skipped for a chain too deep to walk");
	}

	/// <summary>
	/// <c>wiz.c:531</c>: a victim whose home is the container they are stuck in would be sent straight
	/// back into it, so Penn moves their home to PLAYER_START first.
	/// </summary>
	[Test]
	public async ValueTask AVictimNestedPastMaxDepthWhoseHomeIsTheirContainerGoesToPlayerStart()
	{
		var mover = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "TooDeepHomeMover");
		var room = await Dig("TooDeepHomeRoom");
		var destination = await OpenRoom("TooDeepHomeDest");
		var innermost = await NestPastMaxDepth("TooDeepHomeBox", mover.DbRef, room);
		var playerStart = $"#{Configuration.CurrentValue.Database.PlayerStart}";

		await God($"@link {mover.DbRef}={innermost}");
		await Assert.That(BareDbref((await GodParser.FunctionParse(MarkupText.Plain($"[home({mover.DbRef})]")))!
			.Message.ToPlainText().Trim())).IsEqualTo(innermost);

		await As(mover.Handle, $"@teleport {destination}");

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(playerStart);
		await Assert.That(BareDbref((await GodParser.FunctionParse(MarkupText.Plain($"[home({mover.DbRef})]")))!
			.Message.ToPlainText().Trim())).IsEqualTo(playerStart);
	}

	/// <summary>
	/// <c>do_enter</c> hands an exit it matched to <c>do_move</c> with the same text
	/// (<c>src/move.c:938-940</c>), so <c>enter &lt;exit&gt;</c> walks it exactly as <c>GOTO</c> would.
	/// </summary>
	[Test]
	public async ValueTask EnteringAnExitWalksIt()
	{
		var (mover, _, to, _) = await Corridor("EnterExit");

		await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("enter out"));

		await Assert.That(await LocationOf(mover.DbRef.ToString())).IsEqualTo(BareDbref(to));
	}

	/// <summary>
	/// <c>do_enter</c> answers a room with <c>"Permission denied."</c> (<c>src/move.c:935-937</c>).
	/// Only a Hasprivs enterer can match a room at all (<c>MAT_ABSOLUTE</c>, <c>move.c:930-931</c>).
	/// </summary>
	[Test]
	public async ValueTask EnteringARoomIsPermissionDenied()
	{
		var enterer = await Wizard("EnterRoomWizard");
		var room = await Dig("EnterRoomTarget");

		var entererSaw = await MessagesWhile(enterer.DbRef, async () =>
			await As(enterer.Handle, $"enter {room}"));

		await Assert.That(entererSaw).Contains(ErrorMessages.Notifications.PermissionDeniedEnterRoom);
		await Assert.That(entererSaw).DoesNotContain("You can't enter that.");
		await Assert.That(await LocationOf(enterer.DbRef.ToString())).IsNotEqualTo(BareDbref(room));
	}

	/// <summary>
	/// <c>do_teleport_one</c>'s Tel_Anywhere player-to-player branch (<c>src/wiz.c:487-497</c>) does
	/// its own OXTPORT/safe_tel/TPORT and returns before <c>wiz.c:585</c>, so the teleporter is not
	/// told <c>"Teleported."</c>. <c>/inside</c> takes the ordinary path, which does tell them.
	/// </summary>
	[Test]
	public async ValueTask TeleportingAPlayerBesideAPlayerDoesNotConfirm()
	{
		var teleporter = await Wizard("BesideTeleporter");
		var room = await Dig("BesideRoom");
		var host = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "BesideHost");
		var guest = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "BesideGuest");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@teleport/silent {host.DbRef}={room}"));

		var beside = await MessagesWhile(teleporter.DbRef, async () =>
			await As(teleporter.Handle, $"@teleport {guest.DbRef}={host.DbRef}"));

		await Assert.That(await LocationOf(guest.DbRef.ToString())).IsEqualTo(BareDbref(room))
			.Because("the beside branch has to have run for its silence to mean anything");
		await Assert.That(beside).DoesNotContain(ErrorMessages.Notifications.Teleported);

		var inside = await MessagesWhile(teleporter.DbRef, async () =>
			await As(teleporter.Handle, $"@teleport/inside {guest.DbRef}={host.DbRef}"));

		await Assert.That(inside).Contains(ErrorMessages.Notifications.Teleported);
	}

	/// <summary>
	/// <c>look_simple</c> (<c>src/look.c:430-440</c>): looking at a TRANSPARENT exit shows the room it
	/// leads to after the exit itself — its description, not its name, which <c>look_room</c> leaves
	/// out when looking through an exit (<c>look.c:469</c>). An ordinary exit shows only itself.
	/// </summary>
	[Test]
	public async ValueTask LookingAtATransparentExitLooksThroughIt()
	{
		var (mover, _, to, exit) = await Corridor("LookThrough");
		var beyond = TestIsolationHelpers.GenerateUniqueName("BeyondTheExit");
		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@describe {to}={beyond}"));

		var plain = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("look out")));
		await Assert.That(plain).DoesNotContain(beyond)
			.Because("an exit that is neither TRANSPARENT nor CLOUDY is not looked through");

		await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {exit}=TRANSPARENT"));

		var through = await MessagesWhile(mover.DbRef, async () =>
			await GodParser.CommandParse(mover.Handle, ConnectionService, MarkupText.Plain("look out")));
		await Assert.That(through).Contains(beyond);
	}
}
