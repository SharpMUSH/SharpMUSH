using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>How a path to a file a package carries is written: relative, with <c>/</c> between folders.</summary>
public static class PackageFilePath
{
	/// <summary>
	/// <paramref name="path"/> as every <see cref="IPackageFileSource"/> takes it, or null when it would leave the
	/// package directory or is not a plain relative path: no leading <c>/</c>, no <c>\</c>, no drive, no empty,
	/// <c>.</c> or <c>..</c> part, and no control character.
	/// </summary>
	public static string? Normalize(string? path)
	{
		var trimmed = path?.Trim() ?? "";
		if (trimmed.Length == 0 || trimmed.StartsWith('/') || trimmed.Contains('\\') || trimmed.Contains(':')
			|| trimmed.Any(char.IsControl))
		{
			return null;
		}

		var parts = trimmed.Split('/');
		return parts.Any(part => part is "" or "." or "..") ? null : string.Join('/', parts);
	}
}

/// <summary>An <see cref="IPackageFileSource"/> over a package directory on disk, which never reads outside it.</summary>
public sealed class DirectoryPackageFileSource(string directory) : IPackageFileSource
{
	private readonly string _root = Path.GetFullPath(directory);

	public async Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
		=> Find(path) is { } file ? await File.ReadAllBytesAsync(file.FullName, cancellationToken) : null;

	public async Task<PackageFileRead> ReadFileAsync(string path, long maxBytes, CancellationToken cancellationToken = default)
	{
		if (Find(path) is not { } file)
		{
			return new NotFound();
		}

		if (file.Length > maxBytes)
		{
			return new PackageFileTooLarge(file.Length);
		}

		var bytes = await File.ReadAllBytesAsync(file.FullName, cancellationToken);
		return bytes.LongLength > maxBytes ? new PackageFileTooLarge(bytes.LongLength) : bytes;
	}

	private FileInfo? Find(string path)
	{
		if (PackageFilePath.Normalize(path) is not { } normalized)
		{
			return null;
		}

		// Join, not Combine: Combine drops the root when the second part is rooted. Normalize refuses a rooted path, and
		// the containment check below holds whatever it lets through.
		var full = Path.GetFullPath(Path.Join(_root, normalized.Replace('/', Path.DirectorySeparatorChar)));
		var inside = full.StartsWith(_root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar,
			StringComparison.Ordinal);
		var file = new FileInfo(full);
		return inside && file.Exists && file.LinkTarget is null ? file : null;
	}
}

/// <summary>
/// Reads the bodies of a manifest's <c>file:</c> wiki pages, once, before the manifest is planned: the plan
/// carries the text, so the review screen and the apply see the same pages.
/// </summary>
public static class PackageWikiBodies
{
	/// <summary>The largest page body a package may carry.</summary>
	public const int MaxBodyBytes = 1024 * 1024;

	/// <summary>The most page body bytes one package may carry in all; the largest pack shipped has under 5 MiB.</summary>
	public const long MaxTotalBytes = 64L * 1024 * 1024;

	/// <summary>True when a <c>file:</c> page has yet to be read.</summary>
	public static bool NeedsFiles(PackageManifest manifest) => manifest.WikiPages.Any(page => page.Markdown is null);

