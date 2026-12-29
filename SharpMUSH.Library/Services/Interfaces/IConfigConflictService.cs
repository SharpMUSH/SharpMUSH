using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Finds what is already in the world that a tighter <c>@config</c> value conflicts with, for the options whose
/// rules the engine applies to new data only: <c>player_name_spaces</c>, <c>player_name_len</c>,
/// <c>max_attrs_per_obj</c>, <c>max_attribute_value_length</c>, <c>max_wizard_attribute_value_length</c>, and <c>page_log_retention_days</c>, whose next
/// purge deletes the older pages. Reads only; nothing it finds is changed.
/// </summary>
public interface IConfigConflictService
{
	/// <summary>The properties (<c>PlayerNameLen</c>, as <see cref="IConfigOptionWriter.PropertyFor"/> names them) of the options this checks.</summary>
	IReadOnlySet<string> CheckedProperties { get; }

	/// <summary>
	/// One report for each checked option that <paramref name="proposed"/> makes tighter than
	/// <paramref name="current"/> and that finds something; none when nothing conflicts.
	/// </summary>
	ValueTask<IReadOnlyList<ConfigConflictReport>> FindAsync(SharpMUSHOptions current, SharpMUSHOptions proposed,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// What conflicts with <paramref name="property"/>'s value in <paramref name="proposed"/>, whether or not it is
	/// tighter than the value in force; a report with a total of 0 when nothing does. For a property this does not
	/// check, a <see cref="NotFound"/>.
	/// </summary>
	ValueTask<Found<ConfigConflictReport>> MeasureAsync(string property, SharpMUSHOptions proposed,
		CancellationToken cancellationToken = default);
}
