using System.Net.WebSockets;
using Bunit;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// <see cref="SharedTerminalSocket"/>: this tab's hold on a socket the browser's tabs share through
/// <c>js/terminal-share.js</c>, which holds a socket of the tab's own where there is no shared worker or no key.
/// </summary>
public class SharedTerminalSocketTests : BunitContext
{
	private static readonly Uri Server = new("ws://game.test/ws");

	[Test]
	public async Task Each_frame_says_whether_another_tab_alerts_for_it()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(3, true, true, "tok-1", 2, ["one", "two"], [true, false]));
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.start", 3).SetVoidResult();
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");

		await socket.ConnectAsync(Server, CancellationToken.None);
		socket.Message("three", true);
		socket.Message("four", false);

		var heard = new List<(string?, bool)>();
		for (var i = 0; i < 4; i++) heard.Add((await socket.ReceiveAsync(CancellationToken.None), socket.HeardElsewhere));

		await Assert.That(heard).IsEquivalentTo(new List<(string?, bool)> { ("one", true), ("two", false), ("three", true), ("four", false) });
	}

	[Test]
	public async Task A_joined_socket_reads_its_backlog_before_what_comes_live()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(3, true, true, "tok-1", 2, ["{\"type\":\"resumeToken\",\"token\":\"tok-1\"}", "one"]));
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.start", 3).SetVoidResult();
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");

		await socket.ConnectAsync(Server, CancellationToken.None);
		socket.Message("two", false);

		await Assert.That(socket.State).IsEqualTo(WebSocketState.Open);
		await Assert.That(socket.Joined).IsTrue();
		await Assert.That(socket.JoinedToken).IsEqualTo("tok-1");
		await Assert.That(socket.SharedWithOtherTabs).IsTrue();
		await Assert.That(await socket.ReceiveAsync(CancellationToken.None)).Contains("resumeToken");
		await Assert.That(await socket.ReceiveAsync(CancellationToken.None)).IsEqualTo("one");
		await Assert.That(await socket.ReceiveAsync(CancellationToken.None)).IsEqualTo("two");
	}

	[Test]
	public async Task The_other_tab_leaving_makes_it_this_tabs_alone()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(1, true, false, null, 2, []));
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.start", 1).SetVoidResult();
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");
		await socket.ConnectAsync(Server, CancellationToken.None);

		socket.Holders(1);

		await Assert.That(socket.SharedWithOtherTabs).IsFalse();
	}

	[Test]
	public async Task A_closed_socket_ends_its_reads_and_closing_lets_go_of_the_hold()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(5, true, false, null, 1, []));
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.start", 5).SetVoidResult();
		var detach = JSInterop.SetupVoid("SharpMUSH.SharedTerminal.detach", 5, false);
		detach.SetVoidResult();
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");
		await socket.ConnectAsync(Server, CancellationToken.None);

		await socket.CloseAsync(CancellationToken.None);

		await Assert.That(socket.State).IsEqualTo(WebSocketState.Closed);
		await Assert.That(await socket.ReceiveAsync(CancellationToken.None)).IsNull();
		await Assert.That(detach.Invocations.Count).IsEqualTo(1);
	}

	[Test]
	public async Task A_socket_the_worker_could_not_open_fails_the_connect()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(2, false, false, null, 0, []));
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");

		await Assert.That(() => socket.ConnectAsync(Server, CancellationToken.None)).Throws<WebSocketException>();
		await Assert.That(socket.State).IsEqualTo(WebSocketState.Closed);
	}

	[Test]
	public async Task A_line_the_page_script_would_not_take_is_a_failed_send()
	{
		JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true)
			.SetResult(new SharedTerminalSocket.Attachment(4, true, false, null, 1, []));
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.start", 4).SetVoidResult();
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.send", _ => true).SetException(new Microsoft.JSInterop.JSException("gone"));
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, "key");
		await socket.ConnectAsync(Server, CancellationToken.None);

		await Assert.That(() => socket.SendAsync("say hi", CancellationToken.None)).Throws<WebSocketException>()
			.Because("the socket service keeps a line whose send failed for the next connection");
	}

	[Test]
	public async Task A_connect_given_up_while_opening_tells_the_page_script_to_give_up_that_socket()
	{
		// The wait for the attach is given up: a socket still opening on a network that changed under it.
		var attach = JSInterop.Setup<SharedTerminalSocket.Attachment?>("SharpMUSH.SharedTerminal.attach", _ => true);
		attach.SetCanceled();
		var abandon = JSInterop.SetupVoid("SharpMUSH.SharedTerminal.abandon", _ => true);
		abandon.SetVoidResult();
		var socket = new SharedTerminalSocket(JSInterop.JSRuntime, null);

		await Assert.That(() => socket.ConnectAsync(Server, CancellationToken.None)).Throws<OperationCanceledException>();
		var ticket = attach.Invocations.Single().Arguments[3];
		await Assert.That(abandon.Invocations.Single().Arguments.Single()).IsEqualTo(ticket)
			.Because("the page script closes the socket it is still opening, which would hold up the next one");
	}
}
