using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// <see cref="IAttributeTreeSeparatorConversion"/>: one pass over the world's objects in number order, renaming
/// each object's attributes together and storing how far it got every <see cref="BatchSize"/> objects. A rename
/// writes the attribute under its new name with the same value, owner and flags, then clears the old name.
/// </summary>
public sealed class AttributeTreeSeparatorConversion(
	IMediator mediator,
	IExpandedDataStore store,
	IConfigOptionWriter config,
	TimeProvider time,
	ILogger<AttributeTreeSeparatorConversion> logger) : IAttributeTreeSeparatorConversion, IDisposable
{
	/// <summary>Objects between two saves of the job's progress.</summary>
	public const int BatchSize = 100;

	private readonly SemaphoreSlim _starting = new(1, 1);
	private readonly CancellationTokenSource _stopping = new();
	private volatile string _pending = string.Empty;
	private Task _completion = Task.CompletedTask;

	// The running job as it stands between saves, so progress shows object by object.
	private AttributeTreeSeparatorJob? _live;

	public string Pending => _pending;

	public Task Completion => _completion;

	public async ValueTask<AttributeTreeSeparatorJob?> StatusAsync(CancellationToken cancellationToken = default)
		=> _live is { } live && !_completion.IsCompleted
			? live
			: await StoredAsync(cancellationToken);

	private async ValueTask<AttributeTreeSeparatorJob?> StoredAsync(CancellationToken cancellationToken)
		=> await store.GetExpandedServerData<AttributeTreeSeparatorJob>(AttributeTreeSeparatorJob.StorageKey, cancellationToken);

	public async ValueTask<Result<AttributeTreeSeparatorPreview>> PreviewAsync(string separators,
		CancellationToken cancellationToken = default)
	{
		if (AttributeTreeSeparators.Normalized(separators) is not { } wanted)
		{
			return Refusal();
		}

		var adding = AttributeTreeSeparators.Added((await config.CurrentAsync()).Attribute.TreeSeparators, wanted);
		var (objects, renames, skippedCount) = (0, 0, 0);
		var skipped = new List<AttributeTreeRenameSkip>();
		if (adding.Length > 0)
		{
			await foreach (var obj in mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken))
			{
				var plan = await PlanAsync(obj.DBRef, adding, cancellationToken);
				objects += plan.Renames.Count > 0 ? 1 : 0;
				renames += plan.Renames.Count;
				skippedCount += plan.Skipped.Count;
				skipped.AddRange(plan.Skipped.Take(AttributeTreeSeparatorJob.SkippedListed - skipped.Count));
			}
		}

		return new AttributeTreeSeparatorPreview(wanted, adding, objects, renames, skippedCount, skipped);
	}

	public async ValueTask<Result<AttributeTreeSeparatorJob>> StartAsync(string separators, string startedBy,
		CancellationToken cancellationToken = default)
	{
		if (AttributeTreeSeparators.Normalized(separators) is not { } wanted)
		{
			return Refusal();
		}

		await _starting.WaitAsync(cancellationToken);
		try
		{
			if (await StatusAsync(cancellationToken) is { Running: true })
			{
				return new Error<string>("A change of attribute tree separators is already running.");
			}

			var current = (await config.CurrentAsync()).Attribute.TreeSeparators;
			var adding = AttributeTreeSeparators.Added(current, wanted);
			var total = adding.Length == 0 ? 0 : await mediator.Send(new GetObjectCountQuery(), cancellationToken);
			var now = time.GetUtcNow();
			var job = new AttributeTreeSeparatorJob(wanted, adding, 0, 0, total, 0, 0, [], startedBy, now,
				adding.Length == 0 ? now : null);

			// In force from the start, so nothing written while the job runs is named the old way. The job and the
			// setting are stored together, whatever happens to the request that asked; a resume puts the setting
			// right if the process stopped between the two.
			await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, CancellationToken.None);
			await ApplySettingAsync(wanted);
			logger.LogInformation("Attribute tree separators set to '{Separators}' by {By}; {Renaming}.",
				wanted, startedBy, adding.Length == 0 ? "no attribute needs renaming" : $"renaming names holding '{adding}'");

			if (job.Running)
			{
				Run(job);
			}

			return job;
		}
		finally
		{
			_starting.Release();
		}
	}

	public async ValueTask ResumeAsync(CancellationToken cancellationToken = default)
	{
		await _starting.WaitAsync(cancellationToken);
		try
		{
			if (await StoredAsync(cancellationToken) is { Running: true } job && _completion.IsCompleted)
			{
				logger.LogInformation("Resuming the attribute tree separator change from #{Next}.", job.NextObject);
				if (((await config.CurrentAsync()).Attribute.TreeSeparators ?? string.Empty) != job.Separators)
				{
					await ApplySettingAsync(job.Separators);
				}

				Run(job);
			}
		}
		finally
		{
			_starting.Release();
		}
	}

	private async ValueTask ApplySettingAsync(string separators)
		=> await config.UpdateAsync(options => options with
		{
			Attribute = options.Attribute with { TreeSeparators = separators.Length == 0 ? null : separators }
		}, CancellationToken.None);

	private void Run(AttributeTreeSeparatorJob job)
	{
		_pending = job.Adding;
		_live = job;
		// The command that started the change carries its own budget and read state in async locals; the change
		// outlives that command and must not inherit them.
		using (ExecutionContext.SuppressFlow())
		{
			_completion = Task.Run(() => RunAsync(job, _stopping.Token));
		}
	}

	private async Task RunAsync(AttributeTreeSeparatorJob job, CancellationToken cancellationToken)
	{
		try
		{
			var sinceSave = 0;
			// Read before any rename: a listing holds the world as it was when it began, and a write may not wait on it.
			var next = job.NextObject;
			var objects = await mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken)
				.Where(obj => obj.Key >= next)
				.ToListAsync(cancellationToken);
			foreach (var obj in objects)
			{
				job = await RenameAsync(job, obj, cancellationToken) with
				{
					NextObject = obj.Key + 1,
					Scanned = job.Scanned + 1
				};
				_live = job;

				if (++sinceSave >= BatchSize)
				{
					sinceSave = 0;
					await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, cancellationToken);
					await Task.Yield();
				}
			}

			job = job with { FinishedAt = time.GetUtcNow() };
			await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, cancellationToken);
			logger.LogInformation(
				"Attribute tree separator change done: {Renamed} attributes renamed, {Skipped} kept their names, {Scanned} objects.",
				job.Renamed, job.SkippedCount, job.Scanned);
		}
		catch (OperationCanceledException)
		{
			// Stopped at shutdown: what was saved is where the next start carries on.
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "The attribute tree separator change stopped at #{Next}; it carries on at the next start.",
				job.NextObject);
			await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, CancellationToken.None);
		}
		finally
		{
			_pending = string.Empty;
		}
	}

	private async ValueTask<AttributeTreeSeparatorJob> RenameAsync(AttributeTreeSeparatorJob job, SharpObject obj,
		CancellationToken cancellationToken)
	{
		var (renamed, skipped) = await RenameObjectAsync(obj, job.Adding, cancellationToken);
		return renamed == 0 && skipped.Count == 0
			? job
			: job with
			{
				Renamed = job.Renamed + renamed,
				SkippedCount = job.SkippedCount + skipped.Count,
				Skipped = [.. job.Skipped.Concat(skipped).Take(AttributeTreeSeparatorJob.SkippedListed)]
			};
	}

	/// <summary>
	/// Renames <paramref name="obj"/>'s attributes whose names hold one of <paramref name="adding"/>, as the job does
	/// for each object: how many it renamed, and which kept their names and why.
	/// </summary>
	public async ValueTask<(int Renamed, IReadOnlyList<AttributeTreeRenameSkip> Skipped)> RenameObjectAsync(SharpObject obj,
		string adding, CancellationToken cancellationToken = default)
	{
		var plan = await PlanAsync(obj.DBRef, adding, cancellationToken);
		if (plan.Renames.Count == 0)
		{
			return (0, plan.Skipped);
		}

		var objectOwner = await obj.Owner.WithCancellation(cancellationToken);
		var moved = new List<(SharpAttribute Attribute, string[] Path)>();
		foreach (var (attribute, path) in plan.Renames)
		{
			if (await CopyAsync(obj.DBRef, attribute, path, objectOwner, cancellationToken))
			{
				moved.Add((attribute, path));
				continue;
			}

			plan.Skipped.Add(new AttributeTreeRenameSkip($"#{obj.Key}", attribute.LongName, "it could not be written under its new name"));
		}

		// Leaves first, so a branch is never cleared while an old leaf is still under it.
		foreach (var (attribute, path) in moved.OrderByDescending(move => move.Attribute.LongName.Count(c => c == '`')))
		{
			await CarryLaterWriteAsync(obj.DBRef, attribute, path, objectOwner, cancellationToken);
			await mediator.Send(new ClearAttributeCommand(obj.DBRef, attribute.LongName.Split('`')), cancellationToken);
		}

		return (moved.Count, plan.Skipped);
	}

	/// <summary>Writes <paramref name="attribute"/> under <paramref name="path"/> with its value, owner and flags.</summary>
	private async ValueTask<bool> CopyAsync(DBRef dbref, SharpAttribute attribute, string[] path, SharpPlayer objectOwner,
		CancellationToken cancellationToken)
	{
		// Written since the plan was made: the name is taken, so this attribute keeps its own.
		if (await ExistsAsync(dbref, string.Join('`', path), cancellationToken))
		{
			return false;
		}

		var owner = await attribute.Owner.WithCancellation(cancellationToken) ?? objectOwner;
		if (!await mediator.Send(new SetAttributeCommand(dbref, path, attribute.Value, owner, null, attribute.StoredValue),
				cancellationToken))
		{
			return false;
		}

		if (await mediator.CreateStream(new GetAttributeQuery(dbref, path), cancellationToken)
				.LastOrDefaultAsync(cancellationToken) is not { } written)
		{
			return false;
		}

		var wanted = attribute.Flags.Select(flag => flag.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var has = written.Flags.Select(flag => flag.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var flag in written.Flags.Where(flag => !wanted.Contains(flag.Name)))
		{
			await mediator.Send(new UnsetAttributeFlagCommand(dbref, written, flag), cancellationToken);
		}

		foreach (var flag in attribute.Flags.Where(flag => !has.Contains(flag.Name)))
		{
			await mediator.Send(new SetAttributeFlagCommand(dbref, written, flag), cancellationToken);
		}

		return true;
	}

	/// <summary>
	/// A value written to <paramref name="attribute"/>'s old name after it was copied goes to the new name too, so
	/// clearing the old name loses nothing.
	/// </summary>
	private async ValueTask CarryLaterWriteAsync(DBRef dbref, SharpAttribute attribute, string[] path,
		SharpPlayer objectOwner, CancellationToken cancellationToken)
	{
		if (await mediator.CreateStream(new GetAttributeQuery(dbref, attribute.LongName.Split('`')), cancellationToken)
				.LastOrDefaultAsync(cancellationToken) is not { } now
			|| !now.LongName.Equals(attribute.LongName, StringComparison.OrdinalIgnoreCase)
			|| Same(now, attribute))
		{
			return;
		}

		var owner = await now.Owner.WithCancellation(cancellationToken) ?? objectOwner;
		await mediator.Send(new SetAttributeCommand(dbref, path, now.Value, owner, null, now.StoredValue), cancellationToken);
	}

	private static bool Same(SharpAttribute now, SharpAttribute then)
		=> now.StoredValue is { } stored && then.StoredValue is { } was
			? stored.Serialized == was.Serialized
			: now.Value.Equals(then.Value);

	private sealed record ObjectPlan(List<(SharpAttribute Attribute, string[] Path)> Renames, List<AttributeTreeRenameSkip> Skipped);

	/// <summary>
	/// Which of <paramref name="dbref"/>'s attributes take a new name, branches before their leaves, and which keep
	/// theirs: a new name with an empty level, one already taken, and anything under a branch that keeps its name.
	/// </summary>
	private async ValueTask<ObjectPlan> PlanAsync(DBRef dbref, string adding, CancellationToken cancellationToken)
	{
		var plan = new ObjectPlan([], []);
		var affected = await mediator
			.CreateStream(new GetAttributesQuery(dbref, ".*", false, IAttributeService.AttributePatternMode.Regex), cancellationToken)
			.Select(found => found.Attribute)
			.Where(attribute => attribute.LongName.AsSpan().IndexOfAny(adding) >= 0)
			.ToListAsync(cancellationToken);
		if (affected.Count == 0)
		{
			return plan;
		}

		var kept = new List<string>();
		var planned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var target = $"#{dbref.Number}";
		foreach (var attribute in affected.OrderBy(attribute => attribute.LongName.Count(c => c == '`')))
		{
			var renamed = AttributeTreeSeparators.Typed(attribute.LongName, adding);
			string? reason = kept.FirstOrDefault(branch => attribute.LongName.StartsWith(branch + "`", StringComparison.Ordinal))
				is { } branch
				? $"its branch {branch} keeps its name"
				: !AttributeTreeSeparators.WellFormed(renamed)
					? $"{renamed} would have an empty level"
					: planned.TryGetValue(renamed, out var first)
						? $"{first} takes the name {renamed}"
						: await ExistsAsync(dbref, renamed, cancellationToken)
							? $"{renamed} already exists"
							: null;

			if (reason is null)
			{
				planned[renamed] = attribute.LongName;
				plan.Renames.Add((attribute, renamed.Split('`')));
				continue;
			}

			kept.Add(attribute.LongName);
			plan.Skipped.Add(new AttributeTreeRenameSkip(target, attribute.LongName, reason));
		}

		return plan;
	}

	private async ValueTask<bool> ExistsAsync(DBRef dbref, string name, CancellationToken cancellationToken)
		=> await mediator.CreateStream(new GetAttributeQuery(dbref, name.Split('`')), cancellationToken)
			.LastOrDefaultAsync(cancellationToken) is { } found
			&& found.LongName.Equals(name, StringComparison.OrdinalIgnoreCase);

	private static Error<string> Refusal()
		=> new($"Tree separators may only be these characters: {AttributeTreeSeparators.Allowed}");

	public void Dispose()
	{
		_stopping.Cancel();
		_stopping.Dispose();
		_starting.Dispose();
	}
}
