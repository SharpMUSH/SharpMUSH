using SharpMUSH.Client.Models.Applications;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// Play's settings that follow the player: read from and written to the account's <c>portal.play</c> group, kept in
/// the browser without an account, and moved off the keys Play used to keep in the browser.
/// </summary>
public class PlaySettingsTests : TrackingBunitContext
{
	/// <summary>The account's <c>portal.play</c> values as a fake server keeps them.</summary>
	private sealed class AccountGroup : HttpMessageHandler
	{
		public readonly Dictionary<string, JsonElement> Stored = new(StringComparer.OrdinalIgnoreCase);
		public readonly List<Dictionary<string, JsonElement>> Puts = [];

		/// <summary>The version each stored JSON value was written at, where it is not its key's declared one.</summary>
		public readonly Dictionary<string, int> StoredVersions = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>When set, a read's answer is made, then held until this finishes.</summary>
		public Task? HoldReads;

		/// <summary>When set, the next write is stored and its answer made, then held until this finishes.</summary>
		public Task? HoldNextWrite;

		/// <summary>How many reads have reached the server.</summary>
		public int Reads;

		/// <summary>When set, every write is refused.</summary>
		public bool RefuseWrites;

		/// <summary>When set, every read is refused.</summary>
		public bool RefuseReads;

