using System.Text.Json.Serialization;

namespace SharpMUSH.Library.API;

/// <summary>
/// What a tighter value for one <c>@config</c> option finds already in the world: players whose names
/// break a name rule, objects or attributes over a limit, logged pages the next purge deletes. Nothing is
/// changed by finding them; the report is shown so the administrator knows before, or right after, setting.
/// </summary>
/// <param name="Option">The option's <c>@config</c> name, such as <c>player_name_len</c>.</param>
/// <param name="Path">The option's property path, such as <c>Limit.PlayerNameLen</c>, as the portal keys it.</param>
/// <param name="Kind">Which check found them, which says what each <see cref="Examples"/> entry is.</param>
/// <param name="Value">The new value the existing data was measured against, as text.</param>
/// <param name="Total">How many conflict in all.</param>
/// <param name="Examples">The largest of them, largest first, at most <see cref="MaxExamples"/>; none for logged pages, which only their owners may read.</param>
public sealed record ConfigConflictReport(
	[property: JsonPropertyName("option")] string Option,
	[property: JsonPropertyName("path")] string Path,
	[property: JsonPropertyName("kind")] ConfigConflictKind Kind,
	[property: JsonPropertyName("value")] string Value,
	[property: JsonPropertyName("total")] int Total,
	[property: JsonPropertyName("examples")] IReadOnlyList<ConfigConflictExample> Examples)
{
	/// <summary>How many conflicts a report names; the rest are only counted.</summary>
	public const int MaxExamples = 10;
}

/// <summary>One thing already in the world that a tighter value conflicts with.</summary>
/// <param name="Object">The object, as <c>Name(#dbref)</c>.</param>
/// <param name="Attribute">The attribute, for an attribute value over the length limit; otherwise null.</param>
/// <param name="Measure">How big it is: a name's length in characters, an object's attribute count, a value's length in bytes.</param>
public sealed record ConfigConflictExample(
	[property: JsonPropertyName("object")] string Object,
	[property: JsonPropertyName("attribute")] string? Attribute,
	[property: JsonPropertyName("measure")] long Measure);

/// <summary>The checks <c>@config</c> runs when an option is made tighter.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConfigConflictKind>))]
public enum ConfigConflictKind
{
	/// <summary><c>player_name_spaces</c> turned off: players whose names hold a space.</summary>
	PlayerNameSpaces,

	/// <summary><c>player_name_len</c> lowered: players whose names are longer.</summary>
	PlayerNameLength,

	/// <summary><c>max_attrs_per_obj</c> lowered: objects holding more attributes.</summary>
	AttributesPerObject,

	/// <summary><c>max_attribute_value_length</c> or <c>max_wizard_attribute_value_length</c> lowered: attribute values longer, in bytes.</summary>
	AttributeValueLength,

	/// <summary><c>page_log_retention_days</c> lowered: logged pages older, which the next purge deletes.</summary>
	PageLogRetention
}
