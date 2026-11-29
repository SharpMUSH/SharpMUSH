using SharpMUSH.Library.Services.Interfaces;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace SharpMUSH.Library.Services;

/// <inheritdoc cref="ICommandOutputCapture" />
public class CommandOutputCapture : ICommandOutputCapture, ICharacterOutputWatch
{
	// A stack, as in HttpOutputCapture, so a nested capture is well-defined; only the innermost frame copies.
	private static readonly AsyncLocal<ImmutableStack<(int Character, CommandTranscript Transcript)>> Frames = new();

	// Watches hold for a stretch of time rather than one command's flow, so they are shared, not async-local.
	private readonly ConcurrentDictionary<int, ImmutableList<CommandTranscript>> _watches = new();

	public IDisposable BeginCapture(int character, CommandTranscript transcript)
	{
		var prior = Frames.Value ?? ImmutableStack<(int, CommandTranscript)>.Empty;
		Frames.Value = prior.Push((character, transcript));
		return new CaptureScope(prior);
	}

	public void Offer(int dbref, string text)
	{
		if (_watches.TryGetValue(dbref, out var watching))
		{
			foreach (var transcript in watching) transcript.Append(text);
		}

		if (Frames.Value is not { IsEmpty: false } frames) return;

		var (character, framed) = frames.Peek();
		if (character == dbref) framed.Append(text);
	}

	public bool Captures(int dbref)
		=> _watches.ContainsKey(dbref) || Frames.Value is { IsEmpty: false } frames && frames.Peek().Character == dbref;

	/// <inheritdoc />
	public IDisposable Watch(int character, CommandTranscript transcript)
	{
		_watches.AddOrUpdate(character, _ => [transcript], (_, list) => list.Add(transcript));
		return new WatchScope(this, character, transcript);
	}

	private void Unwatch(int character, CommandTranscript transcript)
	{
		while (_watches.TryGetValue(character, out var list))
		{
			var remaining = list.Remove(transcript);
			if (remaining.IsEmpty
					? _watches.TryRemove(new KeyValuePair<int, ImmutableList<CommandTranscript>>(character, list))
					: _watches.TryUpdate(character, remaining, list))
			{
				return;
			}
		}
	}

	private sealed class CaptureScope(ImmutableStack<(int, CommandTranscript)> prior) : IDisposable
	{
		public void Dispose() => Frames.Value = prior;
	}

	private sealed class WatchScope(CommandOutputCapture owner, int character, CommandTranscript transcript) : IDisposable
	{
		private int _disposed;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Unwatch(character, transcript);
		}
	}
}