	/// <summary>
	/// <paramref name="manifest"/> with every page's body read from <paramref name="files"/>, and the warnings about
	/// those bodies' links; or every file that is missing, too large or not UTF-8 text, and every link in them that
	/// does not name its page in full (<see cref="PackageWikiLinks"/>). Inline bodies were checked when the manifest
	/// was read.
	/// </summary>
	public static async Task<Result<PackageWikiLoad>> LoadAsync(
		PackageManifest manifest, IPackageFileSource? files, CancellationToken cancellationToken = default)
	{
		if (!NeedsFiles(manifest))
		{
			return new PackageWikiLoad(manifest, []);
		}

		if (files is null)
		{
			return new Error<string>($"{manifest.Name} ships wiki pages in files, and there is nothing to read them from.");
		}

		var problems = new List<string>();
		var pages = new List<PackageWikiPageSpec>();
		var read = new List<(PackageWikiPageSpec Page, string File)>();
		var remaining = MaxTotalBytes;
		foreach (var page in manifest.WikiPages)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (page.Markdown is not null || page.File is null)
			{
				pages.Add(page);
				continue;
			}

			switch (await files.ReadFileAsync(page.File, Math.Min(MaxBodyBytes, remaining), cancellationToken))
			{
				case byte[] bytes:
					remaining -= bytes.LongLength;
					switch (Decode(page.File, bytes))
					{
						case string markdown:
							var loaded = page with { Markdown = markdown };
							pages.Add(loaded);
							read.Add((loaded, page.File));
							break;
						case Error<string> error:
							problems.Add($"{page.Label}: {error.Value}");
							break;
					}

					break;
				case NotFound:
					problems.Add($"{page.Label}: {page.File} is not in the package.");
					break;
				case PackageFileTooLarge large when large.Length > MaxBodyBytes:
					problems.Add($"{page.Label}: {page.File} is larger than {MaxBodyBytes / 1024} KB.");
					break;
				case PackageFileTooLarge:
					// Nothing more is read once the pages run past the total.
					return new Error<string>(
						$"Wiki pages cannot be read: the package's page files are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
				case Error<string> error:
					return new Error<string>($"Wiki pages cannot be read: {error.Value}");
			}
		}

		var issues = read.SelectMany(body => PackageWikiLinks.Check(body.Page, manifest.WikiPages, body.File)).ToList();
		problems.AddRange(issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => i.ToString()));

		return problems.Count > 0
			? new Error<string>($"Wiki pages cannot be read: {string.Join("; ", problems)}")
			: new PackageWikiLoad(manifest with { Wiki = pages },
				issues.Where(i => i.Severity != PackageManifestIssueSeverity.Error).ToList());
	}

	private static Result<string> Decode(string path, byte[] bytes)
	{
		try
		{
			var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
			return PackageWikiContent.NormalizeMarkdown(text.TrimStart('﻿'));
		}
		catch (DecoderFallbackException)
		{
			return new Error<string>($"{path} is not UTF-8 text.");
		}
	}
}

/// <summary>A manifest with its wiki bodies read, and the warnings about their links.</summary>
/// <param name="Manifest">The manifest, every page carrying its body.</param>
/// <param name="Warnings">Links that look like a typo for a page the package ships.</param>
public sealed record PackageWikiLoad(PackageManifest Manifest, IReadOnlyList<PackageManifestIssue> Warnings);

/// <summary>
/// The README a package carries beside its <c>package.yaml</c>. It is read with the manifest, from the same source,
/// and kept with the revision an apply records, so the Packages page shows the README of the version installed.
/// </summary>
public static class PackageReadme
{
	/// <summary>The file names a README may have, in the order they are looked for.</summary>
	public static readonly IReadOnlyList<string> FileNames = ["README.md", "README.MD", "readme.md", "Readme.md"];

	/// <summary>The largest README a package may carry; a larger one is left out.</summary>
	public const int MaxBytes = 256 * 1024;

	/// <summary>
	/// The README in <paramref name="files"/>, or <see cref="NotFound"/> when there is none, or it is larger than
	/// <see cref="MaxBytes"/> or not UTF-8 text. A package without a readable README still installs.
	/// </summary>
	public static async Task<Found<string>> ReadAsync(IPackageFileSource? files, CancellationToken cancellationToken = default)
	{
		if (files is null)
		{
			return new NotFound();
		}

		foreach (var name in FileNames)
		{
			switch (await files.ReadFileAsync(name, MaxBytes, cancellationToken))
			{
				case byte[] bytes:
					return Decode(bytes);
				case PackageFileTooLarge:
					return new NotFound();
			}
		}

		return new NotFound();
	}

