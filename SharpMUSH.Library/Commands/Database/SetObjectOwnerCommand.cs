using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Commands.Database;

public record SetObjectOwnerCommand(AnySharpObject Target, SharpPlayer Owner) : ICommand, IPartialObjectWrite
{
	public string[] CacheKeys => [Definitions.CacheKeys.Object(Target.Object().DBRef), Definitions.CacheKeys.Object(Owner.Object.DBRef)];

	/// <summary>The new owner is named only because the target now refers to it.</summary>
	public bool ChangesObject(int number) => number == Target.Object().DBRef.Number;

	public string[] CacheTags => [];
}