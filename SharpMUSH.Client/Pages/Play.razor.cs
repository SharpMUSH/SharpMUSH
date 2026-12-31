using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using MudBlazor;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Components.Kit;
using SharpMUSH.Client.Components.Play;
using SharpMUSH.Client.Components.Widgets;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Models.Widgets;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Typing;
using SharpMUSH.Client.Widgets;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Applications;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Library.Models.Portal.Widgets;

namespace SharpMUSH.Client.Pages;

public partial class Play
{
	/// <summary>
	/// The character session this page plays: <see cref="For"/>, else the tab's focused one when the page was built.
	/// Kept, not read again, so the page and everything under it go on showing that character while a switch brings
	/// another to the front.
	/// </summary>
	private CharacterSession Session => _session ??= For ?? Sessions.Focused;

	/// <summary>
	/// The session to play. On <c>/client</c> PlayRoute keeps a page for each of the tab's characters, so switching
	/// finds the one it left as it was; on <c>/play</c> none is given and the page plays the one in front.
	/// </summary>
	[Parameter] public CharacterSession? For { get; set; }

	/// <summary>
	/// Whether this page is the one on screen. A page kept behind (on <c>/client</c>) goes on hearing its character's
	/// game, but leaves the keys, the screen watchers, the palette and the address's <c>page=</c> to the one in front.
	/// </summary>
	[Parameter] public bool InFront { get; set; } = true;

	/// <summary>Whether this page holds the keys, the screen watchers and the palette now; it takes them on coming to the front.</summary>
	private bool _holdsFront;

	private CharacterSession? _session;

	/// <summary>The account's character this page plays: its session's, else the tab's acting one before it connects.</summary>
	private AccountAuthService.CharacterSummary? PageCharacter => Session.CharacterIn(AccountAuth.Characters) ?? AccountAuth.ActiveCharacter;

	private IPlayTerminalService PlayTerminal => Session.Terminal;

	private ICommFeed Comms => Session.Comms;

	private GlobalTerminal? _playTerm;
	private PlayComposer? _composer;
	private RoomState Room = RoomState.Empty;

	[CascadingParameter] private Task<AuthenticationState>? AuthState { get; set; }

	/// <summary>
	/// Shown as the client (<c>/client</c>): the characters the tab keeps lead the phone menu, as the character rail
	/// leads a desktop in place of the site's. Once kept, they stay connected on <c>/play</c>, which shows the site's.
	/// </summary>
	[Parameter] public bool Client { get; set; }

	/// <summary>The sidebar links to the client: not from the client itself, and only for an account with characters to switch between.</summary>
	private bool OfferClient => !Client && AccountAuth.ListedCharacters.Count > 1;

	/// <summary>MainLayout's drawer; null outside the shell (tests).</summary>
	[CascadingParameter] private ShellNavigation? Shell { get; set; }

	// Whether the account-vs-roster question has been answered yet, and its answer. All three start
	// "unknown"/false so the terminal is not mounted — and no dead Connect button rendered — until
	// we know which state this visitor is in.
	private bool _rosterResolved;
	private bool _needsCharacter;
	private bool _rosterFailed;

	/// <summary>The gate shown instead of the terminal, or null once the visitor may play.</summary>
	private PlayGateState? Gate =>
		!_rosterResolved ? PlayGateState.Resolving
		: _rosterFailed ? PlayGateState.RosterFailed
		: _needsCharacter ? PlayGateState.NeedsCharacter
		: null;

	/// <summary>The player's choice of view in a scene; null until they choose (the terminal, by default).</summary>
	private PlayView? _chosenView;

	/// <summary>The scene <see cref="_chosenView"/> was chosen in: a scene that starts later opens in the terminal again.</summary>
	private string? _chosenFor;

	private bool _focus;

	/// <summary>A phone, either way up (layout.js compactScreenQuery).</summary>
	private bool _compactScreen;

	/// <summary>
	/// A phone held sideways (layout.js shortScreenQuery): wider than the narrow tier, so the tablet layout,
	/// but short of height for it. Play.razor.css tightens that layout under play--short (#1506).
	/// </summary>
	private bool _shortScreen;

	/// <summary>The shell is in touch chrome (layout.js isTouchChrome): its header is merged into the card header.</summary>
	private bool _touchChrome;

	/// <summary>The player opened the full banner on a larger screen; remembered (play.banner = open).</summary>
	private bool _bannerOpen;

	/// <summary>The player collapsed the aside to its strip, giving the terminal its width; remembered (play.aside = collapsed).</summary>
	private bool _asideCollapsed;

	private DotNetObjectReference<Play>? _self;
	private bool _disposed;
	private string? _sheetName;
	private RoomOccupant? _sheetOccupant;

	/// <summary>The sheet's character's objid, from their room row or the portrait that opened it.</summary>
	private string? _sheetObjId;
	private PlaySheet? _mobileSheet;

	/// <summary>The play layout's aside, then the scope panels it does not place, as the Room sheet's tabs.</summary>
	private IReadOnlyList<PlayAsideEntry> _asideEntries = [];

	/// <summary>The minimum-role gate for the aside and the Room sheet, the one every zone applies.</summary>
	private ApplicationWidgetGate? _asideGate;

	private ApplicationWidgetGate AsideGate => _asideGate ??= new ApplicationWidgetGate(Widgets, ServiceProvider);

	/// <summary>The Room sheet's current tab: Exits when there is one (board 11), else the first.</summary>
	private string? _sheetEntry;

	/// <summary>The sheet's variant of the page context: sheet mode, and a send that closes the sheet.</summary>
	private PlayPageContext _sheetContext = null!;

	/// <summary>What the play-scope widgets may do on this page: open the sheet, send a command.</summary>
	private PlayPageContext _pageContext = null!;

	/// <summary>Widget apps registered for the Play scope that the play layout does not place itself.</summary>
	private IReadOnlyList<PortalApplication> _scopePanels = [];

	private bool _scenesOn = true;

	/// <summary>The scene whose live subscription the hub refused, as SceneStory reported it.</summary>
	private string? _liveRefusedFor;

	/// <summary>Live poses are not arriving because the scene connection is down; the story retries and catches up.</summary>
	private bool _storyLiveDown;

	/// <summary>The scene whose marker the player hid; a scene that starts later is marked again.</summary>
	private string? _hintHiddenFor;

	/// <summary>The channel or conversation main is showing (board 06), or null for the scene card.</summary>
	private string? _commKey;

	// A join the game refused, kept for the scene it was asked of: the refusal goes to the terminal, which
	// the Story view does not show, so the join bar repeats it.
	private (string SceneId, string Text)? _joinRefusal;
	private bool _joining;

	private PlaySettingsMenu? _settingsOpen;

	// The player's preferred terminal width in columns (min 78). The terminal autoscales its
	// font to fill this many columns; the value is also what the client reports over NAWS.
	// Persisted per-browser in localStorage, with whether the room banner is open (larger screens).
	private const int MinCols = 78;
	private const int MaxCols = 240;
	private const string BannerKey = "play.banner";
	private const string AsideKey = "play.aside";

