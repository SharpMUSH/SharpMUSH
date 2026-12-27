using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Reads the stylesheets and pictures a theme package's themes name (format 1.22), the pictures a package's wiki
/// pages show (<c>images:</c>, format 1.26), the sounds a sound pack carries (format 1.30), and the stylesheets and
/// pictures a theme style package's choices name (format 1.32), the pictures of a tile map package's sets (format 1.33) and those of
/// a package's kinds of map effect (format 1.34), once, before the manifest is planned: the plan carries them, so the review
/// screen and the apply see the same files. Each stylesheet is checked as a staff-written one is
/// (<see cref="ThemeStylesheet.Validate"/>), with its pictures named by their path in the package.
/// </summary>
public static partial class PackageThemeFiles
{
	/// <summary>The largest picture a theme may carry.</summary>
	public const int MaxImageBytes = 4 * 1024 * 1024;

	/// <summary>The largest sound a sound pack may carry.</summary>
	public const int MaxSoundBytes = 2 * 1024 * 1024;

	/// <summary>The most picture or sound bytes one package may carry in all.</summary>
	public const long MaxTotalBytes = 32L * 1024 * 1024;

	/// <summary>The largest picture a tile set may carry.</summary>
	public const int MaxTileBytes = 512 * 1024;

	/// <summary>The most picture bytes one tile map package may carry in all.</summary>
	public const long MaxTileTotalBytes = 4L * 1024 * 1024;

	/// <summary>The largest picture of one of a map effect's particles, the largest backdrop, and the most bytes all of a package's map effects may have.</summary>
	public const int MaxParticleBytes = 32 * 1024, MaxBackdropBytes = 192 * 1024, MaxEffectTotalBytes = 384 * 1024;

	/// <summary>The widest and the tallest one frame of a particle's picture may be, in pixels.</summary>
	public const int MaxParticleSide = 128;

	/// <summary>
	/// The address a stylesheet's pictures are checked against before the game has stored them; the apply replaces it
	/// with where each is served.
	/// </summary>
	private const string CheckedAddress = "/api/wiki-assets/package-theme/";

	/// <summary>True when a theme's stylesheet or a picture has yet to be read.</summary>
	public static bool NeedsFiles(PackageManifest manifest)
		=> manifest.PortalThemes.Any(theme => !theme.Loaded) || manifest.WikiImages.Any(image => image.Content is null)
			|| manifest.PortalLayouts.Any(layout => !layout.Loaded) || manifest.PackedSounds.Any(pack => !pack.Loaded)
			|| manifest.PackagedStyleChoices.Any(choice => !choice.Loaded) || manifest.PackagedTileMaps.Any(set => !set.Loaded)
			|| manifest.PackagedMapEffects.Any(kind => kind.Parts.Any(part => part.Picture is { Content: null }));

