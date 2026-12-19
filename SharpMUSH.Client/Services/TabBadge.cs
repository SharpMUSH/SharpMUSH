using System.Text.Json;
using Microsoft.JSInterop;
using SharpMUSH.Library.Models.Portal.Navigation;
using SharpMUSH.Client.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>The sources the tab's unread count can hold, by the key <see cref="PlayPreferences.BadgeSources"/> stores.</summary>
public static class TabBadgeSources
{
	/// <summary>Pages that arrive in the terminal.</summary>
	public const string Pages = "pages";

	/// <summary>Channel lines that arrive in the terminal.</summary>
	public const string Channels = "channels";

	/// <summary>Mail that arrives in the inbox (<see cref="MailWatch"/>).</summary>
	public const string Mail = "mail";

	/// <summary>An application's unread count (its <c>unread_url</c>, read by <see cref="AppUnreadCounts"/>).</summary>
	public static string App(string slug) => NavKeys.App(slug);

	/// <summary>Whether <paramref name="source"/> counts before the player says: everything but channel lines.</summary>
	public static bool CountsByDefault(string source) => source != Channels;
}

/// <summary>
/// The player's unread mark on the browser tab, as it stands: whether what arrives while the tab is out of sight
/// marks it, and which sources the count holds (<see cref="TabBadgeSources"/>).
/// </summary>
/// <param name="On">Off, the tab is never marked.</param>
/// <param name="Sources">The switches the player set, by source; a source left out keeps its default.</param>
public sealed record TabBadgeSettings(bool On, IReadOnlyDictionary<string, bool> Sources)
{
	/// <summary>Play's defaults: on, with every source at its default.</summary>
	public static TabBadgeSettings Default { get; } = new(true, new Dictionary<string, bool>());

	/// <summary>Whether something new from <paramref name="source"/> adds to the count, rather than only showing the dot.</summary>
	public bool Counts(string source) => Sources.TryGetValue(source, out var on) ? on : TabBadgeSources.CountsByDefault(source);

	/// <summary>Whether a new line of <paramref name="comm"/>'s kind adds to the count; other lines only show the dot.</summary>
	public bool Counts(TerminalLineComm comm) => comm switch
	{
		TerminalLineComm.Page => Counts(TabBadgeSources.Pages),
		TerminalLineComm.Channel => Counts(TabBadgeSources.Channels),
		_ => false
	};

	/// <summary>The switches with <paramref name="source"/> set to <paramref name="on"/>, as <see cref="PlayPreferences.BadgeSources"/> stores them.</summary>
	public JsonElement With(string source, bool on)
	{
		var sources = new Dictionary<string, bool>(Sources, StringComparer.Ordinal) { [source] = on };
		return JsonSerializer.SerializeToElement(sources);
	}

	/// <summary>The switches <paramref name="stored"/> holds; anything that is not a source's true or false is left out.</summary>
	public static IReadOnlyDictionary<string, bool> Parse(JsonElement? stored)
	{
		var sources = new Dictionary<string, bool>(StringComparer.Ordinal);
		if (stored is not { ValueKind: JsonValueKind.Object } value) return sources;
		foreach (var property in value.EnumerateObject()
			.Where(p => p.Name.Length > 0 && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False))
			sources[property.Name] = property.Value.GetBoolean();
		return sources;
	}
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
/// is back in front.
/// </summary>
/// <remarks>
/// <para>Pages and channel lines mark it as they arrive (<see cref="Note"/>). Mail and each application that keeps an
/// unread count mark it by how far their count rose: a count that falls (the player read something, here or elsewhere)
/// only sets where the next rise is measured from. A count that rises while the tab is in front is not marked.</para>
/// <para>The settings are read from the Play settings kept on the account (<see cref="PlaySettings"/>, the
/// <see cref="PlayPreferences.Badge"/> keys), and read again whenever one of them changes, here or on another device.
/// Until they are read, a line is held and a rise only moves the baseline.</para>
/// </remarks>
public sealed class TabBadge : ITabBadge, IDisposable
{
	private readonly IJSRuntime _js;
	private readonly PlaySettings _settings;
	private readonly MailWatch? _mail;
	private readonly AppUnreadCounts? _apps;

