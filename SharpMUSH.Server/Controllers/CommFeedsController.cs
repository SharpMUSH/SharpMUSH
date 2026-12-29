using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Feeds (<c>help @feed</c>) that a package lists beside the channels in Play, read as the session's acting character.
///
/// Routes:
///   GET /api/comm/feeds/{kind}/{key}                       — whether the character is on the feed, and has it gagged
///   GET /api/comm/feeds/{kind}/{key}/recall?lines=N&amp;after=ID — its last N lines, and with after every line past that id
///   GET /api/comm/feeds/{kind}/{key}/who                   — who is listening
///   PUT /api/comm/feeds/{kind}/{key}/marker                — move the character's last-seen mark on
///
/// <para>Only a kind whose owner has a <c>FEED`&lt;KIND&gt;`MESSAGE</c> attribute is served
/// (<see cref="FeedPortalReader"/>), and only to a member of the feed: everything but the first route answers 404 to
/// anyone else, as for a feed that does not exist. Every route takes <c>?character=</c> as <see cref="CommController"/>'s do.</para>
/// </summary>
[ApiController]
[Route("api/comm/feeds/{kind}/{key}")]
[Authorize]
public class CommFeedsController(IMediator mediator, IVisibleWorldProjection projection, FeedPortalReader feeds) : ControllerBase
{
	[HttpGet]
	public async Task<ActionResult<FeedStanding>> Standing(string kind, string key,
		[FromQuery(Name = "character")] string? asCharacter, CancellationToken ct)
	{
		if (await User.ResolveOwnCharacterAsync(projection, asCharacter, ct) is not { } player) return NotYours(asCharacter);
		if (await feeds.KindAsync(kind, ct) is not PortalFeedKind served) return NotFound();

		return await MemberAsync(served, key, player, ct) is SharpFeedMember member
			? new FeedStanding(true, member.Gag)
			: new FeedStanding(false, false);
	}

	[HttpGet("recall")]
	public async Task<ActionResult<IReadOnlyList<ChannelRecallLine>>> Recall(string kind, string key, [FromQuery] int? lines,
		[FromQuery] long? after, [FromQuery(Name = "character")] string? asCharacter, CancellationToken ct)
	{
		if (await User.ResolveOwnCharacterAsync(projection, asCharacter, ct) is not { } player) return NotYours(asCharacter);
		if (lines is < 0) return BadRequest(new { error = "lines must be zero or more." });
		if (await feeds.KindAsync(kind, ct) is not PortalFeedKind served
			|| await MemberAsync(served, key, player, ct) is not SharpFeedMember)
			return NotFound();

		var count = lines is null or 0 ? FeedPortalReader.RecallLimit : Math.Min(lines.Value, FeedPortalReader.RecallLimit);
		return Ok(await feeds.RecallAsync(served, key, player.Object.DBRef, count, after, ct));
	}

	[HttpGet("who")]
	public async Task<ActionResult<ChannelWhoList>> Who(string kind, string key,
		[FromQuery(Name = "character")] string? asCharacter, CancellationToken ct)
	{
		if (await User.ResolveOwnCharacterAsync(projection, asCharacter, ct) is not { } player) return NotYours(asCharacter);
		if (await feeds.KindAsync(kind, ct) is not PortalFeedKind served
			|| await MemberAsync(served, key, player, ct) is not SharpFeedMember)
			return NotFound();

		return await feeds.WhoAsync(served, key, player.Object.DBRef, ct);
	}

	/// <summary>A feed's mark is a line id, so an update without one is refused.</summary>
	[HttpPut("marker")]
	public async Task<ActionResult<ChannelReadMarker>> Mark(string kind, string key, [FromBody] ReadMarkerUpdate update,
		[FromQuery(Name = "character")] string? asCharacter, CancellationToken ct)
	{
		if (await User.ResolveOwnCharacterAsync(projection, asCharacter, ct) is not { } player) return NotYours(asCharacter);
		if (update.LastReadId is not { } id) return BadRequest(new { error = "lastReadId is required." });
		if (await feeds.KindAsync(kind, ct) is not PortalFeedKind served
			|| await MemberAsync(served, key, player, ct) is not SharpFeedMember member)
			return NotFound();

		return await feeds.MarkAsync(served, key, member, id, ct);
	}

	private ValueTask<Found<SharpFeedMember>> MemberAsync(PortalFeedKind kind, string key, SharpPlayer player,
		CancellationToken ct) => mediator.Send(new GetFeedMemberQuery(kind.Name, key, player.Object.DBRef), ct);

	private ActionResult NotYours(string? asCharacter) => asCharacter is null ? Unauthorized() : NotFound();
}
