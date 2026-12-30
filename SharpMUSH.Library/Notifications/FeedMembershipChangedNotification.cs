using Mediator;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Notifications;

/// <summary>Published after a write that changes which feeds <paramref name="Member"/> is on, or whether one is gagged.</summary>
/// <param name="Member">The member, by objid.</param>
/// <param name="Kind">The feed's kind.</param>
/// <param name="Key">The feed's key, after a rename the new one.</param>
/// <param name="Cause">One of <see cref="FeedMembershipCauses"/>.</param>
public record FeedMembershipChangedNotification(DBRef Member, string Kind, string Key, string Cause) : INotification;

/// <summary>What changed a feed membership.</summary>
public static class FeedMembershipCauses
{
	public const string Join = "join";
	public const string Leave = "leave";
	public const string Status = "status";
	public const string Rename = "rename";
	public const string Delete = "delete";
}