	/// <summary>Kept as "on" while lines wrap at the player's width; off is the default and keeps nothing.</summary>
	private const string WrapAtColsKey = "play.wrap";

	/// <summary>
	/// Whether the player's width is also the widest the output gets: lines wrap there, and the server hears it,
	/// however wide the window. Off, a window too wide for the font's largest size shows more columns.
	/// </summary>
	private bool _wrapAtCols;

	/// <summary>Kept while the player has set how tall the input box grows; the default keeps nothing.</summary>
	private const string InputLinesKey = "play.inputlines";

	/// <summary>The most lines the terminal's input box grows to before it scrolls.</summary>
	private int _inputLines = GlobalTerminal.DefaultInputMaxLines;

	/// <summary>Kept while the player has set how large pictures show; the default keeps nothing.</summary>
	private const string PictureSizeKey = "play.picturesize";

	/// <summary>The longest side a picture the game sends without a size may have, in the output and the channel views, in the output's font size.</summary>
	private int _pictureSize = PlayTerminalSettings.DefaultPictureSize;

	/// <summary>The picture size for the output's and the channel views' pictures (shell.css, CommView.razor.css).</summary>
	private string PictureSizeStyle => $"--picture-size:{_pictureSize.ToString(CultureInfo.InvariantCulture)}em";

	private int _targetCols = MinCols;

	// Echo, where pages and channel lines go, and the input examples follow the player: they are kept on the account (PlaySettings).

	/// <summary>Whether the play terminal shows the commands the player sends.</summary>
	private bool EchoShown => PlaySettings.Get(PlayPreferences.Echo, false);

	/// <summary>Whether the player keeps pages to the Pages list, out of the main output.</summary>
	private bool PagesHidden => PlaySettings.Get(PlayPreferences.HidePages, false);

	/// <summary>Whether the player keeps channel lines to their channel's view, out of the main output.</summary>
	private bool ChannelsHidden => PlaySettings.Get(PlayPreferences.HideChannels, false);

	/// <summary>Whether the empty input boxes, the main one and the channel views', show an example of what to type.</summary>
	private bool InputExamplesShown => PlaySettings.Get(PlayPreferences.InputExamples, true);

	/// <summary>Whether a channel's or a conversation's view shows each line's time.</summary>
	private bool CommTimesShown => PlaySettings.Get(PlayPreferences.CommTimes, true);

	/// <summary>Whether a channel's or a conversation's view shows its lines as the terminal does.</summary>
	private bool CommClassic => PlaySettings.Get(PlayPreferences.CommClassic, false);

	/// <summary>
	/// Whether the game's comm feed is filing channels and pages here. Without it (the <c>comm-feed</c> package
	/// removed) the main output is the only place they show, so it hides nothing and the settings are not offered.
	/// </summary>
	private bool CommsFiled => Comms.Channels.Count > 0 || Comms.Conversations.Count > 0;

	/// <summary>The titles of the packages' sections in the sidebar, whose lines the channel switch hides too.</summary>
	private string FeedTitles => string.Join(", ", Comms.Channels.Select(c => c.Source?.Title).OfType<string>().Distinct());

	/// <summary>
	/// The room banner is folded into the card header on every screen: one bar over the game. The header carries
	/// the room's picture and name, and its name and sub-line open the full banner, whose minimise folds it again.
	/// On a larger screen it opens above the card and the choice is remembered. On a phone it drops over the page
	/// as a sheet (PlaySheet.Details) and is never pinned open, so the header stays the only bar.
	/// </summary>
	private bool BannerOpen => !_compactScreen && _bannerOpen;

	private bool BannerFolded => !BannerOpen && !_focus;

	private bool BannerShown => BannerOpen && !_focus;

	/// <summary>
	/// The room's scene the page is about, while the game has the Scene System: the one the player chose from the
	/// In scene rows while it still runs here, else the one the room's push names (the scene they are focused on,
	/// else the most recent). A game that turned the Scene System off has no story view and no In scene row,
	/// whatever the room's last push said.
	/// </summary>
	private RoomScene? SceneHere => _scenesOn && Room.Info is { } info
		? info.RunningScenes.FirstOrDefault(s => s.Id == _chosenFor) ?? info.Scene ?? info.RunningScenes.FirstOrDefault()
		: null;

	/// <summary>
	/// The room as every sidebar shows it: its scene the one the page is about, and without its scenes when the game
	/// has no scene system.
	/// </summary>
	private RoomInfo? SidebarRoom => Room.Info is { } info
		? info with { Scene = SceneHere, Scenes = _scenesOn ? info.RunningScenes : [] }
		: null;

	private bool InScene => SceneHere is not null;

	/// <summary>The composer's draft, kept per character so an alt in another tab keeps its own.</summary>
	private string? DraftKey =>
		(PlayTerminal.ConnectedPlayerName ?? SelfRow?.Name ?? PageCharacter?.Name) is { Length: > 0 } name
			? $"play.draft.{name}"
			: null;

	/// <summary>
	/// This client cannot receive the room scene's poses (a guest, or a character that cannot see it):
	/// the Story says so and its composer does not send, as on the live scene page — a pose sent from
	/// here would be posted and never appear. The terminal view still takes commands.
	/// </summary>
	private bool StoryLiveUnavailable => SceneHere?.Id is { } id && id == _liveRefusedFor;

	/// <summary>
	/// The terminal unless the player opened the room's scene's Story: walking into a room with a scene only
	/// marks it (PlaySceneHint). Outside a scene there is only the terminal.
	/// </summary>
	private PlayView View => SceneHere is { } scene && _chosenFor == scene.Id
		? _chosenView ?? PlayView.Terminal
		: PlayView.Terminal;

	/// <summary>The sidebar's current row: the In scene row only while the Story is shown.</summary>
	private string? SidebarCurrent => _commKey ?? (View == PlayView.Story ? null : string.Empty);

	/// <summary>
	/// The card is headed by who the player is playing, the way the terminal's connection row named them:
	/// the connected character, else the account's active one. The room's name is the banner's job.
	/// </summary>
	private string ViewerName =>
		PlayTerminal.ConnectedPlayerName is { Length: > 0 } connected ? connected
		: SelfRow?.Name is { Length: > 0 } self ? self
		: PageCharacter?.Name is { Length: > 0 } active ? active
		: Loc["TermNotLoggedIn"];

	/// <summary>
	/// The viewer's row in the room's contents while connected. It names a guest, whose character the
	/// server chooses, so nothing on the client knows it otherwise.
	/// </summary>
	private RoomOccupant? SelfRow => PlayTerminal.IsConnected ? Room.Occupants.FirstOrDefault(o => o.You) : null;

	/// <summary>
	/// A guest login that the game answered with a character: the room lists the viewer. A guest login it refused
	/// (every guest in use) leaves the connection at the login screen, with no row to find.
	/// </summary>
	private bool PlayingAsGuest => PlayTerminal.IsGuest && SelfRow is not null;

