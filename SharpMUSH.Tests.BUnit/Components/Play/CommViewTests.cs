using Microsoft.AspNetCore.Components;
using Bunit;
using NSubstitute;
using MarkupString;
using MarkupString.Ansi;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Client.Components.Play;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Components.Characters;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// README §5.1 / board 06 channel view: a channel or a page conversation in main, its lines grouped by day
/// and by author, a "New" divider where the unread lines begin, bodies drawn from their markup, and a composer that
/// sends @chat, or a page through api/commands with what else the game told the pager shown in the conversation.
/// </summary>
public class CommViewTests : TrackingBunitContext
{
	private readonly TestCommFeed _feed = new();
	private readonly TestCommGroupStore _groupStore = new();
	private readonly List<string> _sent = [];
	private readonly List<string?> _pinnedTo = [];
	private readonly OobChannelStore _store = new();
	private readonly FakeCommHistory _server = new();
	private readonly CharactersApiFake _api;

	public CommViewTests()
	{
		(_api, _, _) = CharactersApiFake.Install(this);
		// A page goes to api/commands; it answers with nothing else said unless a test says otherwise.
		_api.Extra["POST /api/commands"] = "{\"output\":[],\"result\":null,\"truncated\":false}";
		_api.OnRequest = async request =>
		{
			if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/api/commands"
				&& await request.Content!.ReadFromJsonAsync<PortalCommandRequest>() is { } command)
			{
				_sent.Add(command.Command);
				_pinnedTo.Add(command.Character);
			}
		};
		Services.AddSingleton<TimeProvider>(new FixedClock(Now));
		Services.AddSingleton<ICommFeed>(_feed);
		Services.AddSingleton<ICommGroupStore>(_groupStore);
		Services.AddSingleton<CommGroups>();
		Services.AddSingleton<IChannelWho>(new ChannelWhoFeed(_store, _server));
	}

	// Noon today, not the clock: lines minutes before "now" must fall on today however soon after
	// midnight the suite runs, or the day dividers read Yesterday where the test expects Today.
	private static readonly DateTimeOffset Now = new(DateTime.Today.AddHours(12));

	private static CommMessage Line(string from, string text, DateTimeOffset at, string? objid = null) =>
		new("channel", "Public", [], from, objid, text, at);

	private IRenderedComponent<CommView> RenderView(string key, Action? onClose = null) =>
		Render<CommView>(p => p.Add(x => x.Key, key).Add(x => x.OnSend, c => _sent.Add(c)).Add(x => x.OnClose, () => onClose?.Invoke()));

	[Test]
	public async Task AChannel_HasItsHeader_ItsLinesByDayAndAuthor_AndTheNewDivider()
	{
		_feed.ChannelList = [new CommChannel("Public", 2)];
		_feed.Lines["Public"] =
		[
			Line("Wren Halloway", "yesterday's line", Now.AddDays(-1)),
			Line("Wren Halloway", "anyone up for a scene?", Now.AddMinutes(-20)),
			Line("Wren Halloway", "no plot, just books", Now.AddMinutes(-19)),
			Line("Magister Oake", "Is the Calendar canon now?", Now.AddMinutes(-5)),
			Line("Wren Halloway", "canon, staff approved it", Now.AddMinutes(-3)),
		];
		var cut = RenderView("Public");
		await Assert.That(cut.Find(".comm-title").TextContent).IsEqualTo("# Public");
		var dividers = cut.FindAll(".comm-day").Select(d => d.TextContent.Trim()).ToList();
		await Assert.That(dividers).IsEquivalentTo(new[] { "Yesterday", "Today" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.FindAll(".comm-group").Count).IsEqualTo(4).Because("Wren's two lines a minute apart share one header");
		var items = cut.FindAll(".comm-group, .comm-new").Select(e => e.ClassList.Contains("comm-new") ? "NEW" : e.QuerySelector(".comm-name")!.TextContent).ToList();
		await Assert.That(items).IsEquivalentTo(new[] { "Wren Halloway", "Wren Halloway", "NEW", "Magister Oake", "Wren Halloway" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task TheMessageBox_ShowsWhoItGoesTo_UnlessTheExamplesAreOff_AndKeepsItsLabel()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(cut.Find("textarea[name=message]").GetAttribute("placeholder")).IsEqualTo("Message #Public");

		cut.Render(p => p.Add(x => x.ShowInputExamples, false));
		await Assert.That(cut.Find("textarea[name=message]").HasAttribute("placeholder")).IsFalse();
		await Assert.That(cut.Find("textarea[name=message]").GetAttribute("aria-label")).IsEqualTo("Message #Public");
	}

	[Test]
	public async Task Opening_SetsViewing_AndMarksRead_ClosingClearsViewing()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(_feed.Viewing).IsEqualTo("Public");
		await Assert.That(_feed.MarkedRead).Contains("Public");
		await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
		await Assert.That(_feed.Viewing).IsNull();
	}

	/// <summary>The view pulls the channel's recent lines when it opens; live lines then append to them.</summary>
	[Test]
	public async Task Opening_PullsTheHistory_OncePerKey()
	{
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("OOC", 0)];
		var cut = RenderView("Public");
		cut.Render(p => p.Add(x => x.Key, "Public"));
		cut.Render(p => p.Add(x => x.Key, "OOC"));

		await Assert.That(_feed.Loaded).IsEquivalentTo(new[] { "Public", "OOC" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ABody_TheGameSentNoMarkupFor_IsText()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] = [Line("Mallory", "<img src=x onerror=alert(1)> [ansi(r,hi)]", Now)];
		var cut = RenderView("Public");
		await Assert.That(cut.FindAll(".comm-text img").Count).IsEqualTo(0);
		await Assert.That(cut.Find(".comm-text").TextContent).IsEqualTo("<img src=x onerror=alert(1)> [ansi(r,hi)]");
	}

	/// <summary>
	/// An @cemit names nobody: it reads as the terminal shows it, on its own line with no name or picture, and
	/// does not join the lines around it into one run.
	/// </summary>
	[Test]
	public async Task AnEmit_StandsAlone_WithoutANameOrPicture()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] =
		[
			Line("Wren Halloway", "anyone up for a scene?", Now.AddMinutes(-3)),
			Line("", "The tower bell rings.", Now.AddMinutes(-2)),
			Line("", "Mercutio says, \"Evening, all.\"", Now.AddMinutes(-2)),
			Line("Wren Halloway", "who rang that?", Now.AddMinutes(-1)),
		];
		var cut = RenderView("Public");

		var emits = cut.FindAll(".comm-emit");
		await Assert.That(emits.Select(e => e.QuerySelector(".comm-text")!.TextContent).ToList())
			.IsEquivalentTo(new[] { "The tower bell rings.", "Mercutio says, \"Evening, all.\"" },
				TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(emits.Any(e => e.QuerySelector(".comm-avatar, .comm-name") is not null)).IsFalse();
		await Assert.That(cut.FindAll(".comm-group").Count).IsEqualTo(2).Because("the emits split Wren's lines");
	}

	/// <summary>
	/// An emit sent with a picture shows it beside the line, still without a name: a Discord member's avatar, say,
	/// beside the line their post came in as.
	/// </summary>
	[Test]
	public async Task AnEmitWithAPicture_ShowsItBesideTheLine()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] =
		[
			new("channel", "Public", [], "", null, "[D] Ann says, \"hi\"", Now, Picture: "https://cdn.example/ann.png")
		];
		var cut = RenderView("Public");

		var row = cut.Find(".comm-emit--pictured");
		await Assert.That(row.QuerySelector("img.comm-avatar")!.GetAttribute("src")).IsEqualTo("https://cdn.example/ann.png");
		await Assert.That(row.QuerySelector(".comm-name")).IsNull();
		await Assert.That(row.QuerySelector(".comm-text")!.TextContent).IsEqualTo("[D] Ann says, \"hi\"");
	}

	/// <summary>A line keeps the colour the game gave it.</summary>
	[Test]
	public async Task ABody_IsDrawnFromItsMarkup()
	{
		var styled = MarkupText.Concat(
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), "ALARM:"),
			MarkupText.Plain(" The tower bell rings."));
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] =
		[
			new("channel", "Public", [], "", null, styled.ToPlainText(), Now, Markup: MarkupTextSerializer.Serialize(styled))
		];
		var cut = RenderView("Public");

		var body = cut.Find(".comm-text");
		await Assert.That(body.TextContent).IsEqualTo("ALARM: The tower bell rings.");
		await Assert.That(body.InnerHtml).Contains("ALARM:</span>").Because("the word keeps its colour");
	}

	[Test]
	public async Task NewLines_Arriving_Rerender()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(cut.Find(".comm-empty")).IsNotNull();
		_feed.Lines["Public"] = [Line("Wren Halloway", "hello", Now)];
		_feed.Raise();
		cut.WaitForAssertion(() => cut.Find(".comm-text"), TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task TheComposer_SendsChat_ToTheChannel()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("placeholder")).IsEqualTo("Message #Public");
		await cut.Find(".comm-compose textarea").InputAsync("hello; world");
		await cut.Find(".comm-compose button.comm-send").ClickAsync();
		await Assert.That(_sent).IsEquivalentTo(new[] { "@chat Public=hello%; world" });
	}

	/// <summary>A view sends what it is given to its channel: a line that looks like a command is still a message.</summary>
	[Test]
	public async Task AChannelView_SendsCommandLikeLines_ToTheChannel()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await cut.Find(".comm-compose textarea").InputAsync("/look");
		await cut.Instance.SendFromEnter();
		await cut.Find(".comm-compose textarea").InputAsync("+pub hello");
		await cut.Instance.SendFromEnter();
		await Assert.That(_sent).IsEquivalentTo(new[] { "@chat Public=/look", "@chat Public=+pub hello" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AChannelView_SendsEachLineOfTheBox_OnItsOwn()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await cut.Find(".comm-compose textarea").InputAsync("first\n\nsecond");
		await cut.Instance.SendFromEnter();
		await Assert.That(_sent).IsEquivalentTo(new[] { "@chat Public=first", "@chat Public=second" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo(string.Empty);
	}

	[Test]
	public async Task AConversation_PagesACommandLikeLine_AsTyped()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		var cut = RenderView(key);
		await cut.Find(".comm-compose textarea").InputAsync("/look");
		await cut.Instance.SendFromEnter();
		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1=/look" });
	}

	/// <summary>
	/// The lines of one draft go where it was typed: a view switched to a channel while the first page is still being
	/// answered does not take the rest of the pages.
	/// </summary>
	[Test]
	public async Task ADraftsLines_StayWithItsConversation_WhenTheViewChangesMidway()
	{
		var key = "page #312:1 #5:1";
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var recorded = _api.OnRequest;
		_api.OnRequest = async request =>
		{
			await recorded!(request);
			if (request.RequestUri!.AbsolutePath == "/api/commands" && !reached.Task.IsCompleted)
			{
				reached.SetResult();
				await release.Task;
			}
		};
		var cut = RenderView(key);
		await cut.Find(".comm-compose textarea").InputAsync("one\ntwo");

		var sending = cut.Instance.SendFromEnter();
		await reached.Task;
		cut.Render(p => p.Add(x => x.Key, "Public"));
		release.SetResult();
		await sending;

		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1=one", "page #312:1=two" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>
	/// By full objid, not the bare dbref: a conversation outlives the player it was with, and once that dbref
	/// is recycled a bare <c>#312</c> pages whoever holds it now. The page command resolves an objid and
	/// refuses a stale one.
	/// </summary>
	[Test]
	public async Task AConversation_PagesItsPeopleByObjid_SoNamesWithSpacesArriveAndARecycledDbrefDoesNot()
	{
		var key = "page #312:1 #313:1 #315:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes", "Dace Kellan"], ["#312:1", "#315:1"], 0, Now)];
		var cut = RenderView(key);
		await Assert.That(cut.Find(".comm-title").TextContent).IsEqualTo("Tomas Reyes, Dace Kellan");
		await cut.Find(".comm-compose textarea").InputAsync("meet at nine");
		await cut.Instance.SendFromEnter();
		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1 #315:1=meet at nine" });
	}

	/// <summary>
	/// On /client a switch binds the tab to the next character before this page goes: a page sent from the
	/// conversation still shown names its own character, so the server refuses it rather than sending it as another.
	/// </summary>
	[Test]
	public async Task OnAPlayPage_APageIsPinnedToThePagesCharacter()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		var terminal = Substitute.For<IPlayTerminalService>();
		terminal.Identity.Returns(new TerminalIdentity("grave", "#5:1"));
		var session = new CharacterSession(new PlayTerminalServiceHost(() => terminal), _feed, Substitute.For<IChannelWho>());
		var cut = Render<CascadingValue<CharacterSession>>(p => p
			.Add(x => x.Value, session)
			.Add(x => x.IsFixed, true)
			.AddChildContent<CommView>(v => v.Add(x => x.Key, key).Add(x => x.OnSend, c => _sent.Add(c))));

		await cut.Find(".comm-compose textarea").InputAsync("hi");
		await cut.FindComponent<CommView>().Instance.SendFromEnter();

		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1=hi" });
		await Assert.That(_pinnedTo).IsEquivalentTo(new[] { (string?)"#5:1" });
	}

	[Test]
	public async Task OpeningAConversation_PullsItsPages()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];

		RenderView(key);

		await Assert.That(_feed.Loaded).IsEquivalentTo(new[] { key });
	}

	/// <summary>A game that keeps no page log says so, so an empty history does not read as nobody having paged.</summary>
	[Test]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(null, false)]
	public async Task AConversation_SaysWhenTheGameKeepsNoPageHistory(bool? logging, bool shown)
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		_feed.PageLogging = logging;

		var cut = RenderView(key);

		await Assert.That(cut.FindAll(".comm-unlogged").Count).IsEqualTo(shown ? 1 : 0);
	}

	[Test]
	public async Task AChannel_NeverSaysSoAboutPages()
	{
		_feed.PageLogging = false;

		var cut = RenderView("Public");

		await Assert.That(cut.FindAll(".comm-unlogged")).IsEmpty();
	}

	[Test]
	public async Task APersonWithoutAnObjid_IsPagedByQuotedName()
	{
		var key = "page Wren Halloway";
		_feed.ConversationList = [new CommConversation(key, ["Wren Halloway"], [null], 0, Now)];
		var cut = RenderView(key);
		await cut.Find(".comm-compose textarea").InputAsync("hi");
		await cut.Find(".comm-compose button.comm-send").ClickAsync();
		await Assert.That(_sent).IsEquivalentTo(new[] { "page \"Wren Halloway\"=hi" });
	}

	[Test]
	[Arguments(2)]
	[Arguments(250)]
	public async Task EveryRetainedLineUnread_PutsTheDividerBeforeTheFirst(int unread)
	{
		// 2 is every line in the history; 250 is more than the bounded history keeps.
		_feed.ChannelList = [new CommChannel("Public", unread)];
		_feed.Lines["Public"] = [Line("A", "one", Now.AddMinutes(-3)), Line("B", "two", Now.AddMinutes(-2))];
		var cut = RenderView("Public");
		var order = cut.FindAll(".comm-group, .comm-new").Select(e => e.ClassList.Contains("comm-new") ? "NEW" : e.QuerySelector(".comm-text")!.TextContent).ToList();
		await Assert.That(order).IsEquivalentTo(new[] { "NEW", "one", "two" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task TheNewDivider_StaysOnItsLine_WhenTheHistoryIsTrimmed()
	{
		// The feed keeps a bounded history: when a line arrives at the cap the oldest drops, and an index
		// would slide the divider one line later each time.
		var first = Line("A", "one", Now.AddMinutes(-3));
		var unread = Line("B", "two", Now.AddMinutes(-2));
		_feed.ChannelList = [new CommChannel("Public", 1)];
		_feed.Lines["Public"] = [first, unread];
		var cut = RenderView("Public");
		_feed.Lines["Public"] = [unread, Line("C", "three", Now)];
		_feed.Raise();
		cut.WaitForAssertion(() => cut.Find(".comm-group .comm-text"), TimeSpan.FromSeconds(5));
		var order = cut.FindAll(".comm-group, .comm-new").Select(e => e.ClassList.Contains("comm-new") ? "NEW" : e.QuerySelector(".comm-text")!.TextContent).ToList();
		await Assert.That(order.IndexOf("NEW")).IsEqualTo(order.IndexOf("two") - 1);
	}

	/// <summary>
	/// In /client a character's page stays open behind another's: its conversation sees nothing while there, and
	/// Escape belongs to the page in front.
	/// </summary>
	[Test]
	public async Task AViewBehindAnotherPage_ReadsNothing_AndTakesNoEscape_UntilItComesToTheFront()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(_feed.Viewing).IsEqualTo("Public");

		cut.Render(p => p.Add(x => x.InFront, false));
		_feed.MarkedRead.Clear();
		await Assert.That(_feed.Viewing).IsNull();
		var escapes = JSInterop.Invocations.Count(i => i.Identifier == "sharpmushInputFocus.onEscape");
		_feed.Viewing = null; // a reconnect, or a line arriving, does not make it seen
		_feed.Raise();
		await Assert.That(_feed.Viewing).IsNull();
		await Assert.That(_feed.MarkedRead).IsEmpty();

		cut.Render(p => p.Add(x => x.InFront, true));
		await Assert.That(_feed.Viewing).IsEqualTo("Public");
		await Assert.That(_feed.MarkedRead).Contains("Public");
		await Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "sharpmushInputFocus.onEscape")).IsEqualTo(escapes + 1);
	}

	[Test]
	public async Task AViewOpenedBehind_TakesNoEscape()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		Render<CommView>(p => p.Add(x => x.Key, "Public").Add(x => x.InFront, false));
		await Assert.That(_feed.Viewing).IsNull();
		await Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "sharpmushInputFocus.onEscape")).IsFalse();
	}

	[Test]
	public async Task AFeedClearedUnderTheView_IsToldAgainWhatIsBeingViewed()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		RenderView("Public");
		_feed.Viewing = null; // a reconnect clears the feed
		_feed.Raise();
		await Assert.That(_feed.Viewing).IsEqualTo("Public");
	}

	/// <summary>
	/// The channel's member list sits beside its lines: read when the view opens, and kept current by
	/// <c>comm.who</c> while it is open.
	/// </summary>
	[Test]
	public async Task AChannel_ListsWhoIsOnIt_AndKeepsTheListCurrent()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_server.Who["Public"] = [new("Wren Halloway", "#12:1"), new("Dace Kellan", "#13:1")];
		var cut = RenderView("Public");

		cut.WaitForState(() => cut.FindAll(".comm-member-name").Count == 2, TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".comm-member-name").Select(e => e.TextContent).ToList())
			.IsEquivalentTo(new[] { "Dace Kellan", "Wren Halloway" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.Find(".comm-members-count").TextContent).IsEqualTo("2");

		await cut.InvokeAsync(() => _store.Set(CommPayloadParser.WhoPackage,
			"""{"v":2,"channel":"Public","member":{"name":"Ilsa Varn","objid":"#19:1"},"online":true}"""));
		await cut.InvokeAsync(() => _store.Set(CommPayloadParser.WhoPackage,
			"""{"v":2,"channel":"Public","member":{"name":"Wren Halloway","objid":"#12:1"},"online":false}"""));

		await Assert.That(cut.FindAll(".comm-member-name").Select(e => e.TextContent).ToList())
			.IsEquivalentTo(new[] { "Dace Kellan", "Ilsa Varn" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AConversation_HasNoMemberList()
	{
		_feed.ConversationList = [new CommConversation("page #5:1 #12:1", ["Wren Halloway"], ["#12:1"], 0, Now)];
		var cut = RenderView("page #5:1 #12:1");

		await Assert.That(cut.FindAll(".comm-members").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll(".comm-members-toggle").Count).IsEqualTo(0);
		await Assert.That(_server.WhoRead).IsEmpty();
	}

	[Test]
	public async Task TheMembersButton_FlipsTheList()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");

		await Assert.That(cut.Find(".comm").ClassList.Contains("comm--members-toggled")).IsFalse();
		await cut.Find("button.comm-members-toggle").ClickAsync();
		await Assert.That(cut.Find(".comm").ClassList.Contains("comm--members-toggled")).IsTrue();
	}

	[Test]
	public async Task TheCloseButton_GoesBack()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var closed = false;
		var cut = RenderView("Public", () => closed = true);
		await cut.Find("button.comm-close").ClickAsync();
		await Assert.That(closed).IsTrue();
	}

	[Test]
	public async Task Escape_GoesBack_AndTheButtonSaysSo()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var closed = false;
		var cut = RenderView("Public", () => closed = true);
		await Assert.That(cut.Find("button.comm-close").GetAttribute("aria-keyshortcuts")).IsEqualTo("Escape");
		await Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "sharpmushInputFocus.onEscape")).IsTrue();

		// What input-focus.js calls on Escape.
		await cut.InvokeAsync(cut.Instance.Escape);

		await Assert.That(closed).IsTrue();
	}

	/// <summary>
	/// Paging someone who is not connected: the page never shows as sent, so what the game said instead is in the
	/// conversation straight away, after the lines before it.
	/// </summary>
	[Test]
	public async Task APageThatReachedNobody_ShowsTheGamesRefusal_InTheConversation()
	{
		var key = "page #315:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Dace Kellan"], ["#315:1"], 0, Now)];
		_feed.Lines[key] = [new CommMessage("page", null, ["Dace Kellan"], "Dace Kellan", "#315:1", "back later", Now.AddMinutes(-5))];
		_api.Extra["POST /api/commands"] = "{\"output\":[\"Dace Kellan is not connected.\",\"Unable to page: Dace Kellan\"],\"result\":null,\"truncated\":false}";
		var cut = RenderView(key);

		await cut.Find(".comm-compose textarea").InputAsync("are you there?");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEquivalentTo(new[] { "page #315:1=are you there?" });
		var notice = cut.Find(".comm-notice .comm-notice-text");
		await Assert.That(notice.TextContent).Contains("Dace Kellan is not connected.");
		await Assert.That(notice.TextContent).Contains("Unable to page: Dace Kellan");
		var order = cut.FindAll(".comm-group, .comm-notice").Select(e => e.ClassList.Contains("comm-notice") ? "NOTICE" : "LINE").ToList();
		await Assert.That(order).IsEquivalentTo(new[] { "LINE", "NOTICE" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo(string.Empty);
	}

	/// <summary>A package's feed is shown under its own name, and a line to it runs the package's command.</summary>
	[Test]
	public async Task AListedFeed_ShowsItsName_AndSendsByThePackagesCommand_ShowingARefusal()
	{
		const string key = "feed radio/3";
		var radio = new CommSource("radio", "Radio", new CommSourceCommands(Send: "+radio {channel}={text}"));
		_feed.ChannelList = [new CommChannel(key, 0) { Label = "Police Band", Source = radio, SpeakAs = "Sgt Wren" }];
		_feed.Lines[key] = [new CommMessage("channel", key, [], "Sgt Vance", null, "Copy", Now.AddMinutes(-5))];
		_server.Who[key] = [new("Wren", "#12:1")];
		_api.Extra["POST /api/commands"] = "{\"output\":[\"RADIO: You are restricted.\"],\"result\":null,\"truncated\":false}";
		var cut = RenderView(key);

		await Assert.That(cut.Find(".comm-title").TextContent).IsEqualTo("Police Band");
		await Assert.That(cut.Find(".comm-sub").TextContent).IsEqualTo("Radio");
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("placeholder")).Contains("Police Band");
		await Assert.That(cut.Find(".comm-speak-as").TextContent).Contains("Sgt Wren");
		await Assert.That(cut.FindAll(".comm-member").Count).IsEqualTo(1);
		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEquivalentTo(new[] { "+radio Police Band=hello" });
		await Assert.That(cut.Find(".comm-notice-text").TextContent).Contains("You are restricted.");
	}

	/// <summary>A feed that its package no longer lists stays readable, and nothing can be sent: no command is known for a line to it.</summary>
	[Test]
	public async Task AFeedNoLongerListed_TakesNoLines()
	{
		const string key = "feed radio/3";
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines[key] = [new CommMessage("channel", key, [], "Sgt Vance", null, "Copy", Now.AddMinutes(-5))];
		var cut = RenderView(key);

		await Assert.That(cut.Markup).Contains("Copy");
		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEmpty();
		await Assert.That(cut.Find(".comm-send").HasAttribute("disabled")).IsTrue();
	}

	/// <summary>A page that got through and was told nothing else adds no notice: the page itself comes through the feed.</summary>
	[Test]
	public async Task APageThatGotThrough_AddsNoNotice()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		var cut = RenderView(key);

		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1=hello" });
		await Assert.That(cut.FindAll(".comm-notice")).IsEmpty();
	}

	/// <summary>A page the server would not run at all says why, and gives the words back to send again.</summary>
	[Test]
	public async Task APageTheServerDidNotRun_SaysSo_AndGivesTheWordsBack()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		_api.Extra.Remove("POST /api/commands");
		var cut = RenderView(key);

		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(cut.FindAll(".comm-notice").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo("hello");
	}

	/// <summary>An answer that was lost or could not be read may follow a page that went out: the words stay sent.</summary>
	[Test]
	public async Task APageWhoseAnswerWasUnreadable_KeepsTheWordsSent()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		_api.Status["POST /api/commands"] = System.Net.HttpStatusCode.InternalServerError;
		var cut = RenderView(key);

		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(cut.FindAll(".comm-notice").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo(string.Empty);
	}

	/// <summary>A guest has no account session for api/commands: their page goes through the terminal as before.</summary>
	[Test]
	public async Task AGuestsPage_GoesThroughTheTerminal()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		var refused = new List<string>();
		_api.OnRequest = async request =>
		{
			if (request.RequestUri!.AbsolutePath == "/api/commands")
				refused.Add((await request.Content!.ReadFromJsonAsync<PortalCommandRequest>())!.Command);
		};
		_api.Extra.Remove("POST /api/commands");
		_api.Status["POST /api/commands"] = System.Net.HttpStatusCode.Unauthorized;
		var cut = RenderView(key);

		await cut.Find(".comm-compose textarea").InputAsync("hello");
		await cut.Instance.SendFromEnter();

		await Assert.That(refused).IsEquivalentTo(new[] { "page #312:1=hello" });
		await Assert.That(_sent).IsEquivalentTo(new[] { "page #312:1=hello" }).Because("the terminal sent it");
		await Assert.That(cut.FindAll(".comm-notice")).IsEmpty();
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo(string.Empty);
	}

	/// <summary>The title's line says whether the person can be paged now.</summary>
	[Test]
	[Arguments("Tomas Reyes", "#312:1", "online", true)]
	[Arguments("Dace Kellan", "#315:1", "offline", false)]
	public async Task AConversation_SaysWhetherItsPersonIsConnected(string name, string objid, string said, bool on)
	{
		var key = $"page {objid} #5:1";
		_feed.ConversationList = [new CommConversation(key, [name], [objid], 0, Now)];

		var cut = RenderView(key);

		cut.WaitForAssertion(() => cut.Find(".comm-presence"));
		await Assert.That(cut.Find(".comm-presence").TextContent.Trim()).IsEqualTo($"· {said}");
		await Assert.That(cut.Find(".comm-presence").ClassList.Contains("comm-presence--on")).IsEqualTo(on);
	}

	[Test]
	public async Task AChannel_SaysNothingAboutPresence()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");
		await Assert.That(cut.FindAll(".comm-presence")).IsEmpty();
	}

	private sealed class FixedClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	private void StoreGroups(params CommGroup[] groups) => _groupStore.Json = CommGroup.ToJson(groups);

	private static CommMessage On(string channel, string from, string text, DateTimeOffset at, long? id = null) =>
		new("channel", channel, [], from, null, text, at, id);

	[Test]
	public async Task AGroup_MergesItsChannels_InTimeOrder_EachLineLabelled()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 1), new CommChannel("Scenes", 0), new CommChannel("OOC", 0)];
		_feed.Lines["Public"] = [On("Public", "Wren", "first", Now.AddMinutes(-10)), On("Public", "Wren", "third", Now.AddMinutes(-2))];
		_feed.Lines["Scenes"] = [On("Scenes", "Wren", "second", Now.AddMinutes(-9))];
		_feed.Lines["OOC"] = [On("OOC", "Wren", "not in the group", Now.AddMinutes(-5))];

		var cut = RenderView("group Roleplay");
		cut.WaitForState(() => cut.Find(".comm-title").TextContent == "Roleplay", TimeSpan.FromSeconds(5));

		var texts = cut.FindAll(".comm-text").Select(t => t.TextContent).ToList();
		await Assert.That(texts).IsEquivalentTo(new[] { "first", "second", "third" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		var tags = cut.FindAll(".comm-group").Select(g => g.QuerySelector(".comm-channel")!.TextContent).ToList();
		await Assert.That(tags).IsEquivalentTo(new[] { "#Public", "#Scenes", "#Public" }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("one author's run breaks where the channel changes, so each line keeps its label");
		var hues = cut.FindAll(".comm-group").Select(g => g.GetAttribute("style")).ToList();
		await Assert.That(hues).IsEquivalentTo(new[] { "--channel-hue: var(--hue-blue)", "--channel-hue: var(--hue-orange)", "--channel-hue: var(--hue-blue)" },
			TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("each channel keeps its own hue, by its place in the group");
		await Assert.That(cut.Find(".comm-meta").FirstElementChild!.ClassList.Contains("comm-channel")).IsTrue()
			.Because("the channel leads the heading, never trails the name");
		await Assert.That(cut.Find(".comm-sub").TextContent).Contains("#Public, #Scenes");
		await Assert.That(cut.FindAll(".comm-members")).IsEmpty().Because("a group has no one member list");
		await Assert.That(_feed.Viewed).IsEquivalentTo(new[] { "Public", "Scenes" });
		await Assert.That(_feed.Loaded).Contains("Public");
		await Assert.That(_feed.Loaded).Contains("Scenes");
		await Assert.That(_feed.Loaded.Any(k => k.StartsWith("group ", StringComparison.Ordinal))).IsFalse()
			.Because("a group's key is never pulled as a channel");
		await Assert.That(cut.FindAll(".comm-new").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".comm-new").NextElementSibling!.TextContent).Contains("third")
			.Because("Public's one unread line is its last");
	}

	[Test]
	public async Task AGroup_SendsToThePickedChannel()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Scenes", 0)];
		var cut = RenderView("group Roleplay");
		cut.WaitForAssertion(() => cut.Find("select.comm-send-to"), TimeSpan.FromSeconds(5));

		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("placeholder")).IsEqualTo("Message #Public");
		await cut.Find("select.comm-send-to").ChangeAsync(new ChangeEventArgs { Value = "Scenes" });
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("placeholder")).IsEqualTo("Message #Scenes");
		await cut.Find(".comm-compose textarea").InputAsync("over here");
		await cut.Find(".comm-compose button.comm-send").ClickAsync();
		await Assert.That(_sent).IsEquivalentTo(new[] { "@chat Scenes=over here" });
	}

	[Test]
	public async Task AGroup_EscapesTheChannelItSendsTo()
	{
		StoreGroups(new CommGroup("Roleplay", ["A=B", "Scenes"]));
		_feed.ChannelList = [new CommChannel("A=B", 0), new CommChannel("Scenes", 0)];
		var cut = RenderView("group Roleplay");
		cut.WaitForAssertion(() => cut.Find("select.comm-send-to"), TimeSpan.FromSeconds(5));

		await cut.Find(".comm-compose textarea").InputAsync("hi");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEquivalentTo(new[] { "@chat A\\=B=hi" });
	}

	[Test]
	public async Task AGroupOnNoneOfItsChannels_KeepsTheDraft()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 0, Joined: false), new CommChannel("Scenes", 0, Joined: false)];
		var cut = RenderView("group Roleplay");
		cut.WaitForAssertion(() => cut.Find(".comm-sub"), TimeSpan.FromSeconds(5));

		await cut.Find(".comm-compose textarea").InputAsync("hold on");
		await cut.Instance.SendFromEnter();

		await Assert.That(_sent).IsEmpty();
		await Assert.That(cut.Find(".comm-compose textarea").GetAttribute("value")).IsEqualTo("hold on");
	}

	[Test]
	public async Task AGroup_NamesTheChannelsTheCharacterIsNotOn_AndOffersOnlyTheOthers()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes", "Staff"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Staff", 0, Joined: false)];
		var cut = RenderView("group Roleplay");
		cut.WaitForAssertion(() => cut.Find("select.comm-send-to"), TimeSpan.FromSeconds(5));

		await Assert.That(cut.Find(".comm-sub").TextContent).Contains("not on #Scenes, #Staff");
		var offered = cut.FindAll("select.comm-send-to option").Select(o => o.TextContent).ToList();
		await Assert.That(offered).IsEquivalentTo(new[] { "#Public" });
	}

	/// <summary>
	/// A channel of the group the character is not on brings no lines, not even history it could recall, and is
	/// neither viewed nor marked read; joining it brings it in.
	/// </summary>
	[Test]
	public async Task AGroup_ShowsNothingFromAChannelTheCharacterIsNotOn_UntilItJoins()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Staff"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Staff", 0, Joined: false)];
		_feed.Lines["Public"] = [On("Public", "Wren", "on public", Now.AddMinutes(-3))];
		_feed.Lines["Staff"] = [On("Staff", "Oake", "on staff", Now.AddMinutes(-2))];
		var cut = RenderView("group Roleplay");
		cut.WaitForAssertion(() => cut.Find("select.comm-send-to"), TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll(".comm-text").Select(t => t.TextContent)).IsEquivalentTo(new[] { "on public" });
		await Assert.That(_feed.Loaded).DoesNotContain("Staff");
		await Assert.That(_feed.MarkedRead).DoesNotContain("Staff");
		await Assert.That(_feed.Viewed).IsEquivalentTo(new[] { "Public" });

		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Staff", 0)];
		await cut.InvokeAsync(_feed.Raise);

		cut.WaitForState(() => cut.FindAll(".comm-text").Count == 2, TimeSpan.FromSeconds(5));
		await Assert.That(_feed.Viewed).IsEquivalentTo(new[] { "Public", "Staff" });
		await Assert.That(_feed.Loaded).Contains("Staff");
	}

	[Test]
	public async Task AGroupRemovedElsewhere_ClosesTheView()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Scenes", 0)];
		var closed = false;
		var cut = RenderView("group Roleplay", () => closed = true);
		cut.WaitForAssertion(() => cut.Find("select.comm-send-to"), TimeSpan.FromSeconds(5));

		await cut.InvokeAsync(() => _groupStore.ChangeElsewhere("[]"));

		cut.WaitForState(() => closed, TimeSpan.FromSeconds(5));
		await Assert.That(closed).IsTrue();
	}

	[Test]
	public async Task ClosingAGroup_ClearsEveryViewedKey()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Scenes", 0)];
		var cut = RenderView("group Roleplay");
		cut.WaitForState(() => _feed.Viewed.Count == 2, TimeSpan.FromSeconds(5));

		await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());

		await Assert.That(_feed.Viewed).IsEmpty();
	}

	[Test]
	public async Task RemovingTheGroupFromItsView_ClosesTheEditorAndTheView()
	{
		StoreGroups(new CommGroup("Roleplay", ["Public", "Scenes"]));
		_feed.ChannelList = [new CommChannel("Public", 0), new CommChannel("Scenes", 0)];
		var closed = false;
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<CommView>(1);
			builder.AddAttribute(2, nameof(CommView.Key), "group Roleplay");
			builder.AddAttribute(3, nameof(CommView.OnClose), EventCallback.Factory.Create(this, () => closed = true));
			builder.CloseComponent();
		});
		cut.WaitForState(() => cut.FindAll(".comm-group-edit").Count == 1, TimeSpan.FromSeconds(5));

		await cut.Find(".comm-group-edit").ClickAsync();
		cut.WaitForState(() => cut.FindAll(".group-edit-remove").Count == 1, TimeSpan.FromSeconds(5));
		await cut.Find(".group-edit-remove").ClickAsync();

		cut.WaitForState(() => closed, TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".mud-dialog")).IsEmpty().Because("the editor closes before the view does");
		await Assert.That(CommGroup.FromJson(_groupStore.Json)).IsEmpty();
	}

	/// <summary>
	/// A conversation's header archives it and goes back to the game; opened again from Archived, the same button lists
	/// it in Pages again and stays.
	/// </summary>
	[Test]
	public async Task TheConversationsHeader_ArchivesIt_AndBringsItBack()
	{
		var key = "page #312:1 #5:1";
		var conversation = new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now.AddMinutes(-2));
		_feed.ConversationList = [conversation];
		var closed = false;
		var archive = Services.GetRequiredService<ConversationArchive>();
		var cut = RenderView(key, () => closed = true);

		var button = cut.Find(".comm-archive");
		await Assert.That(button.GetAttribute("aria-label")).IsEqualTo("Archive conversation");
		await button.ClickAsync();

		await Assert.That(archive.IsArchived(conversation)).IsTrue();
		await Assert.That(closed).IsTrue();

		closed = false;
		var again = RenderView(key, () => closed = true);
		await Assert.That(again.Find(".comm-archive").GetAttribute("aria-label")).IsEqualTo("Move back to Pages");
		await again.Find(".comm-archive").ClickAsync();

		await Assert.That(archive.IsArchived(conversation)).IsFalse();
		await Assert.That(closed).IsFalse();
	}

	[Test]
	public async Task AChannel_HasNoArchiveButton()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = RenderView("Public");

		await Assert.That(cut.FindAll(".comm-archive")).IsEmpty();
	}

	[Test]
	public async Task ClassicLines_ReadAsTheTerminalDoes_WithTheNameInEachLine_AndNoHeaders()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] =
		[
			new("channel", "Public", [], "Wren Halloway", null, "anyone up for a scene?", Now.AddMinutes(-3), Style: "say"),
			new("channel", "Public", [], "Wren Halloway", null, "Wren Halloway waves.", Now.AddMinutes(-2), Style: "pose"),
			new("channel", "Public", [], "", null, "The lamps go out.", Now.AddMinutes(-1), Style: "emit"),
		];
		var cut = Render<CommView>(p => p.Add(x => x.Key, "Public").Add(x => x.Classic, true));

		var lines = cut.FindAll(".comm-classic .comm-text").Select(e => e.TextContent).ToList();
		await Assert.That(lines).IsEquivalentTo(new[] { "Wren Halloway says, \"anyone up for a scene?\"", "Wren Halloway waves.", "The lamps go out." },
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.FindAll(".comm-group")).IsEmpty().Because("no header or portrait over a run");
		await Assert.That(cut.FindAll(".comm-classic .comm-time").Count).IsEqualTo(3);
	}

	[Test]
	public async Task ClassicLines_InAConversation_ArePages()
	{
		var key = "page #312:1 #5:1";
		_feed.ConversationList = [new CommConversation(key, ["Tomas Reyes"], ["#312:1"], 0, Now)];
		_feed.Lines[key] = [new("page", null, ["Wren Halloway"], "Tomas Reyes", "#312:1", "meet at the docks", Now.AddMinutes(-1), Style: "say")];
		var cut = Render<CommView>(p => p.Add(x => x.Key, key).Add(x => x.Classic, true));

		await Assert.That(cut.Find(".comm-classic .comm-text").TextContent).IsEqualTo("Tomas Reyes pages: meet at the docks");
	}

	[Test]
	public async Task HiddenTimes_LeaveEveryLineWithoutItsTime_InEitherLayout()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		_feed.Lines["Public"] =
		[
			Line("Wren Halloway", "anyone up for a scene?", Now.AddMinutes(-3)),
			new("channel", "Public", [], "", null, "The lamps go out.", Now.AddMinutes(-1)),
		];
		var cut = Render<CommView>(p => p.Add(x => x.Key, "Public").Add(x => x.ShowTimes, false));
		await Assert.That(cut.FindAll(".comm-time")).IsEmpty();
		await Assert.That(cut.Find(".comm-name").TextContent).IsEqualTo("Wren Halloway");

		cut.Render(p => p.Add(x => x.Classic, true));
		await Assert.That(cut.FindAll(".comm-time")).IsEmpty();
		await Assert.That(cut.FindAll(".comm-classic").Count).IsEqualTo(2);
	}

	[Test]
	public async Task TheHeadersTimesAndClassicIcons_AreLitWhileOn_AndAskToTurnThemOver()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		bool? times = null, classic = null;
		var cut = Render<CommView>(p => p.Add(x => x.Key, "Public").Add(x => x.ShowTimes, true).Add(x => x.Classic, false)
			.Add(x => x.OnShowTimesChanged, on => times = on).Add(x => x.OnClassicChanged, on => classic = on));

		await Assert.That(cut.Find(".comm-display [data-display='times']").GetAttribute("aria-pressed")).IsEqualTo("true");
		await Assert.That(cut.Find(".comm-display [data-display='classic']").GetAttribute("aria-pressed")).IsEqualTo("false");

		await cut.Find(".comm-display [data-display='times']").ClickAsync();
		await cut.Find(".comm-display [data-display='classic']").ClickAsync();

		await Assert.That(times).IsFalse();
		await Assert.That(classic).IsTrue();
	}

	[Test]
	public async Task WithoutAPlaceToKeepThem_TheHeaderHasNoDisplayIcons()
	{
		_feed.ChannelList = [new CommChannel("Public", 0)];
		var cut = Render<CommView>(p => p.Add(x => x.Key, "Public"));

		await Assert.That(cut.FindAll(".comm-display")).IsEmpty();
	}
}
