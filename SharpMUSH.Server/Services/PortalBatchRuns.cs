using Microsoft.Extensions.Caching.Memory;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Server.Services;

/// <summary>How far one batch of portal commands is. Whoever runs it holds <see cref="Gate"/>.</summary>
public sealed class PortalBatchRun(IReadOnlyList<PortalCommandStep> steps)
{
	public SemaphoreSlim Gate { get; } = new(1, 1);

	public IReadOnlyList<PortalCommandStep> Steps => steps;

	/// <summary>The answer of each command that ran, in order.</summary>
	public List<PortalCommandResponse> Answers { get; } = [];

	/// <summary>The results that later commands name (<see cref="PortalCommandStep.Keep"/>).</summary>
	public Dictionary<string, string> Kept { get; } = new(StringComparer.Ordinal);

	/// <summary>Every command ran, or one did not give the result it should.</summary>
	public bool Ended => Answers.Count == steps.Count || Answers.Count > 0 && !steps[Answers.Count - 1].Worked(Answers[^1].Result);
}

/// <summary>
/// The batches that named themselves (<see cref="PortalCommandBatchRequest.Id"/>), kept for a while so that a caller whose answer was lost
/// can send one again without running any command twice.
/// </summary>
public sealed class PortalBatchRuns : IDisposable
{
	private const int MostKept = 1000;

	private static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(10);

	private readonly MemoryCache _runs = new(new MemoryCacheOptions { SizeLimit = MostKept });
	private readonly Lock _lock = new();

	/// <summary>The run of the batch <paramref name="request"/>: the one <paramref name="account"/> already sent under its id, or a new one.</summary>
	public PortalBatchRun Of(string? account, PortalCommandBatchRequest request)
	{
		if (account is null || string.IsNullOrEmpty(request.Id)) return new(request.Steps);
		var key = (account, request.Character, request.Id);
		lock (_lock)
		{
			if (_runs.TryGetValue(key, out PortalBatchRun? sent) && sent is not null) return sent;
			var run = new PortalBatchRun(request.Steps);
			_runs.Set(key, run, new MemoryCacheEntryOptions { Size = 1, SlidingExpiration = KeptFor });
			return run;
		}
	}

	public void Dispose() => _runs.Dispose();
}
