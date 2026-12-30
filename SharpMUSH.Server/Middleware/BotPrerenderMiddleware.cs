using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Middleware;

/// <summary>
/// Intercepts requests flagged as bot traffic and serves pre-rendered HTML.
/// Must run AFTER <see cref="BotDetectionMiddleware"/> (which sets IsBot in Items).
///
/// For Home and the portal's public lists (<see cref="GamePrerenderHtmlBuilder.IsGamePath"/>): the game's own card.
///
/// For public wiki/character routes:
///   1. Check pre-render cache; serve cached HTML if present.
///   2. Otherwise, look up the page via IWikiService, render to HTML, cache, serve.
///   3. Include canonical link + OpenGraph meta tags.
///
/// For anything else (or if the page doesn't exist): fall through to the SPA.
///
/// W-4: IWikiService may be registered Scoped. This middleware is registered as a
/// singleton-lifetime middleware in the pipeline.  Constructor-injecting a Scoped
/// service would create a captive dependency (the Scoped object lives forever).
/// Fix: inject IServiceScopeFactory and resolve IWikiService per-request.
/// </summary>
public sealed class BotPrerenderMiddleware(
	RequestDelegate next,
	IServiceScopeFactory scopeFactory,
	IPrerenderCacheService prerenderCache,
	ILogger<BotPrerenderMiddleware> logger)
{
	public async Task InvokeAsync(HttpContext context)
	{
		var isBot = context.Items[BotDetectionMiddleware.BotFlagKey] is true;

		if (!isBot)
		{
			await next(context);
			return;
		}

		var path = context.Request.Path.Value ?? "/";
		var scheme = context.Request.Scheme;
		var host = context.Request.Host.Value;
		var canonicalBase = $"{scheme}://{host}";

		// A bot may request any locale, so the locale is part of the cache identity. Keying on path alone
		// would let the first French crawler poison the entry every other reader gets.
		// This is a read path, so the permissive form: an unparseable ?lang= keys the default entry rather
		// than producing an error.
		var requestedLang = context.Request.Query["lang"].FirstOrDefault();
		var normalizedLang = WikiHelpers.NormalizeLocaleOrEmpty(requestedLang);
		var cacheKey = normalizedLang.Length == 0 ? path : $"{path}#{normalizedLang}";

		// W-4: Resolve IWikiService inside a per-request scope to avoid captive
		// dependency if IWikiService is registered as Scoped.
		await using var scope = scopeFactory.CreateAsyncScope();
		var wikiService = scope.ServiceProvider.GetRequiredService<IWikiService>();
		var localization = scope.ServiceProvider.GetRequiredService<IWikiLocalizationService>();

		var options = scope.ServiceProvider.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue;

		// The game's own card for Home and the portal's public lists. Not cached: it is built from the options alone,
		// and a cached copy would go on showing a banner or tagline the game has since changed.
		if (GamePrerenderHtmlBuilder.IsGamePath(path))
		{
			await WriteHtmlResponse(context, GamePrerenderHtmlBuilder.GenerateGamePrerenderHtml(options, canonicalBase, path));
			return;
		}

		var siteName = string.IsNullOrWhiteSpace(options.Net.MudName) ? "SharpMUSH" : options.Net.MudName.Trim();

		// A prerender is anonymous, bot-facing output: it serves what a logged-out reader may see, so neither a
		// draft nor a page whose read requirements the everyone role does not meet reaches a crawler. The check
		// runs before the cache is read: a requirement or a role can change from places that do not clear the
		// cache (@wiki/require, @role), and a page closed since it was cached must stop being served at once.
		var page = await AnonymousPageAsync(scope.ServiceProvider, wikiService, path, context.RequestAborted);
		if (page is null && IsWikiPath(path))
		{
			await next(context);
			return;
		}

		// A page with embeds is answered as a visitor on every request: whether a visitor may see the embedded page can
		// change without this page changing, so no copy of it is kept.
		var answered = false;
		var cached = page is not null && WikiEmbeds.MayHoldEmbed(page.MarkdownSource) ? null : prerenderCache.Get(cacheKey);
		if (cached is not null)
		{
			logger.LogDebug("BotPrerender: cache hit for {Key}", cacheKey);
			await WriteHtmlResponse(context, cached);
			return;
		}

		string? html = null;

		if (page is not null && path.StartsWith("/wiki/", StringComparison.OrdinalIgnoreCase))
		{
			var localized = await localization.LocalizeAsync(page, normalizedLang, includeDrafts: false);
			(localized, answered) = await AnsweredAsync(scope.ServiceProvider, page, localized, context.RequestAborted);
			html = WikiPrerenderHtmlBuilder.GeneratePrerenderHtml(
				localized,
				$"{canonicalBase}{WikiRoutes.WikiPathFor(page.Namespace, page.Slug)}",
				await localization.GetVisibleLocalesAsync(page, includeDrafts: false),
				siteName);
		}
		else if (page is not null)
		{
			var localized = await localization.LocalizeAsync(page, normalizedLang, includeDrafts: false);
			(localized, answered) = await AnsweredAsync(scope.ServiceProvider, page, localized, context.RequestAborted);
			html = WikiPrerenderHtmlBuilder.GenerateCharacterPrerenderHtml(
				localized,
				$"{canonicalBase}/character/{path["/character/".Length..].Trim('/')}",
				await localization.GetVisibleLocalesAsync(page, includeDrafts: false),
				siteName);
		}
		else if (path.StartsWith("/help/", StringComparison.OrdinalIgnoreCase))
		{
			// Help is the shipped helpfile corpus, not a wiki namespace: this used to look the topic
			// up as a wiki slug, which never matched anything on a fresh game. The admin corpus
			// (/help/admin/…) is deliberately absent — a crawler is anonymous, and `ahelp` is
			// wizard-only in game.
			// HttpRequest.Path is already percent-decoded, so "%20" has become a space by now.
			var topic = path["/help/".Length..].Trim('/');
			if (!string.IsNullOrEmpty(topic) && !topic.Contains('/'))
			{
				var resolver = scope.ServiceProvider.GetRequiredService<IHelpTopicResolver>();
				var resolution = await resolver.ResolveAsync(HelpCorpora.Help, topic);
				if (resolution is HelpEntry entry)
				{
					// Every section lookup renders the full article, with stable anchors in its TOC and headings.
					html = HelpController.GeneratePrerenderHtml(
						entry,
						$"{canonicalBase}{HelpController.PublicTopicHref(entry.Article?.Lookup ?? entry.Topic)}");
				}
			}
		}

		if (html is not null)
		{
			if (!answered) prerenderCache.Set(cacheKey, html);
			logger.LogDebug("BotPrerender: rendered and cached {Key}", cacheKey);
			await WriteHtmlResponse(context, html);
			return;
		}

		await next(context);
	}

	/// <summary>
	/// <paramref name="localized"/> with its embeds answered for a signed-out visitor, and whether it held any; as it is
	/// when it holds none.
	/// </summary>
	private static async Task<(LocalizedWikiPage Page, bool Answered)> AnsweredAsync(IServiceProvider services, WikiPage page,
		LocalizedWikiPage localized, CancellationToken ct)
	{
		if (!WikiEmbeds.MayHoldEmbed(localized.MarkdownSource)) return (localized, false);
		var pipeline = services.GetRequiredService<WikiMarkdigPipeline>();
		var document = pipeline.Parse(localized.MarkdownSource);
		if (WikiEmbeds.Blocks(document).Count == 0) return (localized, false);
		var access = services.GetRequiredService<IWikiAccessService>();
		await services.GetRequiredService<IWikiEmbedService>().AnswerAsync(document,
			new WikiEmbedReading(await access.AnonymousAsync(ct), page, localized.RequestedLocale, pipeline.Parse), ct);
		return (localized with { RenderedHtml = pipeline.Render(document) }, true);
	}

	private static bool IsWikiPath(string path)
		=> path.StartsWith("/wiki/", StringComparison.OrdinalIgnoreCase)
			|| path.StartsWith("/character/", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// The published page a <c>/wiki/{ns}/{slug}</c> or <c>/character/{name}</c> path names, when an anonymous
	/// reader may see it; null for any other path, a missing page, a draft, or a page closed to them.
	/// </summary>
	private static async Task<WikiPage?> AnonymousPageAsync(IServiceProvider services, IWikiService wikiService, string path,
		CancellationToken ct)
	{
		Found<WikiPage> found = new NotFound();
		if (path.StartsWith("/wiki/", StringComparison.OrdinalIgnoreCase))
		{
			// Everything after the namespace is the page's name, unless it ends in an address that acts on the page.
			var segments = path["/wiki/".Length..].Trim('/').Split('/', 2);
			if (segments.Length == 2 && WikiSubpages.SplitAction(segments[1]) is { Action: null } named)
				found = await wikiService.GetBySlugAsync(named.Slug, ParseNamespace(segments[0]));
		}
		else if (path.StartsWith("/character/", StringComparison.OrdinalIgnoreCase))
		{
			var name = path["/character/".Length..].Trim('/');
			if (!string.IsNullOrEmpty(name)) found = await wikiService.GetBySlugAsync(name, WikiNamespace.Character);
		}

		if (found is not WikiPage { Published: true } page) return null;

		var access = services.GetRequiredService<IWikiAccessService>();
		return await access.CanSeeAsync(await access.AnonymousAsync(ct), page) ? page : null;
	}

	private static WikiNamespace ParseNamespace(string? ns) =>
		Enum.TryParse<WikiNamespace>(ns, ignoreCase: true, out var result) ? result : WikiNamespace.Main;

	private static Task WriteHtmlResponse(HttpContext context, string html)
	{
		context.Response.ContentType = "text/html; charset=utf-8";
		context.Response.StatusCode = StatusCodes.Status200OK;
		return context.Response.WriteAsync(html);
	}
}
