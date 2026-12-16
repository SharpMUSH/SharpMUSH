using System.Text.Json;
using Microsoft.JSInterop;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The portal's layout style: where the shell puts the site menu, a section's menu, the widget zones and the page. It is
/// the signed-in account's own choice while players may still choose it, else the game's default; a preview (Try it)
/// stands over both until it ends. The layout style is written onto &lt;html&gt; as data attributes
/// (<c>data-layout</c>, <c>data-layout-shell</c>, <c>-width</c>, <c>-front</c>, <c>-footer</c>), which css/layouts.css
/// matches, and kept in localStorage, where <c>index.html</c> reads it before the runtime loads.
/// </summary>
public sealed class LayoutStyleService : IDisposable
{
	/// <summary>The last applied layout style, as JSON (<see cref="Cached"/>). <c>index.html</c> reads its attributes.</summary>
	public const string CacheKey = "sharp-layout";

	private readonly IJSRuntime _js;
	private readonly IHttpClientFactory _http;
	private readonly IAccountAuthState _account;
	private readonly SidebarCollapseService _sidebars;
	private readonly ILogger<LayoutStyleService> _logger;

	private PortalLayoutStylesResponse _catalogue = new(BuiltInLayoutStyles.All, BuiltInLayoutStyles.RailId, []);
	private string? _mine;
	private PortalLayoutStyle? _preview;
	private PortalLayoutStyle _current = BuiltInLayoutStyles.Rail;
	private string? _applied;
	private string? _cached;
	private int _reload;
	private int _mineSaves;
	private Task? _initialized;

	/// <summary>Raised when <see cref="Current"/> or the catalogue changes.</summary>
	public event Action? Changed;

	public LayoutStyleService(IJSRuntime js, IHttpClientFactory http, IAccountAuthState account, SidebarCollapseService sidebars,
		ILogger<LayoutStyleService> logger)
	{
		_js = js;
		_http = http;
		_account = account;
		_sidebars = sidebars;
		_logger = logger;
		_account.AuthStateChanged += OnAuthStateChanged;
	}

	/// <summary>The layout style the portal is placed with: the preview, else the account's choice, else the default.</summary>
	public PortalLayoutStyle Current => _current;

	/// <summary>Every layout style the game has, built-in ones first.</summary>
	public IReadOnlyList<PortalLayoutStyle> Layouts => _catalogue.Layouts;

	/// <summary>The layout style everybody sees until they choose.</summary>
	public string DefaultLayoutId => _catalogue.DefaultLayoutId;

	/// <summary>The layout styles players may choose from; empty when everyone sees the default.</summary>
	public IReadOnlyList<string> Choosable => _catalogue.Choosable;

	/// <summary>The account's own choice, while it is still one players may choose; null for the default.</summary>
	public string? Mine => _mine is { } id && _catalogue.Choosable.Contains(id) ? id : null;

	/// <summary>The account chose a layout style that players may no longer choose, so it sees the default.</summary>
	public bool MineWithdrawn => _mine is { } id && !_catalogue.Choosable.Contains(id);

	/// <summary>The layout style being tried, or null.</summary>
	public PortalLayoutStyle? Previewing => _preview;

	/// <summary>
	/// Restores the last applied layout style from localStorage, then reads the game's layout styles in the background.
	/// Program.cs awaits this before the first render; it touches no network.
	/// </summary>
	public Task InitializeAsync() => _initialized ??= RestoreAsync();

	private async Task RestoreAsync()
	{
		try
		{
			if (await _js.GetItemAsync(BrowserStore.Local, CacheKey) is { Length: > 0 } json
				&& JsonSerializer.Deserialize<Cached>(json) is { Layout: { } layout })
			{
				_cached = json;
				_current = layout;
				_sidebars.SetDefault(layout.Settings.SectionMenu == LayoutStyleChoices.Folded);
			}
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "No usable cached layout style");
		}

