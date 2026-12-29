using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Services.Interfaces;
using ZiggyCreatures.Caching.Fusion;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The answers to <c>GET</c> requests that the HTTP handler's softcode asked to be kept with <c>@respond/cache</c>. A
/// kept answer is given to every reader who asks for the same path and query string, without running the softcode.
/// </summary>
/// <remarks>
/// The answers are in a FusionCache of their own (<see cref="CacheName"/>), so they are bounded by their size in bytes
/// and never push game data out of the engine's cache.
/// </remarks>
public sealed class HttpResponseCache([FromKeyedServices(HttpResponseCache.CacheName)] IFusionCache cache, TimeProvider time)
{
	/// <summary>The name of the FusionCache the answers are kept in.</summary>
	public const string CacheName = "http-responses";

	/// <summary>The memory all kept answers may take together, in bytes (32 MiB). The least recently used go first.</summary>
	public const long MaxBytes = 32 * 1024 * 1024;

	/// <summary>The longest an answer may be kept, in seconds (a day).</summary>
	public const int MaxSeconds = 86400;

	private sealed record Kept(HttpHandlerResult Answer, DateTimeOffset Until);

	/// <summary>The answer kept for this request, unless there is none or its time has passed.</summary>
	public Found<HttpHandlerResult> Find(uint handler, string method, string path)
		=> IsGet(method) && cache.TryGet<Kept>(Key(handler, path)) is { HasValue: true, Value: { } kept } && time.GetUtcNow() < kept.Until
			? kept.Answer
			: new NotFound();

	/// <summary>
	/// Keeps <paramref name="answer"/> for <paramref name="seconds"/>. Only a <c>200</c> answer to a <c>GET</c> is kept, and
	/// not one whose body is a softcode error (<c>#-1 ...</c>), which would otherwise be given to everyone until it expired.
	/// </summary>
	public void Keep(uint handler, string method, string path, HttpHandlerResult answer, int seconds)
	{
		if (seconds <= 0 || !IsGet(method) || answer.Status != 200
			|| answer.Body.AsSpan().TrimStart().StartsWith("#-1", StringComparison.Ordinal))
		{
			return;
		}

		var key = Key(handler, path);
		var duration = TimeSpan.FromSeconds(seconds);
		cache.Set(key, new Kept(answer, time.GetUtcNow() + duration),
			new FusionCacheEntryOptions { Duration = duration, Size = SizeOf(key, answer) });
	}

	private static bool IsGet(string method) => method.Equals("GET", StringComparison.OrdinalIgnoreCase);

	private static string Key(uint handler, string path) => $"{handler}:{path}";

	private static long SizeOf(string key, HttpHandlerResult answer)
		=> 256 + 2L * (key.Length + answer.Body.Length + answer.ContentType.Length
			+ answer.Headers.Sum(header => header.Name.Length + header.Value.Length));
}
