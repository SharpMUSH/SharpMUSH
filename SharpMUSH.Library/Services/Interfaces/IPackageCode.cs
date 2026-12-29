using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>Which attributes hold a package's code, asked while code runs and so answered from memory.</summary>
public interface IPackageCode
{
	/// <summary>
	/// Whether <paramref name="attribute"/> on <paramref name="obj"/> is a package's: an installed package created the
	/// object, or put that attribute on it.
	/// </summary>
	bool Includes(DBRef obj, string attribute);
}
