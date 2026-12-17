using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>
/// Writes the attribute table's entry <paramref name="OldName"/> again under <paramref name="NewName"/>, with its flags,
/// limit, enum, locks, watch and index, and keeps the old entry. Null when there is no entry <paramref name="OldName"/>.
/// </summary>
public record CopyAttributeEntryCommand(string OldName, string NewName) : ICommand<SharpAttributeEntry?>, ICacheInvalidating
{
	public string[] CacheKeys => [];
	public string[] CacheTags => [Definitions.CacheTags.FlagList, Definitions.CacheTags.AttributeEntry];
}