		_ = ReloadAsync();
	}

	/// <summary>Reads the game's layout styles, and the account's own choice, again.</summary>
	public async Task ReloadAsync()
	{
		// A later reload (the account signed in or out) outdates this one; its answers are dropped.
		var reload = ++_reload;
		var mineSaves = _mineSaves;
		var client = _http.CreateClient("api");
		var read = await client.GetApiAsync<PortalLayoutStylesResponse>("api/layout-styles", "The server listed no layout styles.");
		if (reload != _reload) return;
		switch (read)
		{
			case PortalLayoutStylesResponse catalogue:
				_catalogue = catalogue;
				break;
			case ApiFailure failure:
				_logger.LogWarning("Could not read the portal's layout styles: {Message}", failure.Message);
				return;
		}

		if (!_account.IsLoggedIn)
		{
			_mine = null;
		}
		else
		{
			var mine = await client.GetApiAsync<AccountLayoutStyle>("api/layout-styles/mine", "The server did not say.");
			if (reload != _reload) return;
			switch (mine)
			{
				// A choice saved while this read was out is newer than its answer.
				case AccountLayoutStyle chosen when mineSaves == _mineSaves:
					_mine = chosen.LayoutId;
					break;
				case AccountLayoutStyle:
					break;
				case ApiFailure failure:
					// The account still holds whatever it chose; keep showing the layout style already on screen.
					_logger.LogWarning("Could not read the account's layout style: {Message}", failure.Message);
					break;
			}
		}

		await ResolveAsync(force: true);
	}

	/// <summary>Places the portal with <paramref name="layout"/> until called again with null, without storing it.</summary>
	public Task PreviewAsync(PortalLayoutStyle? layout)
	{
		_preview = layout;
		return ResolveAsync(force: true);
	}

	/// <summary>Stores the account's own layout style; null goes back to the game's default.</summary>
	public async Task<ApiResult<AccountLayoutStyle>> SetMineAsync(string? layoutId)
	{
		var result = await _http.CreateClient("api").PutApiAsync<AccountLayoutStyle, AccountLayoutStyle>(
			"api/layout-styles/mine", new AccountLayoutStyle(layoutId), "The server did not say what it stored.");
		if (result is AccountLayoutStyle stored)
		{
			_mineSaves++;
			_mine = stored.LayoutId;
			_preview = null;
			await ResolveAsync(force: true);
		}

		return result;
	}

	/// <summary>Takes a catalogue staff just saved, so the portal follows it without asking the server again.</summary>
	public Task AdoptAsync(PortalLayoutStylesResponse catalogue)
	{
		_catalogue = catalogue;
		return ResolveAsync(force: true);
	}

	private void OnAuthStateChanged() => _ = ReloadAsync();

	private async Task ResolveAsync(bool force)
	{
		var id = _preview?.Id ?? Mine ?? _catalogue.DefaultLayoutId;
		_current = _preview ?? _catalogue.Layouts.FirstOrDefault(l => l.Id == id) ?? BuiltInLayoutStyles.Rail;
		_sidebars.SetDefault(_current.Settings.SectionMenu == LayoutStyleChoices.Folded);
		var json = JsonSerializer.Serialize(new Cached(_current));
		try
		{
			if (json != _applied)
			{
				await _js.InvokeVoidAsync("sharpmushLayout.applyLayoutStyle", Attributes(_current), _current.Stylesheet ?? "");
				_applied = json;
			}

			// A preview is never kept: the next visit shows the layout style that was kept.
			if (_preview is null && json != _cached)
			{
				await _js.SetItemAsync(BrowserStore.Local, CacheKey, json);
				_cached = json;
			}
		}
		catch (JSException ex)
		{
			_logger.LogDebug(ex, "Could not place the layout style on the page");
		}

		if (force) Changed?.Invoke();
	}

	/// <summary>The data attributes the layout style sets on &lt;html&gt;, without their <c>data-</c>.</summary>
	public static IReadOnlyDictionary<string, string> Attributes(PortalLayoutStyle layout) => new Dictionary<string, string>
	{
		["layout"] = layout.Id,
		["layout-shell"] = layout.Shell,
		["layout-width"] = layout.Settings.Width,
		["layout-front"] = layout.Settings.FrontPage,
		["layout-footer"] = layout.Settings.Footer ? "on" : "off",
	};

	/// <summary>What localStorage keeps: the layout style, and its attributes for index.html.</summary>
	public sealed record Cached(PortalLayoutStyle Layout)
	{
		public IReadOnlyDictionary<string, string> Attributes => LayoutStyleService.Attributes(Layout);
	}

	public void Dispose() => _account.AuthStateChanged -= OnAuthStateChanged;
}