	/// <summary>The scene's title in a scene; outside one, the room's name only while no banner shows it.</summary>
	private string? CardSubtitle =>
		SceneHere?.Title is { Length: > 0 } scene ? scene
		: BannerShown ? null
		: Room.Info?.Name;

	/// <summary>The room's picture behind the card header, while no banner shows it.</summary>
	private string? CardImage =>
		!BannerShown && Room.Info?.Image?.Url is { } url && ImageUrlPolicy.IsRenderable(url) ? url : null;

	/// <summary>The viewer's own picture from the room's contents (the row marked as them).</summary>
	private ImageRef? ViewerImage => SelfRow?.Image;

	/// <summary>Who the viewer plays, to find their picture while the room has not listed them yet.</summary>
	private string? ViewerCharacter =>
		SelfRow?.ObjId is { Length: > 0 } objid ? objid
		: PlayTerminal.ConnectedPlayerName is { Length: > 0 } connected ? connected
		: PageCharacter is { } active ? active.Objid
		: null;

	/// <summary>Unread messages in joined channels and in conversations: the menu button's dot.</summary>
	private int UnreadComms => Comms.Channels.Where(c => c.Joined).Sum(c => c.Unread) + Comms.Conversations.Sum(c => c.Unread);

	private string SheetLabel(PlaySheet sheet) => sheet switch
	{
		PlaySheet.Room => Loc["NavPlayTabRoom"],
		PlaySheet.Guide => Loc["GuideWithSharpie"],
		PlaySheet.Details => Room.Info?.Name ?? Loc["NavPlayTabRoom"],
		_ => Loc["NavPlayTabs"],
	};

	protected override void OnInitialized()
	{
		RecallLayout();
		PlayTerminal.ConnectionStateChanged += OnConnectionChanged;
		PlayTerminal.StatusChanged += OnStatusChanged;
		PlayTerminal.OobChannels.RoomChanged += OnRoomChanged;
		Comms.Changed += OnCommsChanged;
		Session.Typing.Changed += OnTypingChanged;
		PlaySettings.Changed += OnPlaySettingChanged;
		Room = PlayTerminal.OobChannels.Room;
		_pageContext = new PlayPageContext(
			occupant => InvokeAsync(() => { OpenSheet(occupant); StateHasChanged(); }),
			SendAsync,
			Page: PageOccupantAsync);
		_sheetContext = new PlayPageContext(
			occupant => InvokeAsync(() => { OpenSheetFromRoom(occupant); StateHasChanged(); }),
			command => InvokeAsync(async () => { await SendFromSheetAsync(command); StateHasChanged(); }),
			InSheet: true,
			Page: occupant => InvokeAsync(async () => { _mobileSheet = null; await PageFromCommAsync(new PortraitTarget(occupant.Name, occupant.ObjId, null)); StateHasChanged(); }));
		Layouts.OnLayoutChanged += OnLayoutChanged;
		ServerInfo.Changed += OnServerInfoChanged;
	}

	private IDisposable? _paletteInserts;

	private void OnTypingChanged() => InvokeAsync(StateHasChanged);

	/// <summary>The line over the input saying who else is typing: one or two by name, more as several; null for none.</summary>
	private string? TypingLine(IReadOnlyList<Typer> typers) => typers.Count switch
	{
		0 => null,
		1 => Loc["NavPlayTypingName", typers[0].Name].Value,
		2 => Loc["NavPlayTypingPair", typers[0].Name, typers[1].Name].Value,
		_ => Loc["NavPlayTypingSeveral"].Value,
	};

	/// <summary>A line from the command palette, to finish and send: the composer in Story, the terminal's own line otherwise.</summary>
	private async Task InsertLineAsync(string line)
	{
		if (View == PlayView.Story && _composer is not null)
		{
			await _composer.StartCommandAsync(line);
		}
		else if (_playTerm is not null)
		{
			await _playTerm.SetInputAsync(line);
		}
	}

	protected override async Task OnInitializedAsync()
	{
		await ScreenReader.LoadAsync();
		await TerminalLog.LoadAsync();
		await PlaySettings.LoadAsync();
		// Before loading: the load's own Changed binds the keys if the first render bound none yet.
		Shortcuts.Changed += OnShortcutsChanged;
		await Shortcuts.LoadAsync();
		_scenesOn = await ServerInfo.HasFeatureAsync(GameFeatures.Scenes);
		_ = CheckRoomCopiesAsync();
		_ = CheckTypingShownAsync();
		await ResolveRosterAsync();
		await LoadAsideAsync();
	}

	/// <summary>
	/// Whether the sidebar offers to start a scene in a copy of this room: the game has scene-rooms'
	/// +scene/create/copy and the tab acts as a character. Asked after the first render, which it does not hold up.
	/// </summary>
	private bool _canCopyRoom;

	private async Task CheckRoomCopiesAsync()
	{
		if (!_scenesOn || !AccountAuth.IsLoggedIn || ServiceProvider.GetService<GameCommandService>() is not { } commands) return;
		if (await commands.TakesCommandAsync("+scene/create/copy x", "CMD`ROOMS`CREATE") != true) return;
		_canCopyRoom = true;
		await InvokeAsync(StateHasChanged);
	}

	/// <summary>
	/// Whether the player sees others typing, so the inputs keep an empty line for it. Assumed until the account's
	/// "See when others are typing" is read; a guest keeps it, as does a read that failed (the space stays rather than
	/// the input moving), and an account on a game without the typing package's preferences does not.
	/// </summary>
	private bool _seesTyping = true;

	private async Task CheckTypingShownAsync()
	{
		if (!AccountAuth.IsLoggedIn || ServiceProvider.GetService<PreferencesService>() is not { } preferences) return;
		var shown = await preferences.GroupAsync(TypingPreferences.Group) switch
		{
			PreferenceGroupResponse group => TypingPreferences.Shown(group),
			ApiFailure { Kind: ApiFailureKind.NotFound } => false,
			_ => _seesTyping
		};
		if (shown == _seesTyping) return;
		_seesTyping = shown;
		await InvokeAsync(StateHasChanged);
	}

	private bool _focusCommandAfterGuide;

	protected override async Task OnAfterRenderAsync(bool firstRender)
	{
		if (_focusAfterComm)
		{
			_focusAfterComm = false;
			try { await JS.InvokeVoidAsync("sharpmushInputFocus.focusUnlessTouch"); }
			catch (JSException) { /* no focus script: the line is there to click */ }
		}
		if (_focusCommandAfterGuide)
		{
			_focusCommandAfterGuide = false;
			if (View == PlayView.Story && _composer is not null) await _composer.FocusCommandAsync();
			else if (_playTerm is not null) await _playTerm.FocusCommandAsync();
		}
		if (_pageLineOnMount is { } line && _playTerm is not null)
		{
			_pageLineOnMount = null;
			await _playTerm.SetInputAsync(line);
		}
		if (_layoutRead && InFront) RememberLayout();
		if (firstRender)
		{
			var stored = await LoadStoredChoicesAsync();
			_self = DotNetObjectReference.Create(this);
			var touchChrome = await IsTouchChromeAsync();
			stored |= touchChrome != _touchChrome;
			_touchChrome = touchChrome;
			_layoutRead = true;
			if (stored) StateHasChanged();
		}
		if (InFront == _holdsFront || _self is null) return;
		if (InFront) await TakeFrontAsync(arriving: !firstRender);
		else LeaveFront();
	}

