using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Which characters this tab plays, told to the browser's other tabs, and whether another tab plays a character
/// (<c>js/tab-presence.js</c>). Play asks before it connects a character on its own, so a second tab says the
/// character is already playing elsewhere instead of opening another connection unasked.
/// </summary>
/// <remarks>
/// Built when Play first opens in the tab and kept for the tab: it follows every session in
/// <see cref="CharacterSessionRegistry"/>, so a character stays reported while the player reads another page.
/// Only tabs of this browser are known; another browser or computer is not.
/// </remarks>
public sealed class TabPresence : IDisposable
{
	private readonly CharacterSessionRegistry _sessions;
	private readonly IJSRuntime _js;
	private readonly Dictionary<CharacterSession, Action<bool>> _watched = [];
	private string[] _told = [];

	public TabPresence(CharacterSessionRegistry sessions, IJSRuntime js)
	{
		_sessions = sessions;
		_js = js;
		_sessions.Changed += Follow;
		Follow();
	}

	/// <summary>The character ids this tab plays now: its connected sessions'.</summary>
	public IReadOnlyList<string> Playing => _sessions.Sessions
		.Where(session => session.Terminal.IsConnected)
		.Select(session => session.Identity?.Character)
		.OfType<string>()
		.Distinct(StringComparer.Ordinal)
		.Order(StringComparer.Ordinal)
		.ToArray();

	/// <summary>Whether another tab of this browser plays the character with id <paramref name="character"/>.</summary>
	public async Task<bool> ElsewhereAsync(string character)
	{
		try
		{
			return await _js.InvokeAsync<bool>("SharpMUSH.TabPresence.elsewhere", character);
		}
		catch (JSException)
		{
			return false;
		}
		catch (InvalidOperationException)
		{
			// Prerendering, or the page is going: no other tab can be asked.
			return false;
		}
	}

	private void Follow()
	{
		foreach (var session in _sessions.Sessions.Where(session => !_watched.ContainsKey(session)))
		{
			Action<bool> changed = _ => Tell();
			_watched[session] = changed;
			session.Terminal.ConnectionStateChanged += changed;
		}

		foreach (var gone in _watched.Keys.Except(_sessions.Sessions).ToArray())
		{
			gone.Terminal.ConnectionStateChanged -= _watched[gone];
			_watched.Remove(gone);
		}

		Tell();
	}

	private void Tell()
	{
		var playing = Playing.ToArray();
		if (playing.SequenceEqual(_told, StringComparer.Ordinal)) return;
		_told = playing;
		_ = SetAsync(playing);
	}

	private async Task SetAsync(string[] playing)
	{
		try
		{
			await _js.InvokeVoidAsync("SharpMUSH.TabPresence.set", [playing]);
		}
		catch (JSException)
		{
			// No presence script: no other tab learns of this one, which is how a lone tab behaves.
		}
		catch (InvalidOperationException)
		{
		}
	}

	public void Dispose()
	{
		_sessions.Changed -= Follow;
		foreach (var (session, changed) in _watched) session.Terminal.ConnectionStateChanged -= changed;
		_watched.Clear();
	}
}
