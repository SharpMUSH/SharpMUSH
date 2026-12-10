using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Reads the stylesheets a package lists under <c>styles:</c> and <c>global_styles:</c> (format 1.28) once, before the manifest is planned, and
/// checks them (<see cref="PackageStyles.Check"/>): the review screen and the apply see the same text.
/// </summary>
/// <summary>A package's stylesheets read and checked: the manifest holding them, and what the review should warn of.</summary>
public sealed record PackageStyleLoad(PackageManifest Manifest, IReadOnlyList<string> Warnings);

public static class PackageStyleFiles
{
	/// <summary>True when a listed stylesheet has yet to be read.</summary>
	public static bool NeedsFiles(PackageManifest manifest) => manifest.StyleFiles.Any(style => style.Css is null);

	/// <summary>
	/// <paramref name="manifest"/> with each stylesheet's text and the checks' warnings, by file; or every file that is
	/// missing, not UTF-8 text or too long, and every error the checks find, by file.
	/// </summary>
	public static async Task<Result<PackageStyleLoad>> LoadAsync(
		PackageManifest manifest, IPackageFileSource? files, CancellationToken cancellationToken = default)
	{
		if (!NeedsFiles(manifest))
		{
			return new PackageStyleLoad(manifest, []);
		}

		if (files is null)
		{
			return new Error<string>($"{manifest.Name} ships stylesheets, and there is nothing to read them from.");
		}

		var problems = new List<string>();
		var warnings = new List<string>();
		var styles = new List<PackageStyleFile>();
		var total = 0;
		foreach (var style in manifest.StyleFiles)
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (await ReadAsync(files, style.File, cancellationToken))
			{
				case byte[] bytes:
					switch (Decode(style.File, bytes))
					{
						case string css:
							total += css.Length;
							var check = PackageStyles.Check(css, style.Global);
							problems.AddRange(check.Errors.Select(problem => $"{style.File}: {problem}"));
							warnings.AddRange(check.Warnings.Select(warning => $"{style.File}: {warning}"));
							if (style.Global)
							{
								warnings.Add($"{style.File}: {PackageStyles.GlobalWarning}");
							}

							styles.Add(style with { Css = css });
							break;
						case Error<string> error:
							problems.Add(error.Value);
							break;
					}

					break;
				case NotFound:
					problems.Add($"{style.File} is not in the package.");
					break;
				case PackageFileTooLarge:
					problems.Add($"{style.File} is longer than a package's stylesheets may be ({PackageStyles.MaxLength} characters in all).");
					break;
				case Error<string> error:
					problems.Add($"{style.File} cannot be read: {error.Value}");
					break;
			}
		}

		if (total > PackageStyles.MaxLength)
		{
			problems.Add($"A package's stylesheets are at most {PackageStyles.MaxLength} characters in all; these are {total}.");
		}

		return problems.Count > 0
			? new Error<string>($"Stylesheets cannot be used: {string.Join(" ", problems)}")
			: new PackageStyleLoad(manifest with { Styles = styles }, warnings);
	}

	/// <summary>A file that is there and cannot be read is a problem with that file, so the others are still checked.</summary>
	private static async Task<PackageFileRead> ReadAsync(IPackageFileSource files, string path, CancellationToken cancellationToken)
	{
		try
		{
			return await files.ReadFileAsync(path, PackageStyles.MaxLength * 4L, cancellationToken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return new Error<string>(exception.Message);
		}
	}

	private static Result<string> Decode(string path, byte[] bytes)
	{
		try
		{
			return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿').Replace("\r\n", "\n");
		}
		catch (DecoderFallbackException)
		{
			return new Error<string>($"{path} is not UTF-8 text.");
		}
	}
}
