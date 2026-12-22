using System.Text.Json;
using Microsoft.JSInterop;
using MudBlazor;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;
using ThemeColor = SharpMUSH.Library.Models.Portal.ThemeColor;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Resolves the portal's theme: the acting character's chosen theme, or the theme for its colour vision or the game's
/// default for the browser's light or dark preference, with the character's accent laid over it. The last theme applied is
/// kept in sessionStorage and localStorage, where <c>index.html</c> reads it before the runtime loads, so a reload
/// paints the right look from the first frame. The tab's own copy is read first, since tabs may play characters with
/// different themes; localStorage's is for a tab that has none yet.
/// </summary>
public sealed class ThemeService : IThemeService, IDisposable
{
	/// <summary>
	/// The last applied theme, as JSON. <c>index.html</c> reads its <c>Css</c> member. While the theme follows the
	/// browser's preference this is the dark one and <see cref="LightCacheKey"/> holds the light one.
	/// </summary>
	public const string CacheKey = "sharp-theme";

	/// <summary>The light theme, kept only while the theme follows the browser's preference.</summary>
	public const string LightCacheKey = "sharp-theme-light";

	/// <summary>
	/// The part that says whether pictures take the theme's picture tone: <c>data-image-filters="on"</c> or <c>"off"</c>
	/// on &lt;html&gt;, from the acting character's <see cref="CharacterAppearance.ImageFilters"/>. shell.css turns the
	/// tone off under "off". It rides with the theme's parts, so the cached theme paints it before the runtime loads.
	/// </summary>
	public const string ImageFiltersPart = "image-filters";

	/// <summary>
	/// The part that says whether the portal holds still: <c>data-reduce-motion="on"</c> or <c>"off"</c> on &lt;html&gt;,
	/// from the acting character's <see cref="CharacterAppearance.ReduceMotion"/>. globals.css stops a theme's motion
	/// under "on", as it does under the browser's reduced-motion preference. It rides with the parts like image filters.
	/// </summary>
	public const string ReduceMotionPart = "reduce-motion";

	/// <summary>
	/// The character whose theme the page keeps while Play shows several characters (<c>/client</c>), in the tab's
	/// own storage, so a reload keeps it. Each character's own theme is drawn on its Play area only. Leaving Play lets
	/// it go (<see cref="ReleasePage"/>), so every other page wears the theme of the character being played.
	/// </summary>
	public const string PageCharacterKey = "sharpmush.client.page-theme";

	private readonly IJSRuntime _js;
	private readonly IHttpClientFactory _http;
	private readonly IAccountAuthState _account;
	private readonly ILogger<ThemeService> _logger;

	private IReadOnlyList<PortalTheme> _themes = BuiltInThemes.All;
	private PortalThemeDefaults _defaults = new(BuiltInThemes.PhosphorId, BuiltInThemes.DaylightId);
	private ThemeStyleCatalog _catalog = ThemeStyleCatalog.BuiltIn;
	private bool _loaded;
	private bool _prefersLight;
	private ResolvedTheme _resolved = ThemeResolver.Resolve(BuiltInThemes.Phosphor);
	private ResolvedTheme? _preview;
	private Task? _initialized;
	private DotNetObjectReference<ThemeService>? _self;
	private string? _pageCharacter;

	public event Action? OnThemeChanged;

	public ThemeService(IJSRuntime js, IHttpClientFactory http, IAccountAuthState account, ILogger<ThemeService> logger)
	{
		_js = js;
		_http = http;
		_account = account;
		_logger = logger;
		_account.ActiveCharacterChanged += Apply;
		_account.AppearanceChanged += Apply;
		_account.RosterChanged += Apply;
	}

	public ResolvedTheme Current => _preview ?? _resolved;

	public IReadOnlyList<PortalTheme> Themes => _themes;

	public PortalThemeDefaults Defaults => _defaults;

	public ThemeStyleCatalog StyleCatalog => _catalog;

	public bool PrefersLight => _prefersLight;

	/// <summary>
	/// Restores the last applied theme from the browser's storage, starts following the browser's light or dark preference,
	/// then reads the game's themes in the background. Program.cs awaits this before the first render; it touches no
	/// network, so that wait is a few storage reads and a media query.
	/// </summary>
	public Task InitializeAsync() => _initialized ??= RestoreAsync();

