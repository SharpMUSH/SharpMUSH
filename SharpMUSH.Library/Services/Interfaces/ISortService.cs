using MoreLinq;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Services.Interfaces;

public interface ISortService
{
	record SortInformation(SortType Type, OrderByDirection Direction, string? AttributeName);

	[Flags]
	enum SortType
	{
		Invalid,
		CasedLexicographically,
		UncasedLexicographically,
		DbRef,
		IntegerSort,
		DecimalSort,
		NaturalSort,
		CasedName,
		UncasedName,
		Conn,
		Idle,
		Owner,
		Location,
		CreatedTime,
		ModifiedTime,
		AttributeName,
		UncasedAttributeContent,
		CasedAttributeContent,
		/// <summary>Culture-invariant collation, as TinyMUX sorts text: <c>a A b B</c>.</summary>
		Collated,
		/// <summary>
		/// <c>keep</c>: no sorting, each item where it first appears; a dbref and an objid of one object are the same
		/// item, alone or before <c>/&lt;attribute&gt;</c>.
		/// </summary>
		KeepOrder
	}

	SortInformation StringToSortType(string sortType);

	/// <summary>
	/// Whether <paramref name="sortType"/> names a sort type, rather than falling back to the
	/// case-insensitive default as <see cref="StringToSortType"/> does.
	/// </summary>
	bool IsSortType(string sortType);

	/// <summary>
	/// Sorts a list of MStrings according to the specified sort type and order.
	/// </summary>
	/// <param name="items">List of MStrings</param>
	/// <param name="parser">MUSHCode Parser with the current state</param>
	/// <param name="sortData">Sort Type</param>
	/// <param name="keySelector">Transform from MString to string</param>
	/// <returns>Sorted List</returns>
	IAsyncEnumerable<MString> Sort(IEnumerable<MString> items, Func<MString, CancellationToken, ValueTask<string>> keySelector, IMUSHCodeParser parser, SortInformation sortData);

	/// <summary>
	/// Sorts a list of MStrings according to the specified sort type and order.
	/// </summary>
	/// <param name="items">List of MStrings</param>
	/// <param name="parser">MUSHCode Parser with the current state</param>
	/// <param name="sortData">Sort Type</param>
	/// <param name="keySelector">Transform from MString to string</param>
	/// <returns>Sorted List</returns>
	IAsyncEnumerable<MString> Sort(IAsyncEnumerable<MString> items, Func<MString, CancellationToken, ValueTask<string>> keySelector, IMUSHCodeParser parser, SortInformation sortData);

	/// <summary>
	/// Returns an IEqualityComparer for set membership testing based on the sort type.
	/// Used by setunion/setdiff/setinter/setsymdiff to compare elements according to the
	/// specified comparison mode (case-insensitive, integer, float, etc.)
	/// </summary>
	IEqualityComparer<string> GetEqualityComparer(SortInformation sortData);
}