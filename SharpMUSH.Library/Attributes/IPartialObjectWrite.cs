namespace SharpMUSH.Library.Attributes;

/// <summary>
/// A write that expires the cached copy of objects whose own name, flags, roles, location and so on it leaves alone:
/// a write to an object's attributes, or the destination of a move. A <c>memo()</c> answer that looked at such an object
/// stands. The attributes and the lists of contents an answer read are checked apart from the objects.
/// </summary>
public interface IPartialObjectWrite : ICacheInvalidating
{
	/// <summary>
	/// Whether the write changes more of object <paramref name="number"/>, one of its <see cref="ICacheInvalidating.CacheKeys"/>,
	/// than its attributes and what is in it.
	/// </summary>
	bool ChangesObject(int number);
}
