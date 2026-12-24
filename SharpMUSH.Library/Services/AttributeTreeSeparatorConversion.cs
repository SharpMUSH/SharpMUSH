using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.Queries;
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
	ILogger<AttributeTreeSeparatorConversion> logger,
	IAttributeIndexBuilder? indexBuilder = null) : IAttributeTreeSeparatorConversion, IDisposable
{
	/// <summary>Objects between two saves of the job's progress.</summary>
	public const int BatchSize = 100;

	/// <summary>How many of the attributes <see cref="UsesAsync"/> finds it names; the rest are counted.</summary>
	public const int UsesListed = 20;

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

		var current = (await config.CurrentAsync()).Attribute.TreeSeparators ?? string.Empty;
		var adding = AttributeTreeSeparators.Added(current, wanted);
		var removing = AttributeTreeSeparators.Added(wanted, current);
		var (objects, renames, skippedCount) = (0, 0, 0);
		var skipped = new List<AttributeTreeRenameSkip>();
		if (adding.Length > 0)
		{
			var entries = await PlanEntriesAsync(adding, cancellationToken);
			renames += entries.Renames.Count;
			skippedCount += entries.Skipped.Count;
			skipped.AddRange(entries.Skipped.Take(AttributeTreeSeparatorJob.SkippedListed));
			await foreach (var obj in mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken))
			{
				var plan = await PlanAsync(obj.DBRef, adding, cancellationToken);
				objects += plan.Renames.Count > 0 ? 1 : 0;
				renames += plan.Renames.Count;
				skippedCount += plan.Skipped.Count;
				skipped.AddRange(plan.Skipped.Take(AttributeTreeSeparatorJob.SkippedListed - skipped.Count));
			}
		}

		return new AttributeTreeSeparatorPreview(wanted, adding, objects, renames, skippedCount, skipped, removing,
			removing.Length == 0 ? AttributeTreeSeparatorUses.None : await UsesAsync(removing, cancellationToken));
	}

	public async ValueTask<AttributeTreeSeparatorUses> UsesAsync(string removing, CancellationToken cancellationToken = default)
	{
		removing = new string(removing.Where(AttributeTreeSeparators.Allowed.Contains).Distinct().ToArray());
		if (removing.Length == 0)
		{
			return AttributeTreeSeparatorUses.None;
		}

		// Every tree name the world stores, so a name in code counts only when it is one of them typed the other way.
		var trees = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		await foreach (var obj in mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken))
		{
			await foreach (var found in AllAttributesAsync(obj.DBRef, cancellationToken))
			{
				if (found.LongName.Contains(AttributeTreeSeparators.Stored))
				{
					trees.Add(found.LongName);
				}
			}
		}

		if (trees.Count == 0)
		{
			return AttributeTreeSeparatorUses.None;
		}

		// Every character that separates trees until the change, so a name mixing them is read whole.
		var separating = new string(((await config.CurrentAsync()).Attribute.TreeSeparators ?? string.Empty)
			.Concat(removing).Where(AttributeTreeSeparators.Allowed.Contains).Distinct().ToArray());
		var typedName = TypedNamePattern(separating);
		var (count, objects) = (0, 0);
		var listed = new List<AttributeTreeSeparatorUse>();
		await foreach (var obj in mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken))
		{
			var usedHere = false;
			await foreach (var found in AllAttributesAsync(obj.DBRef, cancellationToken))
			{
				var named = FirstTypedTree(found.Value.ToPlainText(), removing, separating, trees, typedName);
				if (named is null)
				{
					continue;
				}

				count++;
				usedHere = true;
				if (listed.Count < UsesListed)
				{
					listed.Add(new AttributeTreeSeparatorUse($"#{obj.DBRef.Number}", found.LongName, named));
				}
			}

			objects += usedHere ? 1 : 0;
		}

		return new AttributeTreeSeparatorUses(count, objects, listed);
	}

	/// <summary>
	/// The first name in <paramref name="code"/> typed with one of <paramref name="removing"/>'s characters between
	/// its levels that, read with <c>`</c> for each of <paramref name="separating"/>'s characters (the separators in
	/// force, <paramref name="removing"/>'s among them), is one of <paramref name="trees"/>; null when there is none.
	/// A name may mix separators, such as <c>FN`TABLE.ROLL</c>.
	/// </summary>
	public static string? FirstTypedTree(string code, string removing, string separating, IReadOnlySet<string> trees)
		=> FirstTypedTree(code, removing, separating, trees, TypedNamePattern(separating));

	private static string? FirstTypedTree(string code, string removing, string separating, IReadOnlySet<string> trees,
		System.Text.RegularExpressions.Regex typedName)
		=> typedName.Matches(code)
			.Select(match => match.Value)
			.FirstOrDefault(name => name.AsSpan().IndexOfAny(removing) >= 0
				&& trees.Contains(AttributeTreeSeparators.Typed(name, separating)));

	private IAsyncEnumerable<SharpAttribute> AllAttributesAsync(DBRef dbref, CancellationToken cancellationToken)
		=> mediator.CreateStream(new GetAttributesQuery(dbref, ".*", false, IAttributeService.AttributePatternMode.Regex), cancellationToken)
			.Select(found => found.Attribute);

	/// <summary>
	/// A name typed with <c>`</c> or <paramref name="separating"/>'s characters between its levels, such as
	/// <c>FN.TABLE.ROLL</c>: levels of letters, digits and whichever of <c>_ - ~ '</c> stay plain characters.
	/// </summary>
	private static System.Text.RegularExpressions.Regex TypedNamePattern(string separating)
	{
		var plain = System.Text.RegularExpressions.Regex.Escape(new string(AttributeTreeSeparators.Allowed
			.Where(character => character != '.' && !separating.Contains(character)).ToArray())).Replace("-", "\\-");
		var level = $"[A-Za-z0-9{plain}]+";
		var between = $"[`{System.Text.RegularExpressions.Regex.Escape(separating).Replace("-", "\\-")}]";
		return new System.Text.RegularExpressions.Regex($"{level}(?:{between}{level})+",
			System.Text.RegularExpressions.RegexOptions.CultureInvariant);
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
			var previous = await StoredAsync(CancellationToken.None);
			await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, CancellationToken.None);
			try
			{
				await ApplySettingAsync(wanted);
			}
			catch
			{
				// The setting did not change, so neither does anything else: no job is left running for it.
				await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey,
					previous ?? job with { Separators = current ?? string.Empty, Adding = string.Empty, FinishedAt = now },
					CancellationToken.None);
				throw;
			}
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
			// The attribute table first: its entries' names are what each renamed attribute's rules are found by.
			// Renaming them is safe to repeat, so a resumed job does it again.
			job = await RenameEntriesAsync(job, cancellationToken);
			// Read before any rename: a listing holds the world as it was when it began, and a write may not wait on it.
			var next = job.NextObject;
			var objects = await mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken)
				.Where(obj => obj.Key >= next)
				.ToListAsync(cancellationToken);
			foreach (var obj in objects)
			{
				job = await RenameOrSkipAsync(job, obj, cancellationToken) with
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

			// An index copied with its entry builds over the renamed attributes once they all have their new names.
			await BuildCopiedIndexesAsync(job.Adding, cancellationToken);
			job = job with { FinishedAt = time.GetUtcNow() };
			await store.SetExpandedServerData(AttributeTreeSeparatorJob.StorageKey, job, cancellationToken);
			logger.LogInformation(
				"Attribute tree separator change done: {Renamed} attributes renamed, {Skipped} kept their names, {Scanned} objects.",
				job.Renamed, job.SkippedCount, job.Scanned);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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

	/// <summary>
	/// <see cref="RenameAsync"/>, with an object that cannot be renamed recorded as kept and the job carrying on, so
	/// one bad object never holds the change open.
	/// </summary>
	private async ValueTask<AttributeTreeSeparatorJob> RenameOrSkipAsync(AttributeTreeSeparatorJob job, SharpObject obj,
		CancellationToken cancellationToken)
	{
		try
		{
			return await RenameAsync(job, obj, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			logger.LogError(ex, "The attribute tree separator change could not rename #{Object}'s attributes.", obj.Key);
			return Skip(job, [new AttributeTreeRenameSkip($"#{obj.Key}", "*", $"it could not be read or written: {ex.Message}")]);
		}
	}

	private static AttributeTreeSeparatorJob Skip(AttributeTreeSeparatorJob job, IReadOnlyList<AttributeTreeRenameSkip> skipped)
		=> skipped.Count == 0
			? job
			: job with
			{
				SkippedCount = job.SkippedCount + skipped.Count,
				Skipped = [.. job.Skipped.Concat(skipped).Take(AttributeTreeSeparatorJob.SkippedListed)]
			};

	/// <summary>
	/// Writes the attribute table's entries whose names hold one of the job's characters again under their new names,
	/// rules and locks included. The old entries stay, for any attribute that keeps its old name.
	/// </summary>
	private async ValueTask<AttributeTreeSeparatorJob> RenameEntriesAsync(AttributeTreeSeparatorJob job,
		CancellationToken cancellationToken)
	{
		var plan = await PlanEntriesAsync(job.Adding, cancellationToken);
		var renamed = 0;
		foreach (var (from, to) in plan.Renames)
		{
			if (await mediator.Send(new CopyAttributeEntryCommand(from, to), CancellationToken.None) is null)
			{
				plan.Skipped.Add(new AttributeTreeRenameSkip(EntryTarget, from, "it could not be renamed"));
				continue;
			}

			renamed++;
		}

		return Skip(job with { Renamed = job.Renamed + renamed }, plan.Skipped);
	}

	private async ValueTask BuildCopiedIndexesAsync(string adding, CancellationToken cancellationToken)
	{
		if (indexBuilder is null)
		{
			return;
		}

		await foreach (var entry in mediator.CreateStream(new GetAllAttributeEntriesQuery(), cancellationToken))
		{
			if (entry.Index is { Ready: false } && AttributeTreeSeparators.Typed(entry.Name, adding) == entry.Name
				&& entry.Name.Contains(AttributeTreeSeparators.Stored))
			{
				indexBuilder.Build(entry.Name);
			}
		}
	}

	/// <summary>What <c>@attribute</c> calls the attribute table, as a skipped entry's place.</summary>
	private const string EntryTarget = "@attribute";

	private async ValueTask<(List<(string From, string To)> Renames, List<AttributeTreeRenameSkip> Skipped)> PlanEntriesAsync(
		string adding, CancellationToken cancellationToken)
	{
		var renames = new List<(string, string)>();
		var skipped = new List<AttributeTreeRenameSkip>();
		var entries = await mediator.CreateStream(new GetAllAttributeEntriesQuery(), cancellationToken)
			.ToDictionaryAsync(entry => entry.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
		var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var (name, entry) in entries.Where(pair => pair.Key.AsSpan().IndexOfAny(adding) >= 0)
			.OrderBy(pair => pair.Key, StringComparer.Ordinal))
		{
			var renamed = AttributeTreeSeparators.Typed(name, adding);
			string? reason = !AttributeTreeSeparators.WellFormed(renamed)
				? $"{renamed} would have an empty level"
				: entries.TryGetValue(renamed, out var existing)
					// A copy an earlier, interrupted run already made is done, not taken.
					? SameRules(existing, entry) ? string.Empty : $"{renamed} already exists"
					: !planned.Add(renamed)
						? $"{renamed} already exists"
						: null;
			switch (reason)
			{
				case null:
					renames.Add((name, renamed));
					break;
				case { Length: > 0 }:
					skipped.Add(new AttributeTreeRenameSkip(EntryTarget, name, reason));
					break;
			}
		}

		return (renames, skipped);
	}

	private static bool SameRules(SharpAttributeEntry copy, SharpAttributeEntry source)
		=> copy.DefaultFlags.Order().SequenceEqual(source.DefaultFlags.Order())
			&& copy.Limit == source.Limit
			&& (copy.Enum ?? []).SequenceEqual(source.Enum ?? [])
			&& copy.ReadLock == source.ReadLock
			&& copy.WriteLock == source.WriteLock;

	private async ValueTask<AttributeTreeSeparatorJob> RenameAsync(AttributeTreeSeparatorJob job, SharpObject obj,
		CancellationToken cancellationToken)
	{
		var (renamed, skipped) = await RenameObjectAsync(obj, job.Adding, cancellationToken);
		return Skip(job with { Renamed = job.Renamed + renamed }, skipped);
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
			await RenameIdSetsAsync(obj.DBRef, adding, plan.Skipped, cancellationToken);
			return (0, plan.Skipped);
		}

		var objectOwner = await obj.Owner.WithCancellation(cancellationToken);
		var moved = new List<(SharpAttribute Attribute, string[] Path)>();
		foreach (var (attribute, path, copied) in plan.Renames)
		{
			if (copied || await CopyAsync(obj.DBRef, attribute, path, objectOwner, cancellationToken))
			{
				moved.Add((attribute, path));
				continue;
			}

			plan.Skipped.Add(new AttributeTreeRenameSkip($"#{obj.Key}", attribute.LongName, "it could not be written under its new name"));
		}

		// Leaves first, so a branch is never cleared while an old leaf is still under it. Once copied, the old names
		// are cleared even at shutdown; one left behind is finished by the next start (a copy already made).
		foreach (var (attribute, path) in moved.OrderByDescending(move => move.Attribute.LongName.Count(c => c == '`')))
		{
			await CarryLaterWriteAsync(obj.DBRef, attribute, path, objectOwner, CancellationToken.None);
			await mediator.Send(new ClearAttributeCommand(obj.DBRef, attribute.LongName.Split('`')), CancellationToken.None);
		}

		await RenameIdSetsAsync(obj.DBRef, adding, plan.Skipped, CancellationToken.None);
		return (moved.Count, plan.Skipped);
	}

	/// <summary>
	/// Renames the object's id sets, whose names are read as attribute names are. A set of the new name was made since
	/// the separators changed, or is what both names now mean, so the two are joined. A set whose name is that of an
	/// attribute that keeps its own keeps it too, since that is what the name still finds.
	/// </summary>
	private async ValueTask RenameIdSetsAsync(DBRef dbref, string adding, List<AttributeTreeRenameSkip> skipped,
		CancellationToken cancellationToken)
	{
		var affected = (await mediator.Send(new GetIdSetsQuery(dbref), cancellationToken))
			.Select(set => set.Name)
			.Where(name => name.AsSpan().IndexOfAny(adding) >= 0);
		foreach (var name in affected)
		{
			if (await ExistsAsync(dbref, name, cancellationToken))
			{
				continue;
			}

			var renamed = AttributeTreeSeparators.Typed(name, adding);
			if (!AttributeTreeSeparators.WellFormed(renamed))
			{
				skipped.Add(new AttributeTreeRenameSkip($"#{dbref.Number}", name, $"{renamed} would have an empty level"));
				continue;
			}

			await mediator.Send(new RenameIdSetCommand(new IdSetRef(dbref, name), renamed), cancellationToken);
		}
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

	/// <summary>Whether <paramref name="copy"/> is <paramref name="source"/> written again: value, flags and owner.</summary>
	private static async ValueTask<bool> IsCopyAsync(SharpAttribute copy, SharpAttribute source, CancellationToken cancellationToken)
		=> Same(copy, source)
			&& copy.Flags.Select(flag => flag.Name).Order().SequenceEqual(source.Flags.Select(flag => flag.Name).Order())
			&& (await copy.Owner.WithCancellation(cancellationToken))?.Object.DBRef
				== (await source.Owner.WithCancellation(cancellationToken))?.Object.DBRef;

	private static bool Same(SharpAttribute now, SharpAttribute then)
		=> now.StoredValue is { } stored && then.StoredValue is { } was
			? stored.Serialized == was.Serialized
			: now.Value.Equals(then.Value);

	/// <summary>
	/// An object's renames, each with whether its new name already holds the same value (an interrupted run's copy,
	/// so only the old name is left to clear), and the attributes that keep their names.
	/// </summary>
	private sealed record ObjectPlan(List<(SharpAttribute Attribute, string[] Path, bool Copied)> Renames,
		List<AttributeTreeRenameSkip> Skipped);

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

		// A task waiting on an attribute names it as it is; renaming it would leave the task unreachable by @notify.
		var waitedOn = await mediator.CreateStream(new ScheduleSemaphoreQuery(dbref), cancellationToken)
			.Select(task => string.Join('`', task.SemaphoreSource.Attribute))
			.ToHashSetAsync(StringComparer.OrdinalIgnoreCase, cancellationToken);
		var kept = new List<string>();
		var planned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var target = $"#{dbref.Number}";
		foreach (var attribute in affected.OrderBy(attribute => attribute.LongName.Count(c => c == '`')))
		{
			var renamed = AttributeTreeSeparators.Typed(attribute.LongName, adding);
			var existing = await ExistingAsync(dbref, renamed, cancellationToken);
			var copied = existing is not null && await IsCopyAsync(existing, attribute, cancellationToken);
			string? reason = kept.FirstOrDefault(branch => attribute.LongName.StartsWith(branch + "`", StringComparison.Ordinal))
				is { } branch
				? $"its branch {branch} keeps its name"
				: !AttributeTreeSeparators.WellFormed(renamed)
					? $"{renamed} would have an empty level"
					: waitedOn.Contains(attribute.LongName)
						? "tasks are waiting on it"
						: planned.TryGetValue(renamed, out var first)
							? $"{first} takes the name {renamed}"
							: existing is not null && !copied
								? $"{renamed} already exists"
								: null;

			if (reason is null)
			{
				planned[renamed] = attribute.LongName;
				plan.Renames.Add((attribute, renamed.Split('`'), copied));
				continue;
			}

			kept.Add(attribute.LongName);
			plan.Skipped.Add(new AttributeTreeRenameSkip(target, attribute.LongName, reason));
		}

		return plan;
	}

	private async ValueTask<bool> ExistsAsync(DBRef dbref, string name, CancellationToken cancellationToken)
		=> await ExistingAsync(dbref, name, cancellationToken) is not null;

	private async ValueTask<SharpAttribute?> ExistingAsync(DBRef dbref, string name, CancellationToken cancellationToken)
		=> await mediator.CreateStream(new GetAttributeQuery(dbref, name.Split('`')), cancellationToken)
			.LastOrDefaultAsync(cancellationToken) is { } found
			&& found.LongName.Equals(name, StringComparison.OrdinalIgnoreCase)
				? found
				: null;

	private static Error<string> Refusal()
		=> new($"Tree separators may only be these characters: {string.Join(' ', AttributeTreeSeparators.Allowed.ToCharArray())}");

	public void Dispose()
	{
		_stopping.Cancel();
		_stopping.Dispose();
		_starting.Dispose();
	}
}
