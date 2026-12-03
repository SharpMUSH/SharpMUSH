using Bunit;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// Covers the guest entry into <see cref="GlobalTerminal"/>: an anonymous visitor on a terminal that
/// permits guests (<c>AllowGuest</c>) auto-connects as a game guest — but only when the server
/// actually accepts guest logins (<c>Net.Guests</c>, surfaced anonymously via
/// <see cref="ServerInfoService"/>). No login, no seeded session: Loose-mode <c>getItem</c> reads
/// return null so <see cref="AccountAuthService"/> stays anonymous throughout.
/// </summary>
public class GlobalTerminalGuestTests : BunitContext
{
	public GlobalTerminalGuestTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<CommandHistory>();
		Services.AddSingleton<ScreenReaderMode>();
		Services.AddSingleton<TerminalLog>();
		JSInterop.Mode = JSRuntimeMode.Loose;

		var hostEnv = Substitute.For<IWebAssemblyHostEnvironment>();
		hostEnv.Environment.Returns("Production");
		Services.AddSingleton(hostEnv);

		Services.AddSingleton(Substitute.For<IHttpClientFactory>());
		Services.AddSingleton(sp => new AccountAuthService(
			sp.GetRequiredService<IHttpClientFactory>(),
			sp.GetRequiredService<IJSRuntime>(),
			NullLogger<AccountAuthService>.Instance, []));

		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
	}

	private static ITerminalService AnonymousTerminal()
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(false);
		terminal.Lines.Returns([]);
		return terminal;
	}

	[Test]
	public void Anonymous_visitor_auto_connects_as_guest_when_guests_are_enabled()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(true));
		var terminal = AnonymousTerminal();

		var cut = Render<GlobalTerminal>(p => p
			.Add(g => g.Terminal, terminal)
			.Add(g => g.AllowGuest, true));

		cut.WaitForAssertion(() => terminal.Received(1).ConnectAsGuestAsync(Arg.Any<string>()));
	}

	[Test]
	public async Task Anonymous_visitor_does_not_guest_connect_when_guests_are_disabled()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(false));
		var terminal = AnonymousTerminal();

		Render<GlobalTerminal>(p => p
			.Add(g => g.Terminal, terminal)
			.Add(g => g.AllowGuest, true));

		await terminal.DidNotReceive().ConnectAsGuestAsync(Arg.Any<string>());
	}

	[Test]
	public async Task Guest_connect_is_not_attempted_without_AllowGuest()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(true));
		var terminal = AnonymousTerminal();

		Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal));

		await terminal.DidNotReceive().ConnectAsGuestAsync(Arg.Any<string>());
	}

	[Test]
	public async Task A_terminal_told_not_to_connects_on_open_stays_disconnected()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(true));
		var terminal = AnonymousTerminal();

		Render<GlobalTerminal>(p => p
			.Add(g => g.Terminal, terminal)
			.Add(g => g.AllowGuest, true)
			.Add(g => g.ConnectsOnOpen, false));

		// The same terminal connects within this time when it may (the test above waits for it).
		await Task.Delay(TimeSpan.FromSeconds(1));
		await terminal.DidNotReceive().ConnectAsGuestAsync(Arg.Any<string>());
	}

	[Test]
	public async Task A_terminal_whose_page_says_not_yet_stays_disconnected()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(true));
		var terminal = AnonymousTerminal();
		var asked = 0;

		Render<GlobalTerminal>(p => p
			.Add(g => g.Terminal, terminal)
			.Add(g => g.AllowGuest, true)
			.Add(g => g.ConnectsWhen, () => { asked++; return Task.FromResult(false); }));

		await Task.Delay(TimeSpan.FromSeconds(1));
		await Assert.That(asked).IsEqualTo(1);
		await terminal.DidNotReceive().ConnectAsGuestAsync(Arg.Any<string>());
	}

	[Test]
	public void A_terminal_whose_page_says_yes_connects()
	{
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(true));
		var terminal = AnonymousTerminal();

		var cut = Render<GlobalTerminal>(p => p
			.Add(g => g.Terminal, terminal)
			.Add(g => g.AllowGuest, true)
			.Add(g => g.ConnectsWhen, () => Task.FromResult(true)));

		cut.WaitForAssertion(() => terminal.Received(1).ConnectAsGuestAsync(Arg.Any<string>()));
	}
}
