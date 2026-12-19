using System.Text.Json;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Typing;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>A clock that moves only when the test says, firing each timer whose time has come.</summary>
internal sealed class SteppedClock(DateTimeOffset start) : TimeProvider
{
	private readonly List<Timer> _timers = [];

	public DateTimeOffset Now { get; private set; } = start;

	public override DateTimeOffset GetUtcNow() => Now;

	// Elapsed time is measured on the same clock, so it too moves only when the test says.
	public override long GetTimestamp() => Now.UtcTicks;

	public override long TimestampFrequency => TimeSpan.TicksPerSecond;

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		var timer = new Timer(this, callback, state);
		timer.Change(dueTime, period);
		lock (_timers) _timers.Add(timer);
		return timer;
	}

	public void Advance(TimeSpan by)
	{
		Now += by;
		Timer[] due;
		lock (_timers) due = _timers.Where(t => t.Due is { } at && at <= Now).ToArray();
		foreach (var timer in due) timer.Fire();
	}

	private sealed class Timer(SteppedClock clock, TimerCallback callback, object? state) : ITimer
	{
		public DateTimeOffset? Due { get; private set; }

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.Now + dueTime;
			return true;
		}

		public void Fire()
		{
			Due = null;
			callback(state);
		}

		public void Dispose() => Due = null;

		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}
}

public class TypingReporterTests
{
	private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeMilliseconds(1_764_371_000_000);

	private static JsonElement Data(string? frame)
	{
		using var document = JsonDocument.Parse(frame!);
		var root = document.RootElement;
		return root.GetProperty("data").Clone();
	}

	[Test]
	public async Task TheFirstCharacterStartsTyping_SinceThen()
	{
		var reporter = new TypingReporter();

		var frame = reporter.Changed("W", Start);

		await Assert.That(frame).IsNotNull();
		using var document = JsonDocument.Parse(frame!);
		await Assert.That(document.RootElement.GetProperty("type").GetString()).IsEqualTo("oob");
		await Assert.That(document.RootElement.GetProperty("package").GetString()).IsEqualTo("Client.Typing");
		await Assert.That(Data(frame).GetProperty("is").GetBoolean()).IsTrue();
		await Assert.That(Data(frame).GetProperty("since").GetInt64()).IsEqualTo(Start.ToUnixTimeMilliseconds());
	}

	[Test]
	public async Task KeystrokesRepeatOnlyOnceTenSecondsHavePassed_WithTheFirstSince()
	{
		var reporter = new TypingReporter();
		reporter.Changed("W", Start);

		await Assert.That(reporter.Changed("Wa", Start.AddSeconds(9))).IsNull()
			.Because("the game heard from this player under ten seconds ago");
		var repeat = reporter.Changed("Wav", Start.AddSeconds(10));

		await Assert.That(Data(repeat).GetProperty("is").GetBoolean()).IsTrue();
		await Assert.That(Data(repeat).GetProperty("since").GetInt64()).IsEqualTo(Start.ToUnixTimeMilliseconds())
			.Because("since is when typing started, so a receiving client can debounce on it");
	}

	[Test]
	[Arguments("")]
	[Arguments("   ")]
	public async Task EmptyingTheBoxStops(string emptied)
	{
		var reporter = new TypingReporter();
		reporter.Changed("Wave", Start);

		var frame = reporter.Changed(emptied, Start.AddSeconds(1));

		await Assert.That(Data(frame).GetProperty("is").GetBoolean()).IsFalse();
		await Assert.That(Data(frame).TryGetProperty("since", out _)).IsFalse();
		await Assert.That(reporter.Changed(emptied, Start.AddSeconds(2))).IsNull()
			.Because("the game already knows the player stopped");
	}

	[Test]
	public async Task TenSecondsWithoutAKeyStops_AndTheNextKeyStartsAgain()
	{
		var reporter = new TypingReporter();
		reporter.Changed("Wave", Start);
		reporter.Changed("Waves", Start.AddSeconds(4));

		await Assert.That(reporter.IdleAt).IsEqualTo(Start.AddSeconds(14));
		await Assert.That(reporter.Tick(Start.AddSeconds(13))).IsNull();
		await Assert.That(Data(reporter.Tick(Start.AddSeconds(14))).GetProperty("is").GetBoolean()).IsFalse();

		var again = reporter.Changed("Waves.", Start.AddSeconds(20));
		await Assert.That(Data(again).GetProperty("since").GetInt64()).IsEqualTo(Start.AddSeconds(20).ToUnixTimeMilliseconds())
			.Because("a new start is a new since");
	}

