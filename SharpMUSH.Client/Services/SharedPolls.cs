using System.Net;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Reads the portal repeats for the acting character (an application's unread count, who is online), made once for
/// every tab of the browser that shows that character: the shared worker (<c>js/shared-polls.js</c>, run by
/// <c>js/terminal-share-worker.js</c>) reads the route on its timer and hands each answer to every tab watching it.
/// </summary>
public interface ISharedPolls
{
	/// <summary>
	/// Watches <paramref name="route"/> (relative to the API's address) for the acting character: read at once, then
	/// every <paramref name="every"/> (only when refreshed, when it is zero). <paramref name="read"/> hears each answer,
	/// the body read with <paramref name="parse"/>. Where the reads cannot be shared, the tab reads for itself with
	/// <paramref name="readHere"/>. Nothing is read while there is no acting character, and another character's answers
	/// are not heard: the watch starts again for the new one.
	/// </summary>
	ISharedPoll Watch<T>(string route, TimeSpan every, Func<string, ApiResult<T>> parse, Func<Task<ApiResult<T>>> readHere,
		Action<ApiResult<T>> read);
}

/// <summary>One route watched; disposing it stops the watch.</summary>
public interface ISharedPoll : IDisposable
{
	/// <summary>
	/// Reads the route now, for every tab watching it, unless an answer younger than <paramref name="within"/> is
	/// there: then this tab hears that one. A read already under way is not replaced: its answer is the one heard.
	/// Completes once this tab has heard the answer, or at once while nothing is watched.
	/// </summary>
	Task RefreshAsync(TimeSpan within = default);
}

/// <summary>
/// <see cref="ISharedPolls"/> where nothing is shared: each watch reads for itself, on a timer. A read slower than the
/// interval is left to finish rather than replaced.
/// </summary>
public sealed class LocalPolls(IAccountAuthState auth, TimeProvider? time = null) : ISharedPolls
{
	public ISharedPoll Watch<T>(string route, TimeSpan every, Func<string, ApiResult<T>> parse, Func<Task<ApiResult<T>>> readHere,
		Action<ApiResult<T>> read) =>
		new SharedPolls.Poll<T>(null, auth, time ?? TimeProvider.System, route, every, parse, readHere, read);
}

/// <summary>
/// <see cref="ISharedPolls"/> through the page script. Where the script is not there (a test host), each watch reads
/// for itself, as <see cref="LocalPolls"/> does.
/// </summary>
/// <remarks>
/// The script sends the tab's session token with the watch; the worker reads with the token of the tab that gave one
/// last. A 401 that reaches this tab is renewed once (<see cref="IAccountAuthState.RenewSessionAsync"/>) and read again
/// with the new token, so a session that rotated is not shown as a failure.
/// </remarks>
public sealed class SharedPolls(IJSRuntime js, IHttpClientFactory http, IAccountAuthState auth, TimeProvider? time = null)
	: ISharedPolls
{
	public ISharedPoll Watch<T>(string route, TimeSpan every, Func<string, ApiResult<T>> parse, Func<Task<ApiResult<T>>> readHere,
		Action<ApiResult<T>> read) =>
		new Poll<T>(new Script(js, http), auth, time ?? TimeProvider.System, route, every, parse, readHere, read);

	/// <summary>The page script, and the API's address the routes are under.</summary>
	internal sealed record Script(IJSRuntime Js, IHttpClientFactory Http)
	{
		public Uri BaseAddress => Http.CreateClient("api").BaseAddress ?? new Uri("http://localhost/");
	}

	/// <summary>A watch: through the script when there is one, else read here.</summary>
	internal sealed class Poll<T> : ISharedPoll
	{
		private readonly Script? _script;
		private readonly IAccountAuthState _auth;
		private readonly TimeProvider _time;
		private readonly string _route;
		private readonly TimeSpan _every;
		private readonly Func<string, ApiResult<T>> _parse;
		private readonly Func<Task<ApiResult<T>>> _readHere;
		private readonly Action<ApiResult<T>> _read;
		private DotNetObjectReference<Poll<T>>? _self;

		/// <summary>The script's watch, while there is one.</summary>
		private int _id;

		/// <summary>Counts watches started, so an answer to a watch given up is not heard.</summary>
		private long _watch;

		/// <summary>The token a 401 was renewed for already: it is renewed once.</summary>
		private string? _renewed;

		/// <summary>This tab reads for itself, on this timer when it has an interval.</summary>
		private bool _here;

		private ITimer? _timer;

		/// <summary>The read under way here.</summary>
		private Task? _reading;

		/// <summary>The script's watch is being set up: a refresh meanwhile waits for it.</summary>
		private Task? _starting;

		/// <summary>Refreshes waiting for the script's next answer.</summary>
		private readonly List<TaskCompletionSource> _waiting = [];

		private bool _disposed;

		public Poll(Script? script, IAccountAuthState auth, TimeProvider time, string route, TimeSpan every,
			Func<string, ApiResult<T>> parse, Func<Task<ApiResult<T>>> readHere, Action<ApiResult<T>> read)
		{
			(_script, _auth, _time, _route, _every, _parse, _readHere, _read) = (script, auth, time, route, every, parse, readHere, read);
			_auth.ActiveCharacterChanged += OnActingChanged;
			Start();
		}

		/// <summary>What the tabs of this browser share a read under: the server, the account and the character.</summary>
		private string? Key => _auth.ActiveCharacter is { } character && _auth.Username is { } account && _script is { } script
			? $"{script.BaseAddress}|{account}|{character.Objid}"
			: null;

		private void Start()
		{
			var watch = ++_watch;
			if (_auth.ActiveCharacter is null) return;
			if (Key is { } key) _starting = WatchAsync(watch, key);
			else ReadHere();
		}

		private async Task WatchAsync(long watch, string key)
		{
			_self ??= DotNetObjectReference.Create(this);
			int id;
			try
			{
				id = await _script!.Js.InvokeAsync<int>("SharpMUSH.SharedTerminal.watch", key,
					new Uri(_script.BaseAddress, _route).ToString(), (long)_every.TotalMilliseconds, _auth.AccountSessionToken, _self);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// No page script (a test host, a page still starting): this tab reads for itself.
				id = 0;
			}

			if (watch != _watch || _disposed)
			{
				if (id > 0) _ = CallAsync("SharpMUSH.SharedTerminal.unwatch", id);
				return;
			}

			_starting = null;
			if (id > 0) _id = id;
			else ReadHere();
		}

		/// <summary>An answer from the script: the HTTP status (0 when the server was not reached) and the body.</summary>
		[JSInvokable]
		public async Task Polled(int status, string? body)
		{
			if (_disposed || _here) return;
			var watch = _watch;
			if (status == (int)HttpStatusCode.Unauthorized && _auth.AccountSessionToken is { } token && token != _renewed)
			{
				_renewed = token;
				var renewed = await _auth.RenewSessionAsync(token);
				// Another character's watch started meanwhile: this refusal is not its answer.
				if (watch != _watch || _disposed) return;
				if (renewed is not null && _id > 0)
				{
					await CallAsync("SharpMUSH.SharedTerminal.refresh", _id, renewed, 0L);
					return;
				}
			}
			_read(status switch
			{
				0 => ApiFailure.Transport(new HttpRequestException("The server did not answer.")),
				>= 200 and < 300 => _parse(body ?? ""),
				_ => ApiFailure.FromStatus((HttpStatusCode)status, body)
			});
			Release();
		}

		public async Task RefreshAsync(TimeSpan within = default)
		{
			if (_disposed) return;
			if (_starting is { } starting) await starting;
			if (_here)
			{
				await ReadOnceAsync();
				return;
			}
			if (_id == 0) return;
			var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			_waiting.Add(heard);
			await CallAsync("SharpMUSH.SharedTerminal.refresh", _id, _auth.AccountSessionToken, (long)within.TotalMilliseconds);
			await heard.Task;
		}

		private void ReadHere()
		{
			_here = true;
			_ = ReadOnceAsync();
			if (_every > TimeSpan.Zero) _timer = _time.CreateTimer(_ => _ = ReadOnceAsync(), null, _every, _every);
		}

		private Task ReadOnceAsync()
		{
			if (_disposed || !_here) return Task.CompletedTask;
			if (_reading is { IsCompleted: false } reading) return reading;
			return _reading = ReadAsync(_watch);
		}

		private async Task ReadAsync(long watch)
		{
			var answer = await _readHere();
			if (watch == _watch && !_disposed) _read(answer);
		}

		/// <summary>Another character's answers are another watch's.</summary>
		private void OnActingChanged()
		{
			Stop();
			Start();
		}

		private void Stop()
		{
			_watch++;
			_timer?.Dispose();
			_timer = null;
			_here = false;
			_reading = null;
			_starting = null;
			if (_id > 0) _ = CallAsync("SharpMUSH.SharedTerminal.unwatch", _id);
			_id = 0;
			Release();
		}

		/// <summary>The refreshes waiting have their answer, or will get none.</summary>
		private void Release()
		{
			var waiting = _waiting.ToArray();
			_waiting.Clear();
			foreach (var refresh in waiting) refresh.TrySetResult();
		}

		private async Task CallAsync(string identifier, params object?[] args)
		{
			if (_script is null) return;
			try
			{
				await _script.Js.InvokeVoidAsync(identifier, args);
			}
			catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
			{
				// The page is going; so are its watches.
			}
		}

		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;
			_auth.ActiveCharacterChanged -= OnActingChanged;
			Stop();
			_self?.Dispose();
		}
	}
}
