using System.Collections.Concurrent;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The softcode traces of HTTP requests a portal application made while its traffic was being logged, kept until the
/// browser that made the request reads them (<c>GET api/http-traces/{id}</c>). A trace is read once, only by the
/// character it was taken for, and is gone after <see cref="Lifetime"/> whether read or not. At most
/// <see cref="Capacity"/> are kept; the oldest goes first.
/// </summary>
public sealed class HttpRequestTraces(TimeProvider time)
{
	/// <summary>The request header that asks for a trace, and the response header that names it.</summary>
	public const string Header = "X-SharpMUSH-Trace";

	/// <summary>How long a trace waits to be read.</summary>
	public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

	/// <summary>The most traces kept at once.</summary>
	public const int Capacity = 256;

	private readonly ConcurrentDictionary<string, Kept> _kept = new(StringComparer.Ordinal);

	/// <summary>One trace, the character it was taken for, and when it goes.</summary>
	private sealed record Kept(DBRef Viewer, DebugTraceLog Log, DateTimeOffset Expires);

	/// <summary>Keeps <paramref name="log"/> for <paramref name="viewer"/> and answers the id it is read by.</summary>
	public string Keep(DBRef viewer, DebugTraceLog log)
	{
		var now = time.GetUtcNow();
		foreach (var expired in _kept.Where(entry => entry.Value.Expires <= now).Select(entry => entry.Key).ToList())
			_kept.TryRemove(expired, out _);
		while (_kept.Count >= Capacity
			&& _kept.OrderBy(entry => entry.Value.Expires).Select(entry => entry.Key).FirstOrDefault() is { } oldest)
			_kept.TryRemove(oldest, out _);

		var id = Guid.NewGuid().ToString("N");
		_kept[id] = new Kept(viewer, log, now + Lifetime);
		return id;
	}

	/// <summary>
	/// The trace <paramref name="id"/> names, removed as it is read, when it was taken for <paramref name="viewer"/>
	/// and has not expired. Another character asking leaves it where it is.
	/// </summary>
	public DebugTraceLog? Take(string id, DBRef viewer)
	{
		if (!_kept.TryGetValue(id, out var kept) || !kept.Viewer.SameObjectAs(viewer)) return null;
		_kept.TryRemove(id, out _);
		return kept.Expires > time.GetUtcNow() ? kept.Log : null;
	}
}
