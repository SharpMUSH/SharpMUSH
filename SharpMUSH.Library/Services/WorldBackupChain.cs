using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The on-disk form of incremental world backups, and the restore that reads it back.
///
/// <para>A chain is one directory, named for its first restore point. That point holds every page of
/// the world image; each later point holds only the pages that differ from the point before it. A
/// point is two files, written once and never changed: <c>&lt;name&gt;.pages</c> and
/// <c>&lt;name&gt;.json</c> (<see cref="WorldBackupPoint"/>). Restoring a point writes the full copy, then
/// every increment up to that point in order, each page at its own offset, and cuts the file to the
/// point's page count. The result must hash to the point's <see cref="WorldBackupPoint.ImageSha256"/>,
/// which was taken from the image itself when the point was written, so a restore either reproduces
/// that image byte for byte or reports that it did not.</para>
///
/// <para>A <c>.pages</c> file is a 24-byte header (<c>SMPAGES1</c>, page size as a 32-bit integer, four
/// reserved bytes, the image's page count as a 64-bit integer) followed by runs: the first page's number
/// (64-bit), how many pages follow (32-bit), then those pages. Integers are little-endian.</para>
/// </summary>
public static partial class WorldBackupChain
{
	public const string PagesExtension = ".pages";
	public const string PointExtension = ".json";

	/// <summary>The per-page hashes of a chain's newest point, which the next increment compares against.</summary>
	public const string HashesExtension = ".hashes";

	/// <summary>Suffix of a file still being written. Never read as part of a chain.</summary>
	public const string IncomingSuffix = ".incoming";

	/// <summary>Name of the world file a restore writes, which is LMDB's.</summary>
	public const string WorldFileName = "data.mdb";

	public static ReadOnlySpan<byte> PagesMagic => "SMPAGES1"u8;
	public static ReadOnlySpan<byte> HashesMagic => "SMHASH01"u8;
	public const int HeaderBytes = 24;
	public const int RunHeaderBytes = 12;
	public const int HashBytes = 16;

	public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

	/// <summary>A restore point read from a chain directory, and whether everything it needs is there.</summary>
	/// <param name="Point">The point's metadata.</param>
	/// <param name="ChainPath">The chain directory.</param>
	/// <param name="Bytes">What its two files take on disk.</param>
	/// <param name="Problem">Why it cannot be restored, or empty when it can.</param>
	public sealed record ChainPoint(WorldBackupPoint Point, string ChainPath, long Bytes, string Problem)
	{
		public string PagesPath => Path.Join(ChainPath, Point.Name + PagesExtension);
		public bool IsRestorable => Problem.Length == 0;
	}

	/// <summary>What a restore wrote.</summary>
	public sealed record RestoredWorld(WorldBackupPoint Point, string Path, long Bytes, int Applied);

