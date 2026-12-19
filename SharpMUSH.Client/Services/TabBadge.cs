using Microsoft.JSInterop;
using SharpMUSH.Client.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>Which new lines the tab's unread count holds; the rest only show the dot.</summary>
public enum TabBadgeCount
{
	Pages,
	PagesAndChannels,
	All,
	None
}

/// <summary>
/// The player's unread mark on the browser tab, as it stands: whether lines that arrive while the tab is out of sight
/// mark it, and which of them the count holds.
/// </summary>
/// <param name="On">Off, the tab is never marked.</param>
/// <param name="Count">Which new lines the count holds.</param>
public sealed record TabBadgeSettings(bool On, TabBadgeCount Count)
{
	/// <summary>Play's defaults: on, counting pages.</summary>
	public static TabBadgeSettings Default { get; } = new(true, TabBadgeCount.Pages);

	/// <summary>Whether a new line of <paramref name="comm"/>'s kind adds to the count, rather than only showing the dot.</summary>
	public bool Counts(TerminalLineComm comm) => Count switch
	{
		TabBadgeCount.All => true,
		TabBadgeCount.PagesAndChannels => comm is TerminalLineComm.Page or TerminalLineComm.Channel,
		TabBadgeCount.Pages => comm == TerminalLineComm.Page,
		_ => false
	};

	/// <summary>The stored value of <paramref name="count"/>, one of <see cref="PlayPreferences.BadgeCounts"/>.</summary>
	public static string Stored(TabBadgeCount count) => count switch
	{
		TabBadgeCount.PagesAndChannels => "pages_channels",
		TabBadgeCount.All => "all",
		TabBadgeCount.None => "none",
		_ => "pages"
	};

	/// <summary><paramref name="stored"/> as a count, matched without case; the default when it names none.</summary>
	public static TabBadgeCount Parse(string? stored) => stored?.Trim().ToLowerInvariant() switch
	{
		"pages" => TabBadgeCount.Pages,
		"pages_channels" => TabBadgeCount.PagesAndChannels,
		"all" => TabBadgeCount.All,
		"none" => TabBadgeCount.None,
		_ => Default.Count
	};
}

/// <summary>Where <see cref="TerminalHighlights"/> marks the tab for a new line.</summary>
public interface ITabBadge
{
	TabBadgeSettings Current { get; }

	/// <summary>
	/// A new line of <paramref name="comm"/>'s kind arrived: marks the tab, adding to its count when the settings count
	/// that kind, unless the tab is in front.
	/// </summary>
	void Note(TerminalLineComm comm);
}

/// <summary>
/// The unread mark on the browser tab, through <c>js/tab-badge.js</c>: a dot on the tab's icon, a count (or a dot) in
/// front of its title, and the installed app's icon badge where the browser has one. The script clears it once the tab
/// is back in front. The settings are read from the Play settings kept on the account (<see cref="PlaySettings"/>, the
/// <see cref="PlayPreferences.Badge"/> keys), and read again whenever one of them changes, here or on another device.
/// </summary>
public sealed class TabBadge : ITabBadge, IDisposable
{
	private readonly IJSRuntime _js;
	private readonly PlaySettings _settings;

	public TabBadge(IJSRuntime js, PlaySettings settings)
	{
		_js = js;
		_settings = settings;
		_settings.Changed += OnSettingChanged;
		Current = Read(settings);
	}

	public TabBadgeSettings Current { get; private set; }

	/// <summary>The settings changed.</summary>
	public event Action? Changed;

	public void Dispose() => _settings.Changed -= OnSettingChanged;

	public void Note(TerminalLineComm comm)
	{
		if (!_settings.Loaded)
		{
			Defer(comm);
			return;
		}
		if (Current is not { On: true } settings) return;
		_ = CallAsync("SharpMUSH.TabBadge.note", settings.Counts(comm));
	}

	/// <summary>Lines that arrived before the settings were read, by kind: marked once they are, by what they say.</summary>
	private readonly Dictionary<TerminalLineComm, int> _deferred = [];

	private void Defer(TerminalLineComm comm)
	{
		var first = _deferred.Count == 0;
		_deferred[comm] = _deferred.GetValueOrDefault(comm) + 1;
		if (first) _ = MarkDeferredAsync();
	}

	/// <summary>
	/// Reads the settings, then marks the tab for the lines held meanwhile. A read that fails marks nothing: the
	/// fallback is not the player's choice.
	/// </summary>
	private async Task MarkDeferredAsync()
	{
		KeyValuePair<TerminalLineComm, int>[] held;
		try
		{
			await _settings.LoadAsync();
		}
		catch (JSException)
		{
			// The browser would not give up what it keeps for Play: without the player's settings the tab stays as it is.
		}
		finally
		{
			held = _deferred.ToArray();
			_deferred.Clear();
		}
		if (!_settings.Loaded) return;
		Current = Read(_settings);
		foreach (var (comm, lines) in held)
			for (var i = 0; i < lines; i++)
				Note(comm);
	}

	private void OnSettingChanged(string key)
	{
		if (key != PlayPreferences.Badge && key != PlayPreferences.BadgeCount) return;
		Current = Read(_settings);
		// Turned off, a mark already shown goes at once rather than when the player comes back.
		if (!Current.On) _ = CallAsync("SharpMUSH.TabBadge.clear");
		Changed?.Invoke();
	}

	/// <summary>The settings as <paramref name="settings"/> holds them; a value that is not one of its kind reads as the default.</summary>
	public static TabBadgeSettings Read(PlaySettings settings) => new(
		settings.Get(PlayPreferences.Badge, TabBadgeSettings.Default.On),
		TabBadgeSettings.Parse(settings.Get<string?>(PlayPreferences.BadgeCount, null)));

	private async Task CallAsync(string identifier, params object?[] args)
	{
		try
		{
			await _js.InvokeVoidAsync(identifier, args);
		}
		catch (JSException)
		{
			// A browser that will not change the tab's icon or title leaves it as it was; the lines are still there.
		}
	}
}
