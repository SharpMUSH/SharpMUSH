using System.Collections.Concurrent;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// A <c>dbg</c> trace sends what its watcher is told to the connection that typed <c>dbg</c> alone, so a trace the portal
/// runs on its background terminal never shows in the play terminal; and it ends when nothing it caused is queued.
/// </summary>
public class DebugTraceDeliveryTests
{
	private static readonly DBRef Watcher = new(43, null);
	private static readonly DBRef Other = new(44, null);
	private const long Background = 8;
	private const long Play = 9;
	private const long OtherPlay = 10;

	private static (NotifyService Service, IMessageBus Bus) BuildService()
	{
		var connections = Substitute.For<IConnectionService>();
		var background = Connection(Background, Watcher);
		var play = Connection(Play, Watcher);
		var other = Connection(OtherPlay, Other);
		connections.Get(Background).Returns(background);
		connections.Get(Play).Returns(play);
		connections.Get(OtherPlay).Returns(other);
		connections.Get(Watcher).Returns(_ => new[] { background, play }.ToAsyncEnumerable());
		connections.Get(Other).Returns(_ => new[] { other }.ToAsyncEnumerable());
		var bus = Substitute.For<IMessageBus>();
		return (new NotifyService(bus, connections, Substitute.For<ILocalizationService>(), DisabledRealityPolicy.Instance,
			null, null, null), bus);
	}

	private static IConnectionService.ConnectionData Connection(long handle, DBRef player) =>
		new(handle, player, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>(new Dictionary<string, string> { ["ConnectionType"] = "websocket" }));

	private static string[] Lines(IMessageBus bus, long handle) =>
		[.. bus.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MarkupOutputMessage>()
			.Where(m => m.Handle == handle)
			.Select(m => MarkupTextSerializer.Deserialize(m.Markup).ToPlainText())];

	private static DebugTrace Trace(long? handle) =>
		new(new TestObjectFactory().CreatePlayer(Watcher.Number, "Ada"), verbose: false, puppet: false, handle);

	[Test]
	public async Task WhileATraceRunsItsWatcherIsToldOnlyOnTheConnectionThatStartedIt()
	{
		var (service, bus) = BuildService();
		var trace = Trace(Background);
		trace.Track(1);

		using (DebugTrace.Begin(trace))
		{
			await service.Notify(Watcher, "#10! [add(1,2)] => 3", sender: null);
			await service.Notify(Other, "Ada says, \"Hi.\"", sender: null);
		}

		await Assert.That(Lines(bus, Background)).IsEquivalentTo(["#10! [add(1,2)] => 3"]);
		await Assert.That(Lines(bus, Play)).IsEmpty();
		await Assert.That(Lines(bus, OtherPlay)).IsEquivalentTo(["Ada says, \"Hi.\""])
			.Because("only the watcher's own output is kept to one connection");
	}

	[Test]
	public async Task OutsideTheTraceEveryConnectionHearsIt()
	{
		var (service, bus) = BuildService();
		var trace = Trace(Background);
		trace.Track(1);
		using (DebugTrace.Begin(trace)) { }

		await service.Notify(Watcher, "You see a quay.", sender: null);

		await Assert.That(Lines(bus, Background)).IsEquivalentTo(["You see a quay."]);
		await Assert.That(Lines(bus, Play)).IsEquivalentTo(["You see a quay."]);
	}

	[Test]
	public async Task AnEndedTraceNoLongerKeepsOutputToOneConnection()
	{
		var (service, bus) = BuildService();
		var trace = Trace(Background);
		trace.Track(1);
		trace.Stop();

		using (DebugTrace.Begin(trace))
		{
			await service.Notify(Watcher, "Later.", sender: null);
		}

		await Assert.That(Lines(bus, Play)).IsEquivalentTo(["Later."]);
	}

	[Test]
	public async Task ATraceEndsWhenTheLastEntryCarryingItLeavesTheQueue()
	{
		var trace = Trace(null);
		trace.Track(1);
		trace.Track(2);
		trace.Untrack(1);
		await Assert.That(trace.Active).IsTrue();

		trace.Untrack(2);

		await Assert.That(await trace.Completion).IsEqualTo(DebugTraceEnd.Finished);
		await Assert.That(trace.Active).IsFalse();
	}

	[Test]
	public async Task ATraceStopsAtTheTimeLimitAndSaysWhatIsStillQueued()
	{
		var time = new TimerClock();
		var traces = new DebugTraces(time);
		var trace = Trace(null);
		trace.Track(7);
		traces.Start(trace);

		await Assert.That(time.Due).IsEqualTo(DebugTraces.Limit);
		time.Fire();

		await Assert.That(await trace.Completion).IsEqualTo(DebugTraceEnd.TimedOut);
		await Assert.That(trace.Pending).IsEquivalentTo([7L]);
	}

	[Test]
	public async Task StartingAnotherTraceStopsTheFirst()
	{
		var traces = new DebugTraces(new TimerClock());
		var first = Trace(null);
		var second = Trace(null);
		traces.Start(first);

		traces.Start(second);

		await Assert.That(await first.Completion).IsEqualTo(DebugTraceEnd.Stopped);
		await Assert.That(traces.Of(second.Watcher)).IsSameReferenceAs(second);
	}

	/// <summary>Holds the one timer a trace sets and fires it when told, so no test waits on the real clock.</summary>
	private sealed class TimerClock : TimeProvider
	{
		private TimerCallback? _callback;
		private object? _state;

		public TimeSpan Due { get; private set; }

		public void Fire() => _callback?.Invoke(_state);

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			(_callback, _state, Due) = (callback, state, dueTime);
			return Substitute.For<ITimer>();
		}
	}
}