	/// <summary>Each counted source's count when it was last read, by source key.</summary>
	private readonly Dictionary<string, int> _seen = new(StringComparer.Ordinal);

	public TabBadge(IJSRuntime js, PlaySettings settings, MailWatch? mail = null, AppUnreadCounts? apps = null)
	{
		(_js, _settings, _mail, _apps) = (js, settings, mail, apps);
		_settings.Changed += OnSettingChanged;
		if (_mail is not null) _mail.Changed += OnCountsChanged;
		if (_apps is not null) _apps.Changed += OnCountsChanged;
		Current = Read(settings);
		Measure(mark: false);
	}

	public TabBadgeSettings Current { get; private set; }

	/// <summary>The settings changed.</summary>
	public event Action? Changed;

	public void Dispose()
	{
		_settings.Changed -= OnSettingChanged;
		if (_mail is not null) _mail.Changed -= OnCountsChanged;
		if (_apps is not null) _apps.Changed -= OnCountsChanged;
	}

	public void Note(TerminalLineComm comm)
	{
		if (!_settings.Loaded)
		{
			Defer(comm);
			return;
		}
		if (Current is not { On: true } settings) return;
		_ = CallAsync("SharpMUSH.TabBadge.note", settings.Counts(comm), 1);
	}

	/// <summary>Lines that arrived before the settings were read, by kind: marked once they are, by what they say.</summary>
	private readonly Dictionary<TerminalLineComm, int> _deferred = [];

	/// <summary>How many reads held lines wait through while accounts keep changing, before they are marked by what is known.</summary>
	private const int MaxReadsWhileHeld = 4;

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
			// A read can finish for the account signed in before: then the lines are another account's, and its
			// settings are read in turn. A read already done for the account signed in now returns at once.
			var read = _settings.LoadAsync();
			for (var reads = 0; !read.IsCompleted && reads < MaxReadsWhileHeld; reads++)
			{
				await read;
				read = _settings.LoadAsync();
			}
			await read;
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

	private void OnCountsChanged() => Measure(mark: true);

	/// <summary>
	/// Reads every counted source again, and with <paramref name="mark"/> marks the tab for each that rose. A source
	/// that has no count now (no character, a route that failed) is forgotten, so its next count starts afresh.
	/// </summary>
	private void Measure(bool mark)
	{
		var now = new Dictionary<string, int>(StringComparer.Ordinal);
		if (_mail?.InboxUnread is int mail) now[TabBadgeSources.Mail] = mail;
		if (_apps is { } apps)
			foreach (var (slug, count) in apps.Applications.Select(app => (app.Slug, Count: apps.Count(app.Slug)))
				.Where(app => app.Count.HasValue))
				now[TabBadgeSources.App(slug)] = count.GetValueOrDefault();

		var marking = mark && _settings.Loaded && Current.On;
		foreach (var (source, count) in now)
		{
			if (marking && _seen.TryGetValue(source, out var was) && count > was)
				_ = CallAsync("SharpMUSH.TabBadge.note", Current.Counts(source), count - was);
			_seen[source] = count;
		}
		foreach (var gone in _seen.Keys.Where(source => !now.ContainsKey(source)).ToList()) _seen.Remove(gone);
	}

	private void OnSettingChanged(string key)
	{
		if (key != PlayPreferences.Badge && key != PlayPreferences.BadgeSources) return;
		Current = Read(_settings);
		// Turned off, a mark already shown goes at once rather than when the player comes back.
		if (!Current.On) _ = CallAsync("SharpMUSH.TabBadge.clear");
		Changed?.Invoke();
	}

	/// <summary>The settings as <paramref name="settings"/> holds them; a value that is not one of its kind reads as the default.</summary>
	public static TabBadgeSettings Read(PlaySettings settings) => new(
		settings.Get(PlayPreferences.Badge, TabBadgeSettings.Default.On),
		TabBadgeSettings.Parse(settings.Get<JsonElement?>(PlayPreferences.BadgeSources, null)));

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
