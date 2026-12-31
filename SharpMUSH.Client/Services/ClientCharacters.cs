using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The account's characters on <c>/client</c>. The character the tab acts as connects as Play always does; the others
/// are on the rail without connecting, until the player picks one (a click on its portrait) or connects them all
/// (<see cref="ConnectAllAsync"/>). The tab remembers which characters it has connected (sessionStorage), so a reload
/// connects those again and leaves out the ones the player logged out. A tab keeps at most
/// <see cref="CharacterSessionRegistry.Limit"/>.
/// </summary>
public sealed class ClientCharacters
{
	/// <summary>Where the tab keeps the account's connected characters: <c>{"account":…,"characters":[objid,…]}</c>.</summary>
	public const string RememberedKey = "client.connected";

	private readonly CharacterSessionRegistry _sessions;
	private readonly AccountAuthService _accountAuth;
	private readonly NavigationManager _navigation;
	private readonly IJSRuntime _js;
	private readonly ILogger<ClientCharacters> _logger;

	private Task? _restoring;

	/// <summary>The account whose remembered characters this page load has connected; another account restores its own.</summary>
	private string? _restoredFor;

	public ClientCharacters(CharacterSessionRegistry sessions, AccountAuthService accountAuth, NavigationManager navigation,
		IJSRuntime js, ILogger<ClientCharacters> logger)
	{
		_sessions = sessions;
		_accountAuth = accountAuth;
		_navigation = navigation;
		_js = js;
		_logger = logger;
		// A line heard in the background changes nothing it remembers.
		_sessions.SessionListChanged += Remember;
	}

	/// <summary>
	/// The characters the rail shows, in the account's order, without those the player unlisted: the first <see cref="CharacterSessionRegistry.Limit"/>.
	/// </summary>
	public IReadOnlyList<AccountAuthService.CharacterSummary> Shown =>
		_accountAuth.IsLoggedIn ? _accountAuth.ListedCharacters.Take(CharacterSessionRegistry.Limit).ToList() : [];

	/// <summary>Whether a shown character has no session yet, and the tab has room for one, so Connect all has work.</summary>
	public bool HasUnconnected => _accountAuth.IsLoggedIn && _sessions.CanOpen && Shown.Any(character =>
		TerminalIdentity.Of(_accountAuth.Username, character) is { } identity && _sessions.For(identity) is not CharacterSession);

	/// <summary>
	/// Connects again the characters this tab had connected before a reload, once per page load for each account that
	/// signs in. On a tab's first visit that is nobody: only the character in front connects. Until the account is signed
	/// in and the character it acts as is known, nothing is done and a later call tries again.
	/// </summary>
	public async Task RestoreAsync()
	{
		if (_restoredFor is not null && _restoredFor == _accountAuth.Username) return;

		_restoring ??= RestoreOnceAsync();
		try
		{
			await _restoring;
		}
		finally
		{
			_restoring = null;
		}
	}

	/// <summary>Connects <paramref name="character"/> beside the one in front, when it has no session yet.</summary>
	public async Task ConnectAsync(AccountAuthService.CharacterSummary character)
	{
		if (!await ReadyAsync()) return;
		await ConnectIfAbsentAsync(character);
	}

	/// <summary>Connects every shown character that has no session yet.</summary>
	public async Task ConnectAllAsync()
	{
		if (!await ReadyAsync()) return;
		foreach (var character in Shown) await ConnectIfAbsentAsync(character);
	}

	private async Task RestoreOnceAsync()
	{
		if (!await ReadyAsync()) return;
		_restoredFor = _accountAuth.Username;
		var remembered = await RememberedAsync();
		foreach (var character in Shown.Where(character => remembered.Contains(character.Objid)))
			await ConnectIfAbsentAsync(character);
	}