	private async Task RestoreAsync()
	{
		try
		{
			_self = DotNetObjectReference.Create(this);
			_prefersLight = await _js.InvokeAsync<bool>("sharpmushLayout.watchLightScheme", _self);
		}
		catch (JSException ex)
		{
			_logger.LogDebug(ex, "Could not read the browser's colour scheme; assuming dark");
		}

		_pageCharacter = await _js.GetItemAsync(BrowserStore.Session, PageCharacterKey) is { Length: > 0 } held ? held : null;

		if ((await CachedAsync(BrowserStore.Session) ?? await CachedAsync(BrowserStore.Local)) is { } cached)
		{
			_resolved = cached;
		}

		_ = ReloadAsync();
	}

	/// <summary>The theme <paramref name="store"/> keeps for the browser's light or dark preference.</summary>
	private async Task<ResolvedTheme?> CachedAsync(BrowserStore store)
		=> (_prefersLight ? await CachedAsync(store, LightCacheKey) : null) ?? await CachedAsync(store, CacheKey);

	private async Task<ResolvedTheme?> CachedAsync(BrowserStore store, string key)
	{
		try
		{
			return await _js.GetItemAsync(store, key) is { Length: > 0 } json
				&& JsonSerializer.Deserialize<ResolvedTheme>(json) is { Tokens: not null, Style: not null, Parts: not null } cached
					? cached
					: null;
		}
		catch (JsonException ex)
		{
			_logger.LogDebug(ex, "No usable cached theme under {Key}", key);
			return null;
		}
	}

	/// <summary>The browser switched between light and dark.</summary>
	[JSInvokable]
	public void OnLightSchemeChanged(bool prefersLight)
	{
		_prefersLight = prefersLight;
		// The page's theme may stay as it was while the character in front, on its own Play area, still changes.
		if (!Resolve()) OnThemeChanged?.Invoke();
	}

	public async Task ReloadAsync()
	{
		var result = await _http.CreateClient("api").GetApiAsync<PortalThemesResponse>("api/themes", "The server listed no themes.");
		if (result is PortalThemesResponse themes)
		{
			_themes = themes.Themes;
			_defaults = themes.Defaults;
			_catalog = themes.StyleCatalog();
			_loaded = true;
			// The catalogue changed even when the resolved theme did not: the theme chooser lists it.
			if (!Resolve())
			{
				OnThemeChanged?.Invoke();
			}
		}
		else if (result is ApiFailure failure)
		{
			_logger.LogWarning("Could not read the portal's themes: {Message}", failure.Message);
		}
	}

	public void Preview(ResolvedTheme? theme)
	{
		_preview = theme;
		OnThemeChanged?.Invoke();
	}

	/// <summary>
	/// Resolves the theme for the acting character. Waits for the game's themes: until they arrive the cached
	/// theme stands, rather than flashing Phosphor at a character whose theme is one the game made. A signed-in
	/// tab waits for its acting character the same way, since a reload restores the session before the roster.
	/// Only published themes apply, so staff, who are also sent drafts, see what the settings page reports.
	/// </summary>
	private void Apply() => Resolve();

	/// <summary>
	/// Keeps the page in the theme it has now, the acting character's, while Play shows several characters
	/// (<c>/client</c>): another character coming to the front changes its own Play area (<see cref="For"/>), not the
	/// page. Kept until <see cref="ReleasePage"/>; a call once the page is held changes nothing.
	/// </summary>
	public void HoldPage()
	{
		if (_pageCharacter is not null || _account.ActiveCharacter is not { } acting) return;

		_pageCharacter = acting.Objid;
		_ = _js.SetItemAsync(BrowserStore.Session, PageCharacterKey, _pageCharacter).AsTask();
	}

	/// <summary>
	/// Play is no longer on the page: the page wears the acting character's theme again, so choosing a theme for the
	/// character being played shows it. Play holds the page again when it next shows several characters.
	/// </summary>
	public void ReleasePage()
	{
		if (_pageCharacter is null) return;

		_pageCharacter = null;
		_ = _js.RemoveItemAsync(BrowserStore.Session, PageCharacterKey).AsTask();
		Resolve();
	}

