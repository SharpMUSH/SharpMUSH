using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Commands.Database;

public record RenameAttributeEntryCommand(string OldName, string NewName) : ICommand<SharpAttributeEntry?>, ICacheInvalidating
{
	public string[] CacheKeys => [];
	// An entry that stores object IDs only converts the new name's copies, on any object.
	public string[] CacheTags =>
	[
		Definitions.CacheTags.FlagList,
		Definitions.CacheTags.AttributeEntry,
		Definitions.CacheTags.AllObjectAttributes,
		Definitions.CacheTags.InheritedAttributes
	];
}
