using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// <see cref="TerminalHighlights"/> through the play terminal: every matching server line is coloured, and a frame
/// plays its sound or raises its notification once, however it comes back (a reconnect's replay, a reload's
/// restored screen, a reload that replays from a point that lagged).
/// </summary>
public class TerminalHighlightsTests
{
	private static readonly TerminalIdentity Alice = new("alice", "#5:100");

	/// <summary>Records the alert calls <c>js/terminal-alerts.js</c> would get.</summary>
	private sealed class FakeAlertsJs : IJSRuntime
	{
		public List<(string Call, object?[] Args)> Calls { get; } = [];

		public int Count(string call) => Calls.Count(c => c.Call == call);

		public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
		{
			Calls.Add((identifier, args ?? []));
			object? result = identifier == "SharpMUSH.Alerts.permission" ? "granted" : true;
			return new ValueTask<TValue>((TValue)result!);
		}

		public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
			=> InvokeAsync<TValue>(identifier, args);
	}

	private sealed class Rules(params HighlightRule[] rules) : IHighlightMatcherSource
	{
		public HighlightMatcher Matcher { get; } = HighlightMatching.Unhurried(rules);
	}

	private static readonly HighlightRule AnnRule =
		new("r1", "Ann", Colour: HighlightColour.Warn, Sound: nameof(HighlightSound.Chime), Notify: true);

	private sealed record Rig(TerminalService Terminal, IWebSocketClientService Ws, FakeAlertsJs Alerts);

	private sealed class Sounds(NotificationSoundSettings settings) : INotificationSoundSource
	{
		public NotificationSoundSettings Current { get; } = settings;
	}

	/// <summary>A clock that moves only when told.</summary>
	private sealed class ManualClock : TimeProvider
	{
		public long Ticks { get; set; } = 1_000_000;

		public override long TimestampFrequency => TimeSpan.TicksPerSecond;

		public override long GetTimestamp() => Ticks;

		public void Advance(TimeSpan by) => Ticks += by.Ticks;
	}

	/// <summary>Sounds on: a chime for pages, a knock for channel lines, a ping for the rest.</summary>
	private static readonly NotificationSoundSettings SoundsOn = NotificationSoundSettings.Default with
	{
		On = true,
		Channels = "Knock"
	};

	private static Task<Rig> ConnectedAsync(TerminalResumeSlot? slot = null, params HighlightRule[] rules)
		=> ConnectedAsync(slot, null, null, null, rules);

	private static Task<Rig> ConnectedAsync(TerminalResumeSlot? slot, NotificationSoundSettings? sounds,
		Func<bool>? shown, TimeProvider? time, params HighlightRule[] rules)
		=> ConnectedAsync(slot, sounds, shown, time, null, rules);

	private static async Task<Rig> ConnectedAsync(TerminalResumeSlot? slot, NotificationSoundSettings? sounds,
		Func<bool>? shown, TimeProvider? time, ITabBadge? badge, params HighlightRule[] rules)
	{
		var ws = Substitute.For<IWebSocketClientService>();
		ws.ResumeSlot.Returns(slot);
		var alerts = new FakeAlertsJs();
		var highlights = new TerminalHighlights(new Lazy<IHighlightMatcherSource>(new Rules(rules.Length == 0 ? [AnnRule] : rules)),
			new Lazy<TerminalAlerts>(new TerminalAlerts(alerts)),
			sounds is null ? null : new Lazy<INotificationSoundSource>(new Sounds(sounds)), shown, time,
			badge is null ? null : new Lazy<ITabBadge>(badge));
		var svc = new TerminalService(ws, Substitute.For<ILogger<TerminalService>>(), highlights: highlights);
		await svc.ConnectAsync("ws://localhost:4202/ws");
		svc.ConnectedPlayerName = "Bob";
		return new Rig(svc, ws, alerts);
	}

