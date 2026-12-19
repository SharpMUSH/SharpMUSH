using System.Security.Claims;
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
/// Pull, as the portal's web content is: the counts are read when the acting character changes, when the portal
/// moves to an application's page (reading there changes them), and every <see cref="RefreshEvery"/> while a
/// character is active. An application whose route fails keeps no count rather than a wrong one.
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
	private readonly ITimer _timer;

	/// <summary>Only the latest read may write: reads land in any order.</summary>
	private long _ticket;

	/// <summary>Reads started and not yet finished; a timer tick waits for them rather than replacing them.</summary>
	private int _reading;

	private Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);

	public AppUnreadCounts(ApplicationRegistryClient registry, SchemaAppService schema, IAccountAuthState auth,
		AuthenticationStateProvider? authState = null, NavigationManager? nav = null, TimeProvider? time = null)
	{
		(_registry, _schema, _auth, _authState, _nav) = (registry, schema, auth, authState, nav);
		_auth.ActiveCharacterChanged += OnActingChanged;
		// Signing in or out, or a role change, changes which applications the viewer may open.
		if (_authState is not null) _authState.AuthenticationStateChanged += OnAuthenticationChanged;
		if (_nav is not null) _nav.LocationChanged += OnLocationChanged;
		_timer = (time ?? TimeProvider.System).CreateTimer(_ => OnTick(), null, RefreshEvery, RefreshEvery);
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

	/// <summary>Reads every count again.</summary>
	public async Task RefreshAsync()
	{
		var ticket = ++_ticket;
		if (_auth.ActiveCharacter is null)
		{
			Set([], new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
			return;
		}

		_reading++;
		try
		{
			await ReadAsync(ticket);
		}
		finally
		{
			_reading--;
		}
	}

	private async Task ReadAsync(long ticket)
	{
		var user = _authState is null ? null : (await _authState.GetAuthenticationStateAsync()).User;
		var apps = (await _registry.ListAsync())
			.Where(a => a.KindEnum == Library.Models.Portal.Applications.ApplicationKind.Page)
			.Where(a => !string.IsNullOrWhiteSpace(a.UnreadUrl) && a.Admits(user))
			.OrderBy(a => a.Order).ThenBy(a => a.DisplayName, StringComparer.CurrentCulture)
			.ToList();
		var reads = await Task.WhenAll(apps.Select(async a =>
			(a.Slug, Read: await _schema.GetUnreadAsync(a.UnreadUrl!, ApplicationTraffic.For(a.Slug)))));
		if (ticket != _ticket) return;

		var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var (slug, read) in reads)
			if (read is AppUnread { Count: >= 0 } unread) counts[slug] = unread.Count;
		Set(apps, counts);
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
	/// A read slower than <see cref="RefreshEvery"/> is left to finish: a tick that replaced it would discard every
	/// read and no count would ever show.
	/// </summary>
	private void OnTick()
	{
		if (_reading == 0) _ = RefreshAsync();
	}

	/// <summary>
	/// Another character's counts are not this one's: they go at once, so the new character's first counts are a
	/// starting point rather than a rise.
	/// </summary>
	private void OnActingChanged()
	{
		Set(Applications, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
		_ = RefreshAsync();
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
		_timer.Dispose();
	}
}
