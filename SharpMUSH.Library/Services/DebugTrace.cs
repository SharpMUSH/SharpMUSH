using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using System.Collections.Concurrent;

namespace SharpMUSH.Library.Services;

/// <summary>
/// A <c>dbg</c> run: one command, and every queue entry it causes, traced for the player who typed it.
/// <see cref="Current"/> is the trace the running work belongs to. The queue gives each entry the trace that was
/// current when it was queued and makes it current again when it runs, so <c>@dolist</c>, <c>@wait</c>,
/// <c>@trigger</c> and <c>$</c>-commands stay in it. While it is current, an object <see cref="Watcher"/> controls
/// shows its DEBUG lines to the watcher (and, with <see cref="Verbose"/>, its VERBOSE lines, and with
/// <see cref="Puppet"/>, what it hears) without any flag being set.
/// </summary>
/// <remarks>
/// The trace is done when the last queue entry carrying it is gone (<see cref="Completion"/>). The queue reports
/// entries with <see cref="Track"/> and <see cref="Untrack"/> under its own lock, so they must stay cheap.
/// </remarks>
public sealed class DebugTrace(AnySharpObject watcher, bool verbose, bool puppet, long? handle = null)
{
	private static readonly AsyncLocal<DebugTrace?> Ambient = new();

	/// <summary>The trace the running work belongs to, or null.</summary>
	public static DebugTrace? Current => Ambient.Value;

	/// <summary>Until disposed, what runs on this flow belongs to <paramref name="trace"/>.</summary>
	public static IDisposable Begin(DebugTrace? trace)
	{
		var previous = Ambient.Value;
		Ambient.Value = trace;
		return new Restore(previous);
	}

	private readonly object _lock = new();
	private readonly HashSet<long> _pids = [];
	private readonly TaskCompletionSource<DebugTraceEnd> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly ConcurrentDictionary<int, bool> _controls = new();
	private bool _started;

	/// <summary>The player who typed <c>dbg</c>; everything the trace shows goes to them.</summary>
	public AnySharpObject Watcher { get; } = watcher;

	/// <summary>Whether each command a traced object runs is shown, as VERBOSE shows it.</summary>
	public bool Verbose { get; } = verbose;

	/// <summary>Whether what a traced object hears is relayed, as PUPPET relays it.</summary>
	public bool Puppet { get; } = puppet;

	/// <summary>
	/// The connection that typed <c>dbg</c>. While the trace runs, what the watcher is told goes to it alone, so a
	/// trace run from the portal's background terminal stays out of the play terminal. Null: every connection.
	/// </summary>
	public long? Handle { get; } = handle;

	/// <summary>
	/// Where the trace keeps what it shows instead of telling the watcher, or null to tell them. An HTTP request a
	/// portal application makes is traced this way, and the log goes back with its response.
	/// </summary>
	public DebugTraceLog? Log { get; init; }

	/// <summary>Shows <paramref name="line"/>, which <paramref name="executor"/>'s work produced: into <see cref="Log"/>, or to the watcher.</summary>
	public ValueTask ShowAsync(INotifyService notify, MString line, AnySharpObject executor)
		=> ShowAsync(notify, line, executor, 0);

	/// <summary>
	/// Shows <paramref name="line"/>, which <paramref name="executor"/>'s work produced, whose last
	/// <paramref name="output"/> characters are the output it reports: into <see cref="Log"/>, or to the watcher.
	/// </summary>
	public ValueTask ShowAsync(INotifyService notify, MString line, AnySharpObject executor, int output)
	{
		if (Log is not { } log) return notify.Notify(Watcher, line, executor);
		log.Add(line, output);
		return ValueTask.CompletedTask;
	}

	/// <summary>Completes when the last queue entry carrying the trace is gone, or the trace is stopped, with why it ended.</summary>
	public Task<DebugTraceEnd> Completion => _done.Task;

	/// <summary>Whether the trace still shows anything.</summary>
	public bool Active => !_done.Task.IsCompleted;