	/// <summary>
	/// This page came to the front: it takes the shortcut keys, the screen watchers and the palette's line, and, when
	/// it was kept behind, the caret, as a page that just opened does.
	/// </summary>
	private async Task TakeFrontAsync(bool arriving)
	{
		_holdsFront = true;
		_paletteInserts = ServiceProvider.GetService<PaletteContext>()?.ListenForInsert(line => InvokeAsync(() => InsertLineAsync(line)));
		// A line the palette chose before this page was open to take it.
		if (ServiceProvider.GetService<PaletteContext>()?.TakePendingInsert() is { } pending) await InsertLineAsync(pending);
		var changed = await WatchScreenAsync();
		// The screen may have changed shape while this page was behind: a phone width wants the menu in its header.
		var touchChrome = await IsTouchChromeAsync();
		changed |= touchChrome != _touchChrome;
		_touchChrome = touchChrome;
		await BindShortcutKeysAsync();
		RememberLayout();
		if (arriving) await RunFocusAsync("sharpmushInputFocus.focusUnlessTouch");
		if (changed) StateHasChanged();
		// Its terminal logged in on its own (ConnectsOnOpen) only if it opened in front; one that opened behind, or
		// dropped while there, logs in now as the character the tab just switched to, as a page that opened does.
		// One being made again comes back by itself.
		if (arriving && !PlayTerminal.IsConnected && PlayTerminal.Status is not { TakesInput: true } && _playTerm is { } term) await term.ConnectAsync();
	}

	/// <summary>Another page came to the front: it takes the keys and the watchers, which replace this one's.</summary>
	private void LeaveFront()
	{
		_holdsFront = false;
		_paletteInserts?.Dispose();
		_paletteInserts = null;
	}

	/// <summary>The stored choices and the screen have been read, so the fields hold the layout to remember.</summary>
	private bool _layoutRead;

	/// <summary>Starts from the layout the last Play in this tab settled on, so a switch draws it at once.</summary>
	private void RecallLayout()
	{
		if (ServiceProvider.GetService<PlayLayoutMemory>()?.Last is not { } last) return;
		_targetCols = last.Cols;
		_bannerOpen = last.BannerOpen;
		_asideCollapsed = last.AsideCollapsed;
		_wrapAtCols = last.WrapAtCols;
		_inputLines = last.InputLines;
		_pictureSize = last.PictureSize;
		_compactScreen = last.CompactScreen;
		_shortScreen = last.ShortScreen;
		_touchChrome = last.TouchChrome;
	}

	private void RememberLayout()
	{
		if (ServiceProvider.GetService<PlayLayoutMemory>() is not { } memory) return;
		memory.Last = new PlayLayout(_targetCols, _bannerOpen, _asideCollapsed, _wrapAtCols, _inputLines, _pictureSize,
			_compactScreen, _shortScreen, _touchChrome);
	}

	/// <summary>
	/// The width, the banner's and the aside's state as this browser kept them, or the default where nothing is kept;
	/// true when any changed. Each is set either way: the fields may hold what an earlier Play left, which another tab
	/// may have changed since.
	/// </summary>
	private async Task<bool> LoadStoredChoicesAsync()
	{
		var cols = int.TryParse(await JS.GetItemAsync(BrowserStore.Local, "play.cols"), out var n)
			? Math.Clamp(n, MinCols, MaxCols)
			: MinCols;
		// Folded unless the player opened it; the old "min" (the strip) folds too.
		var bannerOpen = await JS.GetItemAsync(BrowserStore.Local, BannerKey) == "open";
		var asideCollapsed = await JS.GetItemAsync(BrowserStore.Local, AsideKey) == "collapsed";
		var wrapAtCols = await JS.GetItemAsync(BrowserStore.Local, WrapAtColsKey) == "on";
		var inputLines = int.TryParse(await JS.GetItemAsync(BrowserStore.Local, InputLinesKey), out var lines)
			? Math.Clamp(lines, PlayTerminalSettings.MinInputLines, PlayTerminalSettings.MaxInputLines)
			: GlobalTerminal.DefaultInputMaxLines;
		var pictureSize = PictureSizeOf(await JS.GetItemAsync(BrowserStore.Local, PictureSizeKey));

		var changed = cols != _targetCols || bannerOpen != _bannerOpen || asideCollapsed != _asideCollapsed
			|| wrapAtCols != _wrapAtCols || inputLines != _inputLines || pictureSize != _pictureSize;
		(_targetCols, _bannerOpen, _asideCollapsed, _wrapAtCols, _inputLines, _pictureSize) =
			(cols, bannerOpen, asideCollapsed, wrapAtCols, inputLines, pictureSize);
		return changed;
	}

	/// <summary>Starts watching the compact and short screen tiers (layout.js); true when either differs from the default.</summary>
	private async Task<bool> WatchScreenAsync()
	{
		var changed = false;
		try
		{
			var compactScreen = await JS.InvokeAsync<bool>("sharpmushLayout.watchCompactScreen", _self);
			changed |= compactScreen != _compactScreen;
			_compactScreen = compactScreen;
		}
		catch (JSException)
		{
			// No layout script (prerender, tests): the banner follows the stored choice.
		}
		try
		{
			var shortScreen = await JS.InvokeAsync<bool>("sharpmushLayout.watchShortScreen", _self);
			changed |= shortScreen != _shortScreen;
			_shortScreen = shortScreen;
		}
		catch (JSException)
		{
			// No layout script: the tablet layout as it is.
		}
		return changed;
	}

	/// <summary>Hands play-keys.js the keys the player bound, so it takes those and no others.</summary>
	private async Task BindShortcutKeysAsync()
	{
		if (_self is null || _disposed || !_holdsFront) return;
		await Shortcuts.LoadAsync();
		// Removed, or sent behind, while the settings loaded: binding now would leave keys running a page not in front.
		if (_disposed || !_holdsFront) return;
		try
		{
			await JS.InvokeVoidAsync("SharpMUSH.PlayKeys.bind", _self, Shortcuts.Current.Keys.Select(k => k.Key).ToArray());
		}
		catch (JSException)
		{
			// No key script (tests): the leads still work, the keys do nothing.
		}
	}

	private void OnShortcutsChanged() => _ = InvokeAsync(async () =>
	{
		await BindShortcutKeysAsync();
		StateHasChanged();
	});

	private bool _shortcutsOpen;

	/// <summary>The settings menu's Input shortcuts: the menu closes and the editor opens.</summary>
	private void OpenShortcuts()
	{
		_settingsOpen = null;
		_shortcutsOpen = true;
	}