	private static string LineFrame(string text, string? comm = null)
	{
		var frame = new JsonObject
		{
			["type"] = "markup",
			["data"] = JsonNode.Parse(MarkupTextSerializer.Serialize(MString.Plain(text)))
		};
		if (comm is not null) frame["comm"] = comm;
		return frame.ToJsonString();
	}

	/// <summary>Delivers <paramref name="frame"/> as frame number <paramref name="seq"/>, as the client does.</summary>
	private static void Receive(Rig rig, long seq, string frame)
	{
		rig.Ws.FrameSeq.Returns(seq);
		rig.Ws.MessageReceived += Raise.Event<EventHandler<string>>(rig.Ws, frame);
		rig.Ws.FrameSeq.Returns(0L);
	}

	private static TerminalLine Last(Rig rig) => rig.Terminal.Lines.Last(l => l.Source == TerminalLineSource.Server);

	[Test]
	public async Task A_matching_line_is_coloured_and_alerts()
	{
		var rig = await ConnectedAsync();

		Receive(rig, 1, LineFrame("Ann waves to you."));

		await Assert.That(Last(rig).Highlight.Colour).IsEqualTo(HighlightColour.Warn);
		await Assert.That(Last(rig).Seq).IsEqualTo(1L);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
		var notify = rig.Alerts.Calls.Single(c => c.Call == "SharpMUSH.Alerts.notify");
		await Assert.That(notify.Args[0]).IsEqualTo("Bob");
		await Assert.That(notify.Args[1]).IsEqualTo("Ann waves to you.");
		await Assert.That(notify.Args[2]).IsEqualTo("sharpmush-hl-r1");
	}