	/// <summary>The theme <paramref name="character"/> sees, in this browser's light or dark, with its own picture and motion choices.</summary>
	public ResolvedTheme For(AccountAuthService.CharacterSummary? character) => Of(character, _prefersLight);

	private ResolvedTheme Of(AccountAuthService.CharacterSummary? character, bool light)
	{
		var published = _themes.Where(t => t.Published).ToList();
		var theme = ThemeResolver.Resolve(
			ThemeResolver.Pick(published, _defaults, light, character?.ThemeId, character?.Vision), character?.Accent, character?.Vision, _catalog);
		// Signed out, the browser keeps the last character's choice, so signing in again paints no filtered flash.
		var filters = character?.ImageFilters ?? _resolved.Parts.GetValueOrDefault(ImageFiltersPart) != "off";
		var still = character?.ReduceMotion ?? _resolved.Parts.GetValueOrDefault(ReduceMotionPart) == "on";
		return WithPlayerParts(theme, filters, still);
	}

	/// <summary>
	/// The character the page is painted for: the held one while the tab keeps several characters, else the acting
	/// one. Null while a signed-in tab waits for its characters.
	/// </summary>
	private AccountAuthService.CharacterSummary? PageCharacter()
	{
		if (_pageCharacter is not { } held || !_account.IsLoggedIn) return _account.ActiveCharacter;
		if (_account.Characters.Count == 0) return null;
		if (_account.Characters.FirstOrDefault(character => character.Objid == held) is { } kept) return kept;

		// Not one of this account's characters (another account signed in): the page follows the acting one again.
		_pageCharacter = null;
		return _account.ActiveCharacter;
	}

	/// <summary><see cref="Apply"/>, answering whether it told the listeners.</summary>
	private bool Resolve()
	{
		if (!_loaded) return false;
		var character = PageCharacter();
		if (character is null && _account.IsLoggedIn) return false;

		var dark = Of(character, light: false);
		var light = Of(character, light: true);
		var resolved = _prefersLight ? light : dark;
		_ = SaveAsync(dark, light.ThemeId == dark.ThemeId ? null : light);
		if (resolved.Css == _resolved.Css && resolved.ThemeId == _resolved.ThemeId
			&& resolved.Parts.GetValueOrDefault(ImageFiltersPart) == _resolved.Parts.GetValueOrDefault(ImageFiltersPart)
			&& resolved.Parts.GetValueOrDefault(ReduceMotionPart) == _resolved.Parts.GetValueOrDefault(ReduceMotionPart)) return false;

		_resolved = resolved;
		OnThemeChanged?.Invoke();
		return true;
	}

	private static ResolvedTheme WithPlayerParts(ResolvedTheme theme, bool filters, bool still) => theme with
	{
		Parts = new Dictionary<string, string>(theme.Parts, StringComparer.Ordinal)
		{
			[ImageFiltersPart] = filters ? "on" : "off",
			[ReduceMotionPart] = still ? "on" : "off",
		},
	};

	private async Task SaveAsync(ResolvedTheme theme, ResolvedTheme? light)
	{
		var json = JsonSerializer.Serialize(theme);
		var lightJson = light is null ? null : JsonSerializer.Serialize(light);
		foreach (var store in (BrowserStore[])[BrowserStore.Session, BrowserStore.Local])
		{
			await _js.SetItemAsync(store, CacheKey, json);
			if (lightJson is null)
			{
				await _js.RemoveItemAsync(store, LightCacheKey);
			}
			else
			{
				await _js.SetItemAsync(store, LightCacheKey, lightJson);
			}
		}
	}

	public void Dispose()
	{
		_account.ActiveCharacterChanged -= Apply;
		_account.AppearanceChanged -= Apply;
		_account.RosterChanged -= Apply;
		_self?.Dispose();
	}
}

/// <summary>Converts a <see cref="ResolvedTheme"/> to a MudBlazor <see cref="MudTheme"/>.</summary>
public static class ResolvedThemeExtensions
{
	// The theme's own faces, through the custom properties its stylesheet sets.
	private static readonly string[] UiFontFamily = ["var(--font-ui)"];
	private static readonly string[] DisplayFontFamily = ["var(--font-display)"];
	private static readonly string[] MonoFontFamily = ["var(--font-mono)"];

