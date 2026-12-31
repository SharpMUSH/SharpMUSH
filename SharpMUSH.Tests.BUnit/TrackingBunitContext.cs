using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Navigation;

namespace SharpMUSH.Tests.BUnit;

/// <summary>
/// A <see cref="BunitContext"/> that owns the disposables a test builds by hand.
/// <para>
/// Tests here fake the server by handing components an <see cref="HttpClient"/> over a stub
/// <see cref="HttpMessageHandler"/>. The bUnit service provider disposes what it creates, but not
/// objects a test constructs itself and registers as instances, so those clients were left
/// undisposed — a real finding even though the handlers are in-memory and hold no sockets.
/// </para>
/// <para>
/// Wrap such an object in <see cref="Track{T}"/> and the context disposes it, in reverse order of
/// creation, when the test ends. Disposing an <see cref="HttpClient"/> also disposes its handler,
/// so tracking the client is enough.
/// </para>
/// </summary>
public abstract class TrackingBunitContext : BunitContext
{
	private readonly DisposableTracker _tracker = new();

	/// <summary>
	/// Every component that shows the acting character's data reads it from <see cref="IAccountAuthState"/>,
	/// which the app forwards to <see cref="AccountAuthService"/>. A test that registers an
	/// <see cref="AccountAuthService"/> gets that one, as the app would; a test that registers neither gets
	/// a session nobody is signed in to; a test that registers its own <see cref="IAccountAuthState"/>
	/// overrides this.
	/// <para>
	/// Anything that links to an optional application asks <see cref="ServerInfoService"/> whether the game
	/// has it. Unless a test registers its own, the game is a new one: guests allowed, the default name, and
	/// the applications a first boot installs.
	/// </para>
	/// <para>
	/// The rail, the drawer, the tab bar and the palette ask <see cref="PortalNavigation"/>, over the
	/// <see cref="ApplicationRegistryClient"/> and <see cref="NavLayoutClient"/> a test registers (no applications and
	/// no stored layout when it registers none) and the terminal it registers (no character connected when none).
	/// </para>
	/// <para>
	/// The nav's unread counts read <see cref="AppUnreadCounts"/>, over the applications the test's server lists (none
	/// when it fakes no server). The Mail button's unread count and the new-mail notice read <see cref="MailWatch"/>, over the
	/// <see cref="MailService"/> and terminal a test registers (an empty inbox and no terminal when none). The notice
	/// reads the Notices preference through the <see cref="PreferencesService"/> a test registers; without one, over the
	/// server the test fakes, or none.
	/// </para>
	/// <para>
	/// Play's settings, the archived page conversations among them and what a story reads for what it shows beside
	/// each pose, are kept through that
	/// <see cref="PreferencesService"/> for the account signed in, or in the browser.
	/// </para>
	/// <para>
	/// A component that runs a game command, such as a scene's room link, uses the <see cref="GameCommandService"/> a
	/// test registers; without one, over the server the test fakes, or none.
	/// </para>
	/// <para>
	/// An avatar finds a character's picture in the <see cref="CharacterDirectoryService"/> a test registers;
	/// without one, nobody has a picture.
	/// </para>
	/// <para>
	/// The shell is placed by <see cref="LayoutStyleService"/>; until something loads the game's layout styles it is
	/// Rail, as on a game nobody has chosen one for.
	/// </para>
	/// </summary>
	protected TrackingBunitContext()
	{
		Services.TryAddSingleton<IAccountAuthState>(sp =>
			sp.GetService<AccountAuthService>() ?? Substitute.For<IAccountAuthState>());
		Services.TryAddSingleton<ServerInfoService>(new StubServerInfoService(guestsEnabled: true));
		Services.TryAddSingleton<CommandHistory>();
		Services.TryAddSingleton<ScreenReaderMode>();
		Services.TryAddSingleton<PlayInputShortcutStore>();
		Services.TryAddSingleton<TerminalLog>();
		Services.TryAddSingleton<ICharacterPictures>(sp =>
			sp.GetService<CharacterDirectoryService>() ?? (ICharacterPictures)new NoCharacterPictures());
		Services.TryAddSingleton(sp =>
		{
			var factory = sp.GetService<IHttpClientFactory>() ?? NoServer();
			return new PoseTypeService(factory, sp.GetService<GameCommandService>() ?? new GameCommandService(factory),
				sp.GetRequiredService<IAccountAuthState>());
		});
		Services.TryAddSingleton(sp => new CharacterLanguage(sp.GetRequiredService<IAccountAuthState>(),
			sp.GetService<GameCommandService>() ?? new GameCommandService(sp.GetService<IHttpClientFactory>() ?? NoServer()),
			sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(), sp.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>(),
			NullLogger<CharacterLanguage>.Instance));
		Services.TryAddSingleton(sp => new SceneDetailService(sp.GetService<IHttpClientFactory>() ?? NoServer()));
		Services.TryAddSingleton(sp => new PoseActionsService(sp.GetService<IHttpClientFactory>() ?? NoServer()));
		Services.TryAddSingleton(new ApplicationCatalog([]));
		Services.TryAddSingleton(sp => new GameCommandService(sp.GetService<IHttpClientFactory>() ?? NoServer()));
		Services.TryAddSingleton(sp => new PortalNavigation(
			sp.GetService<ApplicationRegistryClient>()
				?? new ApplicationRegistryClient(sp.GetService<IHttpClientFactory>() ?? NoServer(), NullLogger<ApplicationRegistryClient>.Instance),
			sp.GetService<NavLayoutClient>() ?? new NavLayoutClient(sp.GetService<IHttpClientFactory>() ?? NoServer()),
			sp.GetRequiredService<ServerInfoService>(),
			sp.GetRequiredService<IAccountAuthState>(),
			sp.GetService<ITerminalService>() ?? Substitute.For<ITerminalService>(),
			sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
		Services.TryAddSingleton(sp => new MailService(sp.GetService<IHttpClientFactory>() ?? NoServer(),
			sp.GetRequiredService<IAccountAuthState>()));
		Services.TryAddSingleton(sp => new PreferencesService(sp.GetService<IHttpClientFactory>() ?? NoServer()));
		Services.TryAddSingleton<PlaySettings>();
		Services.TryAddSingleton<ConversationArchive>();
		Services.TryAddSingleton(sp => new LayoutStyleService(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(),
			sp.GetService<IHttpClientFactory>() ?? NoServer(), sp.GetRequiredService<IAccountAuthState>(),
			sp.GetService<SidebarCollapseService>() ?? new SidebarCollapseService(sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()),
			NullLogger<LayoutStyleService>.Instance));
		Services.TryAddSingleton(sp => new MailWatch(sp.GetRequiredService<MailService>(),
			sp.GetService<ITerminalService>() ?? Substitute.For<ITerminalService>(), sp.GetRequiredService<IAccountAuthState>()));
		Services.TryAddSingleton(sp => new AppUnreadCounts(
			sp.GetService<ApplicationRegistryClient>()
				?? new ApplicationRegistryClient(sp.GetService<IHttpClientFactory>() ?? NoServer(), NullLogger<ApplicationRegistryClient>.Instance),
			sp.GetService<SchemaAppService>() ?? new SchemaAppService(sp.GetService<IHttpClientFactory>() ?? NoServer(), NullLogger<SchemaAppService>.Instance),
			sp.GetRequiredService<IAccountAuthState>(),
			sp.GetService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(),
			sp.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()));
	}

	/// <summary>
	/// Every story reads the pose types. A test that fakes no server gets a game whose scene package defines none
	/// (every request answered 404), so each pose draws in character.
	/// </summary>
	private IHttpClientFactory NoServer()
	{
		var client = Track(new HttpClient(new NotFoundHandler()) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		return factory;
	}

	private sealed class NotFoundHandler : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
	}

	/// <summary>
	/// Takes ownership of <paramref name="disposable"/> and returns it unchanged. Public so a shared
	/// wiring helper can hand ownership to the context it is setting up.
	/// </summary>
	public T Track<T>(T disposable) where T : IDisposable => _tracker.Track(disposable);

	/// <summary>
	/// The teardown path that actually runs. bUnit's <see cref="BunitContext.DisposeAsync"/> calls
	/// <see cref="DisposeAsyncCore"/> and then <c>Dispose(disposing: false)</c>, and TUnit disposes an
	/// <see cref="IAsyncDisposable"/> test class asynchronously — so releasing only under
	/// <c>disposing: true</c> releases nothing at all. Both overrides are here because either entry
	/// point may be the one used; <see cref="DisposableTracker"/> is idempotent.
	/// </summary>
	protected override async ValueTask DisposeAsyncCore()
	{
		try
		{
			_tracker.Dispose();
		}
		finally
		{
			await base.DisposeAsyncCore();
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			_tracker.Dispose();
		}

		base.Dispose(disposing);
	}
}

/// <summary>
/// The same ownership for a plain test class that is not a bUnit context — one that builds a service
/// over a stub handler and exercises it directly. TUnit disposes a test class that implements
/// <see cref="IDisposable"/>, so deriving from this is enough.
/// </summary>
public abstract class TrackingTestContext : IDisposable
{
	private readonly DisposableTracker _tracker = new();

	/// <inheritdoc cref="TrackingBunitContext.Track{T}"/>
	public T Track<T>(T disposable) where T : IDisposable => _tracker.Track(disposable);

	public void Dispose()
	{
		_tracker.Dispose();
		GC.SuppressFinalize(this);
	}
}

/// <summary>Holds disposables and releases them in reverse order of registration.</summary>
public sealed class DisposableTracker : IDisposable
{
	private readonly List<IDisposable> _owned = [];

	public T Track<T>(T disposable) where T : IDisposable
	{
		_owned.Add(disposable);
		return disposable;
	}

	public void Dispose()
	{
		// Reverse order: a tracked client may wrap a separately tracked handler.
		for (var i = _owned.Count - 1; i >= 0; i--)
		{
			_owned[i].Dispose();
		}

		_owned.Clear();
	}
}
