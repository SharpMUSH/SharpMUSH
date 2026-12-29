using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>
/// Makes the attribute table's entry <paramref name="Name"/> store object IDs only, or stops it; see
/// <see cref="IObjidListStore.SetAttributeObjidsAsync"/>. Turning it on can change copies on any object, so every cached
/// attribute is dropped with the entry caches.
/// </summary>
public record SetAttributeObjidsCommand(string Name, bool On) : ICommand<ObjidListOutcome>, ICacheInvalidating
{
	public string[] CacheKeys => [];

	public string[] CacheTags =>
	[
		Definitions.CacheTags.FlagList,
		Definitions.CacheTags.AttributeEntry,
		Definitions.CacheTags.AllObjectAttributes,
		Definitions.CacheTags.InheritedAttributes
	];
}

/// <summary>
/// Says that a write has changed these lists of object IDs along with what it was asked for: their cached reads are
/// dropped, and a watched one publishes <see cref="Notifications.AttributeChangedNotification"/>, with God as its cause.
/// </summary>
public record ObjidListsChangedCommand(ObjidListChanges Lists) : ICommand, ICacheInvalidating
{
	public string[] CacheKeys
		=> [.. Lists.Changes.SelectMany(change => Definitions.CacheKeys.AttributesTouchedBy(change.Holder, change.Name.Split('`'))).Distinct()];

	public string[] CacheTags
		=> [.. Lists.Changes.SelectMany(change => Definitions.CacheKeys.AttributeWriteTags(change.Holder, change.Name.Split('`'))).Distinct()];
}
