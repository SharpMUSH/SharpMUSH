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
/// A terminal that stops reporting typing (Play shows its Story instead) stops what it reported at once, so its idle
/// stop cannot later clear what the Story's composer reports on the same connection.
/// </summary>
public class GlobalTerminalTypingTests : BunitContext
{
	public GlobalTerminalTypingTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<CommandHistory>();
		Services.AddSingleton<ScreenReaderMode>();
		Services.AddSingleton<TerminalLog>();
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(false));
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

	private static ITerminalService Terminal(bool connected)
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(connected);
		terminal.Lines.Returns([]);
		return terminal;
	}

	[Test]
	public async Task Hiding_the_terminal_stops_the_typing_it_reported()
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);
		var cut = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal).Add(g => g.ReportsTyping, true));

		await cut.Find("textarea").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "hello" });
		await Assert.That(Typing(terminal)).IsEquivalentTo([true]);

		cut.Render(p => p.Add(g => g.ReportsTyping, false));

		cut.WaitForAssertion(() => Typing(terminal).SequenceEqual([true, false]).ShouldBeTrue());
	}

	[Test]
	public async Task The_typing_line_keeps_its_place_only_for_a_player_who_sees_typing()
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);

		var sees = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal).Add(g => g.ReservesTypingLine, true));
		await Assert.That(sees.FindAll(".sharp-terminal-typing")).Count().IsEqualTo(1)
			.Because("an empty line is kept, so a typer showing up moves nothing");

		var doesNot = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal).Add(g => g.ReservesTypingLine, false));
		await Assert.That(doesNot.FindAll(".sharp-terminal-typing")).IsEmpty();
	}

	private static List<bool> Typing(ITerminalService terminal) =>
	[
		.. terminal.ReceivedCalls()
			.Where(c => c.GetMethodInfo().Name == nameof(ITerminalService.SendControlAsync))
			.Select(c => (string)c.GetArguments()[0]!)
			.Where(frame => frame.Contains("Client.Typing"))
			.Select(frame => frame.Contains("\"is\":true"))
	];
}

file static class AssertionShim
{
	public static void ShouldBeTrue(this bool value)
	{
		if (!value) throw new InvalidOperationException("Not yet.");
	}
}