	/// <summary>Whether the account is signed in, its characters read and the character in front known.</summary>
	private async Task<bool> ReadyAsync()
	{
		await _accountAuth.InitAsync();
		// Nothing to connect for a visitor; a later sign-in in this tab asks again.
		if (!_accountAuth.IsLoggedIn) return false;
		if (_accountAuth.Characters.Count == 0 && await _accountAuth.GetCharactersAsync() is ApiFailure) return false;
		// The character in front connects through Play; until the tab knows which one that is, any could be it.
		return _accountAuth.ActiveCharacter?.Objid is string;
	}

	private async Task ConnectIfAbsentAsync(AccountAuthService.CharacterSummary character)
	{
		if (character.Objid == _accountAuth.ActiveCharacter?.Objid || !_sessions.CanOpen) return;
		if (TerminalIdentity.Of(_accountAuth.Username, character) is not { } identity) return;
		if (_sessions.For(identity) is CharacterSession) return;

		await ConnectAsync(character, identity);
	}

	private async Task ConnectAsync(AccountAuthService.CharacterSummary character, TerminalIdentity identity)
	{
		var session = _sessions.Open();
		try
		{
			if (await _accountAuth.GetOttForCharacterAsync(character) is not string ott)
			{
				await _sessions.CloseAsync(session);
				return;
			}

			// Signing out closes every background session; a token that arrives after that connects none.
			if (!_sessions.Sessions.Contains(session)) return;

			session.Terminal.ConnectedPlayerName = character.Name;
			await session.Terminal.ConnectWithOttAsync(TerminalEndpoint.Resolve(_navigation.BaseUri), ott, identity);
			// Closed while it connected: the character leaves the game again.
			if (!_sessions.Sessions.Contains(session)) await QuitAsync(session);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// The gateway may be down; the character stays on the rail, disconnected, as a dropped one does.
			_logger.LogWarning(ex, "Could not connect {Character} in the background", character.Name);
		}
	}

	private static async Task QuitAsync(CharacterSession session)
	{
		if (!session.Terminal.IsConnected) return;
		await session.Terminal.SendAsync("QUIT");
		await session.Terminal.DisconnectAsync();
	}

	private sealed record Remembered(string Account, IReadOnlyList<string> Characters);

	/// <summary>The characters this tab had connected for the account signed in now.</summary>
	private async Task<HashSet<string>> RememberedAsync()
	{
		try
		{
			if (await _js.GetItemAsync(BrowserStore.Session, RememberedKey) is { Length: > 0 } stored
				&& JsonSerializer.Deserialize<Remembered>(stored, JsonSerializerOptions.Web) is { } remembered
				&& remembered.Account == _accountAuth.Username)
				return remembered.Characters.ToHashSet(StringComparer.Ordinal);
		}
		catch (JsonException)
		{
			// Something else wrote the key: nothing is remembered.
		}

		return [];
	}

	private readonly HashSet<CharacterSession> _watched = [];

	/// <summary>
	/// Notes which characters are connected on this tab, on <c>/client</c> only: one that connects is remembered, one the
	/// player logs out or closes is forgotten. Leaving the page disconnects nothing first, so a reload connects the same
	/// ones again.
	/// </summary>
	private void Remember()
	{
		foreach (var session in _sessions.Sessions.Where(_watched.Add)) session.Terminal.ConnectionStateChanged += OnConnection;
		foreach (var gone in _watched.Except(_sessions.Sessions).ToList())
		{
			gone.Terminal.ConnectionStateChanged -= OnConnection;
			_watched.Remove(gone);
		}

		if (!_sessions.KeepsSessions || !_accountAuth.IsLoggedIn || _accountAuth.Username is not { } account) return;
		var connected = _sessions.Sessions
			.Where(session => session.Terminal.IsConnected)
			.Select(session => session.Identity?.Character)
			.OfType<string>()
			.Distinct(StringComparer.Ordinal)
			.ToList();
		_ = _js.SetItemAsync(BrowserStore.Session, RememberedKey,
			JsonSerializer.Serialize(new Remembered(account, connected), JsonSerializerOptions.Web)).AsTask();
	}

	private void OnConnection(bool _) => Remember();
}
