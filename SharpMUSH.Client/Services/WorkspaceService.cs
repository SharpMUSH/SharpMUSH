using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>A page the player has open in the Workbench or Tabs layout style: where it is and what it is called.</summary>
/// <param name="Href">The page's address in the portal, a path with any query ("/wiki/main/home").</param>
/// <param name="Title">Its title, without the game's name.</param>
public sealed record OpenPage(string Href, string Title);

/// <summary>
/// Where the layout styles that give the game a pane of its own (Workbench, Tiles) put it: a player's choice in
/// Settings › Theme. Workbench offers beside and page only; Tiles all three.
/// </summary>
public static class GamePlacements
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
/// open (this tab only, in sessionStorage), and where the game sits (<see cref="GamePlacements"/>, in localStorage,
/// for every tab). The portal shows one page at a time; an open page is a place to go back to, and the
/// game's connection stays up whichever page is shown.
/// </summary>
public sealed class WorkspaceService
{
	public const string PagesKey = "sharp-workspace-pages";
	public const string SetupKey = "sharp-workspace";

	/// <summary>How many pages stay open; opening one more closes the one looked at longest ago.</summary>
	public const int MaxOpen = 12;


	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	private readonly IJSRuntime _js;
	private List<OpenPage> _open = [];
	private readonly List<string> _lastSeen = [];
	private Setup _setup = new();
	private Task? _loaded;

	public WorkspaceService(IJSRuntime js) => _js = js;

	/// <summary>Raised when the open pages or the setup change.</summary>
	public event Action? Changed;

	/// <summary>The open pages, in the order they were opened.</summary>
	public IReadOnlyList<OpenPage> Open => _open;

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

	/// <summary>Where the game sits (<see cref="GamePlacements"/>).</summary>
	public string GamePlacement => GamePlacements.All.Contains(_setup.Game) ? _setup.Game : GamePlacements.Beside;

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

	public Task SetGamePlacementAsync(string placement) =>
		GamePlacements.All.Contains(placement) ? SaveSetupAsync(_setup with { Game = placement }) : Task.CompletedTask;

	private async Task SavePagesAsync()
	{
		Changed?.Invoke();
		await _js.SetItemAsync(BrowserStore.Session, PagesKey, JsonSerializer.Serialize(new Pages(_open), Json));
	}

	private async Task SaveSetupAsync(Setup setup)
	{
		await LoadAsync();
		_setup = setup;
		Changed?.Invoke();
		await _js.SetItemAsync(BrowserStore.Local, SetupKey, JsonSerializer.Serialize(_setup, Json));
	}

	private sealed record Pages(List<OpenPage> Open);

	private sealed record Setup(string Game = GamePlacements.Beside);
}
