using System.Buffers.Binary;
using System.Globalization;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Streams the provider's consistent image of the world into <paramref name="consume"/>, and returns once both the
/// copy and the consumer have finished. The image is the world file page for page: page <c>n</c> at offset
/// <c>n × page size</c>.
/// </summary>
public delegate Task WorldImageReader(Func<Stream, CancellationToken, Task> consume, CancellationToken cancellationToken);

/// <summary>
/// Takes the world's backups as incremental restore points (<see cref="WorldBackupChain"/>): the first run of a
/// chain writes every page, each later run only the pages that changed since the run before, found by comparing
/// each page's hash with the one recorded last time. Nothing but those files is written; the image itself only
/// passes through memory.
///
/// <para>A chain ends, and the next run starts a new one with a full copy, once its increments add up to the size
/// of its full copy, so restoring never has to apply more than about twice the world. <see cref="Keep"/> counts
/// chains: the oldest go once there are more, and with them every point in them.</para>
///
/// <para>Every file is written once and never changed, under a name no other point uses, so a snapshot tool
/// reading the directory finds the files it already has unchanged and only the new point's files new.</para>
/// </summary>
public sealed class IncrementalWorldBackupWriter(
	WorldBackupOptions options,
	Func<int> pageSize,
	WorldImageReader readImage,
	ILogger logger,
	TimeProvider time)
{
	/// <summary>Pages gathered before they are written out as one run.</summary>
	private const int RunPages = 64;

	private readonly SemaphoreSlim _oneAtATime = new(1, 1);

	public string Root => options.Root;

	/// <summary>How many chains survive a run. Each is one full copy and the increments taken on top of it.</summary>
	public int Keep => Math.Max(options.Keep, 1);

	public TimeSpan ScheduledInterval => options.Interval;

	/// <summary>The size of a full copy, for the free-space check a run makes before it writes. Unset skips it.</summary>
	public Func<long>? EstimateCopyBytes { get; init; }

	/// <summary>Free bytes on the filesystem holding a path, or -1 when unknown. Replaceable for tests.</summary>
	public Func<string, long> FreeBytes { get; init; } = DiskSpace.FreeBytes;

	/// <summary>Writes one restore point: a new chain's full copy, or an increment on the newest chain.</summary>
	public async ValueTask<Result<WorldBackup>> CreateAsync(BackupProvenance provenance, CancellationToken ct = default)
	{
		await _oneAtATime.WaitAsync(ct);
		var staging = string.Empty;
		var written = new List<string>();
		var required = -1L;
		try
		{
			Directory.CreateDirectory(options.Root);

			// A run may always turn out to be a full copy, so it has to fit beside everything kept.
			required = EstimateCopyBytes is { } estimate ? WorldBackupWriter.RequiredFreeBytes(estimate()) : -1;
			if (required >= 0 && InsufficientSpace(required) is { Length: > 0 } shortfall)
			{
				logger.LogWarning("World backup into {Root} not started: {Reason}", options.Root, shortfall);
				return new Error<string>(shortfall);
			}

			var size = pageSize();
			var name = NextName();
			var basis = Basis(size);
			var createdAt = time.GetUtcNow();

			if (basis is null)
			{
				staging = Path.Join(options.Root, WorldBackupWriter.IncomingPrefix + Guid.NewGuid().ToString("N")[..8]);
				Directory.CreateDirectory(staging);
				logger.LogInformation("Writing a full world backup {Name} into {Path}", name, staging);
				var full = await WritePointAsync(staging, name, name, 0, null, null, size, createdAt, provenance, ct);
				var chain = Path.Join(options.Root, name);
				Directory.Move(staging, chain);
				staging = string.Empty;
				WorldBackupWriter.PointLatestAt(options.Root, chain, logger);
				Prune();
				return Describe(full, chain);
			}

			logger.LogInformation("Writing world backup increment {Name} on chain {Chain}", name, basis.Chain);
			var point = await WritePointAsync(basis.ChainPath, name, basis.Chain, basis.Last.Point.Sequence + 1,
				basis.Last.Point.Name, basis.Hashes, size, createdAt, provenance, ct, written);
			// The previous point's hashes are only ever read by the run that follows it, which this was.
			WorldBackupChain.TryDelete(Path.Join(basis.ChainPath, basis.Last.Point.Name + WorldBackupChain.HashesExtension));
			WorldBackupWriter.PointLatestAt(options.Root, basis.ChainPath, logger);
			return Describe(point, basis.ChainPath);
		}
		catch (OperationCanceledException)
		{
			CleanUp(staging, written);
			throw;
		}
		catch (Exception ex)
		{
			// Nothing already on disk was touched: a point only exists once its metadata is in place, and that is
			// the last file a run writes.
			CleanUp(staging, written);
			logger.LogError(ex, "World backup into {Root} failed", options.Root);
			var shortfall = required >= 0 ? InsufficientSpace(required) : string.Empty;
			return new Error<string>(shortfall.Length > 0 ? $"{ex.Message} ({shortfall})" : ex.Message);
		}
		finally
		{
			_oneAtATime.Release();
		}
	}

	/// <summary>The chain the next point extends, with the hashes to compare against; null to start a new chain.</summary>
	private sealed record ChainBasis(string ChainPath, string Chain, WorldBackupChain.ChainPoint Last, byte[] Hashes);

	private ChainBasis? Basis(int size)
	{
		if (WorldBackupChain.Chains(options.Root).FirstOrDefault() is not { } chainPath) return null;
		var points = WorldBackupChain.Read(chainPath);
		if (points is not [var full, ..] || !full.Point.IsFull || points.Any(p => !p.IsRestorable)) return null;

		var last = points[^1];
		if (last.Point.PageSize != size) return null;

		// Once the increments weigh as much as the full copy, a fresh full copy is cheaper to restore from than
		// a longer chain, and costs no more disk.
		var incrementBytes = points.Skip(1).Sum(p => p.Bytes);
		if (incrementBytes >= full.Bytes) return null;

		var hashes = WorldBackupChain.ReadHashes(Path.Join(chainPath, last.Point.Name + WorldBackupChain.HashesExtension), size);
		return hashes is null ? null : new ChainBasis(chainPath, Path.GetFileName(chainPath), last, hashes);
	}

	/// <summary>
	/// Streams the image once: every page is hashed into the new hash table and the image hash, and written when it
	/// differs from <paramref name="previous"/> (every page, when there is none). Then the hashes, then the metadata,
	/// each moved into place only once complete.
	/// </summary>
	private async Task<WorldBackupPoint> WritePointAsync(string directory, string name, string chain, int sequence,
		string? previousName, byte[]? previous, int size, DateTimeOffset createdAt, BackupProvenance provenance,
		CancellationToken ct, List<string>? written = null)
	{
		written ??= [];
		var pagesPath = Path.Join(directory, name + WorldBackupChain.PagesExtension);
		var hashesPath = Path.Join(directory, name + WorldBackupChain.HashesExtension);
		var pointPath = Path.Join(directory, name + WorldBackupChain.PointExtension);

		var pagesIncoming = pagesPath + WorldBackupChain.IncomingSuffix;
		written.Add(pagesIncoming);
		var image = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var file = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var hashes = new MemoryStream();
		var pages = 0L;
		var changed = 0L;

		await using (var output = new FileStream(pagesIncoming, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
		{
			var header = new byte[WorldBackupChain.HeaderBytes];
			WorldBackupChain.PagesMagic.CopyTo(header);
			BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), size);
			await WriteAsync(header);

			var page = new byte[size];
			var run = new byte[size * RunPages];
			var runFirst = -1L;
			var runCount = 0;

			await readImage(async (stream, token) =>
			{
				while (true)
				{
					var read = await stream.ReadAtLeastAsync(page, size, throwOnEndOfStream: false, token);
					if (read == 0) break;
					if (read != size) throw new InvalidDataException($"the world image ended part way through page {pages}");

					image.AppendData(page);
					var hash = XxHash128.HashToUInt128(page);
					var hashBytes = new byte[WorldBackupChain.HashBytes];
					BinaryPrimitives.WriteUInt128LittleEndian(hashBytes, hash);
					hashes.Write(hashBytes);

					var offset = pages * WorldBackupChain.HashBytes;
					var same = previous is not null && offset + WorldBackupChain.HashBytes <= previous.Length
						&& BinaryPrimitives.ReadUInt128LittleEndian(previous.AsSpan((int)offset)) == hash;
					if (!same)
					{
						if (runCount > 0 && (runFirst + runCount != pages || runCount == RunPages))
						{
							await FlushRunAsync();
						}

						if (runCount == 0) runFirst = pages;
						page.CopyTo(run, runCount * size);
						runCount++;
						changed++;
					}

					pages++;
				}

				if (runCount > 0) await FlushRunAsync();
			}, ct);

			await output.FlushAsync(ct);
			output.Flush(flushToDisk: true);

			async Task FlushRunAsync()
			{
				var runHeader = new byte[WorldBackupChain.RunHeaderBytes];
				BinaryPrimitives.WriteInt64LittleEndian(runHeader, runFirst);
				BinaryPrimitives.WriteUInt32LittleEndian(runHeader.AsSpan(8), (uint)runCount);
				await WriteAsync(runHeader);
				await WriteAsync(run.AsMemory(0, runCount * size));
				runCount = 0;
			}

			async Task WriteAsync(ReadOnlyMemory<byte> bytes)
			{
				file.AppendData(bytes.Span);
				await output.WriteAsync(bytes, ct);
			}
		}

		if (pages < 2) throw new InvalidDataException($"the world image held {pages} pages; a world has at least two");

		File.Move(pagesIncoming, pagesPath);
		written.Remove(pagesIncoming);
		written.Add(pagesPath);

		var hashesIncoming = hashesPath + WorldBackupChain.IncomingSuffix;
		written.Add(hashesIncoming);
		await using (var output = new FileStream(hashesIncoming, FileMode.CreateNew, FileAccess.Write))
		{
			var header = new byte[WorldBackupChain.HeaderBytes];
			WorldBackupChain.HashesMagic.CopyTo(header);
			BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), size);
			BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), pages);
			await output.WriteAsync(header, ct);
			hashes.Position = 0;
			await hashes.CopyToAsync(output, ct);
		}

		var point = new WorldBackupPoint(WorldBackupPoint.CurrentFormat, name, chain, sequence, previousName, createdAt,
			provenance, size, pages, Convert.ToHexStringLower(image.GetHashAndReset()),
			Convert.ToHexStringLower(file.GetHashAndReset()), changed);

		// The metadata is what makes the point exist, so it goes last, and whole.
		var pointIncoming = pointPath + WorldBackupChain.IncomingSuffix;
		written.Add(pointIncoming);
		await File.WriteAllTextAsync(pointIncoming, JsonSerializer.Serialize(point, WorldBackupChain.Json), ct);
		File.Move(pointIncoming, pointPath);
		written.Remove(pointIncoming);
		File.Move(hashesIncoming, hashesPath);
		written.Clear();

		logger.LogInformation("World backup {Name} written: {Changed} of {Pages} pages", name, changed, pages);
		return point;
	}

	private void CleanUp(string staging, List<string> written)
	{
		foreach (var path in written) WorldBackupChain.TryDelete(path);
		if (staging.Length == 0 || !Directory.Exists(staging)) return;
		try
		{
			Directory.Delete(staging, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			logger.LogWarning(ex, "Could not delete {Path}", staging);
		}
	}

	/// <summary>Why <paramref name="required"/> bytes will not fit in the backup root, or empty when they will.</summary>
	private string InsufficientSpace(long required)
	{
		var free = FreeBytes(options.Root);
		return free >= 0 && free < required
			? $"not enough disk for a new copy: it needs about {required} bytes free in {options.Root}, and {free} are. "
				+ $"Free space there, or keep fewer copies (currently {Keep})"
			: string.Empty;
	}

	/// <summary>Every restore point on disk, newest first.</summary>
	public IReadOnlyList<WorldBackup> List()
	{
		var points = WorldBackupChain.Chains(options.Root)
			.SelectMany(chain => WorldBackupChain.Read(chain).Reverse())
			.OrderByDescending(p => p.Point.Name, StringComparer.Ordinal)
			.ToList();
		var latest = points.FirstOrDefault(p => p.IsRestorable)?.Point.Name;
		return points.Select(p => Describe(p) with { IsLatest = p.Point.Name == latest }).ToArray();
	}

	/// <summary>
	/// Rebuilds the newest point into a scratch directory under <see cref="Root"/>, hands it to
	/// <paramref name="check"/>, and deletes it again however the check went.
	/// </summary>
	public async ValueTask<Result<T>> CheckLatestAsync<T>(Func<WorldBackup, string, CancellationToken, Result<T>> check,
		CancellationToken ct = default)
	{
		var newest = WorldBackupChain.Chains(options.Root)
			.SelectMany(WorldBackupChain.Read)
			.MaxBy(p => p.Point.Name, StringComparer.Ordinal);
		if (newest is null) return new Error<string>("there is no backup to check yet; run @backup first");
		if (!newest.IsRestorable)
			return new Error<string>($"newest backup {newest.Point.Name} cannot be restored: {newest.Problem}; inspect @storage/backups or run @backup");

		var scratch = Path.Join(options.Root, ".check-" + Guid.NewGuid().ToString("N")[..8]);
		try
		{
			return await Task.Run(() => WorldBackupChain.RestorePoint(newest, scratch, ct) switch
			{
				WorldBackupChain.RestoredWorld => check(Describe(newest) with { IsLatest = true }, scratch, ct),
				Error<string> failed => new Error<string>($"backup {newest.Point.Name} failed the check: {failed.Value}")
			}, ct);
		}
		finally
		{
			try
			{
				if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				logger.LogWarning(ex, "Could not delete {Path}", scratch);
			}
		}
	}

	private static WorldBackup Describe(WorldBackupChain.ChainPoint p)
		=> new(p.Point.Name, p.ChainPath, p.Point.CreatedAt, p.Bytes)
		{
			Provenance = p.IsRestorable ? p.Point.Provenance : null,
			Status = (p.IsRestorable, p.Point.IsFull) switch
			{
				(false, _) => $"not recoverable: {p.Problem}",
				(true, true) => FormattableString.Invariant($"complete; full copy, {p.Point.PagesWritten} pages"),
				(true, false) => FormattableString.Invariant(
					$"complete; increment {p.Point.Sequence} on full copy {p.Point.Chain}, {p.Point.PagesWritten} of {p.Point.ImagePages} pages changed")
			},
			IsRecoverable = p.IsRestorable
		};

	private WorldBackup Describe(WorldBackupPoint point, string chainPath)
	{
		var listed = WorldBackupChain.Read(chainPath).First(p => p.Point.Name == point.Name);
		return Describe(listed) with { IsLatest = true };
	}

	/// <summary>
	/// Deletes whole chains past <see cref="Keep"/>, oldest first. Best-effort per chain: one that will not delete
	/// must not stop the others or fail the run that has already written its point.
	/// </summary>
	private void Prune()
	{
		foreach (var stale in WorldBackupChain.Chains(options.Root).Skip(Keep))
		{
			logger.LogInformation("Deleting superseded world backup chain {Name}", Path.GetFileName(stale));
			try
			{
				Directory.Delete(stale, recursive: true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				logger.LogWarning(ex, "Could not delete {Path}", stale);
			}
		}
	}

	/// <summary>
	/// A UTC timestamp strictly after every point on disk, so names sort in the order points were taken even when
	/// the clock has not moved or has stepped back.
	/// </summary>
	private string NextName()
	{
		var clock = time.GetUtcNow().UtcDateTime;
		var now = clock.AddTicks(-(clock.Ticks % TimeSpan.TicksPerMillisecond));
		var newest = WorldBackupChain.Chains(options.Root)
			.SelectMany(chain => Directory.EnumerateFiles(chain).Select(Path.GetFileName))
			.Select(file => WorldBackupChain.StampTime(file!))
			.Where(stamp => stamp is not null)
			.Max();
		if (newest is { } last && now <= last.UtcDateTime) now = last.UtcDateTime.AddMilliseconds(1);
		return now.ToString(WorldBackupChain.StampFormat, CultureInfo.InvariantCulture);
	}
}