	/// <summary>
	/// <paramref name="manifest"/> with every theme's stylesheet and pictures read from <paramref name="files"/>, or
	/// every file that is missing, too large, not UTF-8 text, a picture that is not what its name says or an SVG that
	/// runs script, and every stylesheet problem.
	/// </summary>
	public static async Task<Result<PackageManifest>> LoadAsync(
		PackageManifest manifest, IPackageFileSource? files, CancellationToken cancellationToken = default)
	{
		if (!NeedsFiles(manifest))
		{
			return manifest;
		}

		if (files is null)
		{
			return new Error<string>($"{manifest.Name} ships {(manifest.PortalThemes.Count > 0 ? "theme files" : manifest.PortalLayouts.Count > 0 ? "layout files" : manifest.PackedSounds.Count > 0 ? "sounds" : manifest.PackagedStyleChoices.Count > 0 ? "theme style files" : manifest.PackagedTileMaps.Count > 0 ? "tile pictures" : manifest.PackagedMapEffects.Count > 0 ? "map effect pictures" : "pictures")}, and there is nothing to read them from.");
		}

		var problems = new List<string>();
		var themes = new List<PackageThemeSpec>();
		var remaining = MaxTotalBytes;
		foreach (var theme in manifest.PortalThemes)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var images = new List<PackageThemeImage>();
			foreach (var image in theme.Images)
			{
				switch (await files.ReadFileAsync(image.File, Math.Min(MaxImageBytes, remaining), cancellationToken))
				{
					case byte[] bytes when Problem(image.File, bytes) is { } problem:
						problems.Add($"{theme.Id}: {problem}");
						break;
					case byte[] bytes:
						remaining -= bytes.LongLength;
						images.Add(image with { Content = bytes });
						break;
					case NotFound:
						problems.Add($"{theme.Id}: {image.File} is not in the package.");
						break;
					case PackageFileTooLarge large when large.Length > MaxImageBytes:
						problems.Add($"{theme.Id}: {image.File} is larger than {MaxImageBytes / (1024 * 1024)} MB.");
						break;
					case PackageFileTooLarge:
						return new Error<string>(
							$"Theme files cannot be read: the package's pictures are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
					case Error<string> error:
						return new Error<string>($"Theme files cannot be read: {error.Value}");
				}
			}

			string? stylesheet = null;
			if (theme.StylesheetFile is { } sheetFile)
			{
				switch (await files.ReadFileAsync(sheetFile, ThemeStylesheet.MaxLength * 4L, cancellationToken))
				{
					case byte[] bytes:
						switch (Decode(sheetFile, bytes))
						{
							case string css:
								stylesheet = css;
								problems.AddRange(CheckStylesheet(css, theme).Select(problem => $"{theme.Id}: {sheetFile}: {problem}"));
								break;
							case Error<string> error:
								problems.Add($"{theme.Id}: {error.Value}");
								break;
						}

						break;
					case NotFound:
						problems.Add($"{theme.Id}: {sheetFile} is not in the package.");
						break;
					case PackageFileTooLarge:
						problems.Add($"{theme.Id}: {sheetFile} is longer than a stylesheet may be ({ThemeStylesheet.MaxLength} characters).");
						break;
					case Error<string> error:
						return new Error<string>($"Theme files cannot be read: {error.Value}");
				}
			}

			themes.Add(theme with { Images = images, Stylesheet = stylesheet });
		}

		var wikiImages = new List<PackageThemeImage>();
		foreach (var image in manifest.WikiImages)
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (await files.ReadFileAsync(image.File, Math.Min(MaxImageBytes, remaining), cancellationToken))
			{
				case byte[] bytes when Problem(image.File, bytes) is { } problem:
					problems.Add(problem);
					break;
				case byte[] bytes:
					remaining -= bytes.LongLength;
					wikiImages.Add(image with { Content = bytes });
					break;
				case NotFound:
					problems.Add($"{image.File} is not in the package.");
					break;
				case PackageFileTooLarge large when large.Length > MaxImageBytes:
					problems.Add($"{image.File} is larger than {MaxImageBytes / (1024 * 1024)} MB.");
					break;
				case PackageFileTooLarge:
					return new Error<string>(
						$"Pictures cannot be read: the package's pictures are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
				case Error<string> error:
					return new Error<string>($"Pictures cannot be read: {error.Value}");
			}
		}

		var layouts = new List<PackageLayoutSpec>();
		foreach (var layout in manifest.PortalLayouts)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (layout.StylesheetFile is not { } sheetFile || layout.Stylesheet is not null)
			{
				layouts.Add(layout);
				continue;
			}

			switch (await files.ReadFileAsync(sheetFile, ThemeStylesheet.MaxLength * 4L, cancellationToken))
			{
				case byte[] bytes:
					switch (Decode(sheetFile, bytes))
					{
						case string css:
							problems.AddRange(ThemeStylesheet.Validate(css).Select(problem => $"{layout.Id}: {sheetFile}: {problem}"));
							layouts.Add(layout with { Stylesheet = css });
							break;
						case Error<string> error:
							problems.Add($"{layout.Id}: {error.Value}");
							break;
					}

					break;
				case NotFound:
					problems.Add($"{layout.Id}: {sheetFile} is not in the package.");
					break;
				case PackageFileTooLarge:
					problems.Add($"{layout.Id}: {sheetFile} is longer than a stylesheet may be ({ThemeStylesheet.MaxLength} characters).");
					break;
				case Error<string> error:
					return new Error<string>($"Layout files cannot be read: {error.Value}");
			}
		}