	/// <summary>A key the player bound, pressed on the page (play-keys.js): its command goes to the game.</summary>
	[JSInvokable]
	public Task RunShortcutAsync(string chord) => InvokeAsync(async () =>
	{
		if (_playTerm is not null && Shortcuts.Current.CommandFor(chord) is string command)
			await _playTerm.RunShortcutAsync(command);
	});

	/// <summary>The screen turned into or out of the short tier (layout.js watchCompactScreen).</summary>
	[JSInvokable]
	public Task OnCompactScreenChanged(bool compactScreen) => InvokeAsync(async () =>
	{
		_compactScreen = compactScreen;
		// The sheets are a phone's: a larger screen has the banner above the card and the aside beside it.
		if (_mobileSheet is not null) await CloseMobileSheet();
		// A window that narrows to a phone's width changes chrome as well.
		_touchChrome = await IsTouchChromeAsync();
		StateHasChanged();
	});

	/// <summary>The screen turned into or out of the short tier (layout.js watchShortScreen).</summary>
	[JSInvokable]
	public Task OnShortScreenChanged(bool shortScreen) => InvokeAsync(() =>
	{
		_shortScreen = shortScreen;
		StateHasChanged();
	});

	private async Task<bool> IsTouchChromeAsync()
	{
		try
		{
			return await JS.InvokeAsync<bool>("sharpmushLayout.isTouchChrome");
		}
		catch (JSException)
		{
			return false;
		}
	}

	private Task OpenFoldedBanner() => _compactScreen ? OpenMobileSheetAsync(PlaySheet.Details) : SetBannerOpenAsync(true);

	private async Task SetBannerOpenAsync(bool open)
	{
		_bannerOpen = open;
		await JS.SetItemAsync(BrowserStore.Local, BannerKey, open ? "open" : "folded");
	}

	/// <summary>The open banner's minimise folds it back into the card header.</summary>
	private Task OnBannerMinimisedAsync(bool minimised) => SetBannerOpenAsync(!minimised);

	private string AsideToggleLabel => string.Format(Loc[_asideCollapsed ? "NavSidebarExpand" : "NavSidebarCollapse"], Loc["NavPlayTabRoom"]);

	/// <summary>
	/// Collapses the aside to its strip or opens it again. The terminal's resize observer sees the new width
	/// once the column settles and refits its columns (terminalMetrics.js).
	/// </summary>
	private async Task ToggleAsideAsync()
	{
		_asideCollapsed = !_asideCollapsed;
		await JS.SetItemAsync(BrowserStore.Local, AsideKey, _asideCollapsed ? "collapsed" : "open");
	}

	/// <summary>Focus from the banner's row: the details sheet it sits in closes first, so focus mode is not under it.</summary>
	private async Task EnterFocusAsync()
	{
		if (_mobileSheet == PlaySheet.Details) await CloseMobileSheet();
		OnFocusChanged(true);
	}

	private void OnFocusChanged(bool focus) => _focus = focus;

	private void OnViewChanged(PlayView view) => ChooseView(view);

	/// <summary>
	/// Choosing a view in a scene, the one the page is about unless <paramref name="sceneId"/> names another running
	/// here: the player knows of the scene now, so its marker stays hidden.
	/// </summary>
	private void ChooseView(PlayView view, string? sceneId = null)
	{
		_chosenView = view;
		_chosenFor = sceneId ?? SceneHere?.Id;
		if (view == PlayView.Terminal && _chosenFor is { } scene) _hintHiddenFor = scene;
	}

	private void OnSettingsOpenChanged(PlaySettingsMenu menu, bool open)
	{
		if (open) _settingsOpen = menu;
		else if (_settingsOpen == menu) _settingsOpen = null;
	}

	private void CloseSettings() => _settingsOpen = null;

	private void ClearTerminal() => _playTerm?.ClearOutput();

	/// <summary>Closes the settings menu and opens the export of the terminal's output: the saved log, or what the terminal holds now.</summary>
	private async Task ExportLogAsync()
	{
		CloseSettings();
		await DialogService.ShowAsync<PlayLogExportDialog>(Loc["PlayLogExportTitle"],
			new DialogParameters<PlayLogExportDialog>
			{
				{ x => x.Identity, PlayTerminal.Identity },
				{ x => x.Character, PlayTerminal.ConnectedPlayerName ?? string.Empty },
				{ x => x.Screen, () => PlayTerminal.Lines },
			},
			new DialogOptions { FullWidth = true, MaxWidth = MaxWidth.Small, CloseOnEscapeKey = true });
	}

	private Task OnEchoChanged(bool on) => KeepOnAccountAsync(PlayPreferences.Echo, on);

	private Task OnCommTimesChanged(bool on) => KeepOnAccountAsync(PlayPreferences.CommTimes, on);

	private Task OnCommClassicChanged(bool on) => KeepOnAccountAsync(PlayPreferences.CommClassic, on);

	/// <summary>A setting kept on the account changed, here or on another computer: show it.</summary>
	private void OnPlaySettingChanged(string key) => InvokeAsync(StateHasChanged);

	/// <summary>The player's highlight rules, in a dialog over the page; the settings menu closes first.</summary>
	private async Task OpenHighlightsAsync()
	{
		CloseSettings();
		await DialogService.ShowAsync<HighlightRulesDialog>(Loc["TermHlTitle"],
			new DialogOptions { FullWidth = true, MaxWidth = MaxWidth.Medium, CloseOnEscapeKey = true });
	}

	private async Task OnWrapAtColsChanged(bool on)
	{
		_wrapAtCols = on;
		await KeepOnAsync(WrapAtColsKey, on);
	}

	private Task OnHidePagesChanged(bool on) => KeepOnAccountAsync(PlayPreferences.HidePages, on);

	private Task OnHideChannelsChanged(bool on) => KeepOnAccountAsync(PlayPreferences.HideChannels, on);

	private Task OnInputExamplesChanged(bool on) => KeepOnAccountAsync(PlayPreferences.InputExamples, on);

	/// <summary>Saves a setting that follows the player, saying so when it was not saved, with a way to try again.</summary>
	private async Task KeepOnAccountAsync(string key, bool on)
	{
		if (await PlaySettings.SetAsync(key, on)) return;
		Snackbar.Add(Loc["ResSaveFailedShort"], MudBlazor.Severity.Error, options =>
		{
			options.Action = Loc["Retry"];
			options.OnClick = _ => KeepOnAccountAsync(key, on);
		});
	}

	private async Task KeepOnAsync(string key, bool on)
	{
		if (on) await JS.SetItemAsync(BrowserStore.Local, key, "on");
		else await JS.RemoveItemAsync(BrowserStore.Local, key);
	}

	private async Task OnColsChanged(string? value)
	{
		_targetCols = int.TryParse(value, out var n)
			? Math.Clamp(n, MinCols, MaxCols)
			: MinCols;
		await JS.SetItemAsync(BrowserStore.Local, "play.cols", _targetCols.ToString(CultureInfo.InvariantCulture));
	}

