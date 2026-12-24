using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Throttling;

/// <summary>
/// How often one player, or one connection not logged in, went over one limit: <paramref name="Count"/> times between
/// <paramref name="FirstAt"/> and <paramref name="LastAt"/>. <paramref name="Value"/> is the limit when they last did.
/// </summary>
public sealed record ThrottleRecord(DBRef? Player, long? Handle, ThrottleLimit Limit, uint Value, int Count,
	DateTimeOffset FirstAt, DateTimeOffset LastAt);

/// <summary>
/// Something to tell about a refusal: the player, when <paramref name="Tell"/>, and softcode's <c>PLAYER`THROTTLE</c>, when
/// <paramref name="EventCount"/> is more than 0 (the refusals since the last one raised).
/// </summary>
public sealed record ThrottleNotice(DBRef? Player, long? Handle, ThrottleLimit Limit, uint Value, bool Tell, int EventCount);
