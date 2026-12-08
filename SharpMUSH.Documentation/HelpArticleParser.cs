using Markdig;
using Markdig.Syntax;
using SharpMUSH.Library.Services.Interfaces;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SharpMUSH.Documentation;

/// <summary>Structural Markdown adapter for both legacy aggregates and declared articles.</summary>
public static class HelpArticleParser
{
	private const string MetadataStart = "<!-- help-article";
	private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

	/// <summary>
	/// The <c>since</c> value that marks a topic added after the last release: the release that ships it replaces it with
	/// its version, and the release preflight refuses a release while one is left.
	/// </summary>
	public const string Unreleased = "unreleased";

	public sealed record SectionMetadata(string Id, string Heading, string Lookup, string[]? Aliases = null,
		string[]? ListedIn = null, string? Since = null);
	public sealed record ArticleMetadata(string Corpus, string Id, string Lookup, string[] Aliases,
		SectionMetadata[] Sections, Dictionary<string, string>? Redirects = null, string[]? Links = null,
		string[]? ListedIn = null, string? Since = null);
	public sealed record ParsedArticle(HelpArticle Article, IReadOnlyDictionary<string, string> Redirects,
		IReadOnlyList<string> Links, bool Declared)
	{
		/// <summary>The index topics that list this article or one of its sections, from <c>listedIn</c>.</summary>
		public IReadOnlyList<HelpListing> Listings { get; init; } = [];

		/// <summary>
		/// Where the overview ends in the parsed text: text inserted here, after the overview's last non-blank character,
		/// is appended to <see cref="HelpArticle.Overview"/>. The documentation export lists plugin help this way.
		/// </summary>
		public int OverviewEnd { get; init; }

		/// <summary>Where each section ends in the parsed text, by section id, as <see cref="OverviewEnd"/> is for the overview.</summary>
		public IReadOnlyDictionary<string, int> SectionEnds { get; init; } = new Dictionary<string, int>();

		/// <summary>
		/// The SharpMUSH release that introduced what the article documents, from its <c>since</c>: a version such as
		/// <c>1.0.3</c>, <see cref="Unreleased"/>, or null for a topic that documents no function or command.
		/// </summary>
		public string? Since { get; init; }

		/// <summary>The <c>since</c> of each section that declares its own, by section id; the others take <see cref="Since"/>.</summary>
		public IReadOnlyDictionary<string, string> SectionSince { get; init; } = new Dictionary<string, string>();

		/// <summary>The release that introduced a section's topic: its own <c>since</c>, or else the article's.</summary>
		public string? SinceOf(string sectionId) => SectionSince.TryGetValue(sectionId, out var since) ? since : Since;
	}

	/// <summary>
	/// A topic, <paramref name="Lookup"/>, that asks to be listed on another, <paramref name="Index"/>. A plugin's help
	/// uses it to appear on the engine's own lists, such as <c>@-wizard</c> or a function category.
	/// </summary>
	public sealed record HelpListing(string Lookup, string Index);

	public static IReadOnlyList<HeadingBlock> Headings(string markdown) =>
		Markdown.Parse(markdown).OfType<HeadingBlock>().ToList();

	public static string HeadingText(string markdown, HeadingBlock heading)
	{
		var line = markdown[heading.Span.Start..(heading.Span.End + 1)].Split('\n')[0].Trim();
		return line.TrimStart('#').Trim();
	}

