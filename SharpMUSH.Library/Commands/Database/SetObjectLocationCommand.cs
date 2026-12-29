using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Commands.Database;

public record SetObjectLocationCommand(AnySharpContent Target, AnySharpContainer Container) : ICommand, IPartialObjectWrite
{
	public string[] CacheKeys => [Definitions.CacheKeys.Object(Target.Object().DBRef), Definitions.CacheKeys.Object(Container.Object().DBRef)];

	/// <summary>The new location is named only because the target now refers to it.</summary>
	public bool ChangesObject(int number) => number == Target.Object().DBRef.Number;

	// The raw setter has no old-container argument, so its rare writes invalidate all contents.
	public string[] CacheTags =>
	[
		Definitions.CacheTags.ObjectContents,
		Definitions.CacheKeys.LocationTag(Target.Object().DBRef.Number),
		Definitions.CacheKeys.LocationTag(Target.Object().Id!)
	];
}
