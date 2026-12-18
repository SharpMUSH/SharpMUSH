using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services;

/// <summary>
/// A package's attribute names, read as the game reads a typed name (<c>attribute_tree_separators</c>), so a package
/// that writes <c>DATA.NAME</c> finds, updates and removes the <c>DATA`NAME</c> the game stores once <c>.</c> is a
/// separator.
/// </summary>
public partial class PackageInstallService
{
	/// <summary>
	/// The stored path of <paramref name="name"/> on <paramref name="dbref"/>: the name itself when the object holds an
	/// attribute literally named so (one a separator change kept), else the name with each extra separator read as
	/// <c>`</c>.
	/// </summary>
	private async ValueTask<string[]> StoredPathAsync(DBRef dbref, string name, CancellationToken cancellationToken)
	{
		var typed = TypedName(name);
		if (ReferenceEquals(typed, name))
		{
			return name.Split(AttributeTreeSeparators.Stored);
		}

		var literal = await attributeStore.GetAttributeAsync(dbref, name.Split(AttributeTreeSeparators.Stored), cancellationToken)
			.LastOrDefaultAsync(cancellationToken);
		return literal is not null && literal.LongName.Equals(name, StringComparison.OrdinalIgnoreCase)
			? name.Split(AttributeTreeSeparators.Stored)
			: typed.Split(AttributeTreeSeparators.Stored);
	}

	/// <summary>
	/// The attribute <paramref name="name"/> reaches on <paramref name="dbref"/>, upper case: two spellings are one key only
	/// when they reach the same stored attribute, so a literal <c>FN.TWO</c> kept beside <c>FN`TWO</c> stays apart.
	/// </summary>
	private async ValueTask<string> StoredKeyAsync(DBRef dbref, string name, CancellationToken cancellationToken)
		=> string.Join(AttributeTreeSeparators.Stored, await StoredPathAsync(dbref, name, cancellationToken)).ToUpperInvariant();

	/// <summary><paramref name="name"/> with each extra tree separator read as <c>`</c>.</summary>
	private string TypedName(string name) => AttributeTreeSeparators.Typed(name, configuration.CurrentValue);
}