	[Test]
	public async Task A_line_another_tab_alerts_for_is_coloured_but_neither_sounds_nor_notifies_here()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, AnnRule);

		rig.Ws.FrameHeardElsewhere.Returns(true);
		Receive(rig, 1, LineFrame("Ann waves to you."));
		Receive(rig, 2, LineFrame("Bea says, \"Hi.\""));
		rig.Ws.FrameHeardElsewhere.Returns(false);

		await Assert.That(Last(rig).HeardElsewhere).IsTrue();
		await Assert.That(rig.Terminal.Lines.First(l => l.Text.StartsWith("Ann")).Highlight.Colour).IsEqualTo(HighlightColour.Warn);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(0);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.notify")).IsEqualTo(0);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.cue")).IsEqualTo(0);

		Receive(rig, 3, LineFrame("Ann waves again."));
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.notify")).IsEqualTo(1);
	}

	[Test]
	public async Task A_fresh_session_alerts_for_a_frame_numbered_like_one_the_old_session_alerted_for()
	{
		var rig = await ConnectedAsync();
		Receive(rig, 10, LineFrame("Ann waves to you."));

		rig.Ws.ResumeRefused += Raise.Event<EventHandler>(rig.Ws, EventArgs.Empty);
		Receive(rig, 10, LineFrame("Ann waves to you again."));

		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(2);
	}

	[Test]
	public async Task A_line_no_rule_matches_is_left_alone()
	{
		var rig = await ConnectedAsync();

		Receive(rig, 1, LineFrame("Bob waves."));

		await Assert.That(Last(rig).Highlight.Colour).IsEqualTo(HighlightColour.None);
		await Assert.That(rig.Alerts.Calls).IsEmpty();
	}

	[Test]
	public async Task A_rule_for_pages_sees_the_engines_mark()
	{
		var rig = await ConnectedAsync(null, AnnRule with { Lines = HighlightLines.Pages });

		Receive(rig, 1, LineFrame("Ann says, \"hi\""));
		Receive(rig, 2, LineFrame("Ann pages: hi", "page"));

		var lines = rig.Terminal.Lines.Where(l => l.Source == TerminalLineSource.Server).ToArray();
		await Assert.That(lines[0].Highlight.Colour).IsEqualTo(HighlightColour.None);
		await Assert.That(lines[1].Highlight.Colour).IsEqualTo(HighlightColour.Warn);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
	}

	[Test]
	public async Task The_players_own_commands_never_match()
	{
		var rig = await ConnectedAsync();

		await rig.Terminal.SendAsync("page Ann=hello");

		await Assert.That(rig.Terminal.Lines.Single(l => l.Source == TerminalLineSource.Client).Highlight.Colour).IsEqualTo(HighlightColour.None);
		await Assert.That(rig.Alerts.Calls).IsEmpty();
	}

	[Test]
	public async Task One_frame_of_several_lines_alerts_once()
	{
		var rig = await ConnectedAsync();

		Receive(rig, 7, "Ann arrives.\nAnn waves.\nAnn sits.");

		await Assert.That(rig.Terminal.Lines.Count(l => l.Highlight.Colour == HighlightColour.Warn)).IsEqualTo(3);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.notify")).IsEqualTo(1);
	}

	[Test]
	public async Task A_line_from_no_numbered_frame_is_coloured_but_does_not_alert()
	{
		var rig = await ConnectedAsync();

		Receive(rig, 0, LineFrame("Ann waves."));

		await Assert.That(Last(rig).Highlight.Colour).IsEqualTo(HighlightColour.Warn);
		await Assert.That(rig.Alerts.Calls).IsEmpty();
	}

	[Test]
	public async Task A_frame_already_alerted_for_before_a_reload_does_not_alert_again()
	{
		var js = new FakeResumeJs();
		var store = new TerminalResumeStore(js);
		// The page before the reload: the point it staged lagged at frame 3, but it alerted for frame 5.
		var before = await store.OpenAsync("play", Alice);
		await before.SaveAsync(new TerminalResumePoint("tok", 3));
		await Assert.That(before.TryClaimAlert(5)).IsTrue();

		var slot = await store.OpenAsync("play", Alice);
		var rig = await ConnectedAsync(slot);

		// The server replays 4 and 5 from the lagging point, then 6 is new.
		Receive(rig, 4, LineFrame("Ann waves."));
		Receive(rig, 5, LineFrame("Ann bows."));
		await Assert.That(rig.Alerts.Calls).IsEmpty();
		await Assert.That(Last(rig).Highlight.Colour).IsEqualTo(HighlightColour.Warn);

		Receive(rig, 6, LineFrame("Ann leaves."));
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
		await Assert.That(js.StoredValue(TerminalResumeStore.AlertedKeyFor("play", Alice))).IsEqualTo("6");
	}

	[Test]
	public async Task The_alerted_frame_is_written_at_once_not_staged()
	{
		var js = new FakeResumeJs();
		var slot = await new TerminalResumeStore(js).OpenAsync("play", Alice);
		var rig = await ConnectedAsync(slot);

		Receive(rig, 2, LineFrame("Ann waves."));

		// No Flush: a page killed now still knows frame 2 alerted.
		await Assert.That(js.StoredValue(TerminalResumeStore.AlertedKeyFor("play", Alice))).IsEqualTo("2");
	}

	[Test]
	public async Task A_fresh_session_numbers_from_one_and_alerts_again()
	{
		var js = new FakeResumeJs();
		var slot = await new TerminalResumeStore(js).OpenAsync("play", Alice);
		await Assert.That(slot.TryClaimAlert(40)).IsTrue();

		// The server refused the resume: the client clears the slot, and the new session starts at frame 1.
		await slot.ClearAsync();
		var rig = await ConnectedAsync(slot);
		Receive(rig, 1, LineFrame("Ann waves."));

		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
		await Assert.That(js.StoredValue(TerminalResumeStore.AlertedKeyFor("play", Alice))).IsEqualTo("1");
	}

	[Test]
	public async Task A_restored_screen_is_coloured_and_never_alerts()
	{
		var js = new FakeResumeJs();
		var store = new TerminalResumeStore(js);
		var before = await store.OpenAsync("play", Alice);
		await before.SaveAsync(new TerminalResumePoint("tok", 9));
		await before.AppendLineAsync(new TerminalLine(DateTime.Now, "Ann waves.", TerminalLineSource.Server) { Seq = 9 });
		js.Flush();

		var slot = await store.OpenAsync("play", Alice);
		var rig = await ConnectedAsync(slot);
		rig.Ws.Reattached += Raise.Event<EventHandler>(rig.Ws, EventArgs.Empty);

		await Assert.That(Last(rig).Text).IsEqualTo("Ann waves.");
		await Assert.That(Last(rig).Highlight.Colour).IsEqualTo(HighlightColour.Warn);
		await Assert.That(rig.Alerts.Calls).IsEmpty();
	}

	[Test]
	public async Task A_long_line_is_cut_for_the_notification()
	{
		var body = TerminalAlerts.Body("Ann   says,\n" + new string('x', 400));

		await Assert.That(body.Length).IsEqualTo(TerminalAlerts.MaxBodyLength);
		await Assert.That(body).StartsWith("Ann says, x");
		await Assert.That(body).EndsWith("…");
	}

	[Test]
	public async Task A_rule_that_targets_the_match_marks_it_in_the_shown_html()
	{
		var rule = new HighlightRule("m", "Ann", Colour: HighlightColour.Info, Target: HighlightTarget.Match);
		var rig = await ConnectedAsync(null, rule);

		Receive(rig, 1, LineFrame("Bob waves to Ann."));

		var line = Last(rig);
		await Assert.That(line.Highlight.IsNone).IsTrue();
		await Assert.That(line.ShownHtml).IsEqualTo("Bob waves to <span class=\"terminal-mark terminal-hl-info\">Ann</span>.");
		await Assert.That(line.Text).IsEqualTo("Bob waves to Ann.");
	}

	[Test]
	public async Task A_hidden_line_is_kept_and_still_alerts()
	{
		var rule = new HighlightRule("h", "spam", Colour: HighlightColour.None, Sound: nameof(HighlightSound.Ping), Hide: true);
		var rig = await ConnectedAsync(null, rule);

		Receive(rig, 1, LineFrame("<Public> spam spam"));

		await Assert.That(Last(rig).Hidden).IsTrue();
		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
	}

	private static readonly HighlightRule Quiet = new("q", "nothing matches this", Colour: HighlightColour.Warn);

	private static (string Kind, string Sound, object? Quiet, object? Volume, bool OutOfSight, bool Shown)[] Cues(Rig rig) =>
		rig.Alerts.Calls.Where(c => c.Call == "SharpMUSH.Alerts.cue")
			.Select(c => ((string)c.Args[0]!, (string)c.Args[1]!, c.Args[2], c.Args[3], c.Args[4] is true, c.Args[5] is true)).ToArray();

	[Test]
	public async Task With_sounds_off_no_line_cues()
	{
		var rig = await ConnectedAsync(null, NotificationSoundSettings.Default, null, null, Quiet);

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));
		Receive(rig, 2, LineFrame("Ann waves."));

		await Assert.That(rig.Alerts.Calls).IsEmpty();
	}

	[Test]
	public async Task Each_kind_of_line_cues_its_own_sound()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, Quiet);

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));
		Receive(rig, 2, LineFrame("[Public] Ann says, \"hi\"", "channel"));
		Receive(rig, 3, LineFrame("Ann waves."));

		var cues = Cues(rig);
		await Assert.That(cues.Select(c => (c.Kind, c.Sound)).ToArray())
			.IsEquivalentTo([("page", "Chime"), ("channel", "Knock"), ("activity", "Ping")]);
		await Assert.That(cues[0].Quiet).IsEqualTo(5000);
		await Assert.That(cues[0].Volume).IsEqualTo(60);
		await Assert.That(cues[0].OutOfSight).IsTrue();
		await Assert.That(cues[0].Shown).IsTrue();
	}

	[Test]
	public async Task A_kind_set_to_no_sound_cues_nothing()
	{
		var rig = await ConnectedAsync(null, SoundsOn with { Activity = SoundChoice.None }, null, null, Quiet);

		Receive(rig, 1, LineFrame("Ann waves."));

		await Assert.That(Cues(rig)).IsEmpty();
	}

	[Test]
	public async Task One_frame_of_several_lines_cues_once()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, Quiet);

		Receive(rig, 1, LineFrame("A long listing\nof many lines\nall in one frame"));

		await Assert.That(Cues(rig).Length).IsEqualTo(1);
	}

	[Test]
	public async Task A_frame_cued_for_is_not_cued_again_after_a_reload()
	{
		var store = new TerminalResumeStore(new FakeResumeJs());
		var before = await store.OpenAsync("play", Alice);
		await before.SaveAsync(new TerminalResumePoint("tok", 3));
		var first = await ConnectedAsync(before, SoundsOn, null, null, Quiet);
		Receive(first, 4, LineFrame("Ann waves."));

		var second = await ConnectedAsync(await store.OpenAsync("play", Alice), SoundsOn, null, null, Quiet);
		Receive(second, 4, LineFrame("Ann waves."));
		Receive(second, 5, LineFrame("Ann sits."));

		await Assert.That(Cues(first).Length).IsEqualTo(1);
		await Assert.That(Cues(second).Length).IsEqualTo(1).Because("frame 4 was claimed before the reload; frame 5 is new");
	}

	[Test]
	public async Task A_restored_screen_never_cues()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, Quiet);

		rig.Terminal.MarkEarlier([new TerminalLine(DateTime.Now, "Ann waves.", TerminalLineSource.Server) { Seq = 3 }]);

		await Assert.That(Cues(rig)).IsEmpty();
	}

	[Test]
	public async Task A_rule_with_its_own_sound_plays_that_rather_than_the_kinds()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, AnnRule);

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));

		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.play")).IsEqualTo(1);
		var play = rig.Alerts.Calls.Single(c => c.Call == "SharpMUSH.Alerts.play");
		await Assert.That(play.Args[0]).IsEqualTo("Chime");
		await Assert.That(play.Args[1]).IsEqualTo(60).Because("the rule's sound plays at the player's volume");
		await Assert.That(Cues(rig)).IsEmpty();
	}

	[Test]
	public async Task A_rule_that_only_notifies_leaves_the_kinds_sound()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, AnnRule with { Sound = nameof(HighlightSound.None) });

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));

		await Assert.That(rig.Alerts.Count("SharpMUSH.Alerts.notify")).IsEqualTo(1);
		await Assert.That(Cues(rig).Select(c => c.Sound).ToArray()).IsEquivalentTo(["Chime"]);
	}

	[Test]
	public async Task A_line_a_rule_hides_plays_no_kinds_sound()
	{
		var rig = await ConnectedAsync(null, SoundsOn, null, null, new HighlightRule("h", "spam", Colour: HighlightColour.None, Hide: true));

		Receive(rig, 1, LineFrame("spam spam spam"));

		await Assert.That(Cues(rig)).IsEmpty();
	}

	[Test]
	public async Task Lines_just_after_the_player_sends_are_its_echo_and_play_no_kinds_sound()
	{
		var clock = new ManualClock();
		var rig = await ConnectedAsync(null, SoundsOn, null, clock, Quiet);

		await rig.Terminal.SendAsync("say hi");
		Receive(rig, 1, LineFrame("You say, \"hi\""));
		clock.Advance(TerminalHighlights.EchoWindow);
		Receive(rig, 2, LineFrame("Ann says, \"hello\""));

		await Assert.That(Cues(rig).Length).IsEqualTo(1);
	}

	[Test]
	public async Task A_character_the_tab_does_not_show_cues_as_out_of_sight()
	{
		var shown = false;
		var rig = await ConnectedAsync(null, SoundsOn, () => shown, null, Quiet);

		Receive(rig, 1, LineFrame("Ann waves."));
		shown = true;
		Receive(rig, 2, LineFrame("Ann sits."));

		await Assert.That(Cues(rig).Select(c => c.Shown).ToArray()).IsEquivalentTo([false, true], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>Records the kinds of line that marked the tab.</summary>
	private sealed class FakeBadge(TabBadgeSettings settings) : ITabBadge
	{
		public List<TerminalLineComm> Noted { get; } = [];

		public TabBadgeSettings Current { get; } = settings;

		public void Note(TerminalLineComm comm) => Noted.Add(comm);
	}

	[Test]
	public async Task Each_new_line_marks_the_tab_once_per_kind_in_its_frame()
	{
		var badge = new FakeBadge(TabBadgeSettings.Default);
		var rig = await ConnectedAsync(null, null, null, null, badge, Quiet);

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));
		Receive(rig, 2, LineFrame("[Public] Ann says, \"hi\"", "channel"));
		Receive(rig, 3, "Ann arrives.\nAnn waves.\nAnn sits.");

		await Assert.That(badge.Noted).IsEquivalentTo([TerminalLineComm.Page, TerminalLineComm.Channel, TerminalLineComm.None],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task With_the_mark_off_no_line_marks_the_tab()
	{
		var badge = new FakeBadge(TabBadgeSettings.Default with { On = false });
		var rig = await ConnectedAsync(null, null, null, null, badge, Quiet);

		Receive(rig, 1, LineFrame("Ann pages: hi", "page"));

		await Assert.That(badge.Noted).IsEmpty();
	}

	[Test]
	public async Task A_line_a_rule_hides_does_not_mark_the_tab()
	{
		var badge = new FakeBadge(TabBadgeSettings.Default);
		var rig = await ConnectedAsync(null, null, null, null, badge, new HighlightRule("h", "spam", Colour: HighlightColour.None, Hide: true));

		Receive(rig, 1, LineFrame("spam spam spam"));

		await Assert.That(badge.Noted).IsEmpty();
	}

	[Test]
	public async Task A_restored_screen_does_not_mark_the_tab()
	{
		var badge = new FakeBadge(TabBadgeSettings.Default);
		var rig = await ConnectedAsync(null, null, null, null, badge, Quiet);

		Receive(rig, 0, LineFrame("Ann waves."));
		rig.Terminal.MarkEarlier([new TerminalLine(DateTime.Now, "Ann sits.", TerminalLineSource.Server) { Seq = 3 }]);

		await Assert.That(badge.Noted).IsEmpty();
	}

	[Test]
	public async Task A_frame_that_marked_the_tab_before_a_reload_does_not_mark_it_again()
	{
		var store = new TerminalResumeStore(new FakeResumeJs());
		var before = await store.OpenAsync("play", Alice);
		await before.SaveAsync(new TerminalResumePoint("tok", 3));
		var firstBadge = new FakeBadge(TabBadgeSettings.Default);
		var first = await ConnectedAsync(before, null, null, null, firstBadge, Quiet);
		Receive(first, 4, LineFrame("Ann pages: hi", "page"));

		var secondBadge = new FakeBadge(TabBadgeSettings.Default);
		var second = await ConnectedAsync(await store.OpenAsync("play", Alice), null, null, null, secondBadge, Quiet);
		Receive(second, 4, LineFrame("Ann pages: hi", "page"));
		Receive(second, 5, LineFrame("Ann pages: again", "page"));

		await Assert.That(firstBadge.Noted.Count).IsEqualTo(1);
		await Assert.That(secondBadge.Noted.Count).IsEqualTo(1).Because("frame 4 was claimed before the reload; frame 5 is new");
	}
}
