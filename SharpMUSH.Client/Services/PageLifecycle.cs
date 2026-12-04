using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// What the browser says about the page and the network: the page came back to the front (from another app, another
/// tab, a sleeping phone), and the network went or came back. A terminal checks its socket when the page returns and
/// waits for the network before reconnecting.
/// </summary>
public interface IPageLifecycle
{
	/// <summary>Whether the browser says it has a network. True when it cannot tell.</summary>
	bool Online { get; }

	/// <summary>
	/// Whether the page is in front. A hidden page's timers are slowed (to about once a minute) or stopped, so a
	/// terminal does not judge its socket from one: it asks when the page is back.
	/// </summary>
	bool Visible => true;

	/// <summary>The page is in front again after being hidden, frozen or kept in the back/forward cache.</summary>
	event Action? Returned;

	/// <summary><see cref="Online"/> changed.</summary>
	event Action? OnlineChanged;

	/// <summary>Starts listening, once; later calls do nothing. Nothing is heard before it.</summary>
	void Start();
}

/// <summary>The browser's page lifecycle, through <c>js/page-lifecycle.js</c>.</summary>
public sealed class PageLifecycle(IJSRuntime js, ILogger<PageLifecycle> logger) : IPageLifecycle, IDisposable
{
	private DotNetObjectReference<PageLifecycle>? _self;

	public bool Online { get; private set; } = true;

	public bool Visible { get; private set; } = true;

	/// <summary>What the script answers a start with.</summary>
	public sealed record PageState(bool Online, bool Visible);

	public event Action? Returned;

	public event Action? OnlineChanged;

	public void Start()
	{
		if (_self is not null) return;
		_self = DotNetObjectReference.Create(this);
		_ = StartAsync(_self);
	}

	private async Task StartAsync(DotNetObjectReference<PageLifecycle> self)
	{
		try
		{
			if (await js.InvokeAsync<PageState?>("SharpMUSH.PageLifecycle.start", self) is { } state)
			{
				Visible = state.Visible;
				SetOnline(state.Online);
			}
		}
		catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException)
		{
			// Without the script (a prerender, a test host) the page is taken to be always in front and online.
			logger.LogDebug(ex, "The page lifecycle script is not available");
		}
	}

	/// <summary>The page is in front again.</summary>
	[JSInvokable]
	public void PageReturned()
	{
		Visible = true;
		Returned?.Invoke();
	}

	/// <summary>The page went behind another, or was frozen.</summary>
	[JSInvokable]
	public void PageHidden() => Visible = false;

	/// <summary>The browser's network state changed.</summary>
	[JSInvokable]
	public void NetworkChanged(bool online) => SetOnline(online);

	private void SetOnline(bool online)
	{
		if (Online == online) return;
		Online = online;
		OnlineChanged?.Invoke();
	}

	public void Dispose() => _self?.Dispose();
}
