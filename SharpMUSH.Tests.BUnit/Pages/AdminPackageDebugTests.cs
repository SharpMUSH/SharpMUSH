using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Pages.Admin.Packages;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>The debug page: runs dbg on the background terminal and shows what it is told until the trace ends.</summary>
public class AdminPackageDebugTests : BunitContext
{
	private readonly ITerminalService terminal = Substitute.For<ITerminalService>();
	private readonly OobChannelStore oob = new();
	private readonly List<string> sent = [];

	public AdminPackageDebugTests()
	{
		terminal.IsConnected.Returns(true);
		terminal.OobChannels.Returns(oob);
		terminal.SendAsync(Arg.Do<string>(sent.Add)).Returns(Task.CompletedTask);
		Services.AddMudServices().AddSingleton(terminal).AddEchoLocalizer();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private IRenderedComponent<AdminPackageDebug> RenderPage()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageDebug>(c => c.Add(x => x.Id, "welcome")));
		return host.FindComponent<AdminPackageDebug>();
	}

	private static async Task TypeAndRunAsync(IRenderedComponent<AdminPackageDebug> cut)
	{
		await cut.Find(".pkg-debug-command input").InputAsync(new ChangeEventArgs { Value = "+welcome" });
		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugRun")).ClickAsync();
	}

	private void Hear(string text, TerminalLineSource source = TerminalLineSource.Server)
		=> terminal.LineReceived += Raise.Event<Action<TerminalLine>>(new TerminalLine(DateTime.UtcNow, text, source));

	private static void CopyEnabled(IRenderedComponent<AdminPackageDebug> cut)
	{
		if (cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugCopy")).HasAttribute("disabled"))
			throw new InvalidOperationException("Copy is still disabled.");
	}

	private void End() => oob.Receive(new OobFrame("sharp.debug", """{"ended":"finished"}"""));

	[Test]
	public async Task Run_sends_dbg_on_the_background_terminal_and_shows_its_lines_until_the_trace_ends()
	{
		var cut = RenderPage();

		await TypeAndRunAsync(cut);
		Hear("dbg/verbose +welcome", TerminalLineSource.Client);
		Hear("#10] +welcome");
		Hear("#10! [u(me/greet)] => Hello");
		cut.WaitForAssertion(() => cut.Find(".pkg-debug-output"));

		await Assert.That(sent).IsEquivalentTo(["dbg/verbose +welcome"]);
		await Assert.That(cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugCopy")).HasAttribute("disabled")).IsTrue();

		End();
		Hear("Later line");
		cut.WaitForAssertion(() => CopyEnabled(cut));

		await Assert.That(cut.FindAll(".pkg-debug-line").Select(l => l.TextContent))
			.IsEquivalentTo(["#10] +welcome", "#10! [u(me/greet)] => Hello"]);
	}

	[Test]
	public async Task The_switches_choose_the_dbg_line()
	{
		var cut = RenderPage();
		await cut.Find(".pkg-debug-command input").InputAsync(new ChangeEventArgs { Value = "+help" });

		await Assert.That(cut.Find(".pkg-debug-hint code").TextContent).IsEqualTo("dbg/verbose +help");
	}

	[Test]
	public async Task Copy_puts_the_plain_output_on_the_clipboard()
	{
		var cut = RenderPage();
		await TypeAndRunAsync(cut);
		Hear("#10] +welcome");
		Hear("#10! [u(me/greet)] => Hello");
		End();
		cut.WaitForAssertion(() => CopyEnabled(cut));

		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugCopy")).ClickAsync();

		var copied = JSInterop.Invocations["navigator.clipboard.writeText"].Single();
		await Assert.That(copied.Arguments[0]).IsEqualTo("#10] +welcome\n#10! [u(me/greet)] => Hello");
		await Assert.That(cut.Markup).Contains("PkgDebugCopied");
	}

	[Test]
	public async Task Stop_ends_the_trace()
	{
		var cut = RenderPage();
		await TypeAndRunAsync(cut);

		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugStop")).ClickAsync();

		await Assert.That(sent).IsEquivalentTo(["dbg/verbose +welcome", "dbg/stop"]);
	}

	[Test]
	public async Task Without_a_character_nothing_runs()
	{
		terminal.IsConnected.Returns(false);
		var cut = RenderPage();
		await cut.Find(".pkg-debug-command input").InputAsync(new ChangeEventArgs { Value = "+welcome" });

		await Assert.That(cut.Markup).Contains("PkgDebugNoCharacter");
		await Assert.That(cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugRun")).HasAttribute("disabled")).IsTrue();
	}

	[Test]
	public async Task Leaving_the_page_while_the_trace_runs_stops_it()
	{
		var cut = RenderPage();
		await TypeAndRunAsync(cut);

		await DisposeComponentsAsync();

		await Assert.That(sent).Contains("dbg/stop");
	}
}
