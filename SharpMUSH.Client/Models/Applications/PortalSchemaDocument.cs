using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpMUSH.Client.Models.Applications;

/// <summary>
/// Client-side models for the Portal Schema Document (Area 21) — the JSON a game's softcode serves
/// to describe a form or view. The portal is a pure renderer: these records carry no game policy.
/// Deserialized with <see cref="SchemaJson.Options"/> (snake_case), so softcode field names like
/// <c>schema_version</c>, <c>visible_to</c>, <c>src_field</c>, and <c>on_success</c> map directly.
/// See <c>docs/design/dynamic-applications.md</c>.
/// </summary>
public static class SchemaJson
{
	/// <summary>Shared options: snake_case property names, case-insensitive, lenient numbers.</summary>
	public static readonly JsonSerializerOptions Options = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
		PropertyNameCaseInsensitive = true,
		NumberHandling = JsonNumberHandling.AllowReadingFromString,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};
}

/// <summary>
/// The whole schema document. <c>Kind</c> is "form" or "view". A view's <c>Layout</c> is "tabs" to show its
/// pages one at a time under a tab strip; otherwise its pages stack. A view's <c>Refresh</c> is how many seconds
/// apart it fetches its data again while it is in view.
/// </summary>
public sealed record PortalSchemaDocument(
	string? Kind,
	int SchemaVersion,
	string? Title,
	string? DataSource,
	IReadOnlyList<SchemaPage>? Pages,
	IReadOnlyDictionary<string, SchemaAction>? Actions,
	string? Layout = null,
	int? Refresh = null)
{
	/// <summary>The least <see cref="Refresh"/> the portal honours, so a view cannot hammer its data route.</summary>
	public const int MinimumRefreshSeconds = 10;

	/// <summary>
	/// How often a view fetches its data again while it is in view; null when it does not. A form never does,
	/// since a refetch would overwrite what the player is typing.
	/// </summary>
	public TimeSpan? RefreshEvery => !IsForm && Refresh is > 0 and var seconds
		? TimeSpan.FromSeconds(Math.Max(seconds, MinimumRefreshSeconds))
		: null;

	/// <summary>True for an input form (vs. a read-only view).</summary>
	public bool IsForm => string.Equals(Kind, "form", StringComparison.OrdinalIgnoreCase);

	/// <summary>True for a view whose pages are tabs.</summary>
	public bool IsTabbed => !IsForm && string.Equals(Layout, "tabs", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One page of a (possibly multi-step) document.</summary>
public sealed record SchemaPage(
	string? Key,
	string? Title,
	int Order,
	IReadOnlyList<SchemaSection>? Sections,
	string? Next,
	string? Prev);

/// <summary>
/// A section grouping related elements. <c>Columns</c> controls layout: 1 (default) stacks elements
/// one per row; 2+ lays them out side-by-side in an N-column responsive grid (single column on
/// mobile). An element's <see cref="SchemaElement.Span"/> lets it occupy more than one column.
/// <c>Note</c> is a short line shown with the heading, such as the window a list covers ("Next 24 hours").
/// </summary>
public sealed record SchemaSection(
	string? Name,
	int Order,
	[property: JsonPropertyName("visible_to")] string? VisibleTo,
	IReadOnlyList<SchemaElement>? Elements,
	int Columns = 1,
	string? Key = null,
	string? Note = null);

/// <summary>
/// A single element. <c>Kind</c> discriminates: "field" (an input/value) or a display element
/// ("markdown", "image", "table", "keyvalue", "timeline", "stats", "chips", "graph", "divider", "button"). Unused properties stay null.
/// </summary>
/// <remarks>
/// <c>Empty</c> is a table's or timeline's text for no rows. <c>Confirm</c>, <c>Values</c>, <c>Color</c> and
/// <c>Variant</c> belong to a button: a question asked before it dispatches, values merged over the field
/// values it posts, and its MudBlazor color and variant. <c>TriggersAction</c> belongs to a field: the action
/// dispatched whenever its value changes. <c>Format</c> belongs to markdown: "mstring" draws <c>Value</c> as a
/// serialized MString, the way an mstring field is drawn. <c>Reorder</c> belongs to a table: the row group whose
/// rows the viewer may drag into a new order. A graph draws <c>SrcField</c>'s <c>{ nodes, edges }</c>, and its
/// <c>Link</c> is the href template each node follows, filled from that node like a table column's.
/// <c>ItemFields</c> belongs to a <c>rows</c> field: the fields of each row, whose value is a list of objects.
/// With <c>ItemBy</c>, the row's value under that key (one of the item fields, usually a select) picks further
/// fields from <c>ItemVariants</c>, so each kind of row has its own details.
/// <c>Placeholder</c> belongs to a text, textarea, mstring or number field: an example shown while it is empty.
/// <c>Graph</c> belongs to a <c>graph</c> field: the step kinds it offers and where its guidance comes from.
/// <c>OptionsFrom</c> belongs to a select on a graph edge: the rows field of the edge's step whose rows are its
/// choices, each row's <c>id</c> the value and its <c>label</c> (else its first shown item field, else the id) the text.
/// </remarks>
public sealed record SchemaElement(
	string? Kind = null,
	string? Key = null,
	string? Label = null,
	string? Type = null,
	IReadOnlyList<SchemaOption>? Options = null,
	[property: JsonConverter(typeof(SchemaDefaultConverter))] JsonElement? Default = null,
	string? Help = null,
	SchemaValidation? Validation = null,
	[property: JsonPropertyName("visible_to")] string? VisibleTo = null,
	// view: show the field even when its value is empty (default true); render Default in its place.
	[property: JsonPropertyName("show_when_empty")] bool ShowWhenEmpty = true,
	string? Value = null,
	[property: JsonPropertyName("src_field")] string? SrcField = null,
	string? Alt = null,
	[property: JsonPropertyName("rows_field")] string? RowsField = null,
	IReadOnlyList<SchemaColumn>? Columns = null,
	IReadOnlyList<string>? Fields = null,
	string? Action = null,
	// layout: how many of the section's columns this element occupies (default 1)
	int Span = 1,
	string? Empty = null,
	string? Confirm = null,
	IReadOnlyDictionary<string, JsonElement>? Values = null,
	string? Color = null,
	string? Variant = null,
	[property: JsonPropertyName("triggers_action")] string? TriggersAction = null,
	string? Format = null,
	SchemaReorder? Reorder = null,
	string? Link = null,
	[property: JsonPropertyName("item_fields")] IReadOnlyList<SchemaElement>? ItemFields = null,
	SchemaGraphSpec? Graph = null,
	[property: JsonPropertyName("options_from")] string? OptionsFrom = null,
	[property: JsonPropertyName("item_by")] string? ItemBy = null,
	[property: JsonPropertyName("item_variants")] IReadOnlyDictionary<string, IReadOnlyList<SchemaElement>>? ItemVariants = null,
	// A click on one of the element's values runs this command as the viewer, filled from the value (SchemaClick).
	string? Command = null,
	// A click on one of the element's values opens the form this route answers, in a dialog.
	string? Dialog = null,
	// An input's example value, shown in grey while it is empty.
	string? Placeholder = null,
	// The field's value is masked wherever an application traffic log would show it.
	bool Private = false);

/// <summary>
/// What a <c>graph</c> field lets its author build: the step kinds, each with the outcomes leaving it and the
/// fields it holds. The value is <c>{ nodes: [{ key, kind, label, x, y, fields }], edges: [{ from, port, to }],
/// start }</c>. <c>Check</c> names the action the Check button dispatches; its answer's data carries the
/// guidance under <c>IssuesField</c>. <c>NotesField</c> and <c>ChangesField</c> name data a reviewer's notes and a
/// revision's changes come from, and <c>NoteAction</c> the action that pins a note. <c>Readonly</c> shows the
/// graph without letting it change.
/// </summary>
public sealed record SchemaGraphSpec(
	IReadOnlyList<SchemaGraphKind>? Kinds = null,
	string? Check = null,
	[property: JsonPropertyName("issues_field")] string? IssuesField = null,
	[property: JsonPropertyName("notes_field")] string? NotesField = null,
	[property: JsonPropertyName("changes_field")] string? ChangesField = null,
	[property: JsonPropertyName("note_action")] string? NoteAction = null,
	bool Readonly = false);

/// <summary>A kind of step: its <c>tone()</c> colour, the outcomes leaving it, and the fields it holds.</summary>
public sealed record SchemaGraphKind(
	string Key,
	string? Label = null,
	string? Tone = null,
	string? Help = null,
	IReadOnlyList<SchemaGraphPort>? Ports = null,
	IReadOnlyList<SchemaElement>? Fields = null);

/// <summary>
/// An outcome leaving a step. It leads to one step, or with <c>Many</c> to any number of them, of which whatever
/// runs the graph picks one. <c>EdgeFields</c> are the settings each of its edges carries (a weight, a condition),
/// stored on the edge under their keys.
/// </summary>
public sealed record SchemaGraphPort(
	string Key,
	string? Label = null,
	string? Tone = null,
	bool Required = false,
	bool Many = false,
	[property: JsonPropertyName("edge_fields")] IReadOnlyList<SchemaElement>? EdgeFields = null);

/// <summary>
/// The rows of a table's <c>Group</c> (rows whose <c>group</c> field holds it) that the viewer may put in a new
/// order. Moving one dispatches <c>Action</c> with <c>Values</c>, plus <c>item</c> (the moved row's <c>Key</c>
/// field) and <c>position</c> (its new place in the group, from 1).
/// </summary>
public sealed record SchemaReorder(
	string? Group,
	string? Action,
	string? Key,
	IReadOnlyDictionary<string, JsonElement>? Values = null);

/// <summary>A select/radio/multiselect choice.</summary>
public sealed record SchemaOption(string Value, string Label);

/// <summary>
/// A table column definition. <c>Link</c> is a portal-relative href template whose <c>{field}</c> tokens are
/// filled from the row; <c>Type</c> is "text" (default) or "chip"; <c>ColorKey</c> names the row field holding
/// the cell's MudBlazor color.
/// </summary>
public sealed record SchemaColumn(
	string Key,
	string Label,
	string? Link = null,
	string? Type = null,
	[property: JsonPropertyName("color_key")] string? ColorKey = null);

/// <summary>Advisory client-side validation hints. Softcode is the authoritative validator.</summary>
public sealed record SchemaValidation(
	bool Required,
	double? Min,
	double? Max,
	[property: JsonPropertyName("max_length")] int? MaxLength,
	string? Pattern);

/// <summary>An action (button/submit). Transport is always "http" in v1.</summary>
public sealed record SchemaAction(
	string? Transport,
	string? Method,
	string? Route,
	string? Payload,
	[property: JsonPropertyName("on_success")] SchemaActionSuccess? OnSuccess,
	[property: JsonPropertyName("on_error")] SchemaActionError? OnError);

/// <summary>What to do when an action succeeds.</summary>
/// <remarks><c>ResetFields</c> clears every input before a result's <c>fields</c> are merged in.</remarks>
public sealed record SchemaActionSuccess(
	string? Navigate,
	string? Toast,
	[property: JsonPropertyName("merge_fields")] bool MergeFields,
	[property: JsonPropertyName("reset_fields")] SchemaFieldReset ResetFields = default);

/// <summary>Preserves explicit JSON null as a supplied default; an absent property remains absent.</summary>
public sealed class SchemaDefaultConverter : JsonConverter<JsonElement?>
{
	public override bool HandleNull => true;
	public override JsonElement? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		using var document = JsonDocument.ParseValue(ref reader);
		return document.RootElement.Clone();
	}
	public override void Write(Utf8JsonWriter writer, JsonElement? value, JsonSerializerOptions options)
	{
		if (value is { } element) element.WriteTo(writer);
		else writer.WriteNullValue();
	}
}

/// <summary>Legacy boolean reset-all or an explicit list of draft keys to remove.</summary>
[JsonConverter(typeof(SchemaFieldResetConverter))]
public readonly record struct SchemaFieldReset(bool All, IReadOnlyList<string>? Keys = null)
{
	public bool Any => All || Keys?.Count > 0;
	public static implicit operator SchemaFieldReset(bool all) => new(all);
}

public sealed class SchemaFieldResetConverter : JsonConverter<SchemaFieldReset>
{
	public override SchemaFieldReset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType is JsonTokenType.True or JsonTokenType.False) return new(reader.GetBoolean());
		if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("reset_fields must be a boolean or an array of field keys.");
		var keys = new List<string>();
		while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
		{
			if (reader.TokenType != JsonTokenType.String || string.IsNullOrWhiteSpace(reader.GetString())) throw new JsonException("reset_fields keys must be nonempty strings.");
			keys.Add(reader.GetString()!);
		}
		return new(false, keys);
	}

	public override void Write(Utf8JsonWriter writer, SchemaFieldReset value, JsonSerializerOptions options)
	{
		if (value.Keys is { } keys) JsonSerializer.Serialize(writer, keys, options);
		else writer.WriteBooleanValue(value.All);
	}
}

