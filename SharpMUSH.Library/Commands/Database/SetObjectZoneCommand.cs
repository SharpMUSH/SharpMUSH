using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Commands.Database;

public record SetObjectZoneCommand(AnySharpObject Target, AnySharpObject Zone) : ICommand, IPartialObjectWrite
{
	public string[] CacheKeys => [Definitions.CacheKeys.Object(Target.Object().DBRef), Definitions.CacheKeys.Object(Zone.Object().DBRef)];

	/// <summary>The zone is named only because the target now refers to it.</summary>
	public bool ChangesObject(int number) => number == Target.Object().DBRef.Number;

	public string[] CacheTags => [Definitions.CacheTags.ZoneObjects];
}