	private async Task OnInputLinesChanged(string? value)
	{
		_inputLines = int.TryParse(value, out var n)
			? Math.Clamp(n, PlayTerminalSettings.MinInputLines, PlayTerminalSettings.MaxInputLines)
			: GlobalTerminal.DefaultInputMaxLines;
		if (_inputLines == GlobalTerminal.DefaultInputMaxLines) await JS.RemoveItemAsync(BrowserStore.Local, InputLinesKey);
		else await JS.SetItemAsync(BrowserStore.Local, InputLinesKey, _inputLines.ToString(CultureInfo.InvariantCulture));
	}

	/// <summary>A picture size as stored or typed, clamped; anything else is the default.</summary>
	private static int PictureSizeOf(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
		? Math.Clamp(n, PlayTerminalSettings.MinPictureSize, PlayTerminalSettings.MaxPictureSize)
		: PlayTerminalSettings.DefaultPictureSize;

	private async Task OnPictureSizeChanged(string? value)
	{
		_pictureSize = PictureSizeOf(value);
		if (_pictureSize == PlayTerminalSettings.DefaultPictureSize) await JS.RemoveItemAsync(BrowserStore.Local, PictureSizeKey);
		else await JS.SetItemAsync(BrowserStore.Local, PictureSizeKey, _pictureSize.ToString(CultureInfo.InvariantCulture));
	}

	private Task ConnectAsync() => _playTerm?.ConnectAsync() ?? Task.CompletedTask;

	private Task DisconnectAsync() => _playTerm?.DisconnectAsync() ?? Task.CompletedTask;

	private void OnLiveUnavailable(string sceneId, bool unavailable)
	{
		if (unavailable) _liveRefusedFor = sceneId;
		else if (_liveRefusedFor == sceneId) _liveRefusedFor = null;
	}

	/// <summary>An edit to the viewer's own pose: the scene package's whole-text edit. The text is softcode (decompose()'s, as the Edit box seeds it), which the package evaluates once.</summary>
	private Task EditPoseAsync((string PoseId, string Text) edit) =>
		SendAsync($"+scene/rewrite {edit.PoseId}={MushComposeEncoder.Encode(edit.Text)}");

	/// <summary>
	/// Joins the room's scene, then asks the same connection what the character is focused on. The query
	/// runs after the join, so a focus that is not this scene means the join was refused, and what the game
	/// printed in between is why. A join that took needs nothing here: the room.info that follows brings
	/// the composer back.
	/// </summary>
	private async Task JoinSceneAsync(RoomScene scene)
	{
		_joining = true;
		_joinRefusal = null;
		var said = new List<string>();
		void Heard(TerminalLine line)
		{
			if (line.Source == TerminalLineSource.Server && !string.IsNullOrWhiteSpace(line.Text))
				lock (said) said.Add(line.Text.Trim());
		}

		PlayTerminal.LineReceived += Heard;
		try
		{
			await PlayTerminal.SendAsync($"+scene/join {scene.Id}");
			var focus = await PlayTerminal.SendCommandAsync("scenefocus(me)");
			if (focus.FirstOrDefault()?.Trim() != scene.Id)
			{
				string text;
				lock (said) text = said.Count > 0 ? string.Join(" ", said) : Loc["NavPlaySceneJoinFailed"];
				_joinRefusal = (scene.Id, text);
			}
		}
		finally
		{
			PlayTerminal.LineReceived -= Heard;
			_joining = false;
		}
	}

	private bool OwnsSceneHere => SceneHere is { Role: "owner" };

	private Task LeaveSceneAsync() => SendAsync(OwnsSceneHere ? "+scene/deactivate" : "+scene/leave");

	/// <summary>
	/// The aside's entries from the play layout, then the widget apps registered for the Play scope that the
	/// layout does not place, that allow the right sidebar, and that the viewer's role allows. An application
	/// the layout places keeps its minimum role too: placing it is not granting it. The placed entries go
	/// through the same <see cref="ApplicationWidgetGate"/> as every zone, so one the catalog has not delivered
	/// yet joins only once its application is found and admits this viewer. Re-read when an admin changes the
	/// layout.
	/// </summary>
	private async Task LoadAsideAsync()
	{
		var layout = await Layouts.GetLayoutAsync(LayoutScopes.Play);
		var role = AuthState is null ? PortalRole.Guest : PortalRoleHelper.CurrentRole((await AuthState).User);
		var placements = (layout.Zones.TryGetValue(WidgetZone.RightSidebar, out var list) ? list : [])
			.OrderBy(p => p.Order)
			.ToList();

		BuildAside(placements, role);
		if (await AsideGate.ResolveAsync(placements.Select(p => p.WidgetName)))
		{
			BuildAside(placements, role);
			StateHasChanged();
		}
	}

	private void BuildAside(List<WidgetPlacement> placements, PortalRole role)
	{
		var placed = placements.Select(p => p.WidgetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
		_scopePanels = Catalog.ForScope(LayoutScopes.Play)
			.Where(a => role >= a.MinimumRoleEnum)
			.Where(a => a.KindEnum == ApplicationKind.Widget && !placed.Contains(a.Slug))
			.Where(a => a.ZoneEnums.Contains(WidgetZone.RightSidebar))
			.ToList();

		var entries = placements
			.Where(p => AsideGate.Admits(p.WidgetName, role))
			.Select(p => AsideEntry(p.WidgetName, p.Config, placed: true))
			.Concat(_scopePanels.Select(app => AsideEntry(app.Slug, null, placed: false)))
			.OfType<PlayAsideEntry>()
			.ToList();
		_asideEntries = entries;
		if (_sheetEntry is null || entries.All(e => e.Name != _sheetEntry))
		{
			_sheetEntry = entries.FirstOrDefault(e => e.Name == "Exits")?.Name ?? entries.FirstOrDefault()?.Name;
		}
	}

	/// <summary>The aside entry for a registered widget; none for a name no widget answers to.</summary>
	private PlayAsideEntry? AsideEntry(string name, JsonElement? config, bool placed)
		=> Widgets.GetWidget(name) is { } widget ? new PlayAsideEntry(name, widget, config, placed) : null;

	/// <summary>An application was switched on or off: the room's scene and the aside's widgets follow it.</summary>
	private void OnServerInfoChanged() => _ = InvokeAsync(async () =>
	{
		AsideGate.ForgetFeatures();
		_scenesOn = await ServerInfo.HasFeatureAsync(GameFeatures.Scenes);
		await LoadAsideAsync();
		StateHasChanged();
	});

	private void OnLayoutChanged(string scope)
	{
		if (!string.Equals(scope, LayoutScopes.Play, StringComparison.OrdinalIgnoreCase)) return;
		_ = InvokeAsync(async () =>
		{
			await LoadAsideAsync();
			StateHasChanged();
		});
	}

	/// <summary>The parameters ZoneRenderer passes a widget, built by the same gate.</summary>
	private Dictionary<string, object> EntryParameters(PlayAsideEntry entry) =>
		AsideGate.Parameters(entry.Name, entry.Widget, entry.Config, nameof(WidgetZone.RightSidebar));

	/// <summary>A Room sheet tab names an application, so the application inside it leaves out its own title.</summary>
	private Dictionary<string, object> SheetEntryParameters(PlayAsideEntry entry)
	{
		var parameters = EntryParameters(entry);
		if (entry.Widget.ComponentType == typeof(SchemaWidget) && Catalog.Get(entry.Name) is not null)
		{
			parameters[nameof(SchemaWidget.TitledByHost)] = true;
		}
		return parameters;
	}

	private async Task ResolveRosterAsync()
	{
		_needsCharacter = false;
		_rosterFailed = false;

		// InitAsync is cached per tab, so this costs a task await once the session has hydrated.
		// It restores the session token but NOT the roster (see AccountAuthService.InitCoreAsync),
		// so a reloaded tab always has to ask the server who this account owns — exactly what
		// GlobalTerminal does before deciding whether it can connect.
		await AccountAuth.InitAsync();

		if (AccountAuth.IsLoggedIn && AccountAuth.Characters.Count == 0)
		{
			if (await AccountAuth.GetCharactersAsync() is IReadOnlyList<AccountAuthService.CharacterSummary> characters)
				_needsCharacter = characters.Count == 0;
			else
				_rosterFailed = true;
		}

		_rosterResolved = true;
	}

	/// <summary>Re-asks the server for the roster, back through the loading state so the failed
	/// card cannot sit there looking answered while the retry is in flight.</summary>
	private async Task RetryRosterAsync()
	{
		_rosterResolved = false;
		await ResolveRosterAsync();
	}

	private void OnConnectionChanged(bool _) => InvokeAsync(StateHasChanged);

	private void OnStatusChanged() => InvokeAsync(StateHasChanged);

	/// <summary>
	/// Whether the play connection is up or coming back by itself: the session goes on, typed lines wait for it, and
	/// the header offers Disconnect rather than Connect.
	/// </summary>
	private bool SessionLive => PlayTerminal.IsConnected || PlayTerminal.Status is { TakesInput: true };

	private void OnCommsChanged() => InvokeAsync(async () =>
	{
		await OpenPendingPageAsync();
		StateHasChanged();
	});

	// The store keeps the room typed and replaces each list whole on every push, so this reads one
	// snapshot rather than parsing the payloads again.
	private void OnRoomChanged()
	{
		Room = PlayTerminal.OobChannels.Room;
		InvokeAsync(StateHasChanged);
	}

	private async Task SendAsync(string command)
	{
		if (!string.IsNullOrWhiteSpace(command))
			await PlayTerminal.SendAsync(command);
	}

	private async Task SendFromSheetAsync(string command)
	{
		_mobileSheet = null;
		await SendAsync(command);
	}

	private void OpenSheet(RoomOccupant occupant)
	{
		_sheetOccupant = occupant;
		_sheetName = occupant.Name;
		_sheetObjId = occupant.ObjId;
	}

	private void OpenSheetFromRoom(RoomOccupant occupant)
	{
		_mobileSheet = null;
		OpenSheet(occupant);
	}

	/// <summary>A name from the story: their room row when they are here, else just the name.</summary>
	private void OpenSheetByName(string name)
	{
		_sheetOccupant = Room.Occupants.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
		_sheetName = name;
		_sheetObjId = _sheetOccupant?.ObjId;
	}

	/// <summary>
	/// A portrait's Peek profile in a channel or conversation: their sheet over the conversation, with their room row
	/// when they are here.
	/// </summary>
	private void PeekFromComm(PortraitTarget target)
	{
		_sheetOccupant = Room.Occupants.FirstOrDefault(o => target.ObjId is { Length: > 0 } objId
			? string.Equals(o.ObjId, objId, StringComparison.Ordinal)
			: string.Equals(o.Name, target.Name, StringComparison.OrdinalIgnoreCase));
		_sheetName = target.Name;
		// Kept apart from the room row: someone elsewhere still has the objid their portrait carried.
		_sheetObjId = target.ObjId ?? _sheetOccupant?.ObjId;
	}

	/// <summary>
	/// A portrait's Page in a channel or conversation: the conversation with them, by objid. When there is none to
	/// open, a page to them started where the player types: the composer in Story, the terminal's line otherwise.
	/// </summary>
	private async Task PageFromCommAsync(PortraitTarget target)
	{
		if (await ConversationWithAsync(target.Name, target.ObjId) is Conversing { Key: var key })
		{
			OpenComm(key);
			return;
		}

		CloseComm();
		// The objid when the portrait has one: before the directory answers, the name may be the line's display
		// name (Tomas (Tom)), which the game cannot find.
		var line = $"page {(target.ObjId is { Length: > 0 } objId ? objId : PageRecipient(target.Name))}=";
		if (View == PlayView.Story && _composer is not null)
		{
			await _composer.StartPageAsync(target.Name, line);
		}
		else if (_playTerm is not null)
		{
			await _playTerm.SetInputAsync(line);
		}
	}

	/// <summary>A Here portrait's Page, from its right-click menu: as a channel portrait's Page.</summary>
	private Task PageOccupantAsync(RoomOccupant occupant) => InvokeAsync(async () =>
	{
		await PageFromCommAsync(new PortraitTarget(occupant.Name, occupant.ObjId, null));
		StateHasChanged();
	});

	private void CloseSheet()
	{
		_sheetName = null;
		_sheetOccupant = null;
		_sheetObjId = null;
	}

	/// <summary>
	/// Who a typed page goes to: their name, in quotes when it has a space so it stays one recipient (as
	/// <c>CommView</c> writes them). The name rather than the objid, since the player reads and edits the line.
	/// </summary>
	private static string PageRecipient(string name) => name.Contains(' ') ? $"\"{name}\"" : name;

	/// <summary>
	/// The sheet's Page: their conversation in the channel view, where the game files pages here. Otherwise the
	/// composer in Story, the terminal's own line in the terminal; there the room row's Page action
	/// (<c>page #312=</c>) is used when it has one: a dbref survives a rename and a name with spaces.
	/// </summary>
	private async Task StartPageAsync(string name)
	{
		var occupant = _sheetOccupant;
		var objId = _sheetObjId;
		CloseSheet();
		if (await ConversationWithAsync(name, objId) is Conversing { Key: var key })
		{
			OpenComm(key);
			return;
		}

		var line = occupant?.Actions.FirstOrDefault(a => string.Equals(a.Label, "Page", StringComparison.OrdinalIgnoreCase))?.Cmd
			?? $"page {PageRecipient(name)}=";
		if (View == PlayView.Story && _composer is not null)
		{
			await _composer.StartPageAsync(name, line);
		}
		else if (_playTerm is not null)
		{
			await _playTerm.SetInputAsync(line);
		}
	}

	/// <summary>A conversation to open, by its key.</summary>
	private sealed record Conversing(string Key);

	/// <summary>No conversation to open: no character answers to the name.</summary>
	private sealed record NoConversation;

	private union PageTarget(Conversing, FeedNotReady, NoConversation);

	/// <summary>
	/// The viewer's conversation with <paramref name="name"/>, filed empty when they have none; not ready while the
	/// game's comm feed has not spoken (a game without the <c>comm-feed</c> package never does). Who they are is
	/// <paramref name="objId"/> when given, else their row in the room, else the character directory's answer.
	/// </summary>
	private async Task<PageTarget> ConversationWithAsync(string name, string? objId)
	{
		objId ??= Room.Occupants.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))?.ObjId;
		if (objId is null && ServiceProvider.GetService<CharacterDirectoryService>() is { } directory)
		{
			objId = await directory.ResolveObjidAsync(name) switch
			{
				string found => found,
				_ => null,
			};
		}
		if (objId is null) return new NoConversation();

		return Comms.Converse(name, objId) switch
		{
			string key => new Conversing(key),
			FeedNotReady notReady => notReady,
		};
	}

