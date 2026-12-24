using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace SharpMUSH.Implementation.Services;

/// <summary>Where the World map's pictures are kept once drawn, and how much room they may take.</summary>
/// <param name="Folder">The folder, made on the first picture. Everything in it can be drawn again.</param>
/// <param name="MaxBytes">The most the pictures may take; the ones longest unused go first.</param>
public sealed record MapPictureOptions(string Folder, long MaxBytes)
{
	/// <summary>Names the folder; unset, it is the world path plus <c>.map-pictures</c>.</summary>
	public const string PathVariable = "SHARPMUSH_MAP_PICTURES_PATH";

	/// <summary>The most megabytes the pictures may take.</summary>
	public const string SizeVariable = "SHARPMUSH_MAP_PICTURES_MB";

	public const long DefaultMegabytes = 512;

	/// <summary>The options for the world at <paramref name="worldPath"/>, from the two variables' values.</summary>
	public static MapPictureOptions ForWorld(string worldPath, string? folder, string? megabytes) => new(
		Path.GetFullPath(folder is { Length: > 0 }
			? folder
			: worldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".map-pictures"),
		(long.TryParse(megabytes, out var size) && size > 0 ? size : DefaultMegabytes) * 1024 * 1024);
}

/// <summary>
/// The World map's drawn pictures on disk, each under a name made from what is in it. A name is worked out with a key only
/// this folder holds, so nobody can guess one, or tell from one what a map they may not see looks like.
/// </summary>
public sealed partial class MapPictureStore(MapPictureOptions options, TimeProvider time, ILogger<MapPictureStore> logger)
{
	/// <summary>How far past its limit the folder grows before the oldest pictures go, and how far under it they take it: a tenth each way.</summary>
	private const double Slack = 0.1;

	/// <summary>How old a picture's last use may be before another use is noted on disk.</summary>
	private static readonly TimeSpan NoteUseAfter = TimeSpan.FromHours(6);

	private readonly Lock _keyLock = new();
	private readonly SemaphoreSlim _trimming = new(1, 1);
	private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _drawing = new(StringComparer.Ordinal);
	private readonly SemaphoreSlim _drawers = new(Math.Max(1, Environment.ProcessorCount / 2));
	private byte[]? _key;
	private long _size = -1;

	/// <summary>The name of the picture <paramref name="contents"/> describes.</summary>
	public string Name(ReadOnlySpan<byte> contents) => Convert.ToHexStringLower(HMACSHA256.HashData(Key(), contents));

	/// <summary>Whether <paramref name="name"/> could be one <see cref="Name"/> gave.</summary>
	public static bool IsName(string name) => NamePattern().IsMatch(name);

	/// <summary>The stored picture named <paramref name="name"/>; null when it has not been drawn, or was dropped since.</summary>
	public async Task<byte[]?> ReadAsync(string name, CancellationToken ct)
	{
		var file = FileFor(name);
		try
		{
			var bytes = await File.ReadAllBytesAsync(file, ct);
			var now = time.GetUtcNow().UtcDateTime;
			if (now - File.GetLastWriteTimeUtc(file) > NoteUseAfter) File.SetLastWriteTimeUtc(file, now);
			return bytes;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	/// The picture named <paramref name="name"/>, drawn by <paramref name="draw"/> and stored when it is not there yet. Asked
	/// for twice at once it is drawn once, and only so many are drawn at a time. One that cannot be stored is still answered.
	/// </summary>
	public async Task<byte[]> GetAsync(string name, Func<byte[]> draw, CancellationToken ct)
	{
		if (await ReadAsync(name, ct) is { } stored) return stored;
		var drawing = _drawing.GetOrAdd(name, _ => new(() => Task.Run(() => DrawAsync(name, draw), CancellationToken.None)));
		return await drawing.Value.WaitAsync(ct);
	}

	private async Task<byte[]> DrawAsync(string name, Func<byte[]> draw)
	{
		await _drawers.WaitAsync();
		try
		{
			var bytes = draw();
			await WriteAsync(name, bytes);
			return bytes;
		}
		finally
		{
			_drawers.Release();
			_drawing.TryRemove(name, out _);
		}
	}

	private async Task WriteAsync(string name, byte[] bytes)
	{
		var file = FileFor(name);
		var partial = $"{file}.{Guid.NewGuid():N}.part";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllBytesAsync(partial, bytes);
			File.Move(partial, file, overwrite: true);
			File.SetLastWriteTimeUtc(file, time.GetUtcNow().UtcDateTime);
			await TrimAsync(bytes.Length);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			logger.LogWarning(exception, "A map picture could not be kept in {Folder}; it is drawn again when it is next asked for.", options.Folder);
			try
			{
				File.Delete(partial);
			}
			catch (Exception again) when (again is IOException or UnauthorizedAccessException)
			{
				// It is counted, and dropped with the others, on the next trim.
			}
		}
	}

	/// <summary>Counts <paramref name="added"/> more bytes, and once the folder is over its limit drops the pictures longest unused.</summary>
	private async Task TrimAsync(long added)
	{
		await _trimming.WaitAsync();
		try
		{
			_size = _size < 0 ? Pictures().Sum(file => file.Length) : _size + added;
			if (_size <= options.MaxBytes * (1 + Slack)) return;
			var files = Pictures().OrderBy(file => file.LastWriteTimeUtc).ToList();
			_size = files.Sum(file => file.Length);
			foreach (var file in files.TakeWhile(_ => _size > options.MaxBytes * (1 - Slack)))
			{
				var length = file.Length;
				file.Delete();
				_size -= length;
			}
		}
		finally
		{
			_trimming.Release();
		}
	}

	private IEnumerable<FileInfo> Pictures() => new DirectoryInfo(options.Folder).EnumerateFiles("*", SearchOption.AllDirectories)
		.Where(file => file.Name != KeyFile);

	private const string KeyFile = "key";

	private byte[] Key()
	{
		lock (_keyLock)
		{
			if (_key is not null) return _key;
			var file = Path.Combine(options.Folder, KeyFile);
			try
			{
				if (File.Exists(file) && File.ReadAllBytes(file) is { Length: 32 } kept) return _key = kept;
				Directory.CreateDirectory(options.Folder);
				var made = RandomNumberGenerator.GetBytes(32);
				File.WriteAllBytes(file, made);
				if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
				return _key = made;
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger.LogWarning(exception, "Map pictures cannot be kept in {Folder}; they are drawn again after a restart.", options.Folder);
				return _key = RandomNumberGenerator.GetBytes(32);
			}
		}
	}

	private string FileFor(string name) => Path.Combine(options.Folder, name[..2], name + ".webp");

	[GeneratedRegex("^[0-9a-f]{64}$")]
	private static partial Regex NamePattern();
}
