using System.Net;
using System.Text;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Navigation;

namespace SharpMUSH.Tests.Client;

/// <summary>
/// Base class for Blazor component tests that use MudBlazor components.
/// Provides proper setup for MudBlazor services required for testing.
/// </summary>
public abstract class MudBlazorTestContext : BunitContext
{
	protected MudBlazorTestContext()
	{
		Services.AddMudServices();
		Services.AddLocalization();
		// NavMenu (and other chrome) inject ITerminalService to gate character-scoped links on
		// connection state, and CharacterSwitchService to run the shared switch flow. In production
		// the interface and the concrete TerminalServiceHost facade are the SAME singleton, so mirror
		// that: register the concrete hosts (wrapping disconnected stubs so nothing hits the network)
		// and alias the interfaces to them. Only the concrete hosts expose RecreateAsync, which
		// CharacterSwitchService's constructor requires.
		var terminalHost = new TerminalServiceHost(() => Substitute.For<ITerminalService>());
		var playTerminalHost = new PlayTerminalServiceHost(() => Substitute.For<IPlayTerminalService>());
		Services.AddSingleton(terminalHost);
		Services.AddSingleton(playTerminalHost);
		Services.AddSingleton<ITerminalService>(terminalHost);
		Services.AddSingleton<IPlayTerminalService>(playTerminalHost);
		var sessions = new CharacterSessionRegistry(new CharacterSession(playTerminalHost, Substitute.For<ICommFeed>(), Substitute.For<IChannelWho>()));
		Services.AddSingleton(sessions);
		// NavMenu renders <ApplicationNavLinks>, which calls ApplicationRegistryClient.ListAsync()
		// on init. Back it with a stub HTTP factory that returns an empty list so chrome renders
		// without a live API; application-specific tests register their own client.
		Services.AddSingleton(new ApplicationRegistryClient(
			StubFactoryReturningEmptyList(), NullLogger<ApplicationRegistryClient>.Instance));
		// NavMenu lists applications from the startup catalog; empty unless a test registers its own.
		Services.AddSingleton(new ApplicationCatalog([]));
		// NavMenu's profile card injects AccountAuthService to show the signed-in display name.
		// Its HTTP/JS dependencies are never exercised during a render (only properties are read),
		// so stubs suffice; Username/Characters default to empty.
		Services.AddSingleton(new AccountAuthService(
			StubFactoryReturningEmptyList(), Substitute.For<IJSRuntime>(), NullLogger<AccountAuthService>.Instance,
			[new TerminalSessionTeardown(terminalHost, sessions, new TerminalResumeStore(Substitute.For<IJSRuntime>()))]));
		// NavMenu's account panel injects CharacterSwitchService. Render tests never invoke a switch,
		// but it must be resolvable; it depends on the AccountAuthService above and the game-hub
		// connection state (reconnected on a switch).
		Services.AddSingleton(Substitute.For<SharpMUSH.Library.Services.Interfaces.IConnectionStateService>());
		Services.AddSingleton<TerminalResumeStore>();
		Services.AddSingleton<CharacterSwitchService>();
		// NavMenu (and other chrome) inject ServerInfoService to gate the guest "Play" affordance on
		// the server's Net.Guests flag and the Scenes links on the Scene System. The stub answers a new
		// game's server-info: guests on, the Scene System installed.
		Services.AddSingleton(new ServerInfoService(StubFactoryReturning(
			"""{"guestsEnabled":true,"mudName":"SharpMUSH","features":["scenes"]}""")));
		// The account block draws the acting character's avatar, which looks its picture up in the
		// character directory; the empty list leaves every avatar as initials.
		Services.AddSingleton<ICharacterPictures>(new CharacterDirectoryService(
			StubFactoryReturningEmptyList(), NullLogger<CharacterDirectoryService>.Instance));
		// The rail, the drawer and the tab bar draw the game's navigation: no stored layout, so the default.
		Services.AddSingleton(sp => new PortalNavigation(
			sp.GetRequiredService<ApplicationRegistryClient>(),
			new NavLayoutClient(StubFactoryReturningEmptyList()),
			sp.GetRequiredService<ServerInfoService>(),
			sp.GetRequiredService<AccountAuthService>(),
			sp.GetRequiredService<ITerminalService>(),
			sp.GetRequiredService<IStringLocalizer<SharedResource>>()));
		// Each nav link's unread count: no character, so no counts. Built by the container, which disposes them.
		Services.AddSingleton(sp => new MailWatch(new MailService(StubFactoryReturningEmptyList(), sp.GetRequiredService<AccountAuthService>()),
			sp.GetRequiredService<ITerminalService>(), sp.GetRequiredService<AccountAuthService>()));
		Services.AddSingleton(sp => new AppUnreadCounts(sp.GetRequiredService<ApplicationRegistryClient>(),
			new SchemaAppService(StubFactoryReturningEmptyList(), NullLogger<SchemaAppService>.Instance),
			sp.GetRequiredService<AccountAuthService>()));
	}

	private IHttpClientFactory StubFactoryReturningEmptyList() => StubFactoryReturning("[]");

	private IHttpClientFactory StubFactoryReturning(string json)
	{
		// One client for every CreateClient() call rather than a fresh one each time: the stubs are
		// stateless, and a client made inside the lambda has no owner to dispose it.
		var client = TrackClient(new HttpClient(new JsonHandler(json))
		{
			BaseAddress = new Uri("http://localhost/")
		});

		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(_ => client);
		return factory;
	}

	private readonly List<IDisposable> _owned = [];

	/// <summary>Takes ownership of a hand-built client so it is disposed with the context.</summary>
	private HttpClient TrackClient(HttpClient client)
	{
		_owned.Add(client);
		return client;
	}

	private void ReleaseOwned()
	{
		// Reverse order, matching the tracking contract: a later registration may depend on an earlier.
		for (var i = _owned.Count - 1; i >= 0; i--)
		{
			_owned[i].Dispose();
		}

		_owned.Clear();
	}

	/// <summary>
	/// The teardown path that actually runs: bUnit's DisposeAsync calls this and then
	/// Dispose(disposing: false), so releasing only under disposing: true releases nothing.
	/// </summary>
	protected override async ValueTask DisposeAsyncCore()
	{
		try
		{
			ReleaseOwned();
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
			ReleaseOwned();
		}

		base.Dispose(disposing);
	}

	private sealed class JsonHandler(string json) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			=> Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent(json, Encoding.UTF8, "application/json")
			});
	}
}