	/// <summary>Who the profile's Page asked for (<c>/play?page=Name</c>).</summary>
	[SupplyParameterFromQuery(Name = "page")] public string? PageTo { get; set; }

	/// <summary>The <see cref="PageTo"/> taken last, so a re-render with the same query does not open it again.</summary>
	private string? _pageToTaken;

	/// <summary>A <see cref="PageTo"/> waiting for the comm feed to hear from the game.</summary>
	private string? _pendingPage;

	private bool _openingPage;

	/// <summary>A <c>page Name=</c> fallback decided before the terminal had mounted, for it to take once it has.</summary>
	private string? _pageLineOnMount;

	protected override async Task OnParametersSetAsync()
	{
		// The address's page= is for the character on screen; a page kept behind leaves it for that one.
		if (!InFront || string.Equals(PageTo, _pageToTaken, StringComparison.Ordinal)) return;
		_pageToTaken = PageTo;
		_pendingPage = PageTo is { Length: > 0 } name ? name : null;
		await OpenPendingPageAsync();
	}

	/// <summary>
	/// Opens the conversation <see cref="PageTo"/> asked for, once the feed can file it; a name no character
	/// answers to gets <c>page Name=</c> in the terminal's line instead.
	/// </summary>
	private async Task OpenPendingPageAsync()
	{
		if (_pendingPage is not { } name || _openingPage) return;
		_openingPage = true;
		try
		{
			var target = await ConversationWithAsync(name, null);
			// Asked for someone else while the lookup was out: that one is opened instead, below.
			var current = string.Equals(_pendingPage, name, StringComparison.Ordinal);
			switch (target)
			{
				case Conversing { Key: var key } when current:
					_pendingPage = null;
					OpenComm(key);
					StateHasChanged();
					break;
				case NoConversation when current:
					_pendingPage = null;
					// The terminal mounts on the first render: until then the line waits (OnAfterRenderAsync).
					if (_playTerm is not null) await _playTerm.SetInputAsync($"page {name}=");
					else _pageLineOnMount = $"page {name}=";
					StateHasChanged();
					break;
			}
		}
		finally
		{
			_openingPage = false;
		}
		if (_pendingPage is { } next && !string.Equals(next, name, StringComparison.Ordinal)) await OpenPendingPageAsync();
	}

