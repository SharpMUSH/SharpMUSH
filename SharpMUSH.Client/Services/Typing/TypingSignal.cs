namespace SharpMUSH.Client.Services.Typing;

/// <summary>
/// An input box's <see cref="TypingReporter"/> with its clock and timer: sends each frame it decides on through
/// <paramref name="send"/> while <paramref name="connected"/> holds, and stops the player on its own once no key has
/// come for <see cref="TypingReporter.Idle"/>. The timer's call goes through <paramref name="dispatch"/>, a
/// component's <c>InvokeAsync</c>, so it runs where the box's own events do.
/// </summary>
public sealed class TypingSignal(Func<string, Task> send, Func<bool> connected, TimeProvider time,
	Func<Func<Task>, Task> dispatch) : IDisposable
{
	private readonly TypingReporter _reporter = new();
	private ITimer? _idle;
	private bool _disposed;

	/// <summary>The box now holds <paramref name="text"/>, because the player typed.</summary>
	public Task ChangedAsync(string text) => connected() ? ReportAsync(_reporter.Changed(text, time.GetUtcNow())) : Task.CompletedTask;

	/// <summary>The line was sent, or the box is no longer for speaking.</summary>
	public Task StopAsync() => ReportAsync(_reporter.Stop());

	/// <summary>The connection closed; the room was told by the server.</summary>
	public void Reset()
	{
		_reporter.Reset();
		_idle?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	private async Task ReportAsync(string? frame)
	{
		if (frame is not null && connected()) await send(frame);
		if (_disposed) return;
		if (_reporter.IdleAt is not { } at)
		{
			_idle?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
			return;
		}

		var due = at - time.GetUtcNow();
		if (due < TimeSpan.Zero) due = TimeSpan.Zero;
		if (_idle is null) _idle = time.CreateTimer(_ => _ = dispatch(OnIdleAsync), null, due, Timeout.InfiniteTimeSpan);
		else _idle.Change(due, Timeout.InfiniteTimeSpan);
	}

	private Task OnIdleAsync() => _disposed ? Task.CompletedTask : ReportAsync(_reporter.Tick(time.GetUtcNow()));

	public void Dispose()
	{
		_disposed = true;
		_idle?.Dispose();
	}
}
