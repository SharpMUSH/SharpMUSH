using Bunit;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Resources;
using SharpMUSH.Tests.BUnit.Services;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// A line after a quiet spell shows at once; the lines of a burst that follow it within
/// <see cref="GlobalTerminal.LineRedrawGap"/> are drawn together once the gap has passed.
/// </summary>
public class GlobalTerminalLineRedrawTests : BunitContext
{
	private readonly SteppedClock _clock = new(DateTimeOffset.FromUnixTimeMilliseconds(1_766_100_000_000));

	public GlobalTerminalLineRedrawTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<CommandHistory>();
		Services.AddSingleton<ScreenReaderMode>();
		Services.AddSingleton<TerminalLog>();
		Services.AddSingleton<ServerInfoService>(new StubServerInfoService(false));
		Services.AddSingleton<TimeProvider>(_clock);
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

	[Test]
	public async Task A_burst_of_lines_is_drawn_together_after_the_first()
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);
		var cut = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal));

		await Receive(cut, terminal, "first of the burst");
		await Assert.That(cut.Markup).Contains("first of the burst").Because("a line after a quiet spell shows at once");

		await Receive(cut, terminal, "second of the burst");
		await Receive(cut, terminal, "third of the burst");
		await Assert.That(cut.Markup).DoesNotContain("second of the burst");

		_clock.Advance(GlobalTerminal.LineRedrawGap);
		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("second of the burst") || !cut.Markup.Contains("third of the burst"))
				throw new InvalidOperationException("Not drawn yet.");
		});
	}

	[Test]
	public async Task A_line_after_the_gap_shows_at_once()
	{
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);
		var cut = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal));

		await Receive(cut, terminal, "an earlier line");
		_clock.Advance(GlobalTerminal.LineRedrawGap);
		await Receive(cut, terminal, "a later line");

		await Assert.That(cut.Markup).Contains("a later line");
	}

	[Test]
	public async Task Lines_that_arrive_while_the_tab_is_away_are_drawn_when_it_is_back()
	{
		var page = Substitute.For<IPageLifecycle>();
		page.Visible.Returns(false);
		Services.AddSingleton(page);
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);
		var cut = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal));

		await Receive(cut, terminal, "said while away");
		_clock.Advance(TimeSpan.FromSeconds(5));
		await Assert.That(cut.Markup).DoesNotContain("said while away").Because("no one is looking at the tab");

		page.Visible.Returns(true);
		page.Returned += Raise.Event<Action>();
		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("said while away")) throw new InvalidOperationException("Not drawn yet.");
		});
	}

	[Test]
	public async Task A_sound_that_arrives_while_the_tab_is_away_is_drawn_at_once()
	{
		var page = Substitute.For<IPageLifecycle>();
		page.Visible.Returns(false);
		Services.AddSingleton(page);
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(true);
		terminal.Lines.Returns([]);
		var cut = Render<GlobalTerminal>(p => p.Add(g => g.Terminal, terminal));

		await cut.InvokeAsync(() => terminal.LineReceived += Raise.Event<Action<TerminalLine>>(
			new TerminalLine(DateTime.UtcNow, "", "<span class=\"ms-sound\" data-src=\"bell.ogg\"></span>", TerminalLineSource.Server)));

		await Assert.That(cut.Markup).Contains("ms-sound").Because("a sound plays when it is drawn");
	}

	// On the renderer's dispatcher, as the terminal's receive loop reaches it, so the line is handled before this returns.
	private static Task Receive(IRenderedComponent<GlobalTerminal> cut, ITerminalService terminal, string text)
		=> cut.InvokeAsync(() => terminal.LineReceived += Raise.Event<Action<TerminalLine>>(
			new TerminalLine(DateTime.UtcNow, text, TerminalLineSource.Server)));
}