	private void OpenScene() => OpenSceneById(null);

	/// <summary>A scene's In scene row: that scene's Story, or the page's own scene's when <paramref name="sceneId"/> is null.</summary>
	private void OpenSceneById(string? sceneId)
	{
		_commKey = null;
		ChooseView(PlayView.Story, sceneId);
	}

	/// <summary>A channel or conversation opens the channel view in main (README §5.1, board 06).</summary>
	private void OpenComm(string key) => _commKey = key;

	/// <summary>Back to the game from a channel or conversation (its back button, Escape, or the sidebar's room row):
	/// the line the player types into is focused again, except on a touch screen.</summary>
	private void CloseComm()
	{
		if (_commKey is null) return;
		_commKey = null;
		_focusAfterComm = true;
	}

	private bool _focusAfterComm;

	/// <summary>The sidebar's room row: the terminal, with no channel over it.</summary>
	private void OpenGame()
	{
		CloseComm();
		_mobileSheet = null;
		if (SceneHere is null) ChooseView(PlayView.Terminal);
	}

	private void OpenSceneFromSheet(string sceneId)
	{
		_mobileSheet = null;
		OpenSceneById(sceneId);
	}

	private void OpenCommFromSheet(string key)
	{
		_mobileSheet = null;
		OpenComm(key);
	}

	private void PeekFromSheet(PortraitTarget target)
	{
		_mobileSheet = null;
		PeekFromComm(target);
	}

	private Task OpenSideSheetAsync() => OpenMobileSheetAsync(PlaySheet.Side);

	/// <summary>Opens a phone sheet, remembering what opened it so closing can hand focus back.</summary>
	private async Task OpenMobileSheetAsync(PlaySheet sheet)
	{
		await RunFocusAsync("sharpmushLayout.rememberFocus");
		_mobileSheet = sheet;
	}

	private async Task CloseMobileSheet()
	{
		_mobileSheet = null;
		await RunFocusAsync("sharpmushLayout.restoreFocus");
	}

	private async Task ReturnToCommandAsync()
	{
		await CloseMobileSheet();
		// Wait until the modal focus trap has left the rendered tree.
		_focusCommandAfterGuide = true;
	}

	private async Task OpenSiteMenu()
	{
		await CloseMobileSheet();
		Shell?.Open();
	}

	private async Task RunFocusAsync(string identifier)
	{
		// Focus is best-effort: the element may be gone, or the page not yet interactive, and neither
		// is worth more than not moving the caret.
		try { await JS.InvokeVoidAsync(identifier); }
		catch (JSException) { }
		catch (InvalidOperationException) { }
	}

	public async ValueTask DisposeAsync()
	{
		_disposed = true;
		Layouts.OnLayoutChanged -= OnLayoutChanged;
		_paletteInserts?.Dispose();
		ServerInfo.Changed -= OnServerInfoChanged;
		PlayTerminal.ConnectionStateChanged -= OnConnectionChanged;
		PlayTerminal.StatusChanged -= OnStatusChanged;
		PlayTerminal.OobChannels.RoomChanged -= OnRoomChanged;
		Comms.Changed -= OnCommsChanged;
		Session.Typing.Changed -= OnTypingChanged;
		PlaySettings.Changed -= OnPlaySettingChanged;
		Shortcuts.Changed -= OnShortcutsChanged;
		if (_self is null) return;
		try
		{
			await JS.InvokeVoidAsync("SharpMUSH.PlayKeys.unbind", _self);
			// The watchers are the front page's: a page kept behind leaves the one in front watching.
			if (_holdsFront)
			{
				await JS.InvokeVoidAsync("sharpmushLayout.unwatchCompactScreen");
				await JS.InvokeVoidAsync("sharpmushLayout.unwatchShortScreen");
			}
		}
		catch (Exception e) when (e is JSException or JSDisconnectedException)
		{
			// The page is going away; so is the listener's reason to call it.
		}
		_self.Dispose();
	}
}
