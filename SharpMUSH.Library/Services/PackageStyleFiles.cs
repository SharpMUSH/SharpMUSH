using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Reads the stylesheets a package lists under <c>styles:</c> (format 1.28) once, before the manifest is planned, and
/// checks them (<see cref="PackageStyles.Check"/>): the review screen and the apply see the same text.
/// </summary>
public static class PackageStyleFiles
{
	/// <summary>True when a listed stylesheet has yet to be read.</summary>
	public static bool NeedsFiles(PackageManifest manifest) => manifest.StyleFiles.Any(style => style.Css is null);

	/// <summary>
	/// <paramref name="manifest"/> with each stylesheet's text, or every file that is missing, not UTF-8 text or too long,
	/// and every problem the checks find, by file.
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
			return new Error<string>($"{manifest.Name} ships stylesheets, and there is nothing to read them from.");
		}

		var problems = new List<string>();
		var styles = new List<PackageStyleFile>();
		var total = 0;
		foreach (var style in manifest.StyleFiles)
		{
			cancellationToken.ThrowIfCancellationRequested();
			switch (await files.ReadFileAsync(style.File, PackageStyles.MaxLength * 4L, cancellationToken))
			{
				case byte[] bytes:
					switch (Decode(style.File, bytes))
					{
						case string css:
							total += css.Length;
							problems.AddRange(PackageStyles.Check(css).Select(problem => $"{style.File}: {problem}"));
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
					return new Error<string>($"Stylesheets cannot be read: {error.Value}");
			}
		}

		if (total > PackageStyles.MaxLength)
		{
			problems.Add($"A package's stylesheets are at most {PackageStyles.MaxLength} characters in all; these are {total}.");
		}

		return problems.Count > 0
			? new Error<string>($"Stylesheets cannot be used: {string.Join(" ", problems)}")
			: manifest with { Styles = styles };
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
