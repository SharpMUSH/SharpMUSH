using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SharpMUSH.Plugins.World.Common;

/// <summary>A list a field gives: its items, what goes between them as text, and the list as JSON.</summary>
public sealed record WorldItems(IReadOnlyList<string> Items, Func<JsonNode> ToJson, string Separator = " ")
{
	/// <summary>A list whose JSON is an array of its items.</summary>
	public static WorldItems Of(IReadOnlyList<string> items, string separator = " ") =>
		new(items, () => new JsonArray([.. items.Select(item => (JsonNode?)item)]), separator);
}

/// <summary>A JSON object kept as it was written.</summary>
public sealed record WorldJson(string Text);

/// <summary>What one field gives, as text or as JSON. Empty text says nothing, and has no key in JSON.</summary>
public union WorldValue(string, int, bool, WorldItems, WorldJson);

/// <summary>Writes a <see cref="WorldValue"/>.</summary>
public static class WorldValues
{
	/// <summary>A place's data may be as deep as a reader takes (64), and a window puts it three levels further in.</summary>
	private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 128 };

	/// <summary>The value as text.</summary>
	public static MarkupText Text(this WorldValue value) => value switch
	{
		string text => MarkupText.Plain(text),
		int number => MarkupText.Plain(number.ToString(CultureInfo.InvariantCulture)),
		bool flag => MarkupText.Plain(flag ? "1" : "0"),
		WorldItems list => MarkupText.Join(MarkupText.Plain(list.Separator), list.Items.Select(MarkupText.Plain)),
		WorldJson json => MarkupText.Plain(json.Text),
	};

	/// <summary>The value as JSON; null when it says nothing.</summary>
	public static JsonNode? Json(this WorldValue value) => value switch
	{
		string text when string.IsNullOrWhiteSpace(text) => null,
		string text => JsonValue.Create(text),
		int number => JsonValue.Create(number),
		bool flag => JsonValue.Create(flag),
		WorldItems { Items.Count: 0 } => null,
		WorldItems list => list.ToJson(),
		WorldJson json => WorldPlaceData.Parse(json.Text),
	};

	/// <summary>An object with a key for each field that says something.</summary>
	public static JsonObject Object<T>(IEnumerable<(T Field, WorldValue Value)> values) where T : struct, Enum
	{
		var result = new JsonObject();
		foreach (var (field, value) in values)
			if (value.Json() is { } json) result[WorldFieldList<T>.Name(field)] = json;
		return result;
	}

	/// <summary>JSON as a function gives it, on one line.</summary>
	public static string Write(JsonNode node) => node.ToJsonString(Relaxed);
}
