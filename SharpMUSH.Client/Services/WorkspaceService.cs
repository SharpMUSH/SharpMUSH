using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>A page the player has open in the Workbench or Tabs layout style: where it is and what it is called.</summary>
/// <param name="Href">The page's address in the portal, a path with any query ("/wiki/main/home").</param>
/// <param name="Title">Its title, without the game's name.</param>
public sealed record OpenPage(string Href, string Title);

/// <summary>How the Tiles layout style arranges the page and the game.</summary>
public static class TileBoards
{
	/// <summary>The game in a tile beside the page.</summary>
	public const string Beside = "beside";

	/// <summary>The game in a tile under the page.</summary>
	public const string Under = "under";

	/// <summary>The page alone; the game stays connected out of sight.</summary>
	public const string PageOnly = "page";

	public static readonly IReadOnlyList<string> All = [Beside, Under, PageOnly];
}

/// <summary>
/// What the app-like layout styles (Workbench, Tabs, Tiles, Windows) keep for a browser tab: the pages a player has
/// open and those they closed lately (this tab only, in sessionStorage), and how they set out the game (in
/// localStorage, for every tab): shown or hidden beside the page, the board the Tiles style uses, and which windows
/// are minimised or maximised. The portal shows one page at a time; an open page is a place to go back to, and the
/// game's connection stays up whichever page is shown.
/// </summary>
public sealed class WorkspaceService
{
	public const string PagesKey = "sharp-workspace-pages";
	public const string SetupKey = "sharp-workspace";

	/// <summary>How many pages stay open; opening one more closes the one looked at longest ago.</summary>
	public const int MaxOpen = 12;

	/// <summary>How many closed pages the launcher offers again.</summary>
	public const int MaxRecent = 6;

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	private readonly IJSRuntime _js;
	private List<OpenPage> _open = [];
	private List<OpenPage> _recent = [];
	private readonly List<string> _lastSeen = [];
	private Setup _setup = new();
	private Task? _loaded;

	public WorkspaceService(IJSRuntime js) => _js = js;

	/// <summary>Raised when the open pages or the setup change.</summary>
	public event Action? Changed;

	/// <summary>The open pages, in the order they were opened.</summary>
	public IReadOnlyList<OpenPage> Open => _open;

	/// <summary>Pages closed lately, the latest first.</summary>
	public IReadOnlyList<OpenPage> Recent => _recent;

	/// <summary>The title of the page shown, without the game's name: the status bar's, a tile's and a window's.</summary>
	public string ShownTitle { get; private set; } = "";

	/// <summary>
	/// The page at <paramref name="href"/> is shown, titled <paramref name="title"/> (until it names itself, its
	/// <see cref="FallbackTitle"/>). Under the shells that keep open pages (<paramref name="keep"/>) it becomes one,
	/// if it is not already.
	/// </summary>
	public async Task ShowAsync(string href, string title, bool keep)
	{
		ShownTitle = title;
		if (keep) await VisitAsync(href, title);
		Changed?.Invoke();
	}

	/// <summary>The page shown at <paramref name="href"/> named itself <paramref name="title"/>.</summary>
	public async Task RetitleShownAsync(string href, string title)
	{
		if (title.Length == 0) return;
		ShownTitle = title;
		await Retitle(href, title);
		Changed?.Invoke();
	}

	/// <summary>Whether the game shows in its own pane or window beside the page.</summary>
	public bool GameShown => _setup.GameShown;

	/// <summary>The Tiles board (<see cref="TileBoards"/>).</summary>
	public string Board => TileBoards.All.Contains(_setup.Board) ? _setup.Board : TileBoards.Beside;

	/// <summary>Whether the Windows window <paramref name="window"/> ("page" or "game") is minimised to the taskbar.</summary>
	public bool IsMinimised(string window) => _setup.Down.Contains(window);

	/// <summary>The Windows window that fills the desktop, or null.</summary>
	public string? Maximised => _setup.Maximised;

	/// <summary>The page <paramref name="nav"/> shows, as an open page's <see cref="OpenPage.Href"/>: a path with any query.</summary>
	public static string PageAt(NavigationManager nav) => "/" + nav.ToBaseRelativePath(nav.Uri).Split('#')[0];

	/// <summary>
	/// The title a page gives the browser ("Home — Game"), without the game's name after the last dash; empty for an
	/// empty title.
	/// </summary>
	public static string PageTitle(string title)
	{
		var trimmed = title.Trim();
		var dash = trimmed.LastIndexOf(" — ", StringComparison.Ordinal);
		return dash > 0 ? trimmed[..dash].Trim() : trimmed;
	}

	/// <summary>
	/// A page's title before it names itself: its last path segment in words ("/wiki/main/house-rules" is "House
	/// rules"), Home for "/".
	/// </summary>
	public static string FallbackTitle(string href, string home)
	{
		var path = href.Split('?')[0].TrimEnd('/');
		var last = path[(path.LastIndexOf('/') + 1)..];
		if (last.Length == 0) return home;
		var words = Uri.UnescapeDataString(last).Replace('-', ' ').Replace('_', ' ');
		return char.ToUpperInvariant(words[0]) + words[1..];
	}

