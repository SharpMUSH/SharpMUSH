using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Commands.Database;

public record SetObjectParentCommand(AnySharpObject Target, AnySharpObject Parent) : ICommand, IPartialObjectWrite
{
	public string[] CacheKeys => [Definitions.CacheKeys.Object(Target.Object().DBRef), Definitions.CacheKeys.Object(Parent.Object().DBRef)];

	/// <summary>The parent is named only because the target now refers to it.</summary>
	public bool ChangesObject(int number) => number == Target.Object().DBRef.Number;

	// Every read through the target's chain, its children's included, now walks another one.
	public string[] CacheTags => [Definitions.CacheTags.InheritedAttributes];
}