	public static MudTheme ToMudTheme(this ResolvedTheme theme)
	{
		static string Ink(MudBlazor.Utilities.MudColor color)
		{
			var background = new ThemeColor(color.R, color.G, color.B);
			return ThemeColor.Contrast(ThemeColor.White, background) > ThemeColor.Contrast(ThemeColor.Black, background)
				? ThemeColor.White.Hex : ThemeColor.Black.Hex;
		}
		var t = theme.Tokens;
		Palette Fill(Palette palette)
		{
			palette.Primary = theme.Accent;
			palette.Secondary = t["accent-dim"];
			palette.Tertiary = t["accent-dim"];
			palette.Background = t[ThemeTokens.Background];
			palette.Surface = t[ThemeTokens.Surface];
			palette.AppbarBackground = t[ThemeTokens.Surface3];
			palette.DrawerBackground = t[ThemeTokens.Surface3];
			palette.TextPrimary = t[ThemeTokens.Text];
			palette.TextSecondary = t[ThemeTokens.TextDim];
			palette.TextDisabled = t[ThemeTokens.TextFaint];
			palette.AppbarText = theme.Accent;
			palette.DrawerText = t[ThemeTokens.Text];
			palette.DrawerIcon = theme.Accent;
			palette.ActionDefault = t[ThemeTokens.TextDim];
			palette.Warning = t[ThemeTokens.Warn];
			palette.Error = t[ThemeTokens.LinkMissing];
			// A theme cached before these tokens existed lacks them until the game's themes load.
			palette.Info = t.GetValueOrDefault("info", theme.Dark ? "#5aa9ff" : "#1f63b8");
			palette.Success = theme.Accent;
			palette.LinesDefault = t[ThemeTokens.Border];
			palette.LinesInputs = t[ThemeTokens.Border];
			palette.TableLines = t[ThemeTokens.Border];
			palette.Divider = t[ThemeTokens.BorderSoft];
			palette.PrimaryContrastText = t["accent-on"];
			palette.SecondaryContrastText = Ink(palette.Secondary);
			palette.TertiaryContrastText = Ink(palette.Tertiary);
			palette.SuccessContrastText = Ink(palette.Success);
			palette.ErrorContrastText = Ink(palette.Error);
			palette.WarningContrastText = Ink(palette.Warning);
			palette.InfoContrastText = Ink(palette.Info);
			return palette;
		}

		// Sizes are the type scale in tokens.css (--text-*), so MudBlazor's text matches the portal's own.
		var typography = new Typography
		{
			Default = new DefaultTypography
			{
				FontFamily = UiFontFamily,
				FontSize = "var(--text-base)",
				FontWeight = "400",
				LineHeight = "1.5",
			},
			H1 = new H1Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-3xl)" },
			H2 = new H2Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-3xl)" },
			H3 = new H3Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-3xl)" },
			H4 = new H4Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-2xl)" },
			H5 = new H5Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-xl)" },
			H6 = new H6Typography { FontFamily = DisplayFontFamily, FontWeight = "600", FontSize = "var(--text-lg)" },
			Subtitle1 = new Subtitle1Typography { FontSize = "var(--text-md)" },
			Subtitle2 = new Subtitle2Typography { FontSize = "var(--text-base)" },
			Body1 = new Body1Typography { FontSize = "var(--text-base)" },
			Body2 = new Body2Typography { FontSize = "var(--text-base)" },
			Button = new ButtonTypography { FontFamily = UiFontFamily, FontWeight = "500", TextTransform = "none", FontSize = "var(--text-base)" },
			Caption = new CaptionTypography { FontFamily = MonoFontFamily, FontSize = "var(--text-xs)" },
			Overline = new OverlineTypography { FontFamily = MonoFontFamily, FontSize = "var(--text-xs)" },
		};

		var layout = new LayoutProperties
		{
			DefaultBorderRadius = "var(--radius)",
			DrawerWidthLeft = "250px",
			DrawerMiniWidthLeft = "60px",
		};

		return new MudTheme
		{
			PaletteDark = (PaletteDark)Fill(new PaletteDark()),
			PaletteLight = (PaletteLight)Fill(new PaletteLight()),
			Typography = typography,
			LayoutProperties = layout,
		};
	}
}
