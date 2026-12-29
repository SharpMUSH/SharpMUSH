using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>
/// Puts <paramref name="Target"/> in exactly <paramref name="Zones"/>, the first as its zone; none clears them. Checks
/// nothing: the caller has decided who may. See <see cref="IZoneListStore"/>.
/// </summary>
public record SetObjectZonesCommand(AnySharpObject Target, IReadOnlyList<AnySharpObject> Zones) : ICommand, IPartialObjectWrite
{
	public string[] CacheKeys =>
	[
		Definitions.CacheKeys.Object(Target.Object().DBRef),
		.. Zones.Select(zone => Definitions.CacheKeys.Object(zone.Object().DBRef))
	];

	/// <summary>The zones are named only because the target now refers to them.</summary>
	public bool ChangesObject(int number) => number == Target.Object().DBRef.Number;

	public string[] CacheTags => [Definitions.CacheTags.ZoneObjects];
}