	/// <summary><paramref name="bytes"/> as README text, or <see cref="NotFound"/> when too large or not UTF-8.</summary>
	public static Found<string> Decode(byte[] bytes)
	{
		if (bytes.Length > MaxBytes)
		{
			return new NotFound();
		}

		try
		{
			var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
			return text.TrimStart('﻿').ReplaceLineEndings("\n");
		}
		catch (DecoderFallbackException)
		{
			return new NotFound();
		}
	}
}

/// <summary>The pictures a package's README read, and why the ones it names but could not show were left out.</summary>
/// <param name="Pictures">Each picture read, by its path in the package.</param>
/// <param name="Warnings">One line per picture left out, naming it and the reason.</param>
public sealed record PackageReadmePictureRead(IReadOnlyList<PackageReadmePicture> Pictures, IReadOnlyList<string> Warnings);

/// <summary>
/// The pictures a package's README shows from the package's own files (<c>![Board](shots/board.png)</c>). They are read
/// with the README, from the same source, and the revision keeps them with it, so the README of an installed package
/// shows its pictures with no remote. Each is checked as a theme's picture is (<see cref="PackageThemeFiles.PictureProblem"/>);
/// one that cannot be shown is left out, and the README shows its description in its place.
/// </summary>
public static class PackageReadmePictures
{
	/// <summary>The most pictures one README may show from the package.</summary>
	public const int MaxPictures = 32;

	/// <summary>The most bytes a README's pictures may hold in all.</summary>
	public const long MaxTotalBytes = 8L * 1024 * 1024;

	/// <summary>
	/// The path in the package that <paramref name="url"/>, an image URL as a README writes it, names: <c>./</c>, a query
	/// and a fragment left off and <c>%20</c>-style escapes read. Null when it is not a path inside the package.
	/// </summary>
	public static string? PathOf(string url)
	{
		var end = url.IndexOfAny(['?', '#']);
		var path = end < 0 ? url : url[..end];
		try
		{
			path = Uri.UnescapeDataString(path);
		}
		catch (UriFormatException)
		{
			return null;
		}

		while (path.StartsWith("./", StringComparison.Ordinal))
		{
			path = path[2..];
		}

		return PackageFilePath.Normalize(path);
	}