	/// <summary>The pids of the queue entries still carrying the trace.</summary>
	public IReadOnlyList<long> Pending
	{
		get
		{
			lock (_lock) return [.. _pids.Order()];
		}
	}

	/// <summary>The queue holds an entry carrying the trace.</summary>
	public void Track(long pid)
	{
		lock (_lock)
		{
			_pids.Add(pid);
			_started = true;
		}
	}

	/// <summary>The queue no longer holds <paramref name="pid"/>; the trace is done once it holds none.</summary>
	public void Untrack(long pid)
	{
		bool empty;
		lock (_lock)
		{
			_pids.Remove(pid);
			empty = _started && _pids.Count == 0;
		}

		if (empty) _done.TrySetResult(DebugTraceEnd.Finished);
	}

	/// <summary>Ends the trace now: nothing more is shown, whatever is still queued.</summary>
	public void Stop(DebugTraceEnd why = DebugTraceEnd.Stopped) => _done.TrySetResult(why);

	/// <summary>
	/// Whether <paramref name="obj"/>'s output is shown to the watcher: the trace is still running and the watcher
	/// controls the object, the same rule DEBUG output to an owner follows. Asked once per object.
	/// </summary>
	public async ValueTask<bool> ShowsAsync(IPermissionService permissions, AnySharpObject obj)
	{
		if (!Active) return false;
		var number = obj.Object().DBRef.Number;
		if (_controls.TryGetValue(number, out var known)) return known;
		var controls = await permissions.Controls(Watcher, obj);
		_controls[number] = controls;
		return controls;
	}

	/// <summary>Whether <paramref name="obj"/> is the watcher.</summary>
	public bool IsWatcher(AnySharpObject obj) => obj.Object().DBRef.Number == Watcher.Object().DBRef.Number;

	/// <summary>
	/// Whether a line told to <paramref name="obj"/> already reaches the trace: <paramref name="obj"/> is the watcher and
	/// the trace tells the watcher rather than keeping a <see cref="Log"/>.
	/// </summary>
	public bool HeardThrough(AnySharpObject obj) => Log is null && IsWatcher(obj);

	private sealed class Restore(DebugTrace? previous) : IDisposable
	{
		public void Dispose() => Ambient.Value = previous;
	}
}

/// <summary>Why a <see cref="DebugTrace"/> ended.</summary>
public enum DebugTraceEnd
{
	/// <summary>Nothing it caused is left in the queue.</summary>
	Finished,

	/// <summary>The watcher stopped it, or started another.</summary>
	Stopped,

	/// <summary>It ran for <see cref="DebugTraces.Limit"/>.</summary>
	TimedOut
}

/// <summary>The <c>dbg</c> trace each player has running, so <c>dbg/stop</c> can find it.</summary>
public sealed class DebugTraces(TimeProvider time)
{
	/// <summary>How long a trace runs at most; what it caused may still be queued then, and shows nothing more.</summary>
	public static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

	private readonly ConcurrentDictionary<int, DebugTrace> _running = new();

	/// <summary>Records <paramref name="trace"/> as its watcher's, stopping the one they had, and ends it at <see cref="Limit"/>.</summary>
	public void Start(DebugTrace trace)
	{
		var number = trace.Watcher.Object().DBRef.Number;
		if (_running.TryGetValue(number, out var previous)) previous.Stop();
		_running[number] = trace;
		var limit = time.CreateTimer(_ => trace.Stop(DebugTraceEnd.TimedOut), null, Limit, Timeout.InfiniteTimeSpan);
		_ = trace.Completion.ContinueWith(_ =>
		{
			limit.Dispose();
			_running.TryRemove(new(number, trace));
		}, System.Threading.Tasks.TaskScheduler.Default);
	}

	/// <summary>The trace <paramref name="watcher"/> has running, if any.</summary>
	public DebugTrace? Of(AnySharpObject watcher)
		=> _running.TryGetValue(watcher.Object().DBRef.Number, out var trace) ? trace : null;
}
