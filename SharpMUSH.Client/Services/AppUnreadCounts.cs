using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Services.Applications;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The unread count of every page application the viewer may open that keeps one (its <c>unread_url</c>), as the
/// nav shows beside the application and the browser tab's unread mark counts.
/// </summary>
/// <remarks>
/// Pull, as the portal's web content is: each application's count is watched (<see cref="ISharedPolls"/>), read every
/// <see cref="RefreshEvery"/> once for every tab showing the character, and read again when the acting character
/// changes and when the portal moves to an application's page (reading there changes them). An application whose
/// route fails keeps no count rather than a wrong one.
/// </remarks>
public sealed class AppUnreadCounts : IDisposable
{
	/// <summary>How often the counts are read again while a character is active.</summary>
	public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);

	private readonly ApplicationRegistryClient _registry;
	private readonly SchemaAppService _schema;
	private readonly IAccountAuthState _auth;
	private readonly AuthenticationStateProvider? _authState;
	private readonly NavigationManager? _nav;
	private readonly ISharedPolls _polls;

	/// <summary>Only the latest list may write: lists land in any order.</summary>
	private long _ticket;

	/// <summary>Each application's watch, by slug, with the route it watches.</summary>
	private readonly Dictionary<string, (string Url, ISharedPoll Poll)> _watched = new(StringComparer.OrdinalIgnoreCase);

	private Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The applications watched now, by slug.</summary>
	private HashSet<string> _live = new(StringComparer.OrdinalIgnoreCase);

	public AppUnreadCounts(ApplicationRegistryClient registry, SchemaAppService schema, IAccountAuthState auth,
		AuthenticationStateProvider? authState = null, NavigationManager? nav = null, TimeProvider? time = null,
		ISharedPolls? polls = null)
	{
		(_registry, _schema, _auth, _authState, _nav) = (registry, schema, auth, authState, nav);
		_polls = polls ?? new LocalPolls(auth, time);
		_auth.ActiveCharacterChanged += OnActingChanged;
		// Signing in or out, or a role change, changes which applications the viewer may open.
		if (_authState is not null) _authState.AuthenticationStateChanged += OnAuthenticationChanged;
		if (_nav is not null) _nav.LocationChanged += OnLocationChanged;
		if (_auth.ActiveCharacter is not null) _ = RefreshAsync();
	}

	/// <summary>The applications that keep a count and the viewer may open, in nav order.</summary>
	public IReadOnlyList<PortalApplication> Applications { get; private set; } = [];

	/// <summary>
	/// <paramref name="slug"/>'s unread count, or null while there is no character, the count has not been read, or
	/// the application keeps none.
	/// </summary>
	public int? Count(string slug) => _counts.TryGetValue(slug, out var count) ? count : null;

	/// <summary>Raised when <see cref="Applications"/> or a count changes.</summary>
	public event Action? Changed;

	/// <summary>Reads the list of applications and every count again; completes once each count is heard.</summary>
	public Task RefreshAsync() => SyncAsync(readAgain: true);

	/// <param name="readAgain">The counts already watched are read again; else only new watches read.</param>
	private async Task SyncAsync(bool readAgain)
	{
		var ticket = ++_ticket;
		if (_auth.ActiveCharacter is null)
		{
			Watch([]);
			Set([], new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
			return;
		}

		var user = _authState is null ? null : (await _authState.GetAuthenticationStateAsync()).User;
		var apps = (await _registry.ListAsync())
			.Where(a => a.KindEnum == Library.Models.Portal.Applications.ApplicationKind.Page)
			.Where(a => !string.IsNullOrWhiteSpace(a.UnreadUrl) && a.Admits(user))
			.OrderBy(a => a.Order).ThenBy(a => a.DisplayName, StringComparer.CurrentCulture)
			.ToList();
		if (ticket != _ticket) return;

		var fresh = Watch(apps);
		Set(apps, new Dictionary<string, int>(_counts.Where(c => _live.Contains(c.Key)), StringComparer.OrdinalIgnoreCase));
		// A watch just made reads at once (or takes another tab's answer from this minute); the others read again now.
		await Task.WhenAll(_watched.Where(w => readAgain || fresh.Contains(w.Key))
			.Select(w => w.Value.Poll.RefreshAsync(fresh.Contains(w.Key) ? RefreshEvery : TimeSpan.Zero)));
	}

	/// <summary>Watches each application's route, and stops watching the ones gone. Answers the slugs newly watched.</summary>
	private HashSet<string> Watch(IReadOnlyList<PortalApplication> apps)
	{
		var wanted = apps.ToDictionary(a => a.Slug, a => a.UnreadUrl!, StringComparer.OrdinalIgnoreCase);
		foreach (var (slug, watched) in _watched.ToList())
		{
			if (wanted.TryGetValue(slug, out var url) && url == watched.Url) continue;
			watched.Poll.Dispose();
			_watched.Remove(slug);
		}

		var fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		_live = wanted.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var app in apps.Where(a => !_watched.ContainsKey(a.Slug)).ToList())
		{
			var slug = app.Slug;
			fresh.Add(slug);
			// A watch may hear its first answer before it is stored.
			_watched[slug] = (app.UnreadUrl!, _polls.Watch(app.UnreadUrl!, RefreshEvery, Parse,
				() => _schema.GetUnreadAsync(app.UnreadUrl!, ApplicationTraffic.For(slug)), read => OnRead(slug, read)));
		}
		return fresh;
	}

	private static ApiResult<AppUnread> Parse(string body)
	{
		try
		{
			return JsonSerializer.Deserialize<AppUnread>(body, SchemaJson.Options) is AppUnread unread
				? unread
				: new ApiFailure(ApiFailureKind.Unexpected, "The unread route returned nothing.");
		}
		catch (JsonException ex)
		{
			return ApiFailure.Malformed(ex);
		}
	}

	private void OnRead(string slug, ApiResult<AppUnread> read)
	{
		if (!_live.Contains(slug)) return;
		var counts = new Dictionary<string, int>(_counts, StringComparer.OrdinalIgnoreCase);
		if (read is AppUnread { Count: >= 0 } unread) counts[slug] = unread.Count;
		else counts.Remove(slug);
		Set(Applications, counts);
	}

	private void Set(IReadOnlyList<PortalApplication> apps, Dictionary<string, int> counts)
	{
		var same = apps.Select(a => a.Slug).SequenceEqual(Applications.Select(a => a.Slug), StringComparer.OrdinalIgnoreCase)
			&& counts.Count == _counts.Count && counts.All(c => _counts.TryGetValue(c.Key, out var was) && was == c.Value);
		Applications = apps;
		_counts = counts;
		if (!same) Changed?.Invoke();
	}

	/// <summary>
	/// Another character's counts are not this one's: they go at once, so the new character's first counts are a
	/// starting point rather than a rise. The watches start again for the new character on their own; the list of
	/// applications is read again, since another character may open others.
	/// </summary>
	private void OnActingChanged()
	{
		Set(Applications, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
		_ = SyncAsync(readAgain: false);
	}

	private void OnAuthenticationChanged(Task<AuthenticationState> state) => _ = RefreshAsync();

	private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
	{
		if (_nav is not null && _nav.ToBaseRelativePath(e.Location).StartsWith("apps/", StringComparison.OrdinalIgnoreCase))
			_ = RefreshAsync();
	}

	public void Dispose()
	{
		_auth.ActiveCharacterChanged -= OnActingChanged;
		if (_authState is not null) _authState.AuthenticationStateChanged -= OnAuthenticationChanged;
		if (_nav is not null) _nav.LocationChanged -= OnLocationChanged;
		Watch([]);
	}
}