	/// <summary>
	/// The pictures the image URLs <paramref name="urls"/> (<see cref="WikiMarkdigPipeline.ReadmePictureUrls"/>) name in
	/// <paramref name="files"/>, each path once. A picture that is missing, not a picture its name says, larger than
	/// <see cref="PackageThemeFiles.MaxImageBytes"/>, past <see cref="MaxPictures"/> or past <see cref="MaxTotalBytes"/>
	/// in all is left out with a warning; a package installs either way.
	/// </summary>
	public static async Task<PackageReadmePictureRead> ReadAsync(IReadOnlyList<string> urls, IPackageFileSource? files,
		CancellationToken cancellationToken = default)
	{
		var paths = urls.Select(PathOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
		if (paths.Count == 0 || files is null)
		{
			return new PackageReadmePictureRead([], files is null && paths.Count > 0
				? [$"The README's pictures cannot be read: there is nothing to read them from."]
				: []);
		}

		var pictures = new List<PackageReadmePicture>();
		var warnings = new List<string>();
		var remaining = MaxTotalBytes;
		foreach (var path in paths)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (pictures.Count == MaxPictures)
			{
				warnings.Add($"README picture {path} is left out: a README shows at most {MaxPictures} pictures from the package.");
				continue;
			}

			if (PackageThemeImageTypes.For(path) is not { } type)
			{
				warnings.Add($"README picture {path} is left out: it is not a PNG, JPEG, GIF, WebP, AVIF or SVG picture.");
				continue;
			}

			switch (await files.ReadFileAsync(path, Math.Min(PackageThemeFiles.MaxImageBytes, remaining), cancellationToken))
			{
				case byte[] bytes when PackageThemeFiles.PictureProblem(path, bytes) is { } problem:
					warnings.Add($"README picture {path} is left out: {problem}");
					break;
				case byte[] bytes:
					remaining -= bytes.LongLength;
					pictures.Add(new PackageReadmePicture(path, type, bytes));
					break;
				case NotFound:
					warnings.Add($"README picture {path} is left out: it is not in the package.");
					break;
				case PackageFileTooLarge large when large.Length > PackageThemeFiles.MaxImageBytes:
					warnings.Add($"README picture {path} is left out: it is larger than {PackageThemeFiles.MaxImageBytes / (1024 * 1024)} MB.");
					break;
				case PackageFileTooLarge:
					warnings.Add($"README picture {path} is left out: the README's pictures are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
					break;
				case Error<string> error:
					warnings.Add($"README picture {path} is left out: {error.Value}");
					break;
			}
		}

		return new PackageReadmePictureRead(pictures, warnings);
	}

	/// <summary>
	/// For <see cref="WikiMarkdigPipeline.RenderReadmeToHtml(string, Func{string, string?})"/>: the picture of
	/// <paramref name="pictures"/> an image URL names, as a <c>data:</c> URL the page shows without asking the server
	/// again, or null. Each answer counts every time it is given, so a README that names one picture many times still
	/// embeds at most <see cref="MaxTotalBytes"/> of pictures in all; past that an image gets null and shows its
	/// description. One function serves one render.
	/// </summary>
	public static Func<string, string?> Addresses(IReadOnlyList<PackageReadmePicture>? pictures)
	{
		if (pictures is not { Count: > 0 })
		{
			return _ => null;
		}

		var byPath = pictures.GroupBy(picture => picture.Path, StringComparer.Ordinal)
			.ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
		var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
		var remaining = MaxTotalBytes;
		return url =>
		{
			if (PathOf(url) is not { } path || !byPath.TryGetValue(path, out var picture)
				|| picture.Content.LongLength > remaining)
			{
				return null;
			}

			remaining -= picture.Content.LongLength;
			if (!addresses.TryGetValue(path, out var address))
			{
				address = $"data:{picture.ContentType};base64,{Convert.ToBase64String(picture.Content)}";
				addresses[path] = address;
			}

			return address;
		};
	}
}

/// <summary>A package's README and the pictures it shows from the package's own files.</summary>
/// <param name="Markdown">The README as written.</param>
/// <param name="Pictures">The pictures read with it (<see cref="PackageReadmePictures"/>).</param>
public sealed record PackageReadmeContent(string Markdown, IReadOnlyList<PackageReadmePicture> Pictures);

/// <summary>The README an installed package was applied with, as its current revision kept it.</summary>
public static class InstalledPackageReadme
{
	private static readonly System.Text.Json.JsonSerializerOptions SnapshotJson = new(System.Text.Json.JsonSerializerDefaults.Web);

	/// <summary>
	/// The README and pictures <paramref name="packageId"/>'s current revision kept, or <see cref="NotFound"/> when it is
	/// not installed or was applied without a README.
	/// </summary>
	public static async Task<Found<PackageReadmeContent>> ReadAsync(IPackageRegistryService registry, string packageId)
	{
		if (await registry.GetInstalledPackageAsync(packageId) is not InstalledPackageRecord installed
			|| await registry.GetPackageRevisionAsync(packageId, installed.CurrentRevision) is not PackageRevisionRecord revision)
		{
			return new NotFound();
		}

		return System.Text.Json.JsonSerializer.Deserialize<PackageRevisionSnapshot>(revision.ManifestSnapshotJson, SnapshotJson) switch
		{
			{ Readme: { Length: > 0 } readme } snapshot => new PackageReadmeContent(readme, snapshot.ReadmePictures ?? []),
			_ => new NotFound()
		};
	}
}