	[Test]
	public async Task StopAfterSendingSaysSo_OnceOnly()
	{
		var reporter = new TypingReporter();
		reporter.Changed("Wave", Start);

		await Assert.That(Data(reporter.Stop()).GetProperty("is").GetBoolean()).IsFalse();
		await Assert.That(reporter.Stop()).IsNull();
	}

	[Test]
	public async Task AResetSendsNothing()
	{
		var reporter = new TypingReporter();
		reporter.Changed("Wave", Start);

		reporter.Reset();

		await Assert.That(reporter.Typing).IsFalse();
		await Assert.That(reporter.Stop()).IsNull().Because("the server tells the room when a connection closes");
	}
}

public class TypingSignalTests
{
	[Test]
	public async Task TheIdleTimerStopsThePlayer_AndAKeystrokeMovesIt()
	{
		var clock = new SteppedClock(DateTimeOffset.FromUnixTimeMilliseconds(1_764_371_000_000));
		var sent = new List<string>();
		using var signal = new TypingSignal(frame => { sent.Add(frame); return Task.CompletedTask; }, () => true, clock, work => work());

		await signal.ChangedAsync("W");
		clock.Advance(TimeSpan.FromSeconds(6));
		await signal.ChangedAsync("Wa");
		clock.Advance(TimeSpan.FromSeconds(6));

		await Assert.That(sent).Count().IsEqualTo(1).Because("the keystroke at 6s moved the stop to 16s");

		clock.Advance(TimeSpan.FromSeconds(4));

		await Assert.That(sent).Count().IsEqualTo(2);
		await Assert.That(sent[1]).Contains("\"is\":false");
	}

	[Test]
	public async Task NothingIsSentWhileDisconnected()
	{
		var clock = new SteppedClock(DateTimeOffset.UnixEpoch);
		var sent = new List<string>();
		using var signal = new TypingSignal(frame => { sent.Add(frame); return Task.CompletedTask; }, () => false, clock, work => work());

		await signal.ChangedAsync("Wave");

		await Assert.That(sent).IsEmpty();
	}
}

public class TypingRosterTests
{
	private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeMilliseconds(1_764_371_000_000);

	private static string Entry(string id, string name, string session, bool typing, long since = 1_764_370_990_000, int ttl = 30,
		string? scene = null) =>
		typing
			? $$"""{"name":"{{name}}","id":"{{id}}","session":"{{session}}","is":true,"since":{{since}},"ttl":{{ttl}}{{(scene is null ? "" : $",\"scene\":\"{scene}\"")}}}"""
			: $$"""{"name":"{{name}}","id":"{{id}}","session":"{{session}}","is":false{{(scene is null ? "" : $",\"scene\":\"{scene}\"")}}}""";

	private static void Local(OobChannelStore store, params string[] entries) =>
		store.Receive(new OobFrame(TypingRoster.LocalPackage, $"[{string.Join(',', entries)}]"));

	[Test]
	public async Task APlayerShowsOnce_UntilEverySessionStopped()
	{
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, new SteppedClock(Start));

		Local(store, Entry("#12:1", "Wren", "a", true), Entry("#12:1", "Wren", "b", true, since: 1_764_370_980_000));
		await Assert.That(roster.Local.Select(t => t.Name)).IsEquivalentTo(["Wren"]);
		await Assert.That(roster.Local[0].Since).IsEqualTo(DateTimeOffset.FromUnixTimeMilliseconds(1_764_370_980_000))
			.Because("a player typing on two connections started when the first did");

		Local(store, Entry("#12:1", "Wren", "a", false));
		await Assert.That(roster.Local).Count().IsEqualTo(1).Because("session b is still typing");

