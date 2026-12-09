using System.Collections.Concurrent;
using System.Collections.Immutable;
using Markdig.Extensions.CustomContainers;
using Markdig.Syntax;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <inheritdoc cref="IWikiEmbedService"/>
/// <remarks>
/// A missing page, a missing heading, a page the reader may not read and a draft they may not see all give the same
/// notice, so an embed cannot be used to learn whether a hidden page exists. A reader who may edit the page holding the
/// embed and may read the embedded page is told why it is broken instead. Whether a reader may see a page is asked on
/// every view; only the reader-independent half, one section of one revision, is kept.
/// </remarks>
public sealed class WikiEmbedService(IWikiService wiki, IWikiLocalizationService localization, IWikiAccessService access)
	: IWikiEmbedService
{
	/// <summary>The most sections kept; past it the cache starts again.</summary>
	private const int MaxCachedSections = 1024;

	private readonly ConcurrentDictionary<(string Page, int Revision, string Locale, string Heading, bool UntilAny), WikiSection?> _sections = new();

	private sealed class Tally
	{
		public int Embeds;
		public int Characters;
		public bool? MayEditHost;
	}

	public Task AnswerAsync(MarkdownDocument document, WikiEmbedReading reading, CancellationToken ct = default)
	{
		var chain = reading.Host is { } host ? ImmutableHashSet.Create(host.Id) : ImmutableHashSet<string>.Empty;
		return AnswerAllAsync(document, reading, chain, 1, new Tally(), ct);
	}

	private async Task AnswerAllAsync(ContainerBlock block, WikiEmbedReading reading, ImmutableHashSet<string> chain, int depth,
		Tally tally, CancellationToken ct)
	{
		// An embed inside another one's own text is that one's to answer (or to drop, when it is hidden).
		foreach (var embed in WikiEmbeds.Blocks(block).Where(embed => !InsideEmbed(embed, block)))
		{
			ct.ThrowIfCancellationRequested();
			await AnswerOneAsync(embed, reading, chain, depth, tally, ct);
		}
	}

	private static bool InsideEmbed(Block embed, ContainerBlock root)
	{
		for (var parent = embed.Parent; parent is not null && parent != root; parent = parent.Parent)
			if (parent is CustomContainer container && WikiEmbeds.IsEmbed(container))
				return true;
		return false;
	}

	private async Task AnswerOneAsync(CustomContainer embed, WikiEmbedReading reading, ImmutableHashSet<string> chain, int depth,
		Tally tally, CancellationToken ct)
	{
		if (WikiEmbeds.Read(embed) is not WikiEmbedSpec spec)
		{
			var why = WikiEmbeds.Read(embed) is Error<string> error ? error.Value : "it cannot be read";
			WikiEmbeds.Hide(embed, null, await MayEditHostAsync(reading, tally) ? $"Embed: {why}." : WikiEmbeds.Notice);
			return;
		}

		if (depth > WikiEmbeds.MaxDepth)
		{
			WikiEmbeds.Limit(embed, WikiEmbeds.DepthLimit);
			return;
		}

		if (tally.Embeds >= WikiEmbeds.MaxEmbeds)
		{
			WikiEmbeds.Limit(embed, WikiEmbeds.CountLimit);
			return;
		}

		tally.Embeds++;
		var (page, heading) = await ResolveAsync(spec.Target);
		if (page is null || (!reading.IncludeDrafts && !page.Published) || !await access.CanSeeAsync(reading.Reader, page))
		{
			WikiEmbeds.Hide(embed, spec, WikiEmbeds.Notice);
			return;
		}

		if (chain.Contains(page.Id))
		{
			WikiEmbeds.Limit(embed, WikiEmbeds.LoopLimit);
			return;
		}

		var localized = reading.ForceSource ? null : await localization.LocalizeAsync(page, reading.Locale, includeDrafts: !page.Published);
		var title = localized?.Title ?? page.Title;
		var markdown = localized?.MarkdownSource ?? page.MarkdownSource;
		WikiSection? section = null;
		if (heading is not null)
		{
			section = Cut(page, localized, heading, spec.UntilAny);
			// A translation without the heading shows the source language's section.
			if (section is null && localized is not null)
			{
				section = Cut(page, null, heading, spec.UntilAny);
				if (section is not null) title = page.Title;
			}

			if (section is null)
			{
				WikiEmbeds.Hide(embed, spec, await MayEditHostAsync(reading, tally)
					? $"Embed: {page.Title} has no heading \"{heading}\"."
					: WikiEmbeds.Notice);
				return;
			}

			markdown = section.Markdown;
		}

		var text = WikiArguments.Substitute(markdown, spec.Arguments, reading.Parse);
		if (tally.Characters + text.Length > WikiEmbeds.MaxCharacters)
		{
			WikiEmbeds.Limit(embed, WikiEmbeds.CountLimit);
			return;
		}

		tally.Characters += text.Length;
		var number = tally.Embeds;
		var shown = reading.Parse(text);
		await AnswerAllAsync(shown, reading, chain.Add(page.Id), depth + 1, tally, ct);

		var address = new WikiPageAddress(Reference(page), $"{page.Namespace}/{page.Slug}", WikiRoutes.PathFor(page.Namespace, page.Slug), title);
		var sectionId = section is null ? null : section.Id is { Length: > 0 } id ? id : WikiSections.Anchor(section.Title);
		WikiEmbeds.Show(embed, shown, spec, section is not null, $"embed-{number}-", address, new WikiEmbedAnswer.Shown(
			address.Reference + (sectionId is null ? string.Empty : $"#{sectionId}"),
			title,
			section?.Title,
			sectionId,
			address.Href + (sectionId is null ? string.Empty : $"#{Uri.EscapeDataString(sectionId)}"),
			spec.ShowSource));
	}

	/// <summary>The page <paramref name="target"/> names and the heading after its <c>#</c>; a page whose own title holds the <c>#</c> wins.</summary>
	private async Task<(WikiPage? Page, string? Heading)> ResolveAsync(string target)
	{
		var (pageTarget, heading) = WikiHelpers.SplitHeading(target);
		if (heading is not null && WikiHelpers.ResolveTitle(target.Trim()) is var (wholeNs, wholeSlug)
			&& await wiki.GetBySlugAsync(wholeSlug, wholeNs) is WikiPage whole)
			return (whole, null);

		if (pageTarget.Trim().Length == 0) return (null, heading);
		var (ns, slug) = WikiHelpers.ResolveTitle(pageTarget);
		return await wiki.GetBySlugAsync(slug, ns) is WikiPage page ? (page, heading) : (null, heading);
	}

	private WikiSection? Cut(WikiPage page, LocalizedWikiPage? localized, string heading, bool untilAny)
	{
		var key = (page.Id, localized?.RevisionNumber ?? page.RevisionNumber, localized?.Locale ?? string.Empty, heading, untilAny);
		if (_sections.TryGetValue(key, out var cached)) return cached;
		if (_sections.Count >= MaxCachedSections) _sections.Clear();
		var cut = WikiSections.Cut(localized?.MarkdownSource ?? page.MarkdownSource, heading, untilAny);
		_sections[key] = cut;
		return cut;
	}

	private async Task<bool> MayEditHostAsync(WikiEmbedReading reading, Tally tally)
		=> tally.MayEditHost ??= reading.Host is { } host
			&& await access.CanSeeAsync(reading.Reader, host)
			&& (await access.DecideAsync(reading.Reader, host, WikiAction.Edit)).Allowed;

	private static string Reference(WikiPage page) => $"{page.Namespace}:{page.Slug}";
}
