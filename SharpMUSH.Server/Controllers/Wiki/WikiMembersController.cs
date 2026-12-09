using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Logging;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// A private page's members, the portal's face of <c>@wiki/member</c> and <c>@wiki/listed</c>. Who may see and change
/// what is <see cref="IWikiMembersService"/>'s to decide: its members see the list, and a lead or a <c>wiki.admin</c>
/// holder lists the page.
///
/// Routes:
///   GET /api/wiki/{slug}/members?ns=        — the members, the caller's level and whether the page is listed
///   PUT /api/wiki/{slug}/members/listed?ns= — list the page, or take it back out of sight
/// </summary>
[ApiController]
[Route("api/wiki")]
public class WikiMembersController(
	IWikiService wikiService,
	IWikiLocalizationService localization,
	IWikiAccessService access,
	IWikiMembersService members,
	IPrerenderCacheService prerenderCache,
	IWikiNameResolver names,
	ILogger<WikiMembersController> logger) : WikiControllerBase(wikiService, localization, access, names, logger)
{
	/// <summary>The page's members; 404 for a public page, or for a caller who is not in it.</summary>
	[HttpGet("{slug}/members")]
	public async Task<IActionResult> Get(string slug, [FromQuery] string? ns = null)
		=> await Wiki.GetBySlugAsync(slug, ParseNamespace(ns)) is WikiPage page
			&& await members.GetAsync(await ReaderAsync(), page) is WikiPageMembers found
				? Ok(await ToDtoAsync(found))
				: NotFound();

	/// <summary>Lists the page or unlists it; 403 with the reason for a member who is not a lead.</summary>
	[HttpPut("{slug}/members/listed")]
	public async Task<IActionResult> SetListed(string slug, [FromBody] SetWikiListedRequest request, [FromQuery] string? ns = null)
	{
		// A page the caller may not see, a draft included, is not found: the answer says nothing of it.
		if (await Wiki.GetBySlugAsync(slug, ParseNamespace(ns)) is not WikiPage page || !await CanSeeAsync(page)) return NotFound();
		return await members.SetListedAsync(await ReaderAsync(), page, request.Listed) switch
		{
			WikiPageMembers found => await ListedAsync(page, found),
			Error<string> { Value: "No such page." } => NotFound(),
			Error<string> error when error.Value.StartsWith("Permission denied.", StringComparison.Ordinal)
				=> StatusCode(StatusCodes.Status403Forbidden, new { error = error.Value }),
			Error<string> error => BadRequest(new { error = error.Value }),
		};
	}

	private async Task<IActionResult> ListedAsync(WikiPage page, WikiPageMembers found)
	{
		Logger.LogInformation("Wiki page listed={Listed}: page={Page} by={Editor}", found.Listed,
			LogSanitizer.Sanitize(page.Id), LogSanitizer.Sanitize(CallerDbref ?? string.Empty));
		// A listed page's title shows in the listings a crawler reads.
		prerenderCache.InvalidatePrefix("/wiki/");
		return Ok(await ToDtoAsync(found));
	}

	private async Task<WikiPageMembersDto> ToDtoAsync(WikiPageMembers found)
	{
		var rows = new List<WikiMemberDto>(found.Members.Count);
		foreach (var member in found.Members)
		{
			var name = member.RoleSlug is { } role
				? $"role {role}"
				: await Names.NameOfAsync(member.Principal, HttpContext.RequestAborted) ?? member.Principal;
			rows.Add(new WikiMemberDto(member.Principal, name, member.Level.ToString().ToLowerInvariant()));
		}

		return new WikiPageMembersDto(rows, found.Level.ToString().ToLowerInvariant(), found.Listed);
	}
}
