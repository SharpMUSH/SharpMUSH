using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using NSubstitute;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Tests.Shared;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// The portal's theme service: it starts from the theme this browser last used, then paints the acting character's
/// own theme and accent once the game's themes arrive, and follows character switches and saved accents.
/// </summary>
public class ThemeServiceTests : TrackingTestContext
{
	private static readonly PortalTheme Draft = BuiltInThemes.Daylight with { Id = "draft", Name = "Draft", BuiltIn = false, Published = false };

	private static readonly PortalTheme House = BuiltInThemes.Phosphor with
	{
		Id = "house",
		Name = "House",
		BuiltIn = false,
		Tokens = new Dictionary<string, string>(BuiltInThemes.Phosphor.Tokens) { ["accent"] = "#ff5c7a" },
	};

	/// <summary>Answers with the themes, or, when they are held back, never answers.</summary>
	private sealed class ThemesHandler(PortalThemesResponse themes, bool held) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			=> held
				? new TaskCompletionSource<HttpResponseMessage>().Task
				: Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(themes) });
	}

	private readonly FakeAccountAuthState _account = new();

	/// <summary>localStorage, which every tab shares.</summary>
	private readonly Dictionary<string, string?> _storage = [];

	/// <summary>sessionStorage, this tab's own.</summary>
	private readonly Dictionary<string, string?> _tabStorage = [];

	private Dictionary<string, string?> Area(string identifier)
		=> identifier.StartsWith("sessionStorage.", StringComparison.Ordinal) ? _tabStorage : _storage;

	private readonly Browser _browser = new();

	/// <summary>The browser's colour scheme, as the media query reports it.</summary>
	private sealed class Browser
	{
		public bool PrefersLight { get; set; }
	}

	private ThemeService Build(string defaultThemeId = "house", bool themesHeld = false)
	{
		var http = Track(new HttpClient(new ThemesHandler(new PortalThemesResponse([.. BuiltInThemes.All, House, Draft], defaultThemeId, "romance"), themesHeld))
		{
			BaseAddress = new Uri("http://localhost"),
		});
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(http);

		var js = Substitute.For<IJSRuntime>();
		js.InvokeAsync<bool>("sharpmushLayout.watchLightScheme", Arg.Any<object?[]?>()).Returns(_ => new ValueTask<bool>(_browser.PrefersLight));
		js.InvokeAsync<string?>(Arg.Any<string>(), Arg.Any<object?[]?>())
			.Returns(call => new ValueTask<string?>(Area(call.ArgAt<string>(0)).GetValueOrDefault((string)call.ArgAt<object?[]>(1)![0]!)));
		js.InvokeAsync<Microsoft.JSInterop.Infrastructure.IJSVoidResult>(Arg.Any<string>(), Arg.Any<object?[]?>())
			.Returns(call =>
			{
				var args = call.ArgAt<object?[]>(1)!;
				var area = Area(call.ArgAt<string>(0));
				if (call.ArgAt<string>(0).EndsWith(".removeItem", StringComparison.Ordinal))
				{
					area.Remove((string)args[0]!);
				}
				else
				{
					area[(string)args[0]!] = (string?)args[1];
				}

				return new ValueTask<Microsoft.JSInterop.Infrastructure.IJSVoidResult>(default(Microsoft.JSInterop.Infrastructure.IJSVoidResult)!);
			});

		return new ThemeService(js, factory, _account, Substitute.For<ILogger<ThemeService>>());
	}

	private static AccountAuthService.CharacterSummary Character(string? themeId = null, string? accent = null) =>
		new(7, 1, "Seven", "PLAYER", IsActing: true, themeId, accent);

	private static readonly AccountAuthService.CharacterSummary Ash = new(7, 1, "Ash", "PLAYER", IsActing: true);
	private static readonly AccountAuthService.CharacterSummary Brin = new(8, 1, "Brin", "PLAYER", IsActing: true, ThemeId: "daylight");

	private void SignIn(AccountAuthService.CharacterSummary acting, params AccountAuthService.CharacterSummary[] characters)
	{
		_account.AccountSessionToken = "session";
		_account.Characters = characters;
		_account.ActiveCharacter = acting;
	}

	[Test]
	public async Task OnTheClientThePageKeepsItsThemeWhileAnotherCharacterComesToTheFront()
	{
		SignIn(Ash, Ash, Brin);
		var service = Build();
		await service.InitializeAsync();
		await service.ReloadAsync();
		service.HoldPage();

		_account.ActiveCharacter = Brin;
		_account.Fire();

		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
		await Assert.That(service.For(_account.ActiveCharacter).ThemeId).IsEqualTo("daylight");
		await Assert.That(_tabStorage[ThemeService.PageCharacterKey]).IsEqualTo("#7:1");
	}

	[Test]
	public async Task LeavingTheClientPaintsThePageInThePlayedCharactersThemeAndTheirNextChoice()
	{
		SignIn(Ash, Ash, Brin);
		var service = Build();
		await service.InitializeAsync();
		await service.ReloadAsync();
		service.HoldPage();
		_account.ActiveCharacter = Brin;
		_account.Fire();

		service.ReleasePage();

		await Assert.That(service.Current.ThemeId).IsEqualTo("daylight");
		await Assert.That(_tabStorage.ContainsKey(ThemeService.PageCharacterKey)).IsFalse();

		_account.ActiveCharacter = Brin with { ThemeId = "romance" };
		_account.Characters = [Ash, _account.ActiveCharacter];
		_account.FireAppearance();

		await Assert.That(service.Current.ThemeId).IsEqualTo("romance");
	}

	[Test]
	public async Task AReloadedClientTabKeepsThePageInTheThemeItHeld()
	{
		_tabStorage[ThemeService.PageCharacterKey] = "#7:1";
		SignIn(Brin, Ash, Brin);
		var service = Build();
		await service.InitializeAsync();

		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task APageHeldForAnotherAccountsCharacterFollowsTheActingOne()
	{
		_tabStorage[ThemeService.PageCharacterKey] = "#99:1";
		SignIn(Brin, Brin);
		var service = Build();
		await service.InitializeAsync();

		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("daylight");
	}

	[Test]
	public async Task AHeldPageWaitsForTheCharactersAndPaintsOnceTheyArrive()
	{
		_tabStorage[ThemeService.PageCharacterKey] = "#7:1";
		SignIn(Brin);
		var service = Build();
		await service.InitializeAsync();
		await service.ReloadAsync();

		_account.Characters = [Ash, Brin];
		_account.FireRoster();

		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task TheBrowsersSchemeChangingTellsListenersEvenWhenThePageStaysAsItWas()
	{
		var fixedTheme = Ash with { ThemeId = BuiltInThemes.PhosphorId };
		SignIn(fixedTheme, fixedTheme, Brin with { ThemeId = null });
		var service = Build();
		await service.InitializeAsync();
		await service.ReloadAsync();
		var changes = 0;
		service.OnThemeChanged += () => changes++;

		service.OnLightSchemeChanged(prefersLight: true);

		await Assert.That(service.Current.ThemeId).IsEqualTo(BuiltInThemes.PhosphorId);
		await Assert.That(changes).IsEqualTo(1).Because("the character in front may follow the browser on its own Play area");
	}

	[Test]
	public async Task BeforeTheThemesArriveThePortalIsPhosphor()
	{
		var service = Build();

		await Assert.That(service.Current.ThemeId).IsEqualTo(BuiltInThemes.PhosphorId);
	}

	[Test]
	public async Task ACharacterThatChoseNothingGetsTheGamesDefault()
	{
		_account.ActiveCharacter = Character();
		var service = Build();

		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
		await Assert.That(service.Current.Accent).IsEqualTo("#ff5c7a");
		await Assert.That(service.Defaults).IsEqualTo(new PortalThemeDefaults("house", "romance"));
	}

	[Test]
	public async Task ReloadingTellsListenersWhenOnlyTheCatalogueChanged()
	{
		_account.ActiveCharacter = Character("daylight");
		var service = Build();
		await service.ReloadAsync();
		var theme = service.Current;
		var changes = 0;
		service.OnThemeChanged += () => changes++;

		await service.ReloadAsync();

		await Assert.That(service.Current).IsEqualTo(theme).Because("the character's theme did not change");
		await Assert.That(changes).IsEqualTo(1).Because("the theme chooser lists the catalogue the reload brought");
	}

	[Test]
	public async Task TheActingCharactersThemeAndAccentArePainted()
	{
		_account.ActiveCharacter = Character("daylight", "#ffb454");
		var service = Build();

		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("daylight");
		await Assert.That(service.Current.Dark).IsFalse();
		await Assert.That(service.Current.RequestedAccent).IsEqualTo("#ffb454");
		await Assert.That(service.Current.AccentAdjusted).IsTrue();
	}

	[Test]
	public async Task TurningReducedMotionOnRepaintsAndIsCached()
	{
		_account.ActiveCharacter = Character(BuiltInThemes.Directive.Id);
		var service = Build();
		await service.ReloadAsync();
		await Assert.That(service.Current.Parts[ThemeService.ReduceMotionPart]).IsEqualTo("off");
		var changes = 0;
		service.OnThemeChanged += () => changes++;

		_account.ActiveCharacter = Character(BuiltInThemes.Directive.Id) with { ReduceMotion = true };
		_account.FireAppearance();

		await Assert.That(changes).IsEqualTo(1).Because("only reduced motion changed, and that alone repaints");
		await Assert.That(service.Current.Parts[ThemeService.ReduceMotionPart]).IsEqualTo("on");
		var cached = JsonSerializer.Deserialize<ResolvedTheme>(_storage[ThemeService.CacheKey]!)!;
		await Assert.That(cached.Parts[ThemeService.ReduceMotionPart]).IsEqualTo("on").Because("index.html paints the cached parts before the runtime loads");

		_account.ActiveCharacter = null;
		_account.Fire();
		await Assert.That(service.Current.Parts[ThemeService.ReduceMotionPart]).IsEqualTo("on")
			.Because("signed out, the browser keeps the last character's choice");
	}

	[Test]
	public async Task TurningImageFiltersOffRepaintsAndIsCached()
	{
		_account.ActiveCharacter = Character(BuiltInThemes.Directive.Id);
		var service = Build();
		await service.ReloadAsync();
		await Assert.That(service.Current.Parts[ThemeService.ImageFiltersPart]).IsEqualTo("on");
		await Assert.That(service.Current.Parts[ThemeStyles.Imagery]).IsEqualTo("smoke");
		var changes = 0;
		service.OnThemeChanged += () => changes++;

		_account.ActiveCharacter = Character(BuiltInThemes.Directive.Id) with { ImageFilters = false };
		_account.FireAppearance();

		await Assert.That(changes).IsEqualTo(1).Because("only the image filters changed, and that alone repaints");
		await Assert.That(service.Current.Parts[ThemeService.ImageFiltersPart]).IsEqualTo("off");
		await Assert.That(service.Current.Parts[ThemeStyles.Imagery]).IsEqualTo("smoke").Because("the theme keeps its tone for the next time");
		var cached = JsonSerializer.Deserialize<ResolvedTheme>(_storage[ThemeService.CacheKey]!)!;
		await Assert.That(cached.Parts[ThemeService.ImageFiltersPart]).IsEqualTo("off").Because("index.html paints the cached parts before the runtime loads");

		_account.ActiveCharacter = null;
		_account.Fire();
		await Assert.That(service.Current.Parts[ThemeService.ImageFiltersPart]).IsEqualTo("off")
			.Because("signed out, the browser keeps the last character's choice");
	}

	[Test]
	public async Task SwitchingCharactersOrSavingAnAccentRepaints()
	{
		_account.ActiveCharacter = Character();
		var service = Build();
		await service.ReloadAsync();
		var changes = 0;
		service.OnThemeChanged += () => changes++;

		_account.ActiveCharacter = Character(accent: "#5aa9ff");
		_account.FireAppearance();
		await Assert.That(service.Current.Accent).IsEqualTo("#5aa9ff");

		_account.ActiveCharacter = Character("daylight");
		_account.Fire();
		await Assert.That(service.Current.ThemeId).IsEqualTo("daylight");

		_account.Fire();
		await Assert.That(changes).IsEqualTo(2).Because("a change that paints nothing new raises nothing");
	}

	[Test]
	public async Task TheAppliedThemeIsKeptForTheNextVisit()
	{
		_account.ActiveCharacter = Character("daylight");
		var first = Build();
		await first.ReloadAsync();
		await Assert.That(_storage.ContainsKey(ThemeService.CacheKey)).IsTrue();

		var next = Build(themesHeld: true);
		await next.InitializeAsync();

		await Assert.That(next.Current.ThemeId).IsEqualTo("daylight");
		await Assert.That(JsonDocument.Parse(_storage[ThemeService.CacheKey]!).RootElement.GetProperty("Css").GetString())
			.StartsWith(":root{color-scheme:light;");
	}

	[Test]
	public async Task AReloadedTabStartsFromItsOwnThemeNotTheOneAnotherTabUsedLast()
	{
		_account.ActiveCharacter = Character("daylight");
		await Build().ReloadAsync();
		_storage[ThemeService.CacheKey] = JsonSerializer.Serialize(ThemeResolver.Resolve(BuiltInThemes.Fantasy));

		var reloaded = Build(themesHeld: true);
		await reloaded.InitializeAsync();
		await Assert.That(reloaded.Current.ThemeId).IsEqualTo("daylight");

		_tabStorage.Clear();
		var newTab = Build(themesHeld: true);
		await newTab.InitializeAsync();
		await Assert.That(newTab.Current.ThemeId).IsEqualTo("fantasy").Because("a new tab has no theme of its own yet");
	}

	[Test]
	public async Task APreviewPaintsOverTheCharactersThemeUntilCleared()
	{
		var service = Build();
		await service.ReloadAsync();
		var preview = ThemeResolver.Resolve(BuiltInThemes.Daylight);

		service.Preview(preview);
		await Assert.That(service.Current).IsSameReferenceAs(preview);

		service.Preview(null);
		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task ASignedInTabKeepsTheCachedThemeUntilItsCharacterIsKnown()
	{
		_account.ActiveCharacter = Character("daylight");
		await Build().ReloadAsync();
		var cached = _storage[ThemeService.CacheKey];

		_account.ActiveCharacter = null;
		_account.IsLoggedIn = true;
		var reloaded = Build();
		await reloaded.InitializeAsync();
		await reloaded.ReloadAsync();

		await Assert.That(reloaded.Current.ThemeId).IsEqualTo("daylight");
		await Assert.That(_storage[ThemeService.CacheKey]).IsEqualTo(cached);

		_account.ActiveCharacter = Character();
		_account.Fire();
		await Assert.That(reloaded.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task AnUnpublishedThemeIsNotPaintedEvenWhenTheListCarriesIt()
	{
		_account.ActiveCharacter = Character("draft");
		var service = Build();

		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task TheGameDefaultFollowsTheBrowsersLightOrDarkSetting()
	{
		_account.ActiveCharacter = Character();
		_browser.PrefersLight = true;
		var service = Build();
		await service.InitializeAsync();
		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("romance");
		await Assert.That(_storage.ContainsKey(ThemeService.LightCacheKey)).IsTrue().Because("the boot script needs both while following");

		service.OnLightSchemeChanged(false);
		await Assert.That(service.Current.ThemeId).IsEqualTo("house");
	}

	[Test]
	public async Task AChosenThemeIgnoresTheBrowsersSetting()
	{
		_account.ActiveCharacter = Character("mystery");
		_browser.PrefersLight = true;
		_storage[ThemeService.LightCacheKey] = "stale";
		var service = Build();
		await service.ReloadAsync();

		await Assert.That(service.Current.ThemeId).IsEqualTo("mystery");
		await Assert.That(_storage.ContainsKey(ThemeService.LightCacheKey)).IsFalse();
	}

	[Test]
	public async Task ALightBrowserRestoresTheCachedLightTheme()
	{
		_account.ActiveCharacter = Character();
		await Build().ReloadAsync();

		_browser.PrefersLight = true;
		var next = Build(themesHeld: true);
		await next.InitializeAsync();

		await Assert.That(next.Current.ThemeId).IsEqualTo("romance");
	}
}
