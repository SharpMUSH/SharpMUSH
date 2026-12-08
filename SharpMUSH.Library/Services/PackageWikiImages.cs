using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Points a package's wiki pages and settings at the pictures it lists under <c>images:</c> (format 1.26). A page
/// names a picture by its path in the package, as a Markdown image or link target, a reference definition or an
/// <c>&lt;img src&gt;</c>, and a setting by a value that is only that path; each becomes the address the game serves
/// the stored picture from.
/// </summary>
public static partial class PackageWikiImages
{
	/// <summary>
	/// The address a picture is shown at before the game has stored it, in a plan: it reads as one of the game's media
	/// addresses, so the plan checks a setting that names it as it will check the stored address.
	/// </summary>
	public const string PendingAddress = "/api/wiki-assets/package-image/";

	/// <summary>
	/// <paramref name="manifest"/> with each page's Markdown and each setting pointed at <paramref name="address"/>'s
	/// answer for the pictures it names; everything else as written.
	/// </summary>
	public static PackageManifest PointAt(PackageManifest manifest, Func<PackageThemeImage, string> address)
	{
		if (manifest.WikiImages.Count == 0)
		{
			return manifest;
		}

		string Rewrite(string markdown) => PointAt(manifest, markdown, address);

		return manifest with
		{
			Wiki = manifest.Wiki?.Select(page => page.Markdown is { } markdown ? page with { Markdown = Rewrite(markdown) } : page).ToList(),
			Settings = manifest.Settings?.Select(setting => Listed(manifest, setting.Value) is { } image
				? setting with { Value = address(image) }
				: setting).ToList()
		};
	}

	/// <summary><paramref name="markdown"/> with each picture <paramref name="manifest"/> lists pointed at <paramref name="address"/>'s answer for it.</summary>
	public static string PointAt(PackageManifest manifest, string markdown, Func<PackageThemeImage, string> address)
		=> RewriteTargets(markdown, target => Listed(manifest, target) is { } image ? address(image) : null);

	/// <summary>
	/// <paramref name="text"/> with each <see cref="PendingAddress"/> back to the path in the package it stands for, as
	/// the review screen shows a picture the game has yet to store.
	/// </summary>
	public static string? Unpointed(string? text) => text?.Replace(PendingAddress, "", StringComparison.Ordinal);

	/// <summary>
	/// The paths in the package that a page shows as a picture and <c>images:</c> does not list: each would show as a
	/// broken picture.
	/// </summary>
	public static IReadOnlyList<(string Page, string Path)> Unlisted(PackageManifest manifest)
	{
		var unlisted = new List<(string Page, string Path)>();
		foreach (var page in manifest.WikiPages.Where(page => page.Markdown is not null))
		{
			RewriteTargets(page.Markdown!, target =>
			{
				if (PackagePath(target) is { } path && PackageThemeImageTypes.For(path) is not null && Listed(manifest, target) is null
					&& !unlisted.Contains((page.Label, path)))
				{
					unlisted.Add((page.Label, path));
				}

				return null;
			});
		}

		return unlisted;
	}

	/// <summary>The ids of the game's media that <paramref name="text"/> names by address.</summary>
	public static IEnumerable<string> AssetIds(string? text)
		=> string.IsNullOrEmpty(text) ? [] : AssetAddress().Matches(text).Select(match => match.Groups["id"].Value);

	/// <summary>The address the game serves a stored picture from.</summary>
	public static string Address(string assetId, string fileName) => $"/api/wiki-assets/{assetId}/{fileName}";

	/// <summary>The picture <paramref name="manifest"/> lists at <paramref name="target"/> (a path in the package, <c>./</c> allowed), or null.</summary>
	private static PackageThemeImage? Listed(PackageManifest manifest, string target)
		=> PackagePath(target) is { } path ? manifest.WikiImages.FirstOrDefault(image => image.File == path) : null;

	private static string? PackagePath(string target)
	{
		// A query or fragment is not part of the file's path.
		var trimmed = target.Trim();
		if (trimmed.Length > 1 && trimmed.IndexOfAny(['?', '#'], 1) is var end and > 0)
		{
			trimmed = trimmed[..end];
		}

		return trimmed.Length == 0 || trimmed.StartsWith('#') ? null
			: PackageFilePath.Normalize(trimmed.StartsWith("./", StringComparison.Ordinal) ? trimmed[2..] : trimmed);
	}

	/// <summary>
	/// <paramref name="markdown"/> with each image or link target <paramref name="replace"/> answers for replaced. Code
	/// spans and fenced code are examples, and stay as written.
	/// </summary>
	private static string RewriteTargets(string markdown, Func<string, string?> replace)
	{
		string Evaluate(Match match) => replace(match.Groups["target"].Value) is { } address
			? match.Groups["lead"].Value + address
			: match.Value;

		string Prose(string text)
		{
			text = InlineTarget().Replace(text, Evaluate);
			text = ReferenceTarget().Replace(text, Evaluate);
			return ImageSource().Replace(text, Evaluate);
		}

		var result = new System.Text.StringBuilder(markdown.Length);
		var at = 0;
		foreach (var (start, end) in CodeRanges(markdown))
		{
			result.Append(Prose(markdown[at..start])).Append(markdown[start..end]);
			at = end;
		}

		return result.Append(Prose(markdown[at..])).ToString();
	}

	private static readonly MarkdownPipeline SourcePipeline =
		new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

	/// <summary>
	/// Where <paramref name="markdown"/>'s code blocks and code spans are, in order, as Markdig reads them: a fence in a
	/// quote or a list, or an indented block, is code as much as one at the margin.
	/// </summary>
	private static IEnumerable<(int Start, int End)> CodeRanges(string markdown)
	{
		var at = 0;
		foreach (var node in Markdown.Parse(markdown, SourcePipeline).Descendants()
			.Where(node => node is CodeBlock or CodeInline)
			.OrderBy(node => node.Span.Start))
		{
			var start = Math.Max(node.Span.Start, at);
			var end = Math.Min(node.Span.End + 1, markdown.Length);
			if (start >= end)
			{
				continue;
			}

			yield return (start, end);
			at = end;
		}
	}

	/// <summary><c>](target</c>, the target of an inline image or link, optionally in angle brackets.</summary>
	[GeneratedRegex(@"(?<lead>\]\(\s*<?)(?<target>[^\s<>()]+)")]
	private static partial Regex InlineTarget();

	/// <summary><c>[label]: target</c>, a reference definition at the start of a line.</summary>
	[GeneratedRegex(@"(?<lead>^[ ]{0,3}\[[^\]\n]+\]:[ \t]*<?)(?<target>[^\s<>]+)", RegexOptions.Multiline)]
	private static partial Regex ReferenceTarget();

	/// <summary>The <c>src</c> of an HTML <c>&lt;img&gt;</c>.</summary>
	[GeneratedRegex(@"(?<lead><img\b[^>]*?(?<![\w-])src\s*=\s*[""'])(?<target>[^""']+)", RegexOptions.IgnoreCase)]
	private static partial Regex ImageSource();

	[GeneratedRegex(@"/api/wiki-assets/(?<id>[^/\s)""'<>]+)/")]
	private static partial Regex AssetAddress();
}
