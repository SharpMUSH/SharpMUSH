using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services.Applications;

/// <summary>
/// Which application the HTTP work on this flow is for, so <see cref="ApplicationTrafficHandler"/> can log it under
/// that application. <see cref="Enter"/> sets it for the work awaited inside, the way a <c>using</c> scope does.
/// </summary>
/// <param name="App">The application's slug.</param>
/// <param name="PrivateKeys">
/// The keys of the fields the application marks <c>"private": true</c>, whose values the log masks. A task, because the
/// first data read starts beside the schema read that says which fields those are.
/// </param>
public sealed record ApplicationTraffic(string App, Task<IReadOnlyCollection<string>> PrivateKeys)
{
	private static readonly AsyncLocal<ApplicationTraffic?> Ambient = new();

	/// <summary>The application the running work is for, or null.</summary>
	public static ApplicationTraffic? Current => Ambient.Value;

	/// <summary>No field is private.</summary>
	public static readonly Task<IReadOnlyCollection<string>> NoPrivateKeys = Task.FromResult<IReadOnlyCollection<string>>([]);

	/// <summary>Traffic for <paramref name="app"/>, with no private fields known.</summary>
	public static ApplicationTraffic For(string app) => new(app, NoPrivateKeys);

	/// <summary>Until disposed, the HTTP work on this flow is <paramref name="traffic"/>'s. Null leaves it unattributed.</summary>
	public static IDisposable Enter(ApplicationTraffic? traffic)
	{
		var previous = Ambient.Value;
		Ambient.Value = traffic;
		return new Restore(previous);
	}

	private sealed class Restore(ApplicationTraffic? previous) : IDisposable
	{
		public void Dispose() => Ambient.Value = previous;
	}
}

/// <summary>One exchange the console shows, as a collapsed group headed by <see cref="Title"/>.</summary>
/// <param name="App">The application's slug.</param>
/// <param name="Channel"><c>http</c>, <c>play</c> or <c>bridge</c>.</param>
/// <param name="Direction"><c>out</c> (the portal sent it), <c>in</c> (the portal received it) or <c>drop</c> (not delivered).</param>
/// <param name="Title">The heading: what went where, and how it went.</param>
/// <param name="Sent">What the portal sent, as text (JSON is shown as an object).</param>
/// <param name="Received">What came back, as text (JSON is shown as an object).</param>
/// <param name="Note">A sentence on what happened, when the heading does not say it all.</param>
/// <param name="Trace">The softcode trace of the request, when the server sent one.</param>
/// <param name="TraceOutputs">
/// For each line of <paramref name="Trace"/>, how many characters at its end are the output it reports, which the
/// console colours; 0 for none.
/// </param>
/// <param name="TraceTruncated">Whether the trace filled up before the request ended.</param>
/// <param name="PrivateKeys">Fields whose values are masked wherever they appear in <paramref name="Sent"/> or <paramref name="Received"/>.</param>
/// <param name="Problem">Whether the exchange failed, so the console marks it.</param>
public sealed record AppTrafficEntry(
	string App,
	string Channel,
	string Direction,
	string Title,
	string? Sent = null,
	string? Received = null,
	string? Note = null,
	IReadOnlyList<string>? Trace = null,
	IReadOnlyList<int>? TraceOutputs = null,
	bool TraceTruncated = false,
	IReadOnlyCollection<string>? PrivateKeys = null,
	bool Problem = false);

/// <summary>
/// The browser console an application's traffic is logged to, and which applications this browser logs. The choice is
/// kept in this browser alone (<c>localStorage</c>), so turning it on affects nobody else.
/// </summary>
public interface IAppTrafficConsole
{
	/// <summary>Whether this browser logs <paramref name="app"/>'s traffic.</summary>
	bool IsOn(string app);

	/// <summary>Turns logging of <paramref name="app"/>'s traffic on or off in this browser.</summary>
	void Set(string app, bool on);

	/// <summary>Writes <paramref name="entry"/> to the console.</summary>
	void Write(AppTrafficEntry entry);

	/// <summary>Raised when the applications this browser logs change, from a page or from the console.</summary>
	event Action? Changed;
}

/// <summary>
/// <see cref="IAppTrafficConsole"/> through <c>js/app-traffic.js</c> (<c>SharpMUSH.appTraffic</c>), which also gives
/// anyone the same switch from the console: <c>SharpMUSH.appTraffic.on('chargen')</c>.
/// </summary>
public sealed class JsAppTrafficConsole : IAppTrafficConsole, IDisposable
{
	private readonly IJSRuntime _js;
	private DotNetObjectReference<JsAppTrafficConsole>? _listener;

	public JsAppTrafficConsole(IJSRuntime js) => _js = js;

	public event Action? Changed;

	public bool IsOn(string app)
	{
		Listen();
		try
		{
			return _js is IJSInProcessRuntime sync && sync.Invoke<bool>("SharpMUSH.appTraffic.isOn", app);
		}
		catch (JSException)
		{
			return false;
		}
	}

	public void Set(string app, bool on)
	{
		Listen();
		try
		{
			if (_js is IJSInProcessRuntime sync) sync.InvokeVoid(on ? "SharpMUSH.appTraffic.on" : "SharpMUSH.appTraffic.off", app);
		}
		catch (JSException)
		{
			// Storage refused: nothing is logged, which is what the switch shows on its next read.
		}

		Changed?.Invoke();
	}

	public void Write(AppTrafficEntry entry)
	{
		try
		{
			if (_js is IJSInProcessRuntime sync) sync.InvokeVoid("SharpMUSH.appTraffic.log", entry);
		}
		catch (JSException)
		{
			// A console that cannot be written to has nothing to show.
		}
	}

	/// <summary>Called by <c>app-traffic.js</c> when the console or another tab changed what is logged.</summary>
	[JSInvokable]
	public void AppTrafficChanged() => Changed?.Invoke();

	private void Listen()
	{
		if (_listener is not null || _js is not IJSInProcessRuntime sync) return;
		_listener = DotNetObjectReference.Create(this);
		try
		{
			sync.InvokeVoid("SharpMUSH.appTraffic.listen", _listener);
		}
		catch (JSException)
		{
			// Without the script nothing is logged; the switch still reads off.
		}
	}

	public void Dispose() => _listener?.Dispose();
}

/// <summary>A console that logs nothing: where no <see cref="IAppTrafficConsole"/> is registered.</summary>
public sealed class NoAppTraffic : IAppTrafficConsole
{
	public static readonly NoAppTraffic Instance = new();

	public bool IsOn(string app) => false;

	public void Set(string app, bool on)
	{
	}

	public void Write(AppTrafficEntry entry)
	{
	}

	public event Action? Changed
	{
		add { }
		remove { }
	}
}