		var packs = new List<PackageSoundPackSpec>();
		foreach (var pack in manifest.PackedSounds)
		{
			var sounds = new List<PackageSoundSpec>();
			foreach (var sound in pack.Sounds)
			{
				cancellationToken.ThrowIfCancellationRequested();
				switch (await files.ReadFileAsync(sound.File, Math.Min(MaxSoundBytes, remaining), cancellationToken))
				{
					case byte[] bytes when SoundProblem(sound.File, bytes) is { } problem:
						problems.Add($"{pack.Id}: {problem}");
						break;
					case byte[] bytes:
						remaining -= bytes.LongLength;
						sounds.Add(sound with { Content = bytes });
						break;
					case NotFound:
						problems.Add($"{pack.Id}: {sound.File} is not in the package.");
						break;
					case PackageFileTooLarge large when large.Length > MaxSoundBytes:
						problems.Add($"{pack.Id}: {sound.File} is larger than {MaxSoundBytes / (1024 * 1024)} MB.");
						break;
					case PackageFileTooLarge:
						return new Error<string>(
							$"Sounds cannot be read: the package's sounds are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
					case Error<string> error:
						return new Error<string>($"Sounds cannot be read: {error.Value}");
				}
			}

			packs.Add(pack with { Sounds = sounds });
		}

		var choices = new List<PackageThemeStyleSpec>();
		foreach (var choice in manifest.PackagedStyleChoices)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var images = new List<PackageThemeImage>();
			foreach (var image in choice.Images)
			{
				switch (await files.ReadFileAsync(image.File, Math.Min(MaxImageBytes, remaining), cancellationToken))
				{
					case byte[] bytes when Problem(image.File, bytes) is { } problem:
						problems.Add($"{choice.Key}: {problem}");
						break;
					case byte[] bytes:
						remaining -= bytes.LongLength;
						images.Add(image with { Content = bytes });
						break;
					case NotFound:
						problems.Add($"{choice.Key}: {image.File} is not in the package.");
						break;
					case PackageFileTooLarge large when large.Length > MaxImageBytes:
						problems.Add($"{choice.Key}: {image.File} is larger than {MaxImageBytes / (1024 * 1024)} MB.");
						break;
					case PackageFileTooLarge:
						return new Error<string>(
							$"Theme style files cannot be read: the package's pictures are larger than {MaxTotalBytes / (1024 * 1024)} MB in all.");
					case Error<string> error:
						return new Error<string>($"Theme style files cannot be read: {error.Value}");
				}
			}

			string? stylesheet = null;
			switch (await files.ReadFileAsync(choice.StylesheetFile, ThemeStylesheet.MaxLength * 4L, cancellationToken))
			{
				case byte[] bytes:
					switch (Decode(choice.StylesheetFile, bytes))
					{
						case string css:
							stylesheet = css;
							// The portal wraps the sheet in an @scope rule (ThemeStyleChoice.ScopedCss), so it is read as a
							// browser tokenizes it too: nothing in it may close that rule early.
							problems.AddRange(CheckStylesheet(css, choice.Images, "the choice").Concat(ThemeStyleChoiceCss.Problems(css))
								.Distinct(StringComparer.Ordinal)
								.Select(problem => $"{choice.Key}: {choice.StylesheetFile}: {problem}"));
							break;
						case Error<string> error:
							problems.Add($"{choice.Key}: {error.Value}");
							break;
					}

					break;
				case NotFound:
					problems.Add($"{choice.Key}: {choice.StylesheetFile} is not in the package.");
					break;
				case PackageFileTooLarge:
					problems.Add($"{choice.Key}: {choice.StylesheetFile} is longer than a stylesheet may be ({ThemeStylesheet.MaxLength} characters).");
					break;
				case Error<string> error:
					return new Error<string>($"Theme style files cannot be read: {error.Value}");
			}

			choices.Add(choice with { Images = images, Stylesheet = stylesheet });
		}