/// <summary>What to do when an action fails.</summary>
public sealed record SchemaActionError(
	[property: JsonPropertyName("bind_field_errors")] bool BindFieldErrors);

/// <summary>
/// The action response envelope returned by a softcode POST handler. The <c>errors</c> shape
/// matches DynamicConfig.razor's parser: <c>_global</c> → snackbar, keyed → per-field. A returned
/// <c>Data</c> payload replaces the one the page is showing.
/// </summary>
public sealed record SchemaActionResult(
	bool Ok,
	IReadOnlyDictionary<string, string>? Errors,
	IReadOnlyDictionary<string, JsonElement>? Fields,
	PortalSchemaDocument? Schema,
	string? Redirect,
	string? Message,
	SchemaData? Data = null,
	SchemaData? DataMerge = null,
	IReadOnlyList<SchemaReplacement>? Replace = null);

/// <summary>
/// One part of the page an action reply swaps: the section whose <c>key</c> is <c>Section</c>, or the element
/// whose <c>key</c> is <c>Element</c>, for <c>With</c>. The rest of the page stays as it is.
/// </summary>
public sealed record SchemaReplacement(string? Section, string? Element, JsonElement? With);

/// <summary>
/// An action a display element asks its renderer to dispatch: the action's name, and the values to merge
/// over the field values posted (a button's or a timeline entry's <c>values</c>).
/// </summary>
public sealed record SchemaActionRequest(string Action, IReadOnlyDictionary<string, JsonElement>? Values);

/// <summary>
/// A data payload for a view / form prefill — values keyed like the profile API
/// (<c>Fields[key] = { value, visible }</c>). <c>Value</c> is a raw element to allow scalars,
/// arrays (tables), and objects.
/// </summary>
/// <param name="Fields">The values, by field key.</param>
/// <param name="Shown">
/// False when the data route answers that this application shows nothing for the character it was asked about
/// (<c>"shown": false</c>): a widget draws nothing at all, not even its empty state.
/// </param>
public sealed record SchemaData(IReadOnlyDictionary<string, SchemaFieldValue>? Fields, bool Shown = true);

/// <summary>One datum: its value plus whether the viewer may see it (softcode-owned).</summary>
public sealed record SchemaFieldValue(JsonElement? Value, bool Visible = true);
