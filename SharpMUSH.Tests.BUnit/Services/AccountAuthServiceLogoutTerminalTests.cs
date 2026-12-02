using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// Logging out of the portal must also end the game-side session. When a character session is
/// active the terminals are connected to the ConnectionServer over a WebSocket, and until the
/// character leaves the live registry it keeps showing as online (lwho()).
/// <see cref="AccountAuthService.LogoutAsync"/> is the single chokepoint every logout entry point
/// routes through, so the teardown runs from there — but it is now the terminal layer's own
/// <see cref="TerminalSessionTeardown"/>, registered as an
/// <see cref="IAccountSessionEndingHandler"/>, rather than the auth service reaching down into it.
/// <para>
/// A bare socket close is not enough — the ConnectionServer treats it as a droppable disconnect and
/// holds the session for a grace window, so the character lingers in lwho(). Sending the game
/// <c>QUIT</c> command forces the server to fully end the session (immediate registry removal plus a
/// bye frame that suppresses auto-reconnect); the follow-up <c>DisconnectAsync</c> closes the socket
/// and latches the intentional-disconnect flag. Both are guarded on <c>IsConnected</c> so an idle
/// terminal is a no-op.
/// </para>
/// </summary>
public class AccountAuthServiceLogoutTerminalTests : BunitContext
{
	private AccountAuthService CreateService(params IAccountSessionEndingHandler[] handlers)
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		return new AccountAuthService(
			Substitute.For<IHttpClientFactory>(),
			JSInterop.JSRuntime,
			NullLogger<AccountAuthService>.Instance,
			handlers);
	}

	[TUnit.Core.Test]
	public async Task LogoutAsync_ConnectedTerminals_QuitsAndDisconnectsBoth()
	{
		var terminal = Substitute.For<ITerminalService>();
		var playTerminal = Substitute.For<IPlayTerminalService>();
		terminal.IsConnected.Returns(true);
		playTerminal.IsConnected.Returns(true);

		await CreateService(new TerminalSessionTeardown(terminal, Sessions(playTerminal), new TerminalResumeStore(JSInterop.JSRuntime))).LogoutAsync();

		await terminal.Received(1).SendAsync("QUIT");
		await terminal.Received(1).DisconnectAsync();
		await playTerminal.Received(1).SendAsync("QUIT");
		await playTerminal.Received(1).DisconnectAsync();
	}

	[TUnit.Core.Test]
	public async Task LogoutAsync_IdleTerminals_DoesNotQuitOrDisconnect()
	{
		var terminal = Substitute.For<ITerminalService>();
		var playTerminal = Substitute.For<IPlayTerminalService>();
		terminal.IsConnected.Returns(false);
		playTerminal.IsConnected.Returns(false);

		await CreateService(new TerminalSessionTeardown(terminal, Sessions(playTerminal), new TerminalResumeStore(JSInterop.JSRuntime))).LogoutAsync();

		await terminal.DidNotReceive().SendAsync(Arg.Any<string>());
		await terminal.DidNotReceive().DisconnectAsync();
		await playTerminal.DidNotReceive().SendAsync(Arg.Any<string>());
		await playTerminal.DidNotReceive().DisconnectAsync();
	}

	/// <summary>
	/// A shared browser: whoever reloads the tab after a logout must not resume the session that was
	/// logged out, even an idle terminal's, so every stored resume point goes with the session.
	/// </summary>
	[TUnit.Core.Test]
	public async Task LogoutAsync_ForgetsEveryStoredResumePoint()
	{
		var terminal = Substitute.For<ITerminalService>();
		var playTerminal = Substitute.For<IPlayTerminalService>();

		await CreateService(new TerminalSessionTeardown(terminal, Sessions(playTerminal), new TerminalResumeStore(JSInterop.JSRuntime))).LogoutAsync();

		var cleared = JSInterop.VerifyInvoke("SharpMUSH.Resume.removeAll");
		await Assert.That(cleared.Arguments[0]).IsEqualTo(TerminalResumeStore.KeyPrefix);
	}

	/// <summary>
	/// A cleanup that fails must not leave the tab signed in. The alternative to logging and carrying
	/// on is a tab that failed to hang up a socket and still holds a session token.
	/// </summary>
	[TUnit.Core.Test]
	public async Task LogoutAsync_AHandlerThatThrows_StillEndsTheSession()
	{
		var faulty = Substitute.For<IAccountSessionEndingHandler>();
		faulty.OnAccountSessionEndingAsync().Returns(Task.FromException(new InvalidOperationException("boom")));
		var terminal = Substitute.For<ITerminalService>();
		var playTerminal = Substitute.For<IPlayTerminalService>();
		terminal.IsConnected.Returns(true);
		playTerminal.IsConnected.Returns(true);

		var service = CreateService(faulty, new TerminalSessionTeardown(terminal, Sessions(playTerminal), new TerminalResumeStore(JSInterop.JSRuntime)));

		await service.LogoutAsync();

		await Assert.That(service.AccountSessionToken).IsNull();
		await Assert.That(service.ExplicitlyLoggedOut).IsTrue();
		// One handler failing must not skip the ones after it.
		await terminal.Received(1).SendAsync("QUIT");
	}

	/// <summary>A terminal whose QUIT fails is still disconnected, and the play terminal after it still quits.</summary>
	[TUnit.Core.Test]
	public async Task LogoutAsync_ATerminalWhoseQuitFails_IsStillClosedAndTheOthersQuit()
	{
		var terminal = Substitute.For<ITerminalService>();
		var playTerminal = Substitute.For<IPlayTerminalService>();
		terminal.IsConnected.Returns(true);
		playTerminal.IsConnected.Returns(true);
		terminal.SendAsync("QUIT").Returns(Task.FromException(new OperationCanceledException("socket closing")));

		await CreateService(new TerminalSessionTeardown(terminal, Sessions(playTerminal), new TerminalResumeStore(JSInterop.JSRuntime))).LogoutAsync();

		await terminal.Received(1).DisconnectAsync();
		await playTerminal.Received(1).SendAsync("QUIT");
		await playTerminal.Received(1).DisconnectAsync();
	}

	/// <summary>
	/// The next account to sign in on this tab may show the background terminal from the command palette: it is
	/// hidden, and starts again on a new connection with an empty screen, so the last account's lines are gone.
	/// </summary>
	[TUnit.Core.Test]
	public async Task LogoutAsync_HidesTheBackgroundTerminal_AndEmptiesItsScreen()
	{
		var first = Substitute.For<ITerminalService>();
		first.Lines.Returns([new SharpMUSH.Client.Models.TerminalLine(DateTime.Now, "the last account's line", SharpMUSH.Client.Models.TerminalLineSource.Server)]);
		var fresh = Substitute.For<ITerminalService>();
		fresh.Lines.Returns([]);
		var inners = new Queue<ITerminalService>([first, fresh]);
		var host = new TerminalServiceHost(inners.Dequeue);
		var view = new BackgroundTerminalView();
		view.Set(true);

		await CreateService(new TerminalSessionTeardown(host, Sessions(Substitute.For<IPlayTerminalService>()),
			new TerminalResumeStore(JSInterop.JSRuntime), view)).LogoutAsync();

		await Assert.That(view.Shown).IsFalse();
		await Assert.That(host.Lines).IsEmpty();
	}

	/// <summary>A tab with one character session, over <paramref name="playTerminal"/>.</summary>
	private static CharacterSessionRegistry Sessions(IPlayTerminalService playTerminal) =>
		new(new CharacterSession(new PlayTerminalServiceHost(() => playTerminal), Substitute.For<ICommFeed>(), Substitute.For<IChannelWho>()));
}