		var tiles = manifest.PackagedTileMaps.Select(_ => new List<PackageTileFile>()).ToList();
		var tileBytes = MaxTileTotalBytes;
		// The pictures the sets need come first, so one that only a newer server draws never takes the room of a needed one.
		foreach (var (set, tile, index) in manifest.PackagedTileMaps
			.SelectMany((set, index) => set.Files.Select(tile => (Set: set, Tile: tile, Index: index))).OrderBy(file => file.Tile.Unknown))
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (await files.ReadFileAsync(tile.File, Math.Min(MaxTileBytes, tileBytes), cancellationToken))
			{
				case byte[] bytes when Problem(tile.File, bytes) is not null && tile.Unknown:
					break;
				case byte[] bytes when Problem(tile.File, bytes) is { } problem:
					problems.Add($"{set.Id}: {problem}");
					break;
				case byte[] bytes:
					tileBytes -= bytes.LongLength;
					tiles[index].Add(tile with { Content = bytes });
					break;
				case NotFound or PackageFileTooLarge when tile.Unknown:
					break;
				case NotFound:
					problems.Add($"{set.Id}: {tile.File} is not in the package.");
					break;
				case PackageFileTooLarge large when large.Length > MaxTileBytes:
					problems.Add($"{set.Id}: {tile.File} is larger than {MaxTileBytes / 1024} KB.");
					break;
				case PackageFileTooLarge:
					return new Error<string>(
						$"Tile pictures cannot be read: the package's pictures are larger than {MaxTileTotalBytes / (1024 * 1024)} MB in all.");
				case Error<string> error:
					return new Error<string>($"Tile pictures cannot be read: {error.Value}");
			}
		}

		var tileSets = manifest.PackagedTileMaps.Select((set, index) => set with { Files = tiles[index] }).ToList();

		var kinds = new List<MapEffectKind>();
		var effectBytes = (long)MaxEffectTotalBytes;
		foreach (var kind in manifest.PackagedMapEffects)
		{
			var parts = new List<MapEffectPart>();
			foreach (var part in kind.Parts)
			{
				cancellationToken.ThrowIfCancellationRequested();
				if (part.Picture is not { File: var file } picture)
				{
					parts.Add(part);
					continue;
				}

				var most = part.Drawing == MapDrawing.Particles ? MaxParticleBytes : MaxBackdropBytes;
				switch (await files.ReadFileAsync(file, Math.Min(most, effectBytes), cancellationToken))
				{
					case byte[] bytes when (Problem(file, bytes) ?? (part.Drawing == MapDrawing.Particles ? FramesProblem(file, bytes, picture.Frames) : null)) is { } problem:
						problems.Add($"{kind.Id}: {problem}");
						break;
					case byte[] bytes:
						effectBytes -= bytes.LongLength;
						parts.Add(part with { Picture = picture with { Content = bytes } });
						break;
					case NotFound:
						problems.Add($"{kind.Id}: {file} is not in the package.");
						break;
					case PackageFileTooLarge large when large.Length > most:
						problems.Add($"{kind.Id}: {file} is larger than {most / 1024} KB.");
						break;
					case PackageFileTooLarge:
						return new Error<string>(
							$"Map effects cannot be read: their pictures are larger than {MaxEffectTotalBytes / 1024} KB in all.");
					case Error<string> error:
						return new Error<string>($"Map effects cannot be read: {error.Value}");
				}
			}

			kinds.Add(kind with { Parts = parts });
		}

		var what = manifest.PackagedTileMaps.Count > 0 ? "Tile pictures"
			: manifest.PortalThemes.Count > 0 ? "Theme files"
			: manifest.PortalLayouts.Count > 0 ? "Layout files"
			: manifest.PackedSounds.Count > 0 ? "Sounds"
			: manifest.PackagedStyleChoices.Count > 0 ? "Theme style files"
			: manifest.WikiImages.Count == 0 && manifest.PackagedMapEffects.Count > 0 ? "Map effects"
			: "Pictures";
		return problems.Count > 0
			? new Error<string>($"{what} cannot be used: {string.Join(" ", problems)}")
			: manifest with
			{
				Themes = manifest.Themes is null ? null : themes,
				Images = manifest.Images is null ? null : wikiImages,
				Layouts = manifest.Layouts is null ? null : layouts,
				SoundPacks = manifest.SoundPacks is null ? null : packs,
				StyleChoices = manifest.StyleChoices is null ? null : choices,
				TileMaps = manifest.TileMaps is null ? null : tileSets,
				MapEffects = manifest.MapEffects is null ? null : kinds
			};
	}

	/// <summary>The bytes the manifest's loaded pictures and stylesheets hold, for a bound on what a plan keeps in memory.</summary>
	public static long LoadedBytes(PackageManifest manifest)
		=> manifest.PortalThemes.Sum(theme => theme.Images.Sum(image => (long)(image.Content?.Length ?? 0))
			+ 2L * (theme.Stylesheet?.Length ?? 0))
			+ manifest.WikiImages.Sum(image => (long)(image.Content?.Length ?? 0))
			+ manifest.PortalLayouts.Sum(layout => 2L * (layout.Stylesheet?.Length ?? 0))
			+ manifest.PackedSounds.Sum(pack => pack.Sounds.Sum(sound => (long)(sound.Content?.Length ?? 0)))
			+ manifest.PackagedStyleChoices.Sum(choice => choice.Images.Sum(image => (long)(image.Content?.Length ?? 0))
				+ 2L * (choice.Stylesheet?.Length ?? 0))
			+ manifest.PackagedTileMaps.Sum(set => set.Files.Sum(file => (long)(file.Content?.Length ?? 0)))
			+ manifest.PackagedMapEffects.Sum(kind => kind.Parts.Sum(part => (long)(part.Picture?.Content?.Length ?? 0)));

	/// <summary>Why a PNG cannot be cut into <paramref name="frames"/> frames, one below another, of at most <see cref="MaxParticleSide"/> either way; or null.</summary>
	private static string? FramesProblem(string file, byte[] bytes, int frames)
	{
		// A PNG's first part gives its size: the width at byte 16 and the height at 20, the largest digit first.
		if (!bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return $"{file} is not a PNG.";
		if (bytes.Length < 24) return $"{file} is not whole.";
		var (width, height) = (BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)));
		return width is 0 or > MaxParticleSide || height == 0 || height > MaxParticleSide * (uint)frames ? $"{file} is {width} by {height} pixels; a frame is at most {MaxParticleSide} by {MaxParticleSide}."
			: height % (uint)frames != 0 ? $"{file} is {height} pixels high, which is not {frames} frames of one height."
			: null;
	}

	/// <summary>
	/// <paramref name="css"/> with each picture <paramref name="theme"/> carries pointed at <paramref name="address"/>'s
	/// answer for it; every other <c>url()</c> is left as written.
	/// </summary>
	public static string PointAt(string css, PackageThemeSpec theme, Func<PackageThemeImage, string> address)
		=> PointAt(css, theme.Images, address);

	/// <summary>
	/// <paramref name="css"/> with each of <paramref name="images"/> pointed at <paramref name="address"/>'s answer for
	/// it; every other <c>url()</c> is left as written.
	/// </summary>
	public static string PointAt(string css, IReadOnlyList<PackageThemeImage> images, Func<PackageThemeImage, string> address)
		=> ThemeStylesheet.RewriteUrls(css, target => Carried(images, target) is { } image ? address(image) : null);

	/// <summary>The problems with a packaged stylesheet: a picture it names that the theme does not carry, then what <see cref="ThemeStylesheet.Validate"/> finds.</summary>
	public static IReadOnlyList<string> CheckStylesheet(string css, PackageThemeSpec theme)
		=> CheckStylesheet(css, theme.Images, "the theme");

	/// <summary>
	/// The problems with a packaged stylesheet that may show <paramref name="images"/>: a picture it names that
	/// <paramref name="owner"/> (such as "the theme") does not carry, then what <see cref="ThemeStylesheet.Validate"/> finds.
	/// </summary>
	public static IReadOnlyList<string> CheckStylesheet(string css, IReadOnlyList<PackageThemeImage> images, string owner)
	{
		var problems = ThemeStylesheet.UrlTargets(css)
			.Where(target => IsPackagePath(target) && Carried(images, target) is null)
			.Distinct(StringComparer.Ordinal)
			.Select(target => $"url({target}) names a picture {owner} does not list in 'images'.")
			.ToList();
		// A path that is not carried is reported above, so it is checked as if it were stored, not again as a
		// foreign address.
		problems.AddRange(ThemeStylesheet.Validate(ThemeStylesheet.RewriteUrls(css,
			target => Carried(images, target) is { } image ? CheckedAddress + image.File
				: IsPackagePath(target) && SafePath().IsMatch(target) ? CheckedAddress + target
				: null)));
		return problems;
	}

	/// <summary>The one of <paramref name="images"/> at <paramref name="target"/> (a path in the package, <c>./</c> allowed), or null.</summary>
	private static PackageThemeImage? Carried(IReadOnlyList<PackageThemeImage> images, string target)
		=> PackageFilePath.Normalize(target.StartsWith("./", StringComparison.Ordinal) ? target[2..] : target) is { } path
			? images.FirstOrDefault(image => image.File == path)
			: null;

	/// <summary>The characters a theme's file path may use: nothing that could end a quoted <c>url()</c> or start a comment.</summary>
	[GeneratedRegex("^[A-Za-z0-9._/-]+$")]
	public static partial Regex SafePath();

	/// <summary>Whether a <c>url()</c> target is a path in the package rather than an address or a data URL.</summary>
	private static bool IsPackagePath(string target)
		=> target.Length > 0 && !target.StartsWith('/') && !target.StartsWith('#') && !target.Contains(':');

	/// <summary>
	/// Why <paramref name="bytes"/> cannot be the picture <paramref name="file"/> says it is (empty, not that kind of
	/// picture, or an SVG that is not UTF-8 or holds script), or null.
	/// </summary>
	public static string? PictureProblem(string file, byte[] bytes) => Problem(file, bytes);

	/// <summary>Why <paramref name="bytes"/> cannot be the picture <paramref name="file"/> says it is, or null.</summary>
	private static string? Problem(string file, byte[] bytes)
	{
		var type = PackageThemeImageTypes.For(file);
		if (bytes.Length == 0)
		{
			return $"{file} is empty.";
		}

		if (type == "image/svg+xml")
		{
			string text;
			try
			{
				text = new UTF8Encoding(false, true).GetString(bytes);
			}
			catch (DecoderFallbackException)
			{
				return $"{file} is not UTF-8 text.";
			}

			return !text.Contains("<svg", StringComparison.OrdinalIgnoreCase) ? $"{file} is not an SVG picture."
				: SvgContent.LooksActive(text) ? $"{file} holds script, which a packaged picture may not."
				: null;
		}

		return Matches(type, bytes) ? null : $"{file} is not the kind of picture its name says.";
	}

	/// <summary>Why <paramref name="bytes"/> cannot be the sound <paramref name="file"/> says it is, or null.</summary>
	private static string? SoundProblem(string file, byte[] bytes)
		=> bytes.Length == 0 ? $"{file} is empty."
			: Matches(PackageSoundTypes.For(file), bytes) ? null
			: $"{file} is not the kind of audio file its name says.";

	/// <summary>Whether <paramref name="bytes"/> start the way a file of <paramref name="type"/> does.</summary>
	private static bool Matches(string? type, byte[] bytes)
	{
		bool Starts(params byte[] magic) => bytes.Length >= magic.Length && bytes.AsSpan(0, magic.Length).SequenceEqual(magic);
		bool At(int offset, string text) => bytes.Length >= offset + text.Length
			&& bytes.AsSpan(offset, text.Length).SequenceEqual(Encoding.ASCII.GetBytes(text));

		return type switch
		{
			"image/png" => Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
			"image/jpeg" => Starts(0xFF, 0xD8, 0xFF),
			"image/gif" => At(0, "GIF87a") || At(0, "GIF89a"),
			"image/webp" => At(0, "RIFF") && At(8, "WEBP"),
			"image/avif" => At(4, "ftyp") && (At(8, "avif") || At(8, "avis")),
			// An MP3 opens with its ID3 tag or straight on a frame, whose first 11 bits are set.
			"audio/mpeg" => At(0, "ID3") || (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0),
			"audio/ogg" => At(0, "OggS"),
			"audio/wav" => At(0, "RIFF") && At(8, "WAVE"),
			"audio/mp4" => At(4, "ftyp"),
			"audio/webm" => Starts(0x1A, 0x45, 0xDF, 0xA3),
			"audio/flac" => At(0, "fLaC"),
			_ => false
		};
	}

	private static Result<string> Decode(string path, byte[] bytes)
	{
		try
		{
			var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿').Replace("\r\n", "\n");
			return text.Length > ThemeStylesheet.MaxLength
				? new Error<string>($"{path} is longer than a stylesheet may be ({ThemeStylesheet.MaxLength} characters).")
				: text;
		}
		catch (DecoderFallbackException)
		{
			return new Error<string>($"{path} is not UTF-8 text.");
		}
	}
}

