using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// <see cref="OobCommFeed"/> given a channel refresh window, as Play's sessions are: channel lines share one raise of
/// <see cref="OobCommFeed.Changed"/> a window, so a busy channel does not redraw Play once a line, while everything
/// else a line does happens as it arrives.
/// </summary>
public class OobCommFeedRefreshTests
{
	private const string Me = """{"name":"Ilsa","objid":"#5:1"}""";

	private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(150);

	private static string ChannelList(params string[] names) =>
		$$"""{"v":2,"viewer":{{Me}},"channels":[{{string.Join(",", names.Select(n => $$"""{"name":"{{n}}","joined":true}"""))}}]}""";

	private static string Line(string channel, string text) =>
		$$"""{"v":2,"kind":"channel","channel":"{{channel}}","to":[],"from":"Wren","fromObjid":"#12:1","text":"{{text}}","style":"say","ts":1790780182950}""";

	private static string Page(string text) =>
		$$"""{"v":2,"kind":"page","to":["Ilsa"],"toObjids":["#5:1"],"from":"Tomas","fromObjid":"#7:2","text":"{{text}}","style":"say","ts":1790780182950}""";

	private static (OobChannelStore Store, OobCommFeed Feed, SteppedClock Clock, Func<int> Changes) Create()
	{
		var store = new OobChannelStore();
		var clock = new SteppedClock(DateTimeOffset.UnixEpoch);
		var feed = new OobCommFeed(store, clock, channelRefresh: Window);
		store.Set(CommPayloadParser.ChannelsPackage, ChannelList("Public"));
		var changes = 0;
		feed.Changed += () => changes++;
		return (store, feed, clock, () => changes);
	}

	[Test]
	public async Task A_burst_of_channel_lines_refreshes_once_the_window_has_passed()
	{
		var (store, feed, clock, changes) = Create();

		for (var i = 0; i < 12; i++) store.Set(CommPayloadParser.MessagePackage, Line("Public", $"line {i}"));

		await Assert.That(changes()).IsEqualTo(0);
		await Assert.That(feed.Messages("Public").Count).IsEqualTo(12).Because("lines are filed as they arrive");
		await Assert.That(feed.Channels.Single().Unread).IsEqualTo(12).Because("unread is counted as lines arrive");

		clock.Advance(Window);

		await Assert.That(changes()).IsEqualTo(1);
	}

	[Test]
	public async Task A_steady_stream_refreshes_once_a_window_from_its_first_line()
	{
		var (store, _, clock, changes) = Create();
		var step = Window / 3;

		for (var i = 0; i < 6; i++)
		{
			store.Set(CommPayloadParser.MessagePackage, Line("Public", $"line {i}"));
			clock.Advance(step);
		}

		await Assert.That(changes()).IsEqualTo(2).Because("a line arriving does not put off a refresh already due");
	}

	[Test]
	public async Task A_page_refreshes_at_once_and_takes_the_pending_refresh_with_it()
	{
		var (store, feed, clock, changes) = Create();

		store.Set(CommPayloadParser.MessagePackage, Line("Public", "busy"));
		store.Set(CommPayloadParser.MessagePackage, Page("psst"));

		await Assert.That(changes()).IsEqualTo(1);
		await Assert.That(feed.Conversations.Count).IsEqualTo(1);

		clock.Advance(Window);

		await Assert.That(changes()).IsEqualTo(1).Because("the page's refresh already showed the channel line");
	}

	[Test]
	public async Task A_new_channel_list_refreshes_at_once()
	{
		var (store, _, clock, changes) = Create();

		store.Set(CommPayloadParser.MessagePackage, Line("Public", "busy"));
		store.Set(CommPayloadParser.ChannelsPackage, ChannelList("Public", "Builders"));
		clock.Advance(Window);

		await Assert.That(changes()).IsEqualTo(1);
	}

	[Test]
	public async Task A_disposed_feed_raises_nothing_it_was_waiting_on()
	{
		var (store, feed, clock, changes) = Create();

		store.Set(CommPayloadParser.MessagePackage, Line("Public", "busy"));
		feed.Dispose();
		clock.Advance(Window);

		await Assert.That(changes()).IsEqualTo(0);
	}

	[Test]
	public async Task Without_a_window_each_channel_line_refreshes_at_once()
	{
		var store = new OobChannelStore();
		using var feed = new OobCommFeed(store, new SteppedClock(DateTimeOffset.UnixEpoch));
		store.Set(CommPayloadParser.ChannelsPackage, ChannelList("Public"));
		var changes = 0;
		feed.Changed += () => changes++;

		store.Set(CommPayloadParser.MessagePackage, Line("Public", "one"));
		store.Set(CommPayloadParser.MessagePackage, Line("Public", "two"));

		await Assert.That(changes).IsEqualTo(2);
	}
}
