using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SharpMUSH.Library.Services.DebugCapture;

/// <inheritdoc />
internal sealed class DebugCaptureService(
	IMediator mediator,
	IAttributeService attributes,
	IPermissionService permissions,
	IPackageRegistryService registry,
	ICharacterOutputWatch watch,
	IExpandedObjectDataService serverData,
	IAuditLog audit,
	TimeProvider clock,
	ILogger<DebugCaptureService> logger) : IDebugCaptureService
{
	private const string DebugForwardList = "DEBUGFORWARDLIST";
	private const string ForwardList = "FORWARDLIST";

	private readonly ConcurrentDictionary<string, Capture> _captures = new(StringComparer.Ordinal);

	// Starting, finishing and the record of what to put back after a restart change together, one at a time.
	private readonly SemaphoreSlim _gate = new(1, 1);

	// Captures a restart cut short that are not put back yet: kept in every save until they are, so a start that
	// comes before the restore, or a restore that fails, does not drop them. Null until read from the world.
	private List<LeftoverCapture>? _unrestored;

	public async ValueTask<Found<IReadOnlyList<DebugCaptureObjectDto>>> ListObjectsAsync(SharpPlayer staff,
		string packageId, CancellationToken ct = default)
	{
		if (await registry.GetInstalledPackageAsync(packageId) is NotFound)
		{
			return new NotFound();
		}

		var inUse = _captures.Values.Where(c => !c.Finished)
			.SelectMany(c => c.Targets.Select(t => (t.Objid, c.StaffName)))
			.ToDictionary(p => p.Objid, p => p.StaffName, StringComparer.Ordinal);
		var result = new List<DebugCaptureObjectDto>();
		foreach (var record in await registry.GetPackageObjectsAsync(packageId))
		{
			if (await ObjectAsync(record.Objid, ct) is not { } obj)
			{
				continue;
			}

			var hearing = await HearingRefusalAsync(obj, staff);
			result.Add(new DebugCaptureObjectDto(record.Objid, obj.Object().Name, obj.Object().Type, record.Ref,
				await obj.HasFlag("DEBUG"), await obj.HasFlag("VERBOSE"), hearing is null, hearing,
				inUse.GetValueOrDefault(record.Objid)));
		}

		return result;
	}

	public async ValueTask<DebugCaptureStart> StartAsync(SharpPlayer staff, StartDebugCaptureRequest request,
		CancellationToken ct = default)
	{
		if (!request.Debug && !request.Verbose && !request.Hearing)
		{
			return new Error<string>("Choose at least one kind of output to capture.");
		}

		if (request.Objids.Count == 0)
		{
			return new Error<string>("Choose at least one object.");
		}

		if (await registry.GetInstalledPackageAsync(request.PackageId) is NotFound)
		{
			return new NotFound();
		}

		var owned = (await registry.GetPackageObjectsAsync(request.PackageId))
			.Select(o => o.Objid).ToHashSet(StringComparer.Ordinal);
		if (request.Objids.FirstOrDefault(o => !owned.Contains(o)) is { } stranger)
		{
			return new Error<string>($"{stranger} is not one of {request.PackageId}'s objects.");
		}

		await _gate.WaitAsync(ct);
		try
		{
			return await StartLockedAsync(staff, request, ct);
		}
		finally
		{
			_gate.Release();
		}
	}

	private async ValueTask<DebugCaptureStart> StartLockedAsync(SharpPlayer staff, StartDebugCaptureRequest request,
		CancellationToken ct)
	{
		var staffObjid = staff.Object.DBRef.ToString();
		if (_captures.Values.Any(c => !c.Finished && c.StaffObjid == staffObjid))
		{
			return new DebugCaptureBusy("You already have a capture running. Finish it before starting another.");
		}

		foreach (var running in _captures.Values.Where(c => !c.Finished))
		{
			if (running.Targets.FirstOrDefault(t => request.Objids.Contains(t.Objid)) is { } taken)
			{
				return new DebugCaptureBusy($"{taken.Name} is in {running.StaffName}'s capture. Try again when it has finished.");
			}
		}

		var objects = new List<AnySharpObject>();
		foreach (var objid in request.Objids.Distinct(StringComparer.Ordinal))
		{
			if (await ObjectAsync(objid, ct) is not { } obj)
			{
				return new Error<string>($"{objid} no longer exists.");
			}

			objects.Add(obj);
		}

		var now = clock.GetUtcNow();
		var capture = new Capture(Guid.NewGuid().ToString("N"), request.PackageId, staffObjid, staff.Object.Name,
			staff.Object.DBRef.Number, now, now + DebugCaptureLimits.Longest);

		var others = _captures.Values.Where(c => !c.Finished).Select(c => c.StaffObjid).ToList();
		foreach (var obj in objects)
		{
			capture.Targets.Add(await PlanAsync(obj, staff, request, others));
		}

		// Copying starts before anything changes, so the first line the change causes is kept.
		capture.Watch = watch.Watch(capture.StaffNumber, capture.Transcript);
		_captures[capture.Id] = capture;

		// What to put back is written down before the first change, so a restart part-way through still restores it.
		await SaveLeftoversAsync();
		foreach (var (target, obj) in capture.Targets.Zip(objects))
		{
			await ApplyAsync(target, obj, staffObjid, ct);
		}

		await SaveLeftoversAsync();
		await audit.RecordAsync(staff, AuditActions.PackageDebugCapture,
			AuditTargets.Of(AuditTargetKinds.Package, request.PackageId),
			$"started: {string.Join(", ", capture.Targets.Select(t => $"{t.Name} ({string.Join(" ", t.Changes)})"))}", ct);
		capture.LastSeen = now;
		return capture.ToDto(0);
	}

	public ValueTask<Found<DebugCaptureDto>> GetAsync(SharpPlayer staff, string id, int from,
		CancellationToken ct = default)
	{
		if (!_captures.TryGetValue(id, out var capture) || capture.StaffObjid != staff.Object.DBRef.ToString())
		{
			return ValueTask.FromResult<Found<DebugCaptureDto>>(new NotFound());
		}

		capture.LastSeen = clock.GetUtcNow();
		return ValueTask.FromResult<Found<DebugCaptureDto>>(capture.ToDto(from));
	}

	public async ValueTask<Found<DebugCaptureDto>> FinishAsync(SharpPlayer staff, string id, CancellationToken ct = default)
	{
		if (!_captures.TryGetValue(id, out var capture) || capture.StaffObjid != staff.Object.DBRef.ToString())
		{
			return new NotFound();
		}

		await StopAsync(capture, staff, "finished");
		return capture.ToDto(0);
	}

	public async ValueTask SweepAsync(CancellationToken ct = default)
	{
		var now = clock.GetUtcNow();
		foreach (var capture in _captures.Values)
		{
			if (capture.Finished)
			{
				// A finished capture stays long enough for the portal to read its answer, then goes.
				if (now - capture.LastSeen > DebugCaptureLimits.Idle) _captures.TryRemove(capture.Id, out _);
				continue;
			}

			var reason = now >= capture.ExpiresAt ? "stopped at its time limit"
				: now - capture.LastSeen > DebugCaptureLimits.Idle ? "stopped because the portal stopped watching it"
				: null;
			if (reason is null)
			{
				continue;
			}

			try
			{
				await StopAsync(capture, await ObjectAsync(capture.StaffObjid, ct), reason);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				// One capture that cannot be stopped must not keep the others running past their limit.
				logger.LogError(ex, "Debug capture {Id} could not be stopped", capture.Id);
			}
		}
	}

	public async ValueTask RestoreLeftoversAsync(CancellationToken ct = default)
	{
		await _gate.WaitAsync(ct);
		try
		{
			var unrestored = await UnrestoredAsync();
			if (unrestored.Count == 0)
			{
				return;
			}

			foreach (var left in unrestored.ToList())
			{
				var (problems, again) = await RestoreAllAsync(left.Targets);
				foreach (var problem in problems)
				{
					logger.LogWarning("Debug capture {Id}: {Problem}", left.Id, problem);
				}

				// What failed to write stays on the record, so the next start tries it again.
				unrestored.Remove(left);
				if (again.Count > 0)
				{
					unrestored.Add(new LeftoverCapture { Id = left.Id, PackageId = left.PackageId, Targets = again });
				}

				await audit.RecordSystemAsync(AuditActions.PackageDebugCapture,
					AuditTargets.Of(AuditTargetKinds.Package, left.PackageId),
					problems.Count == 0
						? $"put back after a restart: {string.Join(", ", left.Targets.Select(t => t.Name))}"
						: $"put back after a restart; not put back: {string.Join("; ", problems)}", CancellationToken.None);
			}

			await SaveLeftoversAsync();
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>
	/// Puts everything back. It runs to the end whatever the caller does: a browser that gives up waiting must not
	/// leave half the objects changed.
	/// </summary>
	private async ValueTask StopAsync(Capture capture, AnySharpObject? actor, string how)
	{
		var ct = CancellationToken.None;
		await _gate.WaitAsync(ct);
		try
		{
			if (capture.Finished)
			{
				return;
			}

			var (problems, again) = await RestoreAllAsync(capture.Targets);
			if (again.Count > 0)
			{
				// Tried again when the server next starts.
				(await UnrestoredAsync()).Add(new LeftoverCapture { Id = capture.Id, PackageId = capture.PackageId, Targets = again });
			}

			capture.Watch?.Dispose();
			capture.Problems = [.. problems];
			capture.Finished = true;
			capture.LastSeen = clock.GetUtcNow();
			await SaveLeftoversAsync();

			var details = capture.Problems.Count == 0
				? $"{how}, everything put back"
				: $"{how}; not put back: {string.Join("; ", capture.Problems)}";
			var package = AuditTargets.Of(AuditTargetKinds.Package, capture.PackageId);
			if (actor is not null) await audit.RecordAsync(actor, AuditActions.PackageDebugCapture, package, details, ct);
			else await audit.RecordSystemAsync(AuditActions.PackageDebugCapture, package, details, ct);
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>What the capture will change on <paramref name="obj"/>, and what it was before.</summary>
	private async ValueTask<CaptureTarget> PlanAsync(AnySharpObject obj, SharpPlayer staff,
		StartDebugCaptureRequest request, IReadOnlyList<string> others)
	{
		var target = new CaptureTarget { Objid = obj.Object().DBRef.ToString(), Name = obj.Object().Name };
		if (request.Debug && !await obj.HasFlag("DEBUG")) target.Flags.Add("DEBUG");
		if (request.Verbose && !await obj.HasFlag("VERBOSE")) target.Flags.Add("VERBOSE");

		// Debug output already goes to the object's owner; listing the owner too would show every line twice.
		var owner = await obj.Object().Owner.WithCancellation(CancellationToken.None);
		var ownsIt = owner.Object.DBRef.SameObjectAs(staff.Object.DBRef);
		if ((request.Debug || request.Verbose) && !ownsIt)
		{
			target.Attributes.Add(await AttributeBeforeAsync(obj, DebugForwardList, others));
		}

		if (request.Hearing && await HearingRefusalAsync(obj, staff) is null)
		{
			if (!await obj.HasFlag("AUDIBLE")) target.Flags.Add("AUDIBLE");
			target.Attributes.Add(await AttributeBeforeAsync(obj, ForwardList, others));
		}

		return target;
	}

	/// <param name="others">The staff of the other running captures: an inherited list a parent's capture added them
	/// to is copied without them, so they stop hearing this object when their own capture ends.</param>
	private async ValueTask<AttributeBefore> AttributeBeforeAsync(AnySharpObject obj, string name,
		IReadOnlyList<string> others)
	{
		var own = await attributes.GetAttributeAsync(obj, obj, name, IAttributeService.AttributeMode.SystemSet, parent: false);
		if (own is SharpAttribute[] { Length: > 0 } chain)
		{
			var leaf = chain[^1];
			var owner = await leaf.Owner.WithCancellation(CancellationToken.None);
			return new AttributeBefore
			{
				Name = name,
				Existed = true,
				Value = MarkupTextSerializer.Serialize(leaf.Value),
				Owner = owner?.Object.DBRef.ToString()
			};
		}

		// An inherited list keeps reaching who it reached: the object's own copy starts from it.
		var inherited = await attributes.GetAttributeAsync(obj, obj, name, IAttributeService.AttributeMode.SystemSet, parent: true);
		return new AttributeBefore
		{
			Name = name,
			Existed = false,
			Inherited = inherited is SharpAttribute[] { Length: > 0 } parentChain
				? string.Join(' ', parentChain[^1].Value.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries)
					.Where(word => !others.Any(other => SameObject(word, other))))
				: null
		};
	}

	private async ValueTask ApplyAsync(CaptureTarget target, AnySharpObject obj, string staffObjid, CancellationToken ct)
	{
		foreach (var name in target.Flags)
		{
			if (await mediator.Send(new GetObjectFlagQuery(name), ct) is { } flag)
			{
				await mediator.Send(new SetObjectFlagCommand(obj, flag), ct);
			}
		}

		var objectOwner = await obj.Object().Owner.WithCancellation(ct);
		foreach (var before in target.Attributes)
		{
			var current = before.Existed ? MarkupTextSerializer.Deserialize(before.Value!).ToPlainText() : before.Inherited ?? "";
			var words = current.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (words.Any(word => SameObject(word, staffObjid)))
			{
				before.Unchanged = true;
				continue;
			}

			var owner = await OwnerAsync(before.Owner, ct) ?? objectOwner;
			before.Written = string.Join(' ', [.. words, staffObjid]);
			await mediator.Send(new SetAttributeCommand(obj.Object().DBRef, [before.Name],
				MarkupText.Plain(before.Written), owner), ct);
		}
	}

	/// <summary>
	/// Puts every target back, one failure not stopping the rest. Answers with what could not be put back, and the
	/// targets whose writes failed, which a later attempt may still put back.
	/// </summary>
	private async ValueTask<(List<string> Problems, List<CaptureTarget> Again)> RestoreAllAsync(
		IEnumerable<CaptureTarget> targets)
	{
		var problems = new List<string>();
		var again = new List<CaptureTarget>();
		foreach (var target in targets)
		{
			try
			{
				if (await RestoreAsync(target, problems, CancellationToken.None))
				{
					again.Add(target);
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Debug capture could not put back {Objid}", target.Objid);
				problems.Add($"{target.Name} ({target.Objid}) could not be put back.");
				again.Add(target);
			}
		}

		return (problems, again);
	}

	/// <summary>
	/// Puts <paramref name="target"/> back, adding what could not be to <paramref name="problems"/>. True when a write
	/// failed, so trying again may still put it back.
	/// </summary>
	private async ValueTask<bool> RestoreAsync(CaptureTarget target, List<string> problems, CancellationToken ct)
	{
		var failed = false;
		if (await ObjectAsync(target.Objid, ct) is not { } obj)
		{
			problems.Add($"{target.Name} ({target.Objid}) no longer exists.");
			return false;
		}

		foreach (var name in target.Flags)
		{
			if (await mediator.Send(new GetObjectFlagQuery(name), ct) is not { } flag
					|| !await mediator.Send(new UnsetObjectFlagCommand(obj, flag), ct) && await obj.HasFlag(name))
			{
				problems.Add($"{name} could not be cleared on {target.Name}.");
				failed = true;
			}
		}

		foreach (var before in target.Attributes.Where(a => !a.Unchanged))
		{
			try
			{
				// Someone else changed the list while the capture ran: their change stays.
				if (before.Written is not null && await OwnValueAsync(obj, before.Name) != before.Written)
				{
					problems.Add($"{before.Name} on {target.Name} was changed during the capture, so it was left as it is.");
					continue;
				}

				if (!before.Existed)
				{
					await mediator.Send(new ClearAttributeCommand(obj.Object().DBRef, [before.Name]), ct);
					continue;
				}

				var owner = await OwnerAsync(before.Owner, ct) ?? await obj.Object().Owner.WithCancellation(ct);
				await mediator.Send(new SetAttributeCommand(obj.Object().DBRef, [before.Name],
					MarkupTextSerializer.Deserialize(before.Value!), owner), ct);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogError(ex, "Debug capture could not put back {Attribute} on {Objid}", before.Name, target.Objid);
				problems.Add($"{before.Name} on {target.Name} could not be put back.");
				failed = true;
			}
		}

		return failed;
	}

	/// <summary>
	/// Null when what <paramref name="obj"/> hears can be sent to <paramref name="staff"/>, else why not. PennMUSH's
	/// <c>Can_Forward</c> is checked again for every line a FORWARDLIST delivers, so a list it refuses would carry
	/// nothing.
	/// </summary>
	private async ValueTask<string?> HearingRefusalAsync(AnySharpObject obj, SharpPlayer staff)
	{
		if (!obj.IsThing)
		{
			return obj.IsPlayer
				? "Only things forward what they hear here."
				: "Rooms and exits are left alone: AUDIBLE would carry their sound to other rooms.";
		}

		return await ForwardListRestriction.MayForwardToAsync(permissions, obj, staff, isMail: false)
			? null
			: "It may not forward to you. Add it to your @lock/forward, or own it.";
	}

	private async ValueTask<AnySharpObject?> ObjectAsync(string objid, CancellationToken ct)
		=> DBRef.TryParse(objid, out var parsed) && parsed is { } reference
			&& await mediator.Send(new GetObjectNodeQuery(reference), ct) is AnySharpObject obj
			&& obj.Object().DBRef.SameObjectAs(reference)
				? obj
				: null;

	/// <summary>The plain text of the object's own copy of <paramref name="name"/>, or null when it has none.</summary>
	private async ValueTask<string?> OwnValueAsync(AnySharpObject obj, string name)
		=> await attributes.GetAttributeAsync(obj, obj, name, IAttributeService.AttributeMode.SystemSet, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
			? chain[^1].Value.ToPlainText()
			: null;

	/// <summary>Whether a forward-list word names the object <paramref name="objid"/> names.</summary>
	private static bool SameObject(string word, string objid)
		=> DBRef.TryParse(word, out var a) && a is { } left && DBRef.TryParse(objid, out var b) && b is { } right
			&& left.SameObjectAs(right);

	/// <summary>The attribute's recorded owner, when that player still exists.</summary>
	private async ValueTask<SharpPlayer?> OwnerAsync(string? objid, CancellationToken ct)
		=> objid is not null && await ObjectAsync(objid, ct) is SharpPlayer player ? player : null;

	private async ValueTask<List<LeftoverCapture>> UnrestoredAsync()
		=> _unrestored ??= (await serverData.GetExpandedServerDataAsync<DebugCaptureLeftovers>())?.Captures ?? [];

	private async ValueTask SaveLeftoversAsync()
	{
		var unrestored = await UnrestoredAsync();
		await serverData.SetExpandedServerDataAsync(new DebugCaptureLeftovers
		{
			Captures =
			[
				.. unrestored,
				.. _captures.Values.Where(c => !c.Finished).Select(c => new LeftoverCapture
				{
					Id = c.Id,
					PackageId = c.PackageId,
					Targets = c.Targets
				})
			]
		});
	}

	private sealed class Capture(string id, string packageId, string staffObjid, string staffName, int staffNumber,
		DateTimeOffset startedAt, DateTimeOffset expiresAt)
	{
		public string Id { get; } = id;
		public string PackageId { get; } = packageId;
		public string StaffObjid { get; } = staffObjid;
		public string StaffName { get; } = staffName;
		public int StaffNumber { get; } = staffNumber;
		public DateTimeOffset StartedAt { get; } = startedAt;
		public DateTimeOffset ExpiresAt { get; } = expiresAt;
		public DateTimeOffset LastSeen { get; set; } = startedAt;
		public CommandTranscript Transcript { get; } = new(DebugCaptureLimits.MaxLength);
		public IDisposable? Watch { get; set; }
		public List<CaptureTarget> Targets { get; } = [];
		public ImmutableList<string> Problems { get; set; } = [];
		public bool Finished { get; set; }

		public DebugCaptureDto ToDto(int from)
		{
			var lines = Transcript.Lines;
			return new DebugCaptureDto(Id, PackageId, StaffObjid, StartedAt, ExpiresAt,
				[.. Targets.Select(t => new DebugCaptureTargetDto(t.Objid, t.Name, t.Changes))],
				[.. lines.Skip(Math.Clamp(from, 0, lines.Count))], lines.Count, Transcript.Truncated, Finished, [.. Problems]);
		}
	}
}

/// <summary>
/// Expanded server data: what each running capture changed, written before it changes anything, so a capture a
/// restart cut short is put back when the server starts again.
/// </summary>
internal sealed class DebugCaptureLeftovers
{
	public List<LeftoverCapture> Captures { get; set; } = [];
}

/// <summary>One capture's record in <see cref="DebugCaptureLeftovers"/>.</summary>
internal sealed class LeftoverCapture
{
	public string Id { get; set; } = "";
	public string PackageId { get; set; } = "";
	public List<CaptureTarget> Targets { get; set; } = [];
}

/// <summary>What a capture changed on one object, and what it was before.</summary>
internal sealed class CaptureTarget
{
	public string Objid { get; set; } = "";
	public string Name { get; set; } = "";

	/// <summary>The flags the capture set; each one was not set before.</summary>
	public List<string> Flags { get; set; } = [];

	/// <summary>The attributes the capture wrote.</summary>
	public List<AttributeBefore> Attributes { get; set; } = [];

	/// <summary>The flags and attributes changed, for the portal.</summary>
	[JsonIgnore]
	public IReadOnlyList<string> Changes => [.. Flags, .. Attributes.Where(a => !a.Unchanged).Select(a => a.Name)];
}

/// <summary>One attribute as it was before a capture wrote it.</summary>
internal sealed class AttributeBefore
{
	public string Name { get; set; } = "";

	/// <summary>Whether the object had its own copy.</summary>
	public bool Existed { get; set; }

	/// <summary>Its stored markup, when it existed.</summary>
	public string? Value { get; set; }

	/// <summary>The objid of its owner, when it existed.</summary>
	public string? Owner { get; set; }

	/// <summary>The value inherited from a parent, which the object's own copy started from.</summary>
	public string? Inherited { get; set; }

	/// <summary>The value the capture wrote; it is put back only while the object still holds exactly this.</summary>
	public string? Written { get; set; }

	/// <summary>The staff member was already on the list, so nothing was written.</summary>
	public bool Unchanged { get; set; }
}