		/// <summary>The Boards application's unread count, as its route answers it; null answers 404.</summary>
		public int? BoardsUnread;

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			const string group = "/api/preferences/portal.play";
			var path = request.RequestUri!.AbsolutePath;
			if (path == "/api/applications")
				return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { Boards }) };
			if (path == "/http/boards/unread")
				return BoardsUnread is { } unread
					? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { count = unread }) }
					: new HttpResponseMessage(HttpStatusCode.NotFound);
			if (request.Method == HttpMethod.Get) Reads++;
			if (request.Method == HttpMethod.Delete && path.StartsWith(group + "/", StringComparison.Ordinal))
			{
				Stored.Remove(path[(group.Length + 1)..]);
				path = group;
			}

			if (path != group)
				return new HttpResponseMessage(HttpStatusCode.NotFound);
			if (request.Method == HttpMethod.Get && RefuseReads)
				return new HttpResponseMessage(HttpStatusCode.InternalServerError);
			if (request.Method == HttpMethod.Put && RefuseWrites)
				return new HttpResponseMessage(HttpStatusCode.InternalServerError);
			if (request.Method == HttpMethod.Put)
			{
				var body = (await request.Content!.ReadFromJsonAsync<PreferenceUpdateRequest>(cancellationToken))!;
				Puts.Add(new Dictionary<string, JsonElement>(body.Values));
				foreach (var (key, value) in body.Values)
				{
					Stored[key] = value;
					StoredVersions.Remove(key);
				}

				foreach (var (key, version) in body.Versions ?? new Dictionary<string, int>()) StoredVersions[key] = version;
			}

			var answer = Group();
			if (request.Method == HttpMethod.Get && HoldReads is { } hold) await hold;
			if (request.Method == HttpMethod.Put && HoldNextWrite is { } held)
			{
				HoldNextWrite = null;
				await held;
			}
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(answer) };
		}

		public PreferenceGroupResponse Group()
		{
			var items = PlayPreferences.Group.Keys.Select(spec =>
			{
				var fallback = PreferenceJson.Typed(spec, spec.Default ?? "");
				var set = Stored.TryGetValue(spec.Key, out var value);
				var json = spec.Type == PreferenceType.Json;
				return new PreferenceResponse(spec.Key, Preferences.TypeName(spec.Type), spec.Label, spec.Description,
					set ? value : fallback, fallback, set, [], null, null, null)
				{
					Version = json ? (set ? StoredVersions.GetValueOrDefault(spec.Key, spec.Version) : spec.Version) : null,
					DeclaredVersion = json ? spec.Version : null
				};
			}).ToList();
			return new PreferenceGroupResponse("portal.play", "portal", "account", "Play", "",
				items.ToDictionary(i => i.Key, i => i.Value!.Value), items, null);
		}
	}

	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private static readonly PortalApplication Boards = new("boards", "Boards", "forum", "Page", "http/boards/schema", null, null,
		"Guest", "Community", [], 30, UnreadUrl: "http/boards/unread");

	private readonly AccountGroup _server = new();
	private readonly Clock _clock = new();

	public PlaySettingsTests() => JSInterop.Mode = JSRuntimeMode.Loose;

	private async Task<PlaySettings> Settings(bool signedIn)
	{
		var settings = await Unread(signedIn);
		await settings.LoadAsync();
		return settings;
	}

	/// <summary>The settings, not read yet.</summary>
	private async Task<PlaySettings> Unread(bool signedIn) => (await UnreadWithAuth(signedIn)).Settings;

	/// <summary><see cref="Unread"/>, with the account service, to sign another account in.</summary>
	private async Task<(PlaySettings Settings, AccountAuthService Auth)> UnreadWithAuth(bool signedIn)
	{
		var client = Track(new HttpClient(_server) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.loggedOut").SetResult(null);
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.sessionToken").SetResult(signedIn ? "token-1" : null);
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.username").SetResult("headwiz");
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.mustChangePassword").SetResult(bool.FalseString);
		var auth = new AccountAuthService(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []);
		await auth.InitAsync();
		return (new PlaySettings(new PreferencesService(factory), auth, JSInterop.JSRuntime, _clock), auth);
	}

	[Test]
	public async Task ChannelGroupsAreKeptOnTheAccount_AsAJsonArray()
	{
		var settings = await Settings(signedIn: true);
		using var store = new PlayCommGroupStore(settings);
		var groups = new CommGroups(store);

		await Assert.That(await groups.SaveAsync(null, "Roleplay", ["Public", "Scenes"]) is CommGroup).IsTrue();

		var put = _server.Puts.Single()[PlayPreferences.CommGroups];
		await Assert.That(put.ValueKind).IsEqualTo(JsonValueKind.Array);
		await Assert.That(put[0].GetProperty("name").GetString()).IsEqualTo("Roleplay");

		using var again = new PlayCommGroupStore(await Settings(signedIn: true));
		var read = CommGroup.FromJson((await again.ReadAsync()).Expect<string>());
		await Assert.That(read.Single().Channels).IsEquivalentTo(new[] { "Public", "Scenes" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ChannelGroupsChangedElsewhere_AreNews_ButTheStoresOwnWriteIsNot()
	{
		var settings = await Settings(signedIn: true);
		using var store = new PlayCommGroupStore(settings);
		var news = 0;
		store.Changed += () => news++;

		await store.WriteAsync("""[{"name":"Roleplay","channels":["Public","Scenes"]}]""");
		await Assert.That(news).IsEqualTo(0);

		_server.Stored[PlayPreferences.CommGroups] = JsonSerializer.SerializeToElement(new[] { new { name = "Staff", channels = new[] { "Admin", "Jobs" } } });
		_clock.Now = _clock.Now.AddMinutes(5);
		await settings.OnShownAsync();
		await Assert.That(news).IsEqualTo(1);
		await Assert.That(CommGroup.FromJson((await store.ReadAsync()).Expect<string>()).Single().Name).IsEqualTo("Staff");
	}

	[Test]
	public async Task TheAccountsValuesAreRead()
	{
		_server.Stored[PlayPreferences.HideChannels] = JsonSerializer.SerializeToElement(true);

		var settings = await Settings(signedIn: true);

		await Assert.That(settings.OnAccount).IsTrue();
		await Assert.That(settings.Get(PlayPreferences.HideChannels, false)).IsTrue();
		await Assert.That(settings.Get(PlayPreferences.Echo, true)).IsFalse().Because("echo's default is off");
	}

	[Test]
	public async Task ASettingIsWrittenToTheAccount()
	{
		var settings = await Settings(signedIn: true);
		var changed = new List<string>();
		settings.Changed += changed.Add;

		await Assert.That(await settings.SetAsync(PlayPreferences.Echo, false)).IsTrue();

		await Assert.That(_server.Puts.Single()[PlayPreferences.Echo].GetBoolean()).IsFalse();
		await Assert.That(settings.Get(PlayPreferences.Echo, true)).IsFalse();
		await Assert.That(changed).Contains(PlayPreferences.Echo);
	}

	[Test]
	public async Task WhatThisBrowserKeptBeforeMovesToAnAccountThatHasNone()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.hidepages").SetResult("on");
		JSInterop.Setup<string?>("localStorage.getItem", "play.echo").SetResult("off");
		_server.Stored[PlayPreferences.Echo] = JsonSerializer.SerializeToElement(true);

		var settings = await Settings(signedIn: true);

		await Assert.That(settings.Get(PlayPreferences.HidePages, false)).IsTrue();
		await Assert.That(settings.Get(PlayPreferences.Echo, false)).IsTrue()
			.Because("the account already had echo set, and it wins over this browser's old value");
		await Assert.That(_server.Puts.Single().Keys).IsEquivalentTo(new[] { PlayPreferences.HidePages });
		var removed = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.removeItem").Select(i => (string?)i.Arguments[0]);
		await Assert.That(removed).Contains("play.hidepages");
	}

	[Test]
	public async Task WithoutAnAccountTheBrowserKeepsThem()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.echo").SetResult("off");

		var settings = await Settings(signedIn: false);

		await Assert.That(settings.OnAccount).IsFalse();
		await Assert.That(settings.Get(PlayPreferences.Echo, true)).IsFalse();
		await settings.SetAsync(PlayPreferences.HidePages, true);
		await Assert.That(_server.Puts).IsEmpty();
		var written = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.setItem")
			.Select(i => ((string?)i.Arguments[0], (string?)i.Arguments[1])).ToList();
		await Assert.That(written).Contains(("play.pref.echo", "false"));
		await Assert.That(written).Contains(("play.pref.hide_pages", "true"));
	}

	[Test]
	public async Task AJsonSettingCarriesTheVersionTheAccountReports()
	{
		_server.Stored[PlayPreferences.CommGroups] = JsonSerializer.SerializeToElement(Array.Empty<object>());
		_server.StoredVersions[PlayPreferences.CommGroups] = 7;

		var settings = await Settings(signedIn: true);

		await Assert.That(settings.VersionOf(PlayPreferences.CommGroups)).IsEqualTo(7);
		await settings.SetAsync(PlayPreferences.CommGroups, Array.Empty<object>());
		await Assert.That(settings.VersionOf(PlayPreferences.CommGroups)).IsEqualTo(1).Because("this Play writes the declared version");
		await Assert.That(settings.VersionOf(PlayPreferences.Echo)).IsEqualTo(1);
	}

	[Test]
	public async Task WithoutAnAccountAJsonSettingIsKeptWithItsVersion()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.pref.commgroups")
			.SetResult("""[{"name":"Roleplay","channels":["Public","Scenes"]}]""");

		var settings = await Settings(signedIn: false);

		await Assert.That(settings.Get<JsonElement?>(PlayPreferences.CommGroups, null)!.Value[0].GetProperty("name").GetString())
			.IsEqualTo("Roleplay").Because("a value kept without a version is version 1");
		await Assert.That(settings.VersionOf(PlayPreferences.CommGroups)).IsEqualTo(1);

		await settings.SetAsync(PlayPreferences.CommGroups, new[] { new { name = "Staff", channels = new[] { "Admin", "Jobs" } } });
		var written = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.setItem")
			.Select(i => ((string?)i.Arguments[0], (string?)i.Arguments[1])).ToList();
		await Assert.That(written).Contains(("play.pref.commgroups", """{"version":1,"value":[{"name":"Staff","channels":["Admin","Jobs"]}]}"""));
	}

	[Test]
	public async Task AChangeAnotherComputerMadeShowsWhenTheTabComesBack()
	{
		var settings = await Settings(signedIn: true);
		var changed = new List<string>();
		settings.Changed += changed.Add;
		_server.Stored[PlayPreferences.HidePages] = JsonSerializer.SerializeToElement(true);

		await settings.OnShownAsync();
		await Assert.That(settings.Get(PlayPreferences.HidePages, false)).IsFalse().Because("it was read a moment ago");

		_clock.Now += TimeSpan.FromSeconds(6);
		await settings.OnShownAsync();

		await Assert.That(settings.Get(PlayPreferences.HidePages, false)).IsTrue();
		await Assert.That(changed).IsEquivalentTo(new[] { PlayPreferences.HidePages });
	}

	[Test]
	public async Task WhatThisBrowserKeptWhileSignedOutMovesToTheAccount()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.pref.hide_channels").SetResult("true");

		var settings = await Settings(signedIn: true);

		await Assert.That(_server.Puts.Single()[PlayPreferences.HideChannels].GetBoolean()).IsTrue();
		await Assert.That(settings.Get(PlayPreferences.HideChannels, false)).IsTrue();
		var removed = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.removeItem").Select(i => (string?)i.Arguments[0]);
		await Assert.That(removed).Contains("play.pref.hide_channels");
	}

	[Test]
	public async Task AReadUnderWayDoesNotUndoAChangeMadeMeanwhile()
	{
		var settings = await Settings(signedIn: true);
		_server.Stored[PlayPreferences.HidePages] = JsonSerializer.SerializeToElement(true);
		var hold = new TaskCompletionSource();
		_server.HoldReads = hold.Task;
		_clock.Now += TimeSpan.FromSeconds(6);

		var reading = settings.OnShownAsync();
		var writing = settings.SetAsync(PlayPreferences.HidePages, false);
		await Assert.That(settings.Get(PlayPreferences.HidePages, true)).IsFalse().Because("a change shows at once");
		hold.SetResult();
		await reading;

		await Assert.That(settings.Get(PlayPreferences.HidePages, true)).IsFalse()
			.Because("the read's answer was made before the change");
		await Assert.That(await writing).IsTrue();
		await Assert.That(_server.Stored[PlayPreferences.HidePages].GetBoolean()).IsFalse();
	}

	[Test]
	public async Task AnEarlierWritesAnswerDoesNotUndoALaterChange()
	{
		var settings = await Settings(signedIn: true);
		var held = new TaskCompletionSource();
		_server.HoldNextWrite = held.Task;

		var first = settings.SetAsync(PlayPreferences.HidePages, true);
		var second = settings.SetAsync(PlayPreferences.HideChannels, true);
		held.SetResult();
		await first;
		await second;

		await Assert.That(settings.Get(PlayPreferences.HidePages, false)).IsTrue();
		await Assert.That(settings.Get(PlayPreferences.HideChannels, false)).IsTrue()
			.Because("the first write's answer, made before the second change, does not put the old value back");
	}

	[Test]
	public async Task AChangeMadeWhileTheBrowsersValuesMoveIsNotOverwritten()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.echo").SetResult("off");
		var hold = new TaskCompletionSource();
		_server.HoldReads = hold.Task;
		var settings = await Unread(signedIn: true);

		var reading = settings.LoadAsync();
		var writing = settings.SetAsync(PlayPreferences.Echo, true);
		hold.SetResult();
		await reading;
		await writing;

		await Assert.That(_server.Puts.SelectMany(put => put).Where(pair => pair.Key == PlayPreferences.Echo)
				.Select(pair => pair.Value.GetBoolean()))
			.IsEquivalentTo(new[] { true })
			.Because("the browser's old value is not moved over the change the player made meanwhile");
		await Assert.That(settings.Get(PlayPreferences.Echo, false)).IsTrue();
	}

	[Test]
	public async Task AResetOnTheAccountShowsTheDefault()
	{
		_server.Stored[PlayPreferences.Echo] = JsonSerializer.SerializeToElement(true);
		var settings = await Settings(signedIn: true);

		await Assert.That(await settings.ResetAsync(PlayPreferences.Echo)).IsTrue();

		await Assert.That(settings.Get(PlayPreferences.Echo, true)).IsFalse().Because("echo's default is off");
	}

	[Test]
	public async Task PlaysGroupAsAnotherEditorSavedIt_IsShownAtOnce()
	{
		var settings = await Settings(signedIn: true);
		var changed = new List<string>();
		settings.Changed += changed.Add;
		_server.Stored[PlayPreferences.Echo] = JsonSerializer.SerializeToElement(true);

		settings.Accept(_server.Group());

		await Assert.That(settings.Get(PlayPreferences.Echo, false)).IsTrue()
			.Because("Game preferences' advanced editing saved it, and the plain controls read it from here");
		await Assert.That(changed).Contains(PlayPreferences.Echo);
	}

	[Test]
	public async Task PlaysGroupFromTheAccount_IsNotTakenWithoutOne()
	{
		var settings = await Settings(signedIn: false);
		_server.Stored[PlayPreferences.Echo] = JsonSerializer.SerializeToElement(true);

		settings.Accept(_server.Group());

		await Assert.That(settings.Get(PlayPreferences.Echo, false)).IsFalse().Because("this browser's settings are not the account's");
	}

	[Test]
	public async Task AReadAskedForDuringAWriteWaitsForIt()
	{
		var settings = await Settings(signedIn: true);
		var held = new TaskCompletionSource();
		_server.HoldNextWrite = held.Task;
		_clock.Now += TimeSpan.FromSeconds(6);

		var reads = _server.Reads;
		var writing = settings.SetAsync(PlayPreferences.HidePages, true);
		var reading = settings.OnShownAsync();
		await Task.Delay(50);
		await Assert.That(_server.Reads).IsEqualTo(reads).Because("the read waits for the write to finish");
		held.SetResult();
		await writing;
		await reading;

		await Assert.That(settings.Get(PlayPreferences.HidePages, false)).IsTrue();
		await Assert.That(_server.Reads).IsEqualTo(reads + 1);
	}

	[Test]
	public async Task WithoutAnAccountAValueInTheCurrentFormIsNotWrittenAgain()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "play.pref.echo").SetResult("true");
		JSInterop.Setup<string?>("localStorage.getItem", "play.echo").SetResult("off");

		var settings = await Settings(signedIn: false);

		await Assert.That(settings.Get(PlayPreferences.Echo, false)).IsTrue().Because("the current form wins");
		var touched = JSInterop.Invocations
			.Where(i => i.Identifier is "localStorage.setItem" or "localStorage.removeItem")
			.Select(i => (i.Identifier, (string?)i.Arguments[0])).ToList();
		await Assert.That(touched).IsEquivalentTo(new[] { ("localStorage.removeItem", (string?)"play.echo") })
			.Because("only the old key is forgotten; another tab may have changed the current one");
	}

	[Test]
	public async Task HighlightRulesAreSavedToTheAccount()
	{
		var settings = await Settings(signedIn: true);
		using var rules = new HighlightRules(settings);

		await Assert.That(await rules.SaveAsync([new HighlightRule("a", "Ann")])).IsEqualTo(HighlightSave.Saved);

		var stored = _server.Puts.Single()[HighlightRules.Key];
		await Assert.That(stored[0].GetProperty("pattern").GetString()).IsEqualTo("Ann");
		await Assert.That(rules.Rules.Single().Id).IsEqualTo("a");
	}

	[Test]
	public async Task HighlightRulesTooLongToKeepAreNotSent()
	{
		var settings = await Settings(signedIn: true);
		using var rules = new HighlightRules(settings);
		var many = Enumerable.Range(0, HighlightRule.MaxRules)
			.Select(n => new HighlightRule($"r{n}", new string('x', 1000), Rewrite: new string('y', HighlightRule.MaxRewriteLength)))
			.ToArray();

		await Assert.That(await rules.SaveAsync(many)).IsEqualTo(HighlightSave.TooLarge);
		await Assert.That(_server.Puts).IsEmpty();
		await Assert.That(rules.Rules).IsEmpty();
	}

	/// <summary>
	/// An archived conversation is kept on the account with the time of its latest page, and listed again once a later
	/// page arrives; a write the account refuses leaves the conversation where it was.
	/// </summary>
	[Test]
	public async Task AnArchivedConversation_IsKeptOnTheAccount_UntilANewerPage_AndARefusedWriteIsUndone()
	{
		var settings = await Settings(signedIn: true);
		var archive = new ConversationArchive(settings);
		var at = new DateTimeOffset(2026, 12, 3, 7, 0, 0, TimeSpan.Zero);
		var wren = new CommConversation("page #5:1 #12:1", ["Wren"], ["#12:1"], 0, at);

		await Assert.That(await archive.ArchiveAsync(wren)).IsTrue();
		await Assert.That(archive.IsArchived(wren)).IsTrue();
		await Assert.That(_server.Stored[PlayPreferences.ArchivedPages].GetProperty(wren.Key).GetInt64())
			.IsEqualTo(at.ToUnixTimeMilliseconds());
		await Assert.That(archive.IsArchived(wren with { LastAt = at.AddSeconds(1) })).IsFalse()
			.Because("a newer page lists it again");

		_server.RefuseWrites = true;
		var tomas = new CommConversation("page #5:1 #13:1", ["Tomas"], ["#13:1"], 0, at);
		await Assert.That(await archive.ArchiveAsync(tomas)).IsFalse();
		await Assert.That(archive.IsArchived(tomas)).IsFalse().Because("the account did not keep it");
		await Assert.That(archive.IsArchived(wren)).IsTrue();
	}
	/// <summary>How many times the tab was marked.</summary>
	private int Marks() => JSInterop.Invocations.Count(i => i.Identifier == "SharpMUSH.TabBadge.note");

	[Test]
	public async Task ALineBeforeTheSettingsAreRead_DoesNotMarkTheTabOfAnAccountThatTurnedTheMarkOff()
	{
		_server.Stored[PlayPreferences.Badge] = JsonSerializer.SerializeToElement(false);
		var hold = new TaskCompletionSource();
		_server.HoldReads = hold.Task;
		var settings = await Unread(signedIn: true);
		using var badge = new TabBadge(JSInterop.JSRuntime, settings);

		badge.Note(TerminalLineComm.Page);
		badge.Note(TerminalLineComm.Page);
		await Assert.That(Marks()).IsEqualTo(0).Because("the account's settings are not read yet");
		hold.SetResult();
		await settings.LoadAsync();
		for (var wait = 0; wait < 50 && badge.Current.On; wait++) await Task.Delay(10);

		await Assert.That(badge.Current.On).IsFalse();
		await Assert.That(Marks()).IsEqualTo(0).Because("the account keeps the mark off");
	}

	[Test]
	public async Task ARefusedRead_MarksNothing_BeforeOrAfter()
	{
		_server.Stored[PlayPreferences.Badge] = JsonSerializer.SerializeToElement(false);
		_server.RefuseReads = true;
		var settings = await Unread(signedIn: true);
		using var badge = new TabBadge(JSInterop.JSRuntime, settings);

		badge.Note(TerminalLineComm.Page);
		await settings.LoadAsync();
		badge.Note(TerminalLineComm.Page);
		await settings.LoadAsync();
		await Task.Delay(50);

		await Assert.That(settings.Loaded).IsFalse();
		await Assert.That(Marks()).IsEqualTo(0).Because("the fallback is not the account's choice");
	}

	[Test]
	public async Task ALineBeforeTheSettingsAreRead_MarksTheTabOnceTheyAre()
	{
		var hold = new TaskCompletionSource();
		_server.HoldReads = hold.Task;
		var settings = await Unread(signedIn: true);
		using var badge = new TabBadge(JSInterop.JSRuntime, settings);

		badge.Note(TerminalLineComm.Page);
		badge.Note(TerminalLineComm.Channel);
		await Assert.That(Marks()).IsEqualTo(0);
		hold.SetResult();
		await settings.LoadAsync();
		for (var wait = 0; wait < 50 && Marks() < 2; wait++) await Task.Delay(10);

		await Assert.That(Marks()).IsEqualTo(2).Because("both lines are marked by the settings the account keeps");
	}

	[Test]
	public async Task LinesHeldWhileAnotherAccountSignsIn_AreMarkedOnceThatAccountsSettingsAreRead()
	{
		var hold = new TaskCompletionSource();
		_server.HoldReads = hold.Task;
		var (settings, auth) = await UnreadWithAuth(signedIn: true);
		using var badge = new TabBadge(JSInterop.JSRuntime, settings);

		badge.Note(TerminalLineComm.Page);
		await auth.AdoptExternalSessionAsync(new AccountApiClient.LoginResponse("acct-2", "second", [], "token-2", false, null, null));
		badge.Note(TerminalLineComm.Page);
		hold.SetResult();
		for (var wait = 0; wait < 100 && Marks() < 2; wait++) await Task.Delay(10);

		await Assert.That(settings.Loaded).IsTrue();
		await Assert.That(Marks()).IsEqualTo(2).Because("the held lines wait for the settings of the account signed in now");
	}

	/// <summary>The application counts, read for an acting character, on the fake server's client.</summary>
	private AppUnreadCounts Counts()
	{
		var client = Track(new HttpClient(_server) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		var acting = Substitute.For<IAccountAuthState>();
		acting.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 1, "Ann", "PLAYER", IsActing: true));
		return new AppUnreadCounts(new ApplicationRegistryClient(factory, NullLogger<ApplicationRegistryClient>.Instance),
			new SchemaAppService(factory, NullLogger<SchemaAppService>.Instance), acting, time: _clock);
	}

	/// <summary>The marks made, as (counts, how many).</summary>
	private (bool Counts, int Lines)[] Notes() => JSInterop.Invocations.Where(i => i.Identifier == "SharpMUSH.TabBadge.note")
		.Select(i => ((bool)i.Arguments[0]!, (int)i.Arguments[1]!)).ToArray();

	[Test]
	public async Task AnApplicationsCountThatRises_MarksTheTabByTheRise_AndOneThatFallsMarksNothing()
	{
		_server.BoardsUnread = 2;
		var settings = await Settings(signedIn: true);
		using var counts = Counts();
		await counts.RefreshAsync();
		using var badge = new TabBadge(JSInterop.JSRuntime, settings, apps: counts);

		_server.BoardsUnread = 5;
		await counts.RefreshAsync();
		_server.BoardsUnread = 1;
		await counts.RefreshAsync();
		_server.BoardsUnread = 2;
		await counts.RefreshAsync();

		await Assert.That(counts.Count("boards")).IsEqualTo(2);
		await Assert.That(Notes()).IsEquivalentTo(new[] { (true, 3), (true, 1) }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("the count it had when the badge started is not news, and reading posts only moves where a rise is measured from");
	}

	[Test]
	public async Task AnApplicationSwitchedOff_OnlyShowsTheDot_AndAFailedReadStartsAfresh()
	{
		_server.Stored[PlayPreferences.BadgeSources] = JsonSerializer.SerializeToElement(new Dictionary<string, bool> { ["app:boards"] = false });
		_server.BoardsUnread = 2;
		var settings = await Settings(signedIn: true);
		using var counts = Counts();
		await counts.RefreshAsync();
		using var badge = new TabBadge(JSInterop.JSRuntime, settings, apps: counts);

		_server.BoardsUnread = 4;
		await counts.RefreshAsync();
		_server.BoardsUnread = null;
		await counts.RefreshAsync();
		_server.BoardsUnread = 9;
		await counts.RefreshAsync();

		await Assert.That(counts.Count("boards")).IsEqualTo(9);
		await Assert.That(Notes()).IsEquivalentTo(new[] { (false, 2) }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("a count read after a failed one has nothing to rise from");
	}
}