		Local(store, Entry("#12:1", "Wren", "b", false));
		await Assert.That(roster.Local).IsEmpty();
	}

	[Test]
	public async Task ATtlOrSinceThatIsNotAUsableNumber_FallsBackToTheDefaults()
	{
		var store = new OobChannelStore();
		var clock = new SteppedClock(Start);
		using var roster = new TypingRoster(store, clock);

		Local(store,
			"""{"name":"Wren","id":"#12:1","session":"a","is":true,"since":"soon","ttl":"long"}""",
			"""{"name":"Ash","id":"#13:1","session":"c","is":true,"since":99999999999999999,"ttl":1e3}""");

		await Assert.That(roster.Local.Select(t => t.Name)).IsEquivalentTo(["Wren", "Ash"]);
		await Assert.That(roster.Local.Select(t => t.Since)).IsEquivalentTo([Start, Start])
			.Because("a since that is text or past the calendar's end is taken as now");

		clock.Advance(TimeSpan.FromSeconds(31));
		await Assert.That(roster.Local).IsEmpty().Because("a ttl that is not a whole number is taken as 30 seconds");
	}

	[Test]
	public async Task TypersAreListedEarliestFirst()
	{
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, new SteppedClock(Start));

		Local(store, Entry("#13:1", "Ash", "c", true, since: 1_764_370_995_000), Entry("#12:1", "Wren", "a", true, since: 1_764_370_990_000));

		await Assert.That(string.Join(" ", roster.Local.Select(t => t.Name))).IsEqualTo("Wren Ash");
	}

	[Test]
	public async Task ATyperNotHeardFromWithinTheirTtlDisappears_AndChangedIsRaised()
	{
		var clock = new SteppedClock(Start);
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, clock);
		var changes = 0;
		roster.Changed += () => changes++;

		Local(store, Entry("#12:1", "Wren", "a", true, ttl: 30));
		clock.Advance(TimeSpan.FromSeconds(29));
		await Assert.That(roster.Local).Count().IsEqualTo(1);

		clock.Advance(TimeSpan.FromSeconds(1));

		await Assert.That(roster.Local).IsEmpty();
		await Assert.That(changes).IsEqualTo(2).Because("the indicator clears on its own when the ttl runs out");
	}

	[Test]
	public async Task ARepeatKeepsATyperShown()
	{
		var clock = new SteppedClock(Start);
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, clock);

		Local(store, Entry("#12:1", "Wren", "a", true, ttl: 30));
		clock.Advance(TimeSpan.FromSeconds(20));
		Local(store, Entry("#12:1", "Wren", "a", true, ttl: 30));
		clock.Advance(TimeSpan.FromSeconds(20));

		await Assert.That(roster.Local).Count().IsEqualTo(1);
	}

	[Test]
	public async Task ASceneTyperShowsInThatScene_AlongsideTheRoom()
	{
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, new SteppedClock(Start));

		store.Receive(new OobFrame(TypingRoster.ScenePackage,
			$"[{Entry("#14:1", "Kit", "d", true, scene: "42")},{Entry("#15:1", "Old", "e", true, scene: "7")}]"));
		Local(store, Entry("#12:1", "Wren", "a", true));

		await Assert.That(roster.InScene("42").Select(t => t.Name)).IsEquivalentTo(["Wren", "Kit"]);
		await Assert.That(roster.Local.Select(t => t.Name)).IsEquivalentTo(["Wren"])
			.Because("the terminal shows the room's typers only");
	}

	[Test]
	public async Task MovingRoomsForgetsTheOldRoomsTypers()
	{
		var store = new OobChannelStore();
		store.Receive(new OobFrame("room.info", """{"v":2,"dbref":"#35","name":"Docks"}"""));
		using var roster = new TypingRoster(store, new SteppedClock(Start));

		Local(store, Entry("#12:1", "Wren", "a", true));
		store.Receive(new OobFrame("room.info", """{"v":2,"dbref":"#36","name":"Market"}"""));

		await Assert.That(roster.Local).IsEmpty();
	}

	[Test]
	public async Task AReplayedFrameIsIgnored_AndClearForgetsEveryone()
	{
		var store = new OobChannelStore();
		using var roster = new TypingRoster(store, new SteppedClock(Start));

		store.Receive(new OobFrame(TypingRoster.LocalPackage, $"[{Entry("#12:1", "Wren", "a", true)}]", CatchUp: true));
		await Assert.That(roster.Local).IsEmpty().Because("whoever is still typing says so again");

		Local(store, Entry("#12:1", "Wren", "a", true));
		roster.Clear();
		await Assert.That(roster.Local).IsEmpty();
	}
}

public class TypingPreferencesTests
{
	private static PreferenceGroupResponse Group(JsonElement? show) =>
		new(TypingPreferences.Group, "typing", "account", "Typing indicator", string.Empty, null,
			show is null ? [] : [new PreferenceResponse(TypingPreferences.Show, "boolean", "See when others are typing", string.Empty, show,
				JsonSerializer.SerializeToElement(true), true, [], null, null, null)], null);

	[Test]
	public async Task SeeingTypingIsOnUnlessSetOff()
	{
		await Assert.That(TypingPreferences.Shown(Group(null))).IsTrue();
		await Assert.That(TypingPreferences.Shown(Group(JsonSerializer.SerializeToElement(true)))).IsTrue();
		await Assert.That(TypingPreferences.Shown(Group(JsonSerializer.SerializeToElement(false)))).IsFalse();
		await Assert.That(TypingPreferences.Shown(Group(JsonSerializer.SerializeToElement(0)))).IsFalse();
		await Assert.That(TypingPreferences.Shown(Group(JsonSerializer.SerializeToElement("0")))).IsFalse();
	}
}