	/// <summary>
	/// The points in one chain directory, oldest first. A point whose own files are missing or unreadable, or
	/// that follows one that cannot be restored, is still listed, with the reason, since every later point
	/// depends on it.
	/// </summary>
	public static IReadOnlyList<ChainPoint> Read(string chainPath)
	{
		if (!Directory.Exists(chainPath)) return [];

		var chain = Path.GetFileName(chainPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
		var points = new List<ChainPoint>();
		foreach (var file in Directory.EnumerateFiles(chainPath, "*" + PointExtension))
		{
			var name = Path.GetFileNameWithoutExtension(file);
			if (!NameRegex().IsMatch(name)) continue;
			points.Add(ReadPoint(chainPath, chain, name, file));
		}

		var ordered = points.OrderBy(p => p.Point.Sequence).ThenBy(p => p.Point.Name, StringComparer.Ordinal).ToList();
		for (var i = 0; i < ordered.Count; i++)
		{
			var current = ordered[i];
			if (!current.IsRestorable) continue;
			var expectedPrevious = i == 0 ? null : ordered[i - 1].Point.Name;
			var problem = (i, current.Point) switch
			{
				(0, { Sequence: not 0 }) => "the chain's full copy is missing",
				(_, var point) when point.Sequence != i => $"increment {i} of this chain is missing",
				(_, var point) when point.Previous != expectedPrevious => $"it does not follow {expectedPrevious}",
				(> 0, _) when !ordered[i - 1].IsRestorable => $"it depends on {ordered[i - 1].Point.Name}, which cannot be restored",
				_ => string.Empty
			};
			if (problem.Length > 0) ordered[i] = current with { Problem = problem };
		}

		return ordered;
	}

	private static ChainPoint ReadPoint(string chainPath, string chain, string name, string file)
	{
		var pages = Path.Join(chainPath, name + PagesExtension);
		var bytes = SafeLength(file) + SafeLength(pages);
		var placeholder = new WorldBackupPoint(0, name, chain, int.MaxValue, null, StampTime(name) ?? DateTimeOffset.MinValue,
			new BackupProvenance("unknown"), 0, 0, string.Empty, string.Empty, 0);
		try
		{
			var point = JsonSerializer.Deserialize<WorldBackupPoint>(File.ReadAllText(file), Json);
			return point switch
			{
				null => new ChainPoint(placeholder, chainPath, bytes, "its metadata is empty"),
				{ Format: not WorldBackupPoint.CurrentFormat } => new ChainPoint(placeholder, chainPath, bytes,
					$"it was written in format {point.Format}, which this server does not read"),
				_ when point.Name != name || point.Chain != chain => new ChainPoint(placeholder, chainPath, bytes,
					"its metadata names another point"),
				{ PageSize: <= 0 } or { ImagePages: < 2 } or { Provenance: null } => new ChainPoint(placeholder, chainPath, bytes,
					"its metadata is incomplete"),
				_ when !File.Exists(pages) => new ChainPoint(point, chainPath, bytes, $"{name}{PagesExtension} is missing"),
				_ => new ChainPoint(point, chainPath, bytes, string.Empty)
			};
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
			return new ChainPoint(placeholder, chainPath, bytes, "its metadata cannot be read");
		}
	}

	/// <summary>
	/// The chain directories under <paramref name="root"/>, newest first. Only a timestamp-named directory is a
	/// chain: the <c>latest</c> pointer, copies still being written and <c>pre-package</c> are not.
	/// </summary>
	public static IEnumerable<string> Chains(string root)
		=> Directory.Exists(root)
			? new DirectoryInfo(root).EnumerateDirectories()
				.Where(d => NameRegex().IsMatch(d.Name) && d.LinkTarget is null)
				.Select(d => d.FullName)
				.OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
			: [];

	/// <summary>
	/// Rebuilds the world as it was at <paramref name="pointName"/> (the newest point under
	/// <paramref name="root"/> when null) into <paramref name="target"/>, as <c>data.mdb</c>. The target must
	/// not already hold a world. The file is written aside and moved into place only once its hash matches
	/// the one the point recorded.
	/// </summary>
	public static Result<RestoredWorld> Restore(string root, string? pointName, string target,
		CancellationToken cancellationToken = default)
	{
		var all = Chains(root).SelectMany(Read).ToList();
		if (all.Count == 0) return new Error<string>($"there are no restore points under {root}");

		var chosen = pointName is null or "latest"
			? all.MaxBy(p => p.Point.Name, StringComparer.Ordinal)
			: all.FirstOrDefault(p => p.Point.Name == pointName);
		if (chosen is null) return new Error<string>($"there is no restore point named {pointName} under {root}");

		return RestorePoint(chosen, target, cancellationToken);
	}

	/// <summary>Rebuilds one point of a chain into <paramref name="target"/>. See <see cref="Restore"/>.</summary>
	public static Result<RestoredWorld> RestorePoint(ChainPoint chosen, string target, CancellationToken cancellationToken = default)
	{
		if (!chosen.IsRestorable)
			return new Error<string>($"restore point {chosen.Point.Name} cannot be restored: {chosen.Problem}");

		var world = Path.Join(target, WorldFileName);
		if (File.Exists(world))
			return new Error<string>($"{target} already holds a world; restore into an empty directory");

		var chain = Read(chosen.ChainPath).TakeWhile(p => p.Point.Sequence <= chosen.Point.Sequence).ToList();
		var incoming = world + IncomingSuffix;
		try
		{
			Directory.CreateDirectory(target);
			using (var output = new FileStream(incoming, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
			{
				foreach (var step in chain)
				{
					cancellationToken.ThrowIfCancellationRequested();
					if (Apply(step, output, chosen.Point.PageSize, cancellationToken) is { Length: > 0 } failed)
						return Fail(incoming, $"restore point {step.Point.Name} {failed}");
				}

				output.SetLength(chosen.Point.ImagePages * chosen.Point.PageSize);
				output.Flush(flushToDisk: true);
				output.Position = 0;
				var hash = Convert.ToHexStringLower(SHA256.HashData(output));
				if (hash != chosen.Point.ImageSha256)
					return Fail(incoming, $"the rebuilt world does not match restore point {chosen.Point.Name} (SHA-256 {hash}, expected {chosen.Point.ImageSha256})");
			}

			File.Move(incoming, world);
			return new RestoredWorld(chosen.Point, world, new FileInfo(world).Length, chain.Count);
		}
		catch (OperationCanceledException)
		{
			TryDelete(incoming);
			throw;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return Fail(incoming, ex.Message);
		}
	}

	private static Result<RestoredWorld> Fail(string incoming, string reason)
	{
		TryDelete(incoming);
		return new Error<string>(reason);
	}

	/// <summary>
	/// Writes one point's pages into <paramref name="output"/> at their offsets, after checking the file is the one
	/// the point recorded. Returns why it could not, or empty.
	/// </summary>
	private static string Apply(ChainPoint step, FileStream output, int pageSize, CancellationToken cancellationToken)
	{
		if (step.Point.PageSize != pageSize) return $"has {step.Point.PageSize}-byte pages, not {pageSize}";

		using var input = new FileStream(step.PagesPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
		var fileHash = Convert.ToHexStringLower(SHA256.HashData(input));
		if (fileHash != step.Point.PagesSha256) return $"has a damaged {PagesExtension} file (SHA-256 {fileHash}, expected {step.Point.PagesSha256})";
		input.Position = 0;

		Span<byte> header = stackalloc byte[HeaderBytes];
		if (input.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) != HeaderBytes || !header[..8].SequenceEqual(PagesMagic)
				|| BinaryPrimitives.ReadInt32LittleEndian(header[8..]) != pageSize)
			return $"has a {PagesExtension} file this server cannot read";

		Span<byte> run = stackalloc byte[RunHeaderBytes];
		var buffer = new byte[pageSize];
		var written = 0L;
		while (true)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var read = input.ReadAtLeast(run, RunHeaderBytes, throwOnEndOfStream: false);
			if (read == 0) break;
			if (read != RunHeaderBytes) return $"has a truncated {PagesExtension} file";
			var first = BinaryPrimitives.ReadInt64LittleEndian(run);
			var count = BinaryPrimitives.ReadUInt32LittleEndian(run[8..]);
			output.Position = first * pageSize;
			for (var i = 0u; i < count; i++)
			{
				if (input.ReadAtLeast(buffer, pageSize, throwOnEndOfStream: false) != pageSize)
					return $"has a truncated {PagesExtension} file";
				output.Write(buffer);
			}

			written += count;
		}

		return written == step.Point.PagesWritten ? string.Empty : $"carries {written} pages, not the {step.Point.PagesWritten} it recorded";
	}

	/// <summary>Reads a chain point's per-page hashes, or null when the file is absent or does not match.</summary>
	public static byte[]? ReadHashes(string path, int pageSize)
	{
		try
		{
			if (!File.Exists(path)) return null;
			var bytes = File.ReadAllBytes(path);
			if (bytes.Length < HeaderBytes || !bytes.AsSpan(0, 8).SequenceEqual(HashesMagic)
					|| BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)) != pageSize)
				return null;
			var count = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(16));
			return bytes.Length - HeaderBytes == count * HashBytes ? bytes[HeaderBytes..] : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>The time a timestamp name stands for, or null when it is not one.</summary>
	public static DateTimeOffset? StampTime(string name)
		=> name.Length >= StampFormat.Length && DateTime.TryParseExact(name[..StampFormat.Length], StampFormat,
			CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamp)
			? new DateTimeOffset(stamp, TimeSpan.Zero)
			: null;

	public const string StampFormat = "yyyyMMdd-HHmmss-fff";

	private static long SafeLength(string path)
	{
		try
		{
			return File.Exists(path) ? new FileInfo(path).Length : 0;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return 0;
		}
	}

	internal static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path)) File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Left for the next run or an operator: never a reason to fail the one that is reporting.
		}
	}

	[GeneratedRegex(@"^\d{8}-\d{6}-\d{3}$")]
	public static partial Regex NameRegex();
}
