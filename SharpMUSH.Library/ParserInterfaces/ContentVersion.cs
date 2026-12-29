using SharpMUSH.Library.Behaviors;
using SharpMUSH.Library.Definitions;

namespace SharpMUSH.Library.ParserInterfaces;

/// <summary>
/// Something other than an attribute that a <c>memo()</c> answer looked at, and the version it had then: an object
/// (its name, flags, roles, location and so on), or a list the cache keeps, such as what is in a room, by its tag.
/// </summary>
/// <param name="Number">The object's number, when <paramref name="Tag"/> is null.</param>
/// <param name="Tag">The cache tag of the list.</param>
/// <param name="Version">Its version, read before it was looked at, so a write during the look is seen.</param>
public readonly record struct ContentVersion(int Number, string? Tag, long Version)
{
	/// <summary>The memory one takes in a kept answer, in bytes.</summary>
	public const int Size = 24;

	public static ContentVersion OfObject(int number, ObjectVersions versions) => new(number, null, versions.FactsOf(number));

	public static ContentVersion OfTag(string tag, ObjectVersions versions)
		=> tag.StartsWith("obj:#", StringComparison.Ordinal) && int.TryParse(tag.AsSpan("obj:#".Length), out var number)
			? OfObject(number, versions)
			: new(0, tag, versions.OfTag(tag));

	/// <summary>Whether it has not changed since.</summary>
	public bool Stands(ObjectVersions versions)
		=> Version == (Tag is null ? versions.FactsOf(Number) : versions.OfTag(Tag));

	/// <summary>
	/// Whether <paramref name="tag"/> is one an attribute write expires. An answer's attribute reads are checked by
	/// reading them again (<see cref="AttributeReadDependency"/>), so a write to another attribute does not drop it.
	/// </summary>
	public static bool IsOfAttributes(string tag)
		=> tag is CacheTags.InheritedAttributes or CacheTags.AllObjectAttributes
			|| tag.StartsWith("object-attributes:#", StringComparison.Ordinal);
}