	/// <summary>Reads what this browser kept. Safe to call more than once; later calls wait on the first.</summary>
	public Task LoadAsync() => _loaded ??= ReadAsync();

	private async Task ReadAsync()
	{
		try
		{
			if (await _js.GetItemAsync(BrowserStore.Session, PagesKey) is { Length: > 0 } pages
				&& JsonSerializer.Deserialize<Pages>(pages, Json) is { } kept)
			{
				_open = [.. kept.Open.Where(Valid)];
				_recent = [.. kept.Recent.Where(Valid)];
			}

			if (await _js.GetItemAsync(BrowserStore.Local, SetupKey) is { Length: > 0 } setup
				&& JsonSerializer.Deserialize<Setup>(setup, Json) is { } stored)
				_setup = stored;
		}
		catch (JsonException)
		{
			// Nothing kept that this build can read: start with no pages open.
		}
	}

	private static bool Valid(OpenPage? page) => page is { Href: ['/', ..], Title: not null };

	/// <summary>
	/// The page at <paramref name="href"/> is shown: it becomes an open page if it is not one, titled
	/// <paramref name="title"/> until the page names itself (<see cref="Retitle"/>).
	/// </summary>
	public async Task VisitAsync(string href, string title)
	{
		await LoadAsync();
		_lastSeen.Remove(href);
		_lastSeen.Add(href);
		if (_open.Any(page => page.Href == href)) return;

		_open.Add(new OpenPage(href, title));
		_recent.RemoveAll(page => page.Href == href);
		while (_open.Count > MaxOpen)
		{
			var oldest = _open.OrderBy(page => _lastSeen.IndexOf(page.Href)).First(page => page.Href != href);
			_open.Remove(oldest);
		}
		await SavePagesAsync();
	}

	private async Task Retitle(string href, string title)
	{
		var at = _open.FindIndex(page => page.Href == href);
		if (at < 0 || title.Length == 0 || _open[at].Title == title) return;
		_open[at] = _open[at] with { Title = title };
		await SavePagesAsync();
	}

	/// <summary>
	/// Closes the open page at <paramref name="href"/>. Returns where to go when it was the page shown
	/// (<paramref name="shown"/>): the open page beside it, else Home; null when another page was shown.
	/// </summary>
	public async Task<string?> CloseAsync(string href, string shown)
	{
		var at = _open.FindIndex(page => page.Href == href);
		if (at < 0) return null;
		var closed = _open[at];
		_open.RemoveAt(at);
		_lastSeen.Remove(href);
		_recent.RemoveAll(page => page.Href == href);
		_recent.Insert(0, closed);
		if (_recent.Count > MaxRecent) _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
		await SavePagesAsync();

		if (href != shown) return null;
		return _open.Count == 0 ? "/" : _open[Math.Min(at, _open.Count - 1)].Href;
	}

	public Task ShowGameAsync(bool shown) => SaveSetupAsync(_setup with { GameShown = shown });

	public Task SetBoardAsync(string board) =>
		TileBoards.All.Contains(board) ? SaveSetupAsync(_setup with { Board = board }) : Task.CompletedTask;

	/// <summary>Minimises the window, or brings it back.</summary>
	public Task MinimiseAsync(string window, bool minimised)
	{
		var set = new List<string>(_setup.Down.Where(w => w != window));
		if (minimised) set.Add(window);
		return SaveSetupAsync(_setup with
		{
			Minimised = set,
			Maximised = minimised && _setup.Maximised == window ? null : _setup.Maximised,
		});
	}

	/// <summary>Lets the window fill the desktop, or puts it back where it was.</summary>
	public Task MaximiseAsync(string window, bool maximised) => SaveSetupAsync(_setup with
	{
		Maximised = maximised ? window : _setup.Maximised == window ? null : _setup.Maximised,
		Minimised = maximised ? [.. _setup.Down.Where(w => w != window)] : _setup.Minimised,
	});

	private async Task SavePagesAsync()
	{
		Changed?.Invoke();
		await _js.SetItemAsync(BrowserStore.Session, PagesKey, JsonSerializer.Serialize(new Pages(_open, _recent), Json));
	}

	private async Task SaveSetupAsync(Setup setup)
	{
		await LoadAsync();
		_setup = setup;
		Changed?.Invoke();
		await _js.SetItemAsync(BrowserStore.Local, SetupKey, JsonSerializer.Serialize(_setup, Json));
	}

	private sealed record Pages(List<OpenPage> Open, List<OpenPage> Recent);

	private sealed record Setup(bool GameShown = true, string Board = TileBoards.Beside, List<string>? Minimised = null, string? Maximised = null)
	{
		public IEnumerable<string> Down => Minimised ?? [];
	}
}
