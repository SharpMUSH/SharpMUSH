using Microsoft.AspNetCore.Components;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Connects the command terminal as a specific character at initial login (the single-character
/// auto-login and the <c>?as=</c> new-tab entry). Mints the character's OTT, commits it as the active
/// character, and opens the terminal socket. Separate from <see cref="CharacterSwitchService"/>, which
/// moves a tab that is already playing: it ends the connected terminals' sessions and reconnects them.
/// </summary>
public class TerminalLoginService(
	ITerminalService terminal, AccountAuthService accountAuth, NavigationManager navigation,
	IConnectionStateService connectionState)
{
	public async Task<bool> ConnectAsCharacterAsync(AccountAuthService.CharacterSummary character)
	{
		// Switch rather than merely minting an OTT: this is also the ?as= new-tab entry point, and that
		// tab starts life holding a COPY of its opener's token — bound to the OPENER's character. The
		// switch mints a token bound to this character and the tab adopts it, so the portal half of the
		// new tab is this character too, not just the terminal socket.
		if (await accountAuth.SwitchCharacterAsync(character) is not string ott) return false;

		// The hub authenticates with the session token; it holds the pre-switch one until it
		// reconnects, so without this the portal half would keep acting as the previous character
		// while the terminal and REST calls had already moved.
		await connectionState.ReconnectAsync();

		terminal.ConnectedPlayerName = character.Name;
		await terminal.ConnectWithOttAsync(ServerUri, ott, TerminalIdentity.Of(accountAuth.Username, character));
		return true;
	}

	/// <summary>
	/// Connects the command terminal as the tab's active character, else the account's first: a page's Connect, when
	/// the terminal did not connect on its own (<see cref="PlayPreferences.ConnectOnOpen"/>). False with no character
	/// to connect as, or when the server would not hand out a login.
	/// </summary>
	public async Task<bool> ConnectAsync()
	{
		if (terminal.IsConnected) return true;
		if (accountAuth.Characters.Count == 0) await accountAuth.GetCharactersAsync();
		if ((accountAuth.ActiveCharacter ?? accountAuth.Characters.FirstOrDefault()) is not { } character) return false;
		if (await accountAuth.GetOttForCharacterAsync(character) is not string ott) return false;

		accountAuth.SetActiveCharacter(character);
		terminal.ConnectedPlayerName = character.Name;
		await terminal.ConnectWithOttAsync(ServerUri, ott, TerminalIdentity.Of(accountAuth.Username, character));
		return true;
	}

	public string ServerUri => TerminalEndpoint.Resolve(navigation.BaseUri);
}