/// <summary>Whether SVG text could run script when opened on its own.</summary>
public static partial class SvgContent
{
	/// <summary>
	/// True when <paramref name="svg"/> could run script or load a page: a <c>script</c> or <c>foreignObject</c> element
	/// in any namespace, an event handler attribute, a link that is not to a fragment or a <c>data:image</c> URL, or a
	/// <c>javascript:</c> URL anywhere once XML entities are read. SVG that is not well-formed XML, or declares a DTD,
	/// counts as active: what a browser makes of it cannot be checked.
	/// </summary>
	public static bool LooksActive(string svg)
	{
		if (ActivePattern().IsMatch(svg))
		{
			return true;
		}

		try
		{
			using var reader = XmlReader.Create(new StringReader(svg),
				new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
			while (reader.Read())
			{
				if (reader.NodeType == XmlNodeType.Element && ActiveElement(reader.LocalName))
				{
					return true;
				}

				if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && Scripted(reader.Value))
				{
					return true;
				}

				if (reader.NodeType == XmlNodeType.Element && reader.MoveToFirstAttribute())
				{
					do
					{
						if (reader.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
							|| Scripted(reader.Value)
							|| reader.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase) && !SafeLink(reader.Value))
						{
							return true;
						}
					} while (reader.MoveToNextAttribute());

					reader.MoveToElement();
				}
			}

			return false;
		}
		catch (XmlException)
		{
			return true;
		}
	}

	private static bool ActiveElement(string name)
		=> name.Equals("script", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("foreignObject", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("handler", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("iframe", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("embed", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("object", StringComparison.OrdinalIgnoreCase);

	/// <summary>Whether a value names a script URL once whitespace and control characters are taken out, as a browser does.</summary>
	private static bool Scripted(string value)
	{
		var squeezed = new string(value.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)).ToArray());
		return squeezed.Contains("javascript:", StringComparison.OrdinalIgnoreCase)
			|| squeezed.Contains("vbscript:", StringComparison.OrdinalIgnoreCase);
	}

	private static bool SafeLink(string value)
	{
		var link = value.Trim();
		return link.StartsWith('#') || link.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && !link.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase);
	}

	[GeneratedRegex(@"<script|javascript:|on\w+\s*=", RegexOptions.IgnoreCase)]
	private static partial Regex ActivePattern();
}
