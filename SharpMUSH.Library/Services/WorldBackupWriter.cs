using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Everything about taking a backup that is the same whatever the database is: writing the copy
/// aside, moving it into place only once complete, repointing <c>latest</c>, applying retention, and
/// listing what is on disk. A provider supplies only the part that differs — filling one directory
/// with its own world — as the <c>writePayload</c> delegate.
///
/// <para>Shared rather than reimplemented per provider because these are the parts that are easy to
/// get subtly wrong and expensive to get wrong quietly: a half-written copy a snapshot tool picks up,
/// or retention deleting the copy just made. One implementation, one set of tests.</para>
/// </summary>
public sealed partial class WorldBackupWriter(
	WorldBackupOptions options,
	Func<string, CancellationToken, ValueTask> writePayload,
	ILogger logger,
	TimeProvider time)
{
	/// <summary>
	/// On the system clock. Kept as its own overload rather than an optional parameter so providers
	/// already compiled against the three-argument constructor still bind to it.
	/// </summary>
	public WorldBackupWriter(WorldBackupOptions options, Func<string, CancellationToken, ValueTask> writePayload,
		ILogger logger)
		: this(options, writePayload, logger, TimeProvider.System)
	{
	}

	/// <summary>Prefix for a copy still being written. Hidden, and never matched by <see cref="NameRegex"/>.</summary>
	public const string IncomingPrefix = ".incoming-";

	/// <summary>Name of the pointer at the newest copy.</summary>
	private const string LatestName = "latest";

	/// <summary>Written instead of the pointer where the platform refuses symlinks.</summary>
	private const string LatestFallbackName = "latest.txt";

	private const string StampFormat = "yyyyMMdd-HHmmss-fff";

	/// <summary>
	/// Serialises runs. The scheduled backup and a wizard typing the command can arrive together, and
	/// two copies at once would double the disk traffic for no gain — and race over retention.
	/// </summary>
	private readonly SemaphoreSlim _oneAtATime = new(1, 1);

	/// <summary>
	/// The size the next copy is expected to be, for the free-space check a run makes before it writes
	/// anything. Unset, a run skips the check and relies on the copy failing cleanly if the disk fills.
	/// </summary>
	public Func<long>? EstimateCopyBytes { get; init; }

	/// <summary>Free bytes on the filesystem holding a path, or -1 when unknown. Replaceable for tests.</summary>
	public Func<string, long> FreeBytes { get; init; } = DiskSpace.FreeBytes;

	/// <summary>Reads a symbolic link's target; hosts without link inspection use the text pointer.</summary>
	public Func<string, string?> ReadLinkTarget { get; init; } = path => new DirectoryInfo(path).LinkTarget;

	/// <summary>
	/// What a run must find free before it starts: the copy itself and a margin — a tenth of it, and never
	/// less than 16 MiB — for the estimate being low and for whatever else shares the disk.
	/// </summary>
	public static long RequiredFreeBytes(long copyBytes) => copyBytes + Math.Max(copyBytes / 10, 16L << 20);

	public string Root => options.Root;

	public int Keep => Math.Max(options.Keep, 1);

	public TimeSpan ScheduledInterval => options.Interval;

	public ValueTask<Result<WorldBackup>> CreateAsync(CancellationToken ct = default)
		=> CreateAsync(new BackupProvenance("automatic safeguard"), ct);

	public async ValueTask<Result<WorldBackup>> CreateAsync(BackupProvenance provenance, CancellationToken ct = default)
	{
		await _oneAtATime.WaitAsync(ct);
		try
		{
			var staging = Path.Join(options.Root, IncomingPrefix + Guid.NewGuid().ToString("N")[..8]);
			// Taken once, at the check, and reused to explain a failure: asking again then would ask a
			// store that may be the very thing that failed.
			var required = -1L;
			try
			{
				// Inside the handler: an unwritable or unreachable root is a failure to report like any
				// other, not an exception thrown out of the command a wizard just typed.
				Directory.CreateDirectory(options.Root);

				// Before anything is written: the existing copies are only pruned once the new one is
				// complete, so the new copy has to fit beside all of them.
				required = EstimateCopyBytes is { } estimate ? RequiredFreeBytes(estimate()) : -1;
				if (required >= 0 && InsufficientSpace(required) is { Length: > 0 } shortfall)
				{
					logger.LogWarning("World backup into {Root} not started: {Reason}", options.Root, shortfall);
					return new Error<string>(shortfall);
				}

				Directory.CreateDirectory(staging);
				logger.LogInformation("Writing a world backup into {Path}", staging);
				var createdAt = time.GetUtcNow();
				await writePayload(staging, ct);
				await File.WriteAllTextAsync(Path.Join(staging, "backup.json"),
					JsonSerializer.Serialize(new WorldBackupMetadata(1, createdAt, provenance, true)), ct);

				var final = Path.Join(options.Root, NextName());
				Directory.Move(staging, final);
				PointLatestAt(final);
				Prune();

				var backup = Describe(new DirectoryInfo(final), LatestTarget());
				logger.LogInformation("World backup {Name} written ({Bytes} bytes)", backup.Name, backup.SizeBytes);
				return backup;
			}
			catch (OperationCanceledException)
			{
				// Shutdown, not a failure to report: clean up and let it through.
				TryDelete(staging);
				throw;
			}
			catch (Exception ex)
			{
				// The half-written copy goes; the copies already on disk were never touched, because pruning
				// only follows a complete one.
				TryDelete(staging);
				logger.LogError(ex, "World backup into {Root} failed", options.Root);
				var shortfall = required >= 0 ? InsufficientSpace(required) : string.Empty;
				return new Error<string>(shortfall.Length > 0 ? $"{ex.Message} ({shortfall})" : ex.Message);
			}
		}
		finally
		{
			_oneAtATime.Release();
		}
	}

	/// <summary>Why <paramref name="required"/> bytes will not fit in the backup root, or empty when they
	/// will (or when free space cannot be read).</summary>
	private string InsufficientSpace(long required)
	{
		var free = FreeBytes(options.Root);
		return free >= 0 && free < required
			? $"not enough disk for a new copy: it needs about {required} bytes free in {options.Root}, and {free} are. "
				+ $"Free space there, or keep fewer copies (currently {Keep})"
			: string.Empty;
	}

	public IReadOnlyList<WorldBackup> List()
	{
		var latestTarget = LatestTarget();
		return BackupDirectories()
			.OrderByDescending(d => d.Name, StringComparer.Ordinal)
			.Select(directory => Describe(directory, latestTarget))
			.ToArray();
	}

	private IEnumerable<DirectoryInfo> BackupDirectories()
	{
		if (!Directory.Exists(options.Root)) return [];

		return new DirectoryInfo(options.Root)
			.EnumerateDirectories()
			// The timestamped name is what makes a directory a backup, and everything else in the root
			// is deliberately named so it fails this: the `latest` pointer (one of these copies under
			// another name, which counted twice would let retention delete a real one in its place) and
			// a copy still being written.
			.Where(d => NameRegex().IsMatch(d.Name));
	}

	/// <summary>
	/// A UTC timestamp, which sorts chronologically as text — so retention and "newest first" both
	/// come from an ordinal sort of the names, with no stat call.
	///
	/// <para>Always strictly after the newest copy on disk: where the clock has not moved past it (two
	/// copies in one millisecond, or a clock stepped back) the stamp is taken a millisecond after it
	/// instead. Checking only whether the name is free is not enough — retention frees the oldest
	/// names, and a new copy reusing one would sort oldest and be pruned the moment it was written.</para>
	/// </summary>
	private string NextName()
	{
		var clock = time.GetUtcNow().UtcDateTime;
		// To the millisecond the name carries, so "later than the newest" means a different name.
		var now = clock.AddTicks(-(clock.Ticks % TimeSpan.TicksPerMillisecond));
		var newest = BackupDirectories().Select(d => d.Name).Max(StringComparer.Ordinal);
		if (newest is not null
				&& DateTime.TryParseExact(newest[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture,
					DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var last)
				&& now <= last)
		{
			now = last.AddMilliseconds(1);
		}

		return now.ToString(StampFormat, CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Repoints <c>latest</c> at <paramref name="target"/>, relatively, so the pointer still resolves
	/// when the directory is mounted somewhere else — which is the whole point on a container volume.
	/// Where symlinks are not permitted (Windows without developer mode), a <c>latest.txt</c> naming
	/// the directory takes their place: a convenience for whoever is looking, never something the
	/// backup itself depends on, so failing to write it must not fail the run.
	/// </summary>
	private void PointLatestAt(string target) => PointLatestAt(options.Root, target, logger);

	/// <inheritdoc cref="PointLatestAt(string)"/>
	internal static void PointLatestAt(string root, string target, ILogger logger)
	{
		var name = Path.GetFileName(target);
		var link = Path.Join(root, LatestName);
		try
		{
			var existing = new DirectoryInfo(link);
			// Directory.Delete removes the link itself, never what it points at.
			if (existing.Exists) existing.Delete();

			Directory.CreateSymbolicLink(link, name);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
		{
			logger.LogDebug(ex, "Could not point {Link} at {Name}; writing {Fallback} instead", link, name,
				LatestFallbackName);
			try
			{
				File.WriteAllText(Path.Join(root, LatestFallbackName), name);
			}
			catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException)
			{
				logger.LogWarning(fallback, "Could not record the newest backup's name in {Root}", root);
			}
		}
	}

	/// <summary>
	/// Deletes everything past <see cref="Keep"/>, oldest first. Best-effort per copy: one directory
	/// that will not delete — a snapshot tool holding it open, say — must not stop the others going,
	/// and must not fail a backup that has already been written.
	/// </summary>
	private void Prune()
	{
		foreach (var stale in List().Skip(Keep))
		{
			logger.LogInformation("Deleting superseded world backup {Name}", stale.Name);
			TryDelete(stale.Path);
		}
	}

	private void TryDelete(string path)
	{
		if (!Directory.Exists(path)) return;
		try
		{
			Directory.Delete(path, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			logger.LogWarning(ex, "Could not delete {Path}", path);
		}
	}

	private WorldBackup Describe(DirectoryInfo directory, string? latestTarget)
	{
		var createdAt = DateTime.TryParseExact(directory.Name[..Math.Min(StampFormat.Length, directory.Name.Length)],
			StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
			out var stamp)
			? new DateTimeOffset(stamp, TimeSpan.Zero)
			: new DateTimeOffset(directory.CreationTimeUtc, TimeSpan.Zero);

		var size = directory.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

		WorldBackupMetadata? metadata = null;
		var status = "legacy; completion unrecorded";
		var metadataPath = Path.Join(directory.FullName, "backup.json");
		var metadataPresent = File.Exists(metadataPath);
		if (metadataPresent)
		{
			try
			{
				metadata = JsonSerializer.Deserialize<WorldBackupMetadata>(File.ReadAllText(metadataPath));
				if (metadata is not { Version: 1, Complete: true, Provenance: not null }
					|| metadata.CreatedAt == default || string.IsNullOrWhiteSpace(metadata.Provenance.Trigger))
				{
					metadata = null;
					status = "invalid metadata; not recoverable";
				}
				else status = "complete";
			}
			catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
			{
				status = "unreadable metadata; not recoverable";
			}
		}

		return new WorldBackup(directory.Name, directory.FullName, metadata?.CreatedAt ?? createdAt, size)
		{
			Provenance = metadata?.Provenance,
			Status = status,
			IsRecoverable = !metadataPresent || metadata is not null,
			IsLatest = latestTarget == directory.Name
		};
	}

	private string? LatestTarget()
	{
		try
		{
			if (ReadLinkTarget(Path.Join(options.Root, LatestName)) is { } target) return Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
		{
			// Link inspection can be unavailable on the same hosts that need the text pointer.
			// Keep its read independent, so a failed link probe cannot hide a valid fallback.
		}

		try
		{
			var fallback = Path.Join(options.Root, LatestFallbackName);
			return File.Exists(fallback) ? File.ReadAllText(fallback).Trim() : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	/// Matches <see cref="StampFormat"/>, plus the same-millisecond suffix older versions added, so
	/// copies they wrote are still listed and pruned.
	/// </summary>
	[GeneratedRegex(@"^\d{8}-\d{6}-\d{3}(-\d+)?$")]
	private static partial Regex NameRegex();
}
