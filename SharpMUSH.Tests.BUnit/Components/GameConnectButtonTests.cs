using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Kit;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// <see cref="GameConnectButton"/>: where a page needs the game and the portal did not connect on its own, a
/// signed-in player can connect from the page.
/// </summary>
public class GameConnectButtonTests : TrackingBunitContext
{
	private readonly ITerminalService _terminal = Substitute.For<ITerminalService>();

	public GameConnectButtonTests()
	{
		Services.AddMudServices();
		JSInterop.Mode = JSRuntimeMode.Loose;
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		Services.AddSingleton(_terminal);
		Services.AddSingleton(Substitute.For<IHttpClientFactory>());
		Services.AddSingleton(sp => new AccountAuthService(sp.GetRequiredService<IHttpClientFactory>(),
			sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(), NullLogger<AccountAuthService>.Instance, []));
		Services.AddSingleton<IAccountAuthState>(sp => sp.GetRequiredService<AccountAuthService>());
		Services.AddSingleton(Substitute.For<IConnectionStateService>());
		Services.AddSingleton<TerminalLoginService>();
	}

	private void SignedIn()
	{
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.sessionToken").SetResult("session-token-1");
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.username").SetResult("ilsa");
	}

	[Test]
	public async Task A_signed_in_player_who_is_not_connected_is_offered_Connect()
	{
		SignedIn();
		await Services.GetRequiredService<AccountAuthService>().InitAsync();

		var cut = Render<GameConnectButton>();

		await Assert.That(cut.Find("button.game-connect").TextContent).Contains("GameConnect");
	}

	[Test]
	public async Task Once_connected_there_is_nothing_to_press()
	{
		SignedIn();
		await Services.GetRequiredService<AccountAuthService>().InitAsync();
		var cut = Render<GameConnectButton>();

		_terminal.IsConnected.Returns(true);
		await cut.InvokeAsync(() => _terminal.ConnectionStateChanged += Raise.Event<Action<bool>>(true));

		await Assert.That(cut.FindAll("button.game-connect")).IsEmpty();
	}

	[Test]
	public async Task A_visitor_who_is_not_signed_in_is_not_offered_Connect()
	{
		var cut = Render<GameConnectButton>();

		await Assert.That(cut.FindAll("button.game-connect")).IsEmpty();
	}

	[Test]
	public async Task A_refused_connection_says_so()
	{
		SignedIn();
		await Services.GetRequiredService<AccountAuthService>().InitAsync();
		var cut = Render<GameConnectButton>();

		await cut.Find("button.game-connect").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".game-connect-failed"));
		await _terminal.DidNotReceive().ConnectWithOttAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TerminalIdentity?>());
	}
}
