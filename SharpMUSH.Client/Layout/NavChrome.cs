using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Navigation;

namespace SharpMUSH.Client.Layout;

/// <summary>
/// What every site menu other than the rail reads (the Masthead and Console bars, the Codex contents, the site
/// footer): the game's navigation for this viewer (<see cref="PortalNavigation"/>), the Build &amp; manage entries
/// they may open, the game's name and the page shown. Each follows a sign-in, a saved navigation, a newer server
/// answer and a page change, as the rail does.
/// </summary>
public abstract class NavChrome : ComponentBase, IDisposable
{
	[Inject] protected NavigationManager Nav { get; set; } = null!;
	[Inject] protected PortalNavigation Navigation { get; set; } = null!;
	[Inject] protected ServerInfoService ServerInfo { get; set; } = null!;
	[Inject] protected IAuthorizationService Authorization { get; set; } = null!;
	[Inject] protected ApplicationRegistryClient Registry { get; set; } = null!;
	[Inject] protected ITerminalService Terminal { get; set; } = null!;

	[CascadingParameter] private Task<AuthenticationState>? AuthState { get; set; }

	/// <summary>The game's navigation groups for this viewer.</summary>
	protected ResolvedNav Menu { get; private set; } = ResolvedNav.Empty;

	/// <summary>The Build &amp; manage pages this viewer may open; empty hides the entry.</summary>
	protected IReadOnlyList<BuildNavCatalog.Entry> Build { get; private set; } = [];

	/// <summary>The game's name.</summary>
	protected string GameName { get; private set; } = "SharpMUSH";

	/// <summary>The page shown, an absolute path with no trailing slash ("/" for Home).</summary>
	protected string CurrentPath { get; private set; } = "/";

	private IReadOnlyList<PortalApplication> _buildApps = [];
	private Task<AuthenticationState>? _loadedFor;
	private bool _loaded;
	private int _load;

	protected bool IsHome => CurrentPath == "/";

	protected bool IsUnder(string prefix) =>
		CurrentPath.Equals(prefix, StringComparison.OrdinalIgnoreCase)
		|| CurrentPath.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);

	/// <summary>The Build &amp; manage section: its catalogue pages and its applications.</summary>
	protected bool IsBuildSection =>
		IsUnder("/admin") || IsUnder("/softcode") || IsUnder("/build") || _buildApps.Any(a => IsUnder($"/apps/{a.Slug}"));

	protected override void OnInitialized()
	{
		ServerInfo.Changed += OnServerInfoChanged;
		Navigation.Changed += OnNavigationChanged;
		Terminal.ConnectionStateChanged += OnConnectionChanged;
		Nav.LocationChanged += OnLocationChanged;
		Locate();
	}

	protected override async Task OnInitializedAsync() => GameName = await ServerInfo.GameNameAsync();

	protected override async Task OnParametersSetAsync()
	{
		// A sign-in or sign-out cascades a new AuthState; a parent re-render passes the same one.
		if (_loaded && ReferenceEquals(AuthState, _loadedFor)) return;
		(_loadedFor, _loaded) = (AuthState, true);
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		// A load that a newer one overtook keeps nothing: its lists are for the viewer before.
		var load = ++_load;
		var user = AuthState is null ? new ClaimsPrincipal() : (await AuthState).User;
		var menu = await Navigation.ResolveAsync(user);
		var build = await BuildNavCatalog.VisibleAsync(Authorization, user, ServerInfo);
		var apps = await Registry.ListAsync();
		if (load != _load) return;
		Menu = menu;
		Build = build;
		_buildApps = [.. PortalNavSections.AppsForSection(apps, user, "Build"), .. PortalNavSections.AppsForSection(apps, user, "Manage")];
	}

	private void Locate()
	{
		var path = new Uri(Nav.Uri).AbsolutePath.TrimEnd('/');
		CurrentPath = path.Length == 0 ? "/" : path;
	}

	/// <summary>A new page: the chrome lights its link, and a menu that was open closes.</summary>
	protected virtual void OnPageChanged() { }

	private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => InvokeAsync(() =>
	{
		Locate();
		OnPageChanged();
		StateHasChanged();
	});

	private void OnConnectionChanged(bool connected) => _ = InvokeAsync(ReloadAsync);

	private void OnNavigationChanged() => _ = InvokeAsync(ReloadAsync);

	private void OnServerInfoChanged() => _ = InvokeAsync(async () =>
	{
		GameName = await ServerInfo.GameNameAsync();
		await ReloadAsync();
	});

	private async Task ReloadAsync()
	{
		await LoadAsync();
		StateHasChanged();
	}

	public virtual void Dispose()
	{
		ServerInfo.Changed -= OnServerInfoChanged;
		Navigation.Changed -= OnNavigationChanged;
		Terminal.ConnectionStateChanged -= OnConnectionChanged;
		Nav.LocationChanged -= OnLocationChanged;
		GC.SuppressFinalize(this);
	}
}