	public static IReadOnlyList<ParsedArticle> Parse(string markdown, string corpus)
	{
		markdown = markdown.TrimStart('\uFEFF');
		var headings = Headings(markdown);
		if (!markdown.StartsWith(MetadataStart, StringComparison.Ordinal))
		{
			return ParseLegacy(markdown, corpus, headings);
		}

		var metadataEnd = markdown.IndexOf("-->", StringComparison.Ordinal);
		if (metadataEnd < 0)
		{
			throw new InvalidDataException("Unclosed help article metadata.");
		}
		var metadata = JsonSerializer.Deserialize<ArticleMetadata>(markdown[MetadataStart.Length..metadataEnd], JsonOptions)
			?? throw new InvalidDataException("Missing help article metadata.");
		if (metadata.Corpus != corpus.Split('.')[0] || !ValidId(metadata.Id) || string.IsNullOrWhiteSpace(metadata.Lookup)
			|| metadata.Sections is null || metadata.Aliases is null)
		{
			throw new InvalidDataException("Invalid article identity or corpus.");
		}
		var titles = headings.Where(heading => heading.Level == 1).ToList();
		if (titles.Count != 1)
		{
			throw new InvalidDataException("A declared article must have exactly one H1.");
		}
		var title = titles[0];
		var indexed = new List<(SectionMetadata Metadata, HeadingBlock Heading)>();
		var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var lookups = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { metadata.Lookup };
		foreach (var alias in metadata.Aliases)
		{
			AddUnique(lookups, alias, "lookup");
		}
		ValidateSince(metadata.Since, metadata.Id);
		foreach (var section in metadata.Sections)
		{
			ValidateSince(section.Since, $"{metadata.Id}#{section.Id}");
			if (!ValidId(section.Id) || !ids.Add(section.Id))
			{
				throw new InvalidDataException($"Invalid or duplicate section ID: {section.Id}");
			}
			AddUnique(lookups, section.Lookup, "lookup");
			foreach (var alias in section.Aliases ?? [])
			{
				AddUnique(lookups, alias, "lookup");
			}
			var matches = headings.Where(heading => (heading.Level is 2 or 3)
				&& HeadingText(markdown, heading) == section.Heading).ToList();
			if (matches.Count != 1)
			{
				throw new InvalidDataException($"Section heading must occur exactly once: {section.Heading}");
			}
			indexed.Add((section, matches[0]));
		}
		var undeclared = headings.Where(heading => heading.Level == 2 && !indexed.Any(item => item.Heading == heading)).ToList();
		if (undeclared.Count > 0)
		{
			throw new InvalidDataException($"Every H2 in {metadata.Id} must be declared as a section: "
				+ string.Join(", ", undeclared.Select(heading => HeadingText(markdown, heading))));
		}
		var firstSection = indexed.Count == 0 ? markdown.Length : indexed.Min(item => item.Heading.Span.Start);
		var overview = markdown[title.Span.Start..firstSection].Trim();
		var sectionEnds = indexed.ToDictionary(item => item.Metadata.Id, item => indexed
			.Where(next => next.Heading.Span.Start > item.Heading.Span.Start)
			.Select(next => next.Heading.Span.Start).DefaultIfEmpty(markdown.Length).Min());
		var sections = indexed.Select(item => new HelpSection(item.Metadata.Id, item.Metadata.Lookup, item.Metadata.Heading,
			markdown[item.Heading.Span.Start..sectionEnds[item.Metadata.Id]].Trim(), item.Metadata.Aliases ?? [])).ToList();
		var redirects = metadata.Redirects ?? new Dictionary<string, string>();
		foreach (var (alias, target) in redirects)
		{
			AddUnique(lookups, alias, "redirect");
			if (target != metadata.Lookup && !sections.Any(section => section.Lookup == target))
			{
				throw new InvalidDataException($"Redirect target is not canonical: {target}");
			}
		}
		var listings = (metadata.ListedIn ?? []).Select(index => new HelpListing(metadata.Lookup, index))
			.Concat(metadata.Sections.SelectMany(section => (section.ListedIn ?? []).Select(index => new HelpListing(section.Lookup, index))))
			.ToList();
		if (listings.FirstOrDefault(listing => lookups.Contains(listing.Index)) is { } own)
		{
			throw new InvalidDataException($"An article cannot list itself: {own.Index}");
		}
		return [new ParsedArticle(new HelpArticle(metadata.Corpus, metadata.Id, metadata.Lookup,
			HeadingText(markdown, title), overview, metadata.Aliases, sections), redirects, metadata.Links ?? [], true)
		{
			Listings = listings,
			OverviewEnd = firstSection,
			SectionEnds = sectionEnds,
			Since = metadata.Since,
			SectionSince = metadata.Sections.Where(section => section.Since is not null)
				.ToDictionary(section => section.Id, section => section.Since!)
		}];
	}

	private static IReadOnlyList<ParsedArticle> ParseLegacy(string markdown, string corpus, IReadOnlyList<HeadingBlock> headings)
	{
		var titles = headings.Where(heading => heading.Level == 1).ToList();
		var articles = new List<ParsedArticle>();
		var aliases = new List<string>();
		for (var i = 0; i < titles.Count; i++)
		{
			var title = titles[i];
			aliases.Add(HeadingText(markdown, title));
			var end = i + 1 < titles.Count ? titles[i + 1].Span.Start : markdown.Length;
			var body = markdown[(title.Span.End + 1)..end].Trim();
			if (body.Length == 0 && i + 1 < titles.Count)
			{
				continue;
			}
			var lookup = aliases[0];
			string? since = null;
			if (LegacySince.Match(body) is { Success: true } declared)
			{
				since = declared.Groups["since"].Value;
				ValidateSince(since, lookup);
				body = body[declared.Length..].TrimStart();
			}
			var overview = "# " + lookup + "\n" + body;
			articles.Add(new ParsedArticle(new HelpArticle(corpus.Split('.')[0], "legacy:" + lookup, lookup,
				lookup, overview, aliases.Skip(1).ToArray(), []), new Dictionary<string, string>(), [], false)
			{
				OverviewEnd = end,
				Since = since
			});
			aliases.Clear();
		}
		return articles;
	}

	private static void ValidateSince(string? since, string where)
	{
		if (since is not null && since != Unreleased && !ReleaseVersion.IsMatch(since))
		{
			throw new InvalidDataException($"{where}: since must be a release version such as 1.0.3, or {Unreleased}: {since}");
		}
	}

	/// <summary>
	/// A topic in a file with no metadata block declares its release on the line under its headings:
	/// <c>&lt;!-- since: 1.0.3 --&gt;</c>. The line is not part of the topic's text.
	/// </summary>
	private static readonly Regex LegacySince = new(@"\A<!--\s*since:\s*(?<since>\S+)\s*-->[ \t]*(\r?\n|\z)", RegexOptions.Compiled);

	private static readonly Regex ReleaseVersion = new(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled);

	private static bool ValidId(string? id) => id is not null && Regex.IsMatch(id, "^[a-z][a-z0-9-]*$");

	private static void AddUnique(HashSet<string> values, string value, string kind)
	{
		if (string.IsNullOrWhiteSpace(value) || !values.Add(value))
		{
			throw new InvalidDataException($"Empty or duplicate {kind}: {value}");
		}
	}
}